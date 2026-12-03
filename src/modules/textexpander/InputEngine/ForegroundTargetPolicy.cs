// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Microsoft.PowerToys.InputEngine;

/// <summary>
/// Enforces UIPI integrity-level bounds and process-image exclusions before synthetic input is sent to a foreground window.
/// Never authorizes driving windows above medium integrity, even when the host process is elevated.
/// </summary>
public static partial class ForegroundTargetPolicy
{
    /// <summary>
    /// Windows' medium mandatory integrity RID (<c>SECURITY_MANDATORY_MEDIUM_RID</c>).
    /// </summary>
    public const uint MediumIntegrity = 0x2000;

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;
    private const int TokenIntegrityLevel = 25;
    private const int ErrorInsufficientBuffer = 122;
    private const int InitialImagePathCapacity = 260;
    private const int MaxImagePathCapacity = 32_768;

    private static readonly Lazy<uint?> OurIntegrityLevelLazy = new(
        () => GetIntegrityLevel(GetCurrentProcess()),
        LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// Gets the cached mandatory integrity level RID of the current process, or <see langword="null"/> if it could not be determined.
    /// </summary>
    public static uint? OurIntegrityLevel => OurIntegrityLevelLazy.Value;

    internal static IntPtr CurrentProcessHandle => GetCurrentProcess();

    /// <summary>
    /// Confirms the medium-integrity driving ceiling and returns <see langword="true"/> when the current process
    /// itself runs at or below <see cref="MediumIntegrity"/>.
    /// </summary>
    /// <returns><see langword="true"/> when <see cref="OurIntegrityLevel"/> is known and at most <see cref="MediumIntegrity"/>; otherwise <see langword="false"/>.</returns>
    public static bool ApplyIntegrityCeiling()
    {
        return OurIntegrityLevel is uint level && level <= MediumIntegrity;
    }

    /// <summary>
    /// Returns <see langword="true"/> when synthetic input is allowed to target <paramref name="window"/>:
    /// the target process must be inspectable, its integrity level must be at most <c>min(OurIntegrityLevel, MediumIntegrity)</c>,
    /// and its executable image file name must not appear in <paramref name="excludedProcessImageNames"/>.
    /// Performs at most a single <c>OpenProcess</c> call per invocation.
    /// </summary>
    /// <param name="window">The foreground window handle to evaluate.</param>
    /// <param name="excludedProcessImageNames">Optional set of executable file names (e.g., <c>PowerToys.Settings.exe</c>) that must not be driven.</param>
    /// <returns><see langword="true"/> if synthetic input may drive <paramref name="window"/>; otherwise <see langword="false"/>.</returns>
    public static bool CanDriveWindow(IntPtr window, IReadOnlySet<string>? excludedProcessImageNames = null)
    {
        if (window == IntPtr.Zero)
        {
            return false;
        }

        _ = GetWindowThreadProcessId(window, out uint processId);
        if (processId == 0)
        {
            return false;
        }

        uint? ours = OurIntegrityLevel;
        if (ours is null)
        {
            return false;
        }

        uint ceiling = Math.Min(ours.Value, MediumIntegrity);

        if (processId == (uint)Environment.ProcessId)
        {
            if (ours.Value > ceiling)
            {
                return false;
            }

            if (excludedProcessImageNames is { Count: > 0 })
            {
                string? ownImage = TryGetProcessImageName(GetCurrentProcess());
                if (ownImage is null || IsExcludedProcessImagePath(ownImage, excludedProcessImageNames))
                {
                    return false;
                }
            }

            return true;
        }

        IntPtr process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (process == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            uint? theirs = GetIntegrityLevel(process);
            if (theirs is null || theirs.Value > ceiling)
            {
                return false;
            }

            if (excludedProcessImageNames is { Count: > 0 })
            {
                string? imagePath = TryGetProcessImageName(process);
                if (imagePath is null || IsExcludedProcessImagePath(imagePath, excludedProcessImageNames))
                {
                    return false;
                }
            }

            return true;
        }
        finally
        {
            _ = CloseHandle(process);
        }
    }

    /// <summary>
    /// Queries the full Win32 executable image path for <paramref name="processHandle"/> using
    /// <c>QueryFullProcessImageNameW</c>, dynamically resizing the buffer when <c>ERROR_INSUFFICIENT_BUFFER</c> (122) is returned.
    /// </summary>
    /// <param name="processHandle">An open process handle with at least <c>PROCESS_QUERY_LIMITED_INFORMATION</c>.</param>
    /// <returns>The full process image path, or <see langword="null"/> if it cannot be queried.</returns>
    public static string? TryGetProcessImageName(IntPtr processHandle)
    {
        return TryGetProcessImageName(processHandle, InitialImagePathCapacity);
    }

    internal static string? TryGetProcessImageName(IntPtr processHandle, int initialCapacity)
    {
        if (processHandle == IntPtr.Zero)
        {
            return null;
        }

        int capacity = Math.Clamp(initialCapacity, 1, MaxImagePathCapacity);
        while (capacity <= MaxImagePathCapacity)
        {
            char[] buffer = new char[capacity];
            uint length = (uint)buffer.Length;
            bool ok;
            unsafe
            {
                fixed (char* ptr = buffer)
                {
                    ok = QueryFullProcessImageNameW(processHandle, 0, ptr, ref length);
                }
            }

            if (ok)
            {
                return length == 0 ? null : new string(buffer, 0, (int)length);
            }

            if (Marshal.GetLastPInvokeError() != ErrorInsufficientBuffer || capacity >= MaxImagePathCapacity)
            {
                return null;
            }

            capacity = Math.Min(capacity * 2, MaxImagePathCapacity);
        }

        return null;
    }

    internal static bool IsExcludedProcessImagePath(string? imagePath, IReadOnlySet<string> excludedProcessImageNames)
    {
        if (string.IsNullOrEmpty(imagePath) || excludedProcessImageNames.Count == 0)
        {
            return false;
        }

        string fileName = Path.GetFileName(imagePath);
        if (excludedProcessImageNames.Contains(fileName))
        {
            return true;
        }

        if (excludedProcessImageNames is HashSet<string> hashSet
            && ReferenceEquals(hashSet.Comparer, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (string excluded in excludedProcessImageNames)
        {
            if (string.Equals(fileName, excluded, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static unsafe uint? GetIntegrityLevel(IntPtr process)
    {
        if (!OpenProcessToken(process, TokenQuery, out IntPtr token))
        {
            return null;
        }

        try
        {
            // Query required buffer size first; expected to fail with ERROR_INSUFFICIENT_BUFFER.
            _ = GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out uint size);
            uint minLabelSize = (uint)(IntPtr.Size + sizeof(uint));
            if (size < minLabelSize || size > 65_536)
            {
                return null;
            }

            byte[] buffer = new byte[size];
            fixed (byte* ptr = buffer)
            {
                if (!GetTokenInformation(token, TokenIntegrityLevel, (IntPtr)ptr, size, out _))
                {
                    return null;
                }

                // TOKEN_MANDATORY_LABEL.Label.Sid is a PSID at offset 0 on both x64 and ARM64.
                IntPtr sid = *(IntPtr*)ptr;
                if (sid == IntPtr.Zero)
                {
                    return null;
                }

                IntPtr countPointer = GetSidSubAuthorityCount(sid);
                if (countPointer == IntPtr.Zero)
                {
                    return null;
                }

                byte count = *(byte*)countPointer;
                if (count == 0)
                {
                    return null;
                }

                IntPtr levelPointer = GetSidSubAuthority(sid, (uint)(count - 1));
                if (levelPointer == IntPtr.Zero)
                {
                    return null;
                }

                return *(uint*)levelPointer;
            }
        }
        finally
        {
            _ = CloseHandle(token);
        }
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, char* lpExeName, ref uint lpdwSize);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr GetCurrentProcess();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr hObject);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetTokenInformation(IntPtr tokenHandle, int tokenInformationClass, IntPtr tokenInformation, uint tokenInformationLength, out uint returnLength);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr GetSidSubAuthorityCount(IntPtr pSid);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr GetSidSubAuthority(IntPtr pSid, uint nSubAuthority);
}
