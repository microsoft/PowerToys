// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Security.AccessControl;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Storage.FileSystem;

namespace Microsoft.CmdPal.Ext.Run;

internal static partial class RunExecutableResolver
{
    internal static Lease? Open(string path, string? expectedFamily)
    {
        FileStream? file = null;
        SafeFileHandle? link = null;
        try
        {
            if (!IsLocalExecutable(path))
            {
                return null;
            }

            path = Path.GetFullPath(path);
            RunPackageAlias? package = null;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            {
                link = PInvoke.CreateFile(
                    path,
                    (uint)FileSystemRights.ReadAttributes,
                    FILE_SHARE_MODE.FILE_SHARE_READ,
                    null,
                    FILE_CREATION_DISPOSITION.OPEN_EXISTING,
                    FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OPEN_REPARSE_POINT,
                    null);
                if (link.IsInvalid)
                {
                    return null;
                }

                package = RunPackageAlias.Read(link);
            }

            if (expectedFamily is not null && !string.Equals(package?.Family, expectedFamily, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var target = package?.Target ?? path;
            if (!IsLocalExecutable(target))
            {
                return null;
            }

            file = File.OpenRead(target);
            var resolved = FinalPath(file.SafeFileHandle);
            if (resolved is null || !IsLocalExecutable(resolved) || !PInvoke.GetFileInformationByHandle(file.SafeFileHandle, out var info))
            {
                return null;
            }

            var trusted = package is null
                ? link is null && path.Equals(resolved, StringComparison.OrdinalIgnoreCase) && RunProtectedPath.IsProtected(resolved, file)
                : package.Verify(path, resolved);
            var fingerprint = trusted
                ? FormattableString.Invariant($"{info.dwVolumeSerialNumber:X8}{info.nFileIndexHigh:X8}{info.nFileIndexLow:X8}{info.ftLastWriteTime.dwHighDateTime:X8}{info.ftLastWriteTime.dwLowDateTime:X8}")
                : Convert.ToHexString(SHA256.HashData(file));
            var appId = package is null ? null : $"{package.Family}!{package.Application}";
            var identity = new Identity(package is null ? resolved : path, resolved, appId, trusted, fingerprint);
            var lease = new Lease(identity, file, link);
            file = null;
            link = null;
            return lease;
        }
        catch (Exception)
        {
            // File system and package queries can fail independently during an install or update.
            return null;
        }
        finally
        {
            file?.Dispose();
            link?.Dispose();
        }
    }

    private static bool IsLocalExecutable(string path)
    {
        return Path.IsPathFullyQualified(path) && char.IsAsciiLetter(path[0]) && path[1] == ':' &&
            !path.AsSpan(2).Contains(':') && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
            new DriveInfo(Path.GetPathRoot(path)!).DriveType != DriveType.Network;
    }

    private static string? FinalPath(SafeFileHandle file)
    {
        Span<char> buffer = stackalloc char[512];
        var length = PInvoke.GetFinalPathNameByHandle(file, buffer, GETFINALPATHNAMEBYHANDLE_FLAGS.FILE_NAME_NORMALIZED);
        if (length >= buffer.Length && length <= 32768)
        {
            buffer = new char[length];
            length = PInvoke.GetFinalPathNameByHandle(file, buffer, GETFINALPATHNAMEBYHANDLE_FLAGS.FILE_NAME_NORMALIZED);
        }

        return length > 4 && length < buffer.Length && buffer.StartsWith(@"\\?\", StringComparison.Ordinal)
            ? buffer[4..(int)length].ToString()
            : null;
    }

    internal sealed record Identity(string LaunchPath, string Target, string? AppUserModelId, bool IsProtected, string Fingerprint);

    // Keep files open without write or delete sharing through Process.Start. Confirmation
    // releases the handles and reopens both files after the user responds.
    internal sealed partial class Lease : IDisposable
    {
        private readonly FileStream? _file;
        private readonly SafeFileHandle? _alias;

        internal Lease(Identity identity, FileStream? file = null, SafeFileHandle? alias = null)
        {
            Identity = identity;
            _file = file;
            _alias = alias;
        }

        internal Identity Identity { get; }

        public void Dispose()
        {
            _file?.Dispose();
            _alias?.Dispose();
        }
    }
}
