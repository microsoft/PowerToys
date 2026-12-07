// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Answers whether synthetic input can reach a window. SendInput can't tell: against an elevated window it
/// reports success while UIPI discards the events, so integrity levels are compared before anything is
/// sent. Text Expander never drives above medium integrity, even when its host is elevated.
/// </summary>
internal static class InputTarget
{
    /// <summary>Windows' medium integrity RID (<c>SECURITY_MANDATORY_MEDIUM_RID</c>).</summary>
    internal const uint MediumIntegrity = 0x2000;

    private static readonly Lazy<uint?> CachedOwnIntegrity = new(static () => GetIntegrityLevel(Native.GetCurrentProcess()));
    private static readonly uint GuiThreadInfoSize = (uint)Marshal.SizeOf<Native.GUITHREADINFO>();

    /// <summary>
    /// Gets the highest integrity level this engine may drive. It cannot be promoted by
    /// user-controlled settings or snippet paths.
    /// </summary>
    public static uint TrustCeiling => MediumIntegrity;

    /// <summary>Applies a destination ceiling independent of user-controlled file paths.</summary>
    public static bool ApplyIntegrityCeiling()
    {
        return OurIntegrityLevel() is uint ours && ours <= MediumIntegrity;
    }

    /// <summary>
    /// True when input we synthesize can reach <paramref name="window"/>. False when the target can't be
    /// inspected (elevated or protected processes): nothing is sent there, and the trigger stays as typed.
    /// </summary>
    public static bool CanDrive(IntPtr window)
    {
        if (window == IntPtr.Zero)
        {
            return false;
        }

        _ = Native.GetWindowThreadProcessId(window, out uint processId);
        return InspectProcess(processId, rejectPowerToysSettings: false);
    }

    /// <summary>
    /// True when input we synthesize can reach <paramref name="processId"/> and it is neither PowerToys Settings
    /// nor the snippet editor, inspected with a single <c>OpenProcess</c> handle.
    /// </summary>
    public static bool CanExpandInProcess(uint processId)
        => InspectProcess(processId, rejectPowerToysSettings: true);

    private static bool InspectProcess(uint processId, bool rejectPowerToysSettings)
    {
        if (processId == 0)
        {
            return false;
        }

        if (processId == (uint)Environment.ProcessId)
        {
            return OurIntegrityLevel() is uint ownLevel && ownLevel <= TrustCeiling;
        }

        IntPtr process = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            uint? theirs = GetIntegrityLevel(process);
            uint? ours = OurIntegrityLevel();
            if (theirs is null || ours is null)
            {
                return false;
            }

            // UIPI blocks input travelling up; equal levels are fine. User-controlled configuration must
            // never authorize high-integrity input.
            uint ceiling = Math.Min(ours.Value, TrustCeiling);
            if (theirs.Value > ceiling)
            {
                return false;
            }

            return !rejectPowerToysSettings || !IsPowerToysSettingsHandle(process);
        }
        finally
        {
            Native.CloseHandle(process);
        }
    }

    private static unsafe bool IsPowerToysSettingsHandle(IntPtr process)
    {
        Span<char> path = stackalloc char[1024];
        uint length = (uint)path.Length;
        fixed (char* ptr = path)
        {
            if (!Native.QueryFullProcessImageNameW(process, 0, ptr, ref length))
            {
                return false;
            }
        }

        return IsPowerToysSettingsImage(path[..(int)length]);
    }

    /// <summary>True when <paramref name="imagePath"/> belongs to Settings or the snippet editor.</summary>
    internal static bool IsPowerToysSettingsImage(string? imagePath)
        => !string.IsNullOrEmpty(imagePath) && IsPowerToysSettingsImage(imagePath.AsSpan());

    internal static bool IsPowerToysSettingsImage(ReadOnlySpan<char> imagePath)
    {
        if (imagePath.IsEmpty)
        {
            return false;
        }

        ReadOnlySpan<char> fileName = Path.GetFileName(imagePath);
        return fileName.Equals("PowerToys.Settings.exe", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("PowerToys.TextExpander.Editor.exe", StringComparison.OrdinalIgnoreCase);
    }

    internal static unsafe int GetClassName(IntPtr window, Span<char> buffer)
    {
        if (window == IntPtr.Zero || buffer.IsEmpty)
        {
            return 0;
        }

        fixed (char* ptr = buffer)
        {
            return Native.GetClassNameW(window, ptr, buffer.Length);
        }
    }

    internal static IntPtr FocusedWindow(uint thread)
    {
        var info = new Native.GUITHREADINFO { CbSize = GuiThreadInfoSize };
        return thread != 0 && Native.GetGUIThreadInfo(thread, ref info) ? info.HwndFocus : IntPtr.Zero;
    }

    internal static bool IsFocusedWindow(IntPtr foreground, IntPtr focus)
        => foreground != IntPtr.Zero
            && FocusedWindow(Native.GetWindowThreadProcessId(foreground, out _)) == focus
            && Native.GetForegroundWindow() == foreground;

    /// <summary>
    /// True when <paramref name="window"/> is a Windows Terminal window. Terminal trims trailing whitespace from a one-line
    /// paste (its <c>trimPaste</c> setting, on by default), so the space given back after a pasted snippet would be lost.
    /// Asked by the worker once per insertion, never per key.
    /// </summary>
    public static bool IsWindowsTerminal(IntPtr window)
    {
        Span<char> name = stackalloc char[InjectionPolicy.WindowsTerminalClass.Length + 2];
        int written = GetClassName(window, name);
        return written > 0 && name[..written].Equals(InjectionPolicy.WindowsTerminalClass, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True when <paramref name="window"/> is the console host's window (conhost), which also acts on control characters
    /// that are typed. Asked by the worker once per insertion, never per key.
    /// </summary>
    public static bool IsConsole(IntPtr window)
    {
        Span<char> name = stackalloc char[InjectionPolicy.ConsoleWindowClass.Length + 2];
        int written = GetClassName(window, name);
        return written > 0 && name[..written].Equals(InjectionPolicy.ConsoleWindowClass, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Our own integrity level, read once: it can't change while the process runs.</summary>
    private static uint? OurIntegrityLevel() => CachedOwnIntegrity.Value;

    /// <summary>
    /// Reads a process's integrity level as the last sub-authority of its mandatory label SID,
    /// or null when it cannot be determined.
    /// </summary>
    private static uint? GetIntegrityLevel(IntPtr process)
    {
        if (!Native.OpenProcessToken(process, Native.TOKEN_QUERY, out IntPtr token))
        {
            return null;
        }

        try
        {
            // Sized first: the label is a variable-length SID, so the length is asked for rather
            // than assumed. This call is expected to fail with ERROR_INSUFFICIENT_BUFFER.
            Native.GetTokenInformation(token, Native.TokenIntegrityLevel, IntPtr.Zero, 0, out uint size);
            if (size == 0)
            {
                return null;
            }

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (!Native.GetTokenInformation(token, Native.TokenIntegrityLevel, buffer, size, out _))
                {
                    return null;
                }

                var label = Marshal.PtrToStructure<Native.TOKEN_MANDATORY_LABEL>(buffer);
                if (label.Label.Sid == IntPtr.Zero)
                {
                    return null;
                }

                IntPtr countPointer = Native.GetSidSubAuthorityCount(label.Label.Sid);
                if (countPointer == IntPtr.Zero)
                {
                    return null;
                }

                byte count = Marshal.ReadByte(countPointer);
                if (count == 0)
                {
                    return null;
                }

                IntPtr levelPointer = Native.GetSidSubAuthority(label.Label.Sid, (uint)(count - 1));
                if (levelPointer == IntPtr.Zero)
                {
                    return null;
                }

                return unchecked((uint)Marshal.ReadInt32(levelPointer));
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            Native.CloseHandle(token);
        }
    }
}
