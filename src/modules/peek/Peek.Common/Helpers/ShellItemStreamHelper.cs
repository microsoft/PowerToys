// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;
using System.Threading.Tasks;

using ManagedCommon;
using Peek.Common.Models;

using SIGDN = Windows.Win32.UI.Shell.SIGDN;

namespace Peek.Common.Helpers;

public static class ShellItemStreamHelper
{
    public const string TempSubFolderName = "PeekTemp";

    public const long DefaultMaxExtractBytes = 256L * 1024 * 1024;

    private const int CopyBufferSize = 81920;

    private const int StatFlagNoName = 1;

    private const string FallbackFileName = "item";

    private const int ENotImpl = unchecked((int)0x80004001);

    private const int ENoInterface = unchecked((int)0x80004002);

    private const int CopyEngineEUserCancelled = unchecked((int)0x80270000);

    private const uint ClsctxInprocServer = 0x1;

#pragma warning disable SA1310 // Field names should not contain underscore
    private const uint FOF_SILENT = 0x4;
    private const uint FOF_NOCONFIRMATION = 0x10;
    private const uint FOF_NOCONFIRMMKDIR = 0x200;
    private const uint FOF_NOERRORUI = 0x400;
    private const uint FOFX_NOSKIPJUNCTIONS = 0x10000;
    private const uint FOFX_EARLYFAILURE = 0x100000;
    private const uint FOFX_NOCOPYHOOKS = 0x800000;
    private const uint FOFX_DONTDISPLAYSOURCEPATH = 0x4000000;
    private const uint FOFX_DONTDISPLAYDESTPATH = 0x8000000;
#pragma warning restore SA1310 // Field names should not contain underscore

    private const uint FileOperationExtractFlags = FOF_SILENT | FOF_NOCONFIRMATION |
        FOF_NOCONFIRMMKDIR | FOF_NOERRORUI | FOFX_NOSKIPJUNCTIONS | FOFX_EARLYFAILURE |
        FOFX_NOCOPYHOOKS | FOFX_DONTDISPLAYSOURCEPATH | FOFX_DONTDISPLAYDESTPATH;

    // BHID_Stream: {1CEBB3AB-7C10-499A-A417-92CA16C4CB83}
    private static readonly Guid BhidStream = new("1cebb3ab-7c10-499a-a417-92ca16c4cb83");

    // IID_IStream: {0000000C-0000-0000-C000-000000000046}
    private static readonly Guid IidIStream = new("0000000c-0000-0000-c000-000000000046");

    // IID_IShellItem: {43826D1E-E718-42EE-BC55-A1E261C37BFE}
    private static readonly Guid IidIShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");

    // IID_IShellItem2: {7E9FB0D3-919F-4307-AB2E-9B1860310C93}
    private static readonly Guid IidIShellItem2 = new("7e9fb0d3-919f-4307-ab2e-9b1860310c93");

    // CLSID_FileOperation: {3AD05575-8857-4850-9277-11B85BDB8E09}
    private static readonly Guid ClsidFileOperation = new("3ad05575-8857-4850-9277-11b85bdb8e09");

    // IID_IFileOperation: {947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8}
    private static readonly Guid IidIFileOperation = new("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8");

    // PKEY_Size: {B725F130-47EF-101A-A5F1-02608C9EEBAC}, 12
    private static readonly PropertyKey PkeySize = new(new Guid("b725f130-47ef-101a-a5f1-02608c9eebac"), 12);

    // PKEY_FileName (System.FileName): {41CF5AE0-F75A-4806-BD87-59C7D9248EB9}, 100
    private static readonly PropertyKey PkeyFileName = new(new Guid("41cf5ae0-f75a-4806-bd87-59c7d9248eb9"), 100);

    // Serialize async shell extractions so rapid navigation over half-duplex transports
    // (such as MTP/USB portable devices) does not issue overlapping reads against the same device.
    private static readonly SemaphoreSlim ExtractionGate = new(1, 1);

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    [Flags]
    public enum ShellAttributes : uint
    {
        None = 0,
        CanCopy = 0x00000001,
        Stream = 0x00400000,
        Browsable = 0x08000000,
        Folder = 0x20000000,
        FileSystem = 0x40000000,
    }

    private const ShellAttributes ExtractableVirtualItemMask =
        ShellAttributes.Stream |
        ShellAttributes.CanCopy |
        ShellAttributes.FileSystem |
        ShellAttributes.Folder;

    private const ShellAttributes ExtractableVirtualItemExpected =
        ShellAttributes.Stream |
        ShellAttributes.CanCopy;

    public static string GetTempBaseDirectory() =>
        Path.Combine(Path.GetTempPath(), TempSubFolderName);

    /// <summary>
    /// Determines whether <paramref name="shellItem"/> represents a non-filesystem virtual file
    /// (for example, an entry inside a compressed archive or a file on an MTP/WPD portable device)
    /// that exposes a copyable data stream and can be materialized to a temporary file for preview.
    /// </summary>
    public static bool IsExtractableVirtualItem(IShellItem shellItem)
    {
        ArgumentNullException.ThrowIfNull(shellItem);

        if (!TryGetAttributes(shellItem, (uint)ExtractableVirtualItemMask, out uint itemAttribs))
        {
            return false;
        }

        return ((ShellAttributes)itemAttribs & ExtractableVirtualItemMask) == ExtractableVirtualItemExpected;
    }

    public static string SanitizeFileName(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return FallbackFileName;
        }

        // Normalize both slash styles before taking the leaf name to prevent path traversal.
        string normalized = displayName.Replace('/', '\\');
        string fileName = Path.GetFileName(normalized);

        if (string.IsNullOrWhiteSpace(fileName))
        {
            return FallbackFileName;
        }

        char[] invalidChars = Path.GetInvalidFileNameChars();
        char[] chars = fileName.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if (Array.IndexOf(invalidChars, chars[i]) >= 0)
            {
                chars[i] = '_';
            }
        }

        string sanitized = new string(chars).Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(sanitized) || sanitized is "." or "..")
        {
            return FallbackFileName;
        }

        string baseName = Path.GetFileNameWithoutExtension(sanitized);
        if (ReservedDeviceNames.Contains(baseName))
        {
            sanitized = "_" + sanitized;
        }

        return sanitized;
    }

    public static async Task<string?> ExtractToTempFileAsync(
        IShellItem shellItem,
        CancellationToken cancellationToken,
        long maxBytes = DefaultMaxExtractBytes,
        string? tempBaseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(shellItem);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);

        await ExtractionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(
                () => ExtractToTempFileCore(shellItem, cancellationToken, maxBytes, tempBaseDirectory),
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ExtractionGate.Release();
        }
    }

    public static string? ExtractToTempFileCore(
        IShellItem shellItem,
        CancellationToken cancellationToken,
        long maxBytes = DefaultMaxExtractBytes,
        string? tempBaseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(shellItem);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);

        cancellationToken.ThrowIfCancellationRequested();

        // Prefer System.FileName (PKEY_FileName) because it preserves the real filename and
        // extension across both archives (even when Explorer hides known extensions) and
        // portable devices (where SIGDN_PARENTRELATIVEPARSING is an opaque WPD object GUID).
        string displayName = TryGetShellFileName(shellItem);
        if (string.IsNullOrEmpty(displayName))
        {
            displayName = TryGetDisplayName(shellItem, SIGDN.SIGDN_PARENTRELATIVEPARSING);
        }

        if (string.IsNullOrEmpty(displayName))
        {
            displayName = TryGetDisplayName(shellItem, SIGDN.SIGDN_DESKTOPABSOLUTEPARSING);
        }

        if (string.IsNullOrEmpty(displayName))
        {
            displayName = TryGetDisplayName(shellItem, SIGDN.SIGDN_NORMALDISPLAY);
        }

        string safeFileName = SanitizeFileName(displayName);
        string baseDir = tempBaseDirectory ?? GetTempBaseDirectory();
        string uniqueFolder = Path.Combine(baseDir, Path.GetFileNameWithoutExtension(Path.GetRandomFileName()));
        string destinationPath = Path.Combine(uniqueFolder, safeFileName);

        IntPtr streamPtr = IntPtr.Zero;
        IStream? comStream = null;
        bool succeeded = false;

        try
        {
            Directory.CreateDirectory(uniqueFolder);
            cancellationToken.ThrowIfCancellationRequested();

            bool streamUnsupported = false;
            try
            {
                shellItem.BindToHandler(IntPtr.Zero, BhidStream, IidIStream, out streamPtr);
            }
            catch (Exception ex) when (IsStreamHandlerUnsupported(ex))
            {
                streamUnsupported = true;
            }

            if (!streamUnsupported)
            {
                if (streamPtr == IntPtr.Zero)
                {
                    Logger.LogError($"BindToHandler(BHID_Stream) returned a null stream for '{safeFileName}'.");
                    return null;
                }

                comStream = (IStream)Marshal.GetObjectForIUnknown(streamPtr);
                CopyFromComStream(comStream, destinationPath, maxBytes, cancellationToken);

                succeeded = true;
                return destinationPath;
            }

            // Windows 11 native libarchive shell handlers (.tar, .tar.gz, .7z, .rar, etc.)
            // report SFGAO_STREAM | SFGAO_CANCOPY but return E_NOINTERFACE for BHID_Stream;
            // fall back to IFileOperation on a dedicated STA thread.
            if (TryExtractWithFileOperation(
                shellItem, uniqueFolder, safeFileName, maxBytes, cancellationToken))
            {
                ClearReadOnlyAttributeQuietly(destinationPath);
                succeeded = true;
                return destinationPath;
            }

            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logger.LogError($"Extracting shell item '{safeFileName}' failed: {ex.Message}", ex);
            return null;
        }
        finally
        {
            if (comStream != null)
            {
                ReleaseIfComObject(comStream);
            }

            if (streamPtr != IntPtr.Zero)
            {
                Marshal.Release(streamPtr);
            }

            if (!succeeded)
            {
                TryDeleteDirectoryQuietly(uniqueFolder);
            }
        }
    }

    public static void CopyFromComStream(
        IStream comStream,
        string destinationPath,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(comStream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);

        // Best-effort upfront size check so oversized archive entries fail fast before writing.
        try
        {
            comStream.Stat(out STATSTG stat, StatFlagNoName);
            if (stat.cbSize > maxBytes)
            {
                throw new InvalidOperationException(
                    $"Shell item size ({stat.cbSize} bytes) exceeds maximum allowed extraction size ({maxBytes} bytes).");
            }
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception)
        {
            // Some shell streams do not support Stat(); enforce maxBytes while reading below.
        }

        IntPtr bytesReadPtr = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            byte[] buffer = new byte[CopyBufferSize];
            long totalBytesRead = 0;

            using FileStream fileStream = new(
                destinationPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                CopyBufferSize);

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                Marshal.WriteInt32(bytesReadPtr, 0);
                comStream.Read(buffer, buffer.Length, bytesReadPtr);
                int bytesRead = Marshal.ReadInt32(bytesReadPtr);

                if (bytesRead <= 0)
                {
                    break;
                }

                totalBytesRead += bytesRead;
                if (totalBytesRead > maxBytes)
                {
                    throw new InvalidOperationException(
                        $"Shell item stream exceeds maximum allowed extraction size ({maxBytes} bytes).");
                }

                fileStream.Write(buffer, 0, bytesRead);
            }

            fileStream.Flush();
        }
        finally
        {
            Marshal.FreeHGlobal(bytesReadPtr);
        }
    }

    public static void DeleteTempDirectory(string? tempBaseDirectory = null, bool suppressErrors = false)
    {
        string tempPath = tempBaseDirectory ?? GetTempBaseDirectory();
        if (!Directory.Exists(tempPath))
        {
            return;
        }

        try
        {
            Directory.Delete(tempPath, recursive: true);
            return;
        }
        catch (Exception)
        {
            // Fall back to best-effort per-entry cleanup so one locked preview file
            // does not prevent removing the rest of the temp folder.
        }

        foreach (string subDir in Directory.EnumerateDirectories(tempPath))
        {
            TryDeleteDirectoryQuietly(subDir, suppressErrors);
        }

        foreach (string file in Directory.EnumerateFiles(tempPath))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex)
            {
                if (!suppressErrors)
                {
                    Logger.LogError($"Deleting temporary file '{file}' failed: {ex.Message}", ex);
                }
            }
        }

        TryDeleteDirectoryQuietly(tempPath, suppressErrors);
    }

    public static void TryDeleteTempItemDirectory(string? extractedFilePath, string? tempBaseDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(extractedFilePath))
        {
            return;
        }

        string? itemDir = Path.GetDirectoryName(extractedFilePath);
        if (string.IsNullOrEmpty(itemDir))
        {
            return;
        }

        string fullBase = Path.GetFullPath(tempBaseDirectory ?? GetTempBaseDirectory())
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string fullItemDir = Path.GetFullPath(itemDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        if (!fullItemDir.StartsWith(fullBase, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fullItemDir, fullBase, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        TryDeleteDirectoryQuietly(itemDir);
    }

    private static bool TryGetAttributes(IShellItem shellItem, uint mask, out uint attributes)
    {
        try
        {
            shellItem.GetAttributes(mask, out attributes);
            return true;
        }
        catch (Exception)
        {
            attributes = 0;
            return false;
        }
    }

    private static string TryGetShellFileName(IShellItem shellItem)
    {
        if (!Marshal.IsComObject(shellItem))
        {
            return string.Empty;
        }

        try
        {
            if (shellItem is IInternalShellItem2 item2)
            {
                PropertyKey fileNameKey = PkeyFileName;
                if (item2.GetString(ref fileNameKey, out string fileName) == 0 && !string.IsNullOrWhiteSpace(fileName))
                {
                    return fileName;
                }
            }
        }
        catch (Exception)
        {
            // Fall back to SIGDN display names when IShellItem2 or System.FileName is unavailable.
        }

        return string.Empty;
    }

    private static string TryGetDisplayName(IShellItem shellItem, SIGDN displayNameType)
    {
        try
        {
            return shellItem.GetDisplayName(displayNameType) ?? string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static bool IsStreamHandlerUnsupported(Exception ex) =>
        ex is InvalidCastException or NotImplementedException ||
        (ex is COMException comEx && (comEx.HResult == ENoInterface || comEx.HResult == ENotImpl));

    private static bool TryExtractWithFileOperation(
        IShellItem shellItem,
        string destinationFolder,
        string safeFileName,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!Marshal.IsComObject(shellItem))
        {
            return false;
        }

        int hrPidl = NativeShellInterop.SHGetIDListFromObject(shellItem, out IntPtr pidl);
        if (hrPidl != 0 || pidl == IntPtr.Zero)
        {
            Logger.LogError($"SHGetIDListFromObject failed for '{safeFileName}' with HRESULT 0x{hrPidl:X8}.");
            return false;
        }

        try
        {
            bool extracted = false;
            Exception? threadException = null;

            Thread staThread = new(() =>
            {
                try
                {
                    extracted = ExtractWithFileOperationOnSta(
                        pidl,
                        destinationFolder,
                        safeFileName,
                        maxBytes,
                        cancellationToken);
                }
                catch (Exception ex)
                {
                    threadException = ex;
                }
            })
            {
                IsBackground = true,
                Name = "PeekArchiveFileOperation",
            };

            staThread.SetApartmentState(ApartmentState.STA);
            staThread.Start();
            staThread.Join();

            if (threadException is OperationCanceledException)
            {
                throw threadException;
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (threadException != null)
            {
                Logger.LogError($"IFileOperation extraction failed for '{safeFileName}': {threadException.Message}", threadException);
                return false;
            }

            return extracted;
        }
        finally
        {
            NativeShellInterop.CoTaskMemFree(pidl);
        }
    }

    private static bool ExtractWithFileOperationOnSta(
        IntPtr pidl,
        string destinationFolder,
        string safeFileName,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IntPtr sourceItemPtr = IntPtr.Zero;
        IntPtr item2Ptr = IntPtr.Zero;
        IntPtr destFolderPtr = IntPtr.Zero;
        IntPtr fileOpPtr = IntPtr.Zero;
        IInternalShellItem2? item2 = null;
        IInternalFileOperation? fileOp = null;
        uint adviseCookie = 0;

        try
        {
            Guid iidShellItem = IidIShellItem;
            int hrSource = NativeShellInterop.SHCreateItemFromIDList(pidl, ref iidShellItem, out sourceItemPtr);
            if (hrSource != 0 || sourceItemPtr == IntPtr.Zero)
            {
                Logger.LogError($"SHCreateItemFromIDList failed for '{safeFileName}' with HRESULT 0x{hrSource:X8}.");
                return false;
            }

            // Best-effort upfront size check via PKEY_Size before starting extraction.
            Guid iidShellItem2 = IidIShellItem2;
            if (Marshal.QueryInterface(sourceItemPtr, in iidShellItem2, out item2Ptr) == 0 && item2Ptr != IntPtr.Zero)
            {
                item2 = (IInternalShellItem2)Marshal.GetObjectForIUnknown(item2Ptr);
                PropertyKey sizeKey = PkeySize;
                if (item2.GetUInt64(ref sizeKey, out ulong itemSize) == 0 && itemSize > (ulong)maxBytes)
                {
                    Logger.LogError(
                        $"Shell item '{safeFileName}' size ({itemSize} bytes) exceeds maximum allowed extraction size ({maxBytes} bytes).");
                    return false;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();

            int hrDest = NativeShellInterop.SHCreateItemFromParsingName(
                destinationFolder,
                IntPtr.Zero,
                ref iidShellItem,
                out destFolderPtr);
            if (hrDest != 0 || destFolderPtr == IntPtr.Zero)
            {
                Logger.LogError($"SHCreateItemFromParsingName failed for temp folder with HRESULT 0x{hrDest:X8}.");
                return false;
            }

            Guid clsidFileOp = ClsidFileOperation;
            Guid iidFileOp = IidIFileOperation;
            int hrCreate = NativeShellInterop.CoCreateInstance(
                ref clsidFileOp,
                IntPtr.Zero,
                ClsctxInprocServer,
                ref iidFileOp,
                out fileOpPtr);
            if (hrCreate != 0 || fileOpPtr == IntPtr.Zero)
            {
                Logger.LogError($"CoCreateInstance(CLSID_FileOperation) failed with HRESULT 0x{hrCreate:X8}.");
                return false;
            }

            fileOp = (IInternalFileOperation)Marshal.GetObjectForIUnknown(fileOpPtr);

            int hrFlags = fileOp.SetOperationFlags(FileOperationExtractFlags);
            if (hrFlags != 0)
            {
                Logger.LogError($"IFileOperation.SetOperationFlags failed with HRESULT 0x{hrFlags:X8}.");
                return false;
            }

            var progressSink = new CancelableFileOperationProgressSink(cancellationToken);
            if (fileOp.Advise(progressSink, out uint cookie) == 0)
            {
                adviseCookie = cookie;
            }

            int hrCopy = fileOp.CopyItem(sourceItemPtr, destFolderPtr, safeFileName, IntPtr.Zero);
            if (hrCopy != 0)
            {
                Logger.LogError($"IFileOperation.CopyItem failed for '{safeFileName}' with HRESULT 0x{hrCopy:X8}.");
                return false;
            }

            int hrPerform = fileOp.PerformOperations();

            if (cancellationToken.IsCancellationRequested || hrPerform == CopyEngineEUserCancelled)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            bool aborted = false;
            _ = fileOp.GetAnyOperationsAborted(out aborted);
            if (hrPerform < 0 || aborted)
            {
                Logger.LogError(
                    $"IFileOperation.PerformOperations failed for '{safeFileName}' (HRESULT=0x{hrPerform:X8}, aborted={aborted}).");
                return false;
            }

            string destinationPath = Path.Combine(destinationFolder, safeFileName);
            if (!File.Exists(destinationPath))
            {
                Logger.LogError($"IFileOperation reported success for '{safeFileName}', but '{destinationPath}' was not created.");
                return false;
            }

            long extractedLength = new FileInfo(destinationPath).Length;
            if (extractedLength > maxBytes)
            {
                Logger.LogError(
                    $"Extracted shell item '{safeFileName}' ({extractedLength} bytes) exceeds maximum allowed size ({maxBytes} bytes).");
                return false;
            }

            return true;
        }
        finally
        {
            if (fileOp != null && adviseCookie != 0)
            {
                _ = fileOp.Unadvise(adviseCookie);
            }

            if (fileOp != null)
            {
                ReleaseIfComObject(fileOp);
            }

            if (fileOpPtr != IntPtr.Zero)
            {
                Marshal.Release(fileOpPtr);
            }

            if (destFolderPtr != IntPtr.Zero)
            {
                Marshal.Release(destFolderPtr);
            }

            if (item2 != null)
            {
                ReleaseIfComObject(item2);
            }

            if (item2Ptr != IntPtr.Zero)
            {
                Marshal.Release(item2Ptr);
            }

            if (sourceItemPtr != IntPtr.Zero)
            {
                Marshal.Release(sourceItemPtr);
            }
        }
    }

    private static void ClearReadOnlyAttributeQuietly(string filePath)
    {
        try
        {
            FileAttributes attributes = File.GetAttributes(filePath);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(filePath, attributes & ~FileAttributes.ReadOnly);
            }
        }
        catch (Exception)
        {
            // Best-effort cleanup so read-only archive entries can be deleted cleanly later.
        }
    }

    private static void ReleaseIfComObject(object obj)
    {
        if (Marshal.IsComObject(obj))
        {
            Marshal.ReleaseComObject(obj);
        }
    }

    private static void TryDeleteDirectoryQuietly(string path, bool suppressErrors = false)
    {
        try
        {
            if (Directory.Exists(path))
            {
                foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    ClearReadOnlyAttributeQuietly(file);
                }

                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex)
        {
            if (!suppressErrors)
            {
                Logger.LogError($"Deleting temporary folder '{path}' failed: {ex.Message}", ex);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Fmtid;
        public uint Pid;

        public PropertyKey(Guid fmtid, uint pid)
        {
            Fmtid = fmtid;
            Pid = pid;
        }
    }

    [ComImport]
    [Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInternalShellItem2
    {
        [PreserveSig]
        int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);

        [PreserveSig]
        int GetParent(out IntPtr ppsi);

        [PreserveSig]
        int GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);

        [PreserveSig]
        int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);

        [PreserveSig]
        int Compare(IntPtr psi, uint hint, out int piOrder);

        [PreserveSig]
        int GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);

        [PreserveSig]
        int GetPropertyStoreWithCreateObject(int flags, IntPtr punkCreateObject, ref Guid riid, out IntPtr ppv);

        [PreserveSig]
        int GetPropertyStoreForKeys(IntPtr rgKeys, uint cKeys, int flags, ref Guid riid, out IntPtr ppv);

        [PreserveSig]
        int GetPropertyDescriptionList(ref PropertyKey keyType, ref Guid riid, out IntPtr ppv);

        [PreserveSig]
        int Update(IntPtr pbc);

        [PreserveSig]
        int GetProperty(ref PropertyKey key, IntPtr ppropvar);

        [PreserveSig]
        int GetCLSID(ref PropertyKey key, out Guid pclsid);

        [PreserveSig]
        int GetFileTime(ref PropertyKey key, out long pft);

        [PreserveSig]
        int GetInt32(ref PropertyKey key, out int pi);

        [PreserveSig]
        int GetString(ref PropertyKey key, [MarshalAs(UnmanagedType.LPWStr)] out string ppsz);

        [PreserveSig]
        int GetUInt32(ref PropertyKey key, out uint pui);

        [PreserveSig]
        int GetUInt64(ref PropertyKey key, out ulong pull);

        [PreserveSig]
        int GetBool(ref PropertyKey key, [MarshalAs(UnmanagedType.Bool)] out bool pf);
    }

    [ComImport]
    [Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInternalFileOperationProgressSink
    {
        [PreserveSig]
        int StartOperations();

        [PreserveSig]
        int FinishOperations(int hrResult);

        [PreserveSig]
        int PreRenameItem(uint dwFlags, IntPtr psiItem, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName);

        [PreserveSig]
        int PostRenameItem(uint dwFlags, IntPtr psiItem, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName, int hrRename, IntPtr psiNewlyCreated);

        [PreserveSig]
        int PreMoveItem(uint dwFlags, IntPtr psiItem, IntPtr psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName);

        [PreserveSig]
        int PostMoveItem(uint dwFlags, IntPtr psiItem, IntPtr psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName, int hrMove, IntPtr psiNewlyCreated);

        [PreserveSig]
        int PreCopyItem(uint dwFlags, IntPtr psiItem, IntPtr psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName);

        [PreserveSig]
        int PostCopyItem(uint dwFlags, IntPtr psiItem, IntPtr psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName, int hrCopy, IntPtr psiNewlyCreated);

        [PreserveSig]
        int PreDeleteItem(uint dwFlags, IntPtr psiItem);

        [PreserveSig]
        int PostDeleteItem(uint dwFlags, IntPtr psiItem, int hrDelete, IntPtr psiNewlyCreated);

        [PreserveSig]
        int PreNewItem(uint dwFlags, IntPtr psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName);

        [PreserveSig]
        int PostNewItem(uint dwFlags, IntPtr psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName, [MarshalAs(UnmanagedType.LPWStr)] string? pszTemplateName, uint dwFileAttributes, int hrNew, IntPtr psiNewItem);

        [PreserveSig]
        int UpdateProgress(uint iWorkTotal, uint iWorkSoFar);

        [PreserveSig]
        int ResetTimer();

        [PreserveSig]
        int PauseTimer();

        [PreserveSig]
        int ResumeTimer();
    }

    [ComImport]
    [Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInternalFileOperation
    {
        [PreserveSig]
        int Advise(IInternalFileOperationProgressSink pfops, out uint pdwCookie);

        [PreserveSig]
        int Unadvise(uint dwCookie);

        [PreserveSig]
        int SetOperationFlags(uint dwOperationFlags);

        [PreserveSig]
        int SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string pszMessage);

        [PreserveSig]
        int SetProgressDialog(IntPtr popd);

        [PreserveSig]
        int SetProperties(IntPtr pproparray);

        [PreserveSig]
        int SetOwnerWindow(IntPtr hwndOwner);

        [PreserveSig]
        int ApplyPropertiesToItem(IntPtr psiItem);

        [PreserveSig]
        int ApplyPropertiesToItems(IntPtr punkItems);

        [PreserveSig]
        int RenameItem(IntPtr psiItem, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, IntPtr pfopsItem);

        [PreserveSig]
        int RenameItems(IntPtr pUnkItems, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);

        [PreserveSig]
        int MoveItem(IntPtr psiItem, IntPtr psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName, IntPtr pfopsItem);

        [PreserveSig]
        int MoveItems(IntPtr punkItems, IntPtr psiDestinationFolder);

        [PreserveSig]
        int CopyItem(IntPtr psiItem, IntPtr psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName, IntPtr pfopsItem);

        [PreserveSig]
        int CopyItems(IntPtr punkItems, IntPtr psiDestinationFolder);

        [PreserveSig]
        int DeleteItem(IntPtr psiItem, IntPtr pfopsItem);

        [PreserveSig]
        int DeleteItems(IntPtr punkItems);

        [PreserveSig]
        int NewItem(IntPtr psiDestinationFolder, uint dwFileAttributes, [MarshalAs(UnmanagedType.LPWStr)] string pszName, [MarshalAs(UnmanagedType.LPWStr)] string? pszTemplateName, IntPtr pfopsItem);

        [PreserveSig]
        int PerformOperations();

        [PreserveSig]
        int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool pfAnyOperationsAborted);
    }

    private sealed class CancelableFileOperationProgressSink(CancellationToken cancellationToken) : IInternalFileOperationProgressSink
    {
        private readonly CancellationToken _cancellationToken = cancellationToken;

        private int CheckCancellation() => _cancellationToken.IsCancellationRequested ? CopyEngineEUserCancelled : 0;

        public int StartOperations() => CheckCancellation();

        public int FinishOperations(int hrResult) => 0;

        public int PreRenameItem(uint dwFlags, IntPtr psiItem, string? pszNewName) => CheckCancellation();

        public int PostRenameItem(uint dwFlags, IntPtr psiItem, string? pszNewName, int hrRename, IntPtr psiNewlyCreated) => CheckCancellation();

        public int PreMoveItem(uint dwFlags, IntPtr psiItem, IntPtr psiDestinationFolder, string? pszNewName) => CheckCancellation();

        public int PostMoveItem(uint dwFlags, IntPtr psiItem, IntPtr psiDestinationFolder, string? pszNewName, int hrMove, IntPtr psiNewlyCreated) => CheckCancellation();

        public int PreCopyItem(uint dwFlags, IntPtr psiItem, IntPtr psiDestinationFolder, string? pszNewName) => CheckCancellation();

        public int PostCopyItem(uint dwFlags, IntPtr psiItem, IntPtr psiDestinationFolder, string? pszNewName, int hrCopy, IntPtr psiNewlyCreated) => CheckCancellation();

        public int PreDeleteItem(uint dwFlags, IntPtr psiItem) => CheckCancellation();

        public int PostDeleteItem(uint dwFlags, IntPtr psiItem, int hrDelete, IntPtr psiNewlyCreated) => CheckCancellation();

        public int PreNewItem(uint dwFlags, IntPtr psiDestinationFolder, string? pszNewName) => CheckCancellation();

        public int PostNewItem(uint dwFlags, IntPtr psiDestinationFolder, string? pszNewName, string? pszTemplateName, uint dwFileAttributes, int hrNew, IntPtr psiNewItem) => CheckCancellation();

        public int UpdateProgress(uint iWorkTotal, uint iWorkSoFar) => CheckCancellation();

        public int ResetTimer() => 0;

        public int PauseTimer() => 0;

        public int ResumeTimer() => 0;
    }

    private static class NativeShellInterop
    {
        [DllImport("shell32.dll")]
        internal static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)] object punk, out IntPtr ppidl);

        [DllImport("shell32.dll")]
        internal static extern int SHCreateItemFromIDList(IntPtr pidl, ref Guid riid, out IntPtr ppv);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        internal static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            ref Guid riid,
            out IntPtr ppv);

        [DllImport("ole32.dll")]
        internal static extern int CoCreateInstance(
            ref Guid rclsid,
            IntPtr pUnkOuter,
            uint dwClsContext,
            ref Guid riid,
            out IntPtr ppv);

        [DllImport("ole32.dll")]
        internal static extern void CoTaskMemFree(IntPtr pv);
    }
}
