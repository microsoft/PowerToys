// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

using Microsoft.PowerToys.InputEngine;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Answers whether synthetic input can reach a window, delegating integrity checks, process-image exclusions,
/// and target window classification to <see cref="ForegroundTargetPolicy"/> and <see cref="NativeInput"/>.
/// Text Expander never drives above medium integrity, even when its host is elevated.
/// </summary>
internal static class InputTarget
{
    /// <summary>Windows' medium integrity RID (<c>SECURITY_MANDATORY_MEDIUM_RID</c>).</summary>
    internal const uint MediumIntegrity = ForegroundTargetPolicy.MediumIntegrity;

    private static readonly HashSet<string> ExcludedProcessImageNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "PowerToys.Settings.exe",
        "PowerToys.TextExpander.Editor.exe",
    };

    /// <summary>
    /// Gets the highest integrity level this engine may drive. It cannot be promoted by
    /// user-controlled settings or snippet paths.
    /// </summary>
    public static uint TrustCeiling => MediumIntegrity;

    /// <summary>Confirms the medium-integrity driving ceiling independent of user-controlled file paths.</summary>
    public static bool ApplyIntegrityCeiling() => ForegroundTargetPolicy.ApplyIntegrityCeiling();

    /// <summary>
    /// True when input we synthesize can reach <paramref name="window"/>: at or below medium integrity and not
    /// PowerToys Settings or the snippet editor. Performs at most a single <c>OpenProcess</c> call.
    /// </summary>
    public static bool CanDrive(IntPtr window) => ForegroundTargetPolicy.CanDriveWindow(window, ExcludedProcessImageNames);

    /// <summary>
    /// True when <paramref name="processId"/> is PowerToys Settings or the snippet editor, where Text Expander must not
    /// expand. False when the process can't be inspected; <see cref="CanDrive"/> already refuses those.
    /// </summary>
    public static bool IsPowerToysSettings(uint processId)
    {
        if (processId == 0)
        {
            return false;
        }

        IntPtr process = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            return IsPowerToysSettingsImage(ForegroundTargetPolicy.TryGetProcessImageName(process));
        }
        finally
        {
            _ = Native.CloseHandle(process);
        }
    }

    /// <summary>True when <paramref name="imagePath"/> belongs to Settings or the snippet editor.</summary>
    internal static bool IsPowerToysSettingsImage(string? imagePath)
        => ForegroundTargetPolicy.IsExcludedProcessImagePath(imagePath, ExcludedProcessImageNames);

    internal static IntPtr FocusedWindow(uint thread)
    {
        var info = new Native.GUITHREADINFO { CbSize = (uint)Marshal.SizeOf<Native.GUITHREADINFO>() };
        return thread != 0 && Native.GetGUIThreadInfo(thread, ref info) ? info.HwndFocus : IntPtr.Zero;
    }

    internal static bool IsFocusedWindow(IntPtr foreground, IntPtr focus)
        => foreground != IntPtr.Zero
            && Native.GetForegroundWindow() == foreground
            && FocusedWindow(Native.GetWindowThreadProcessId(foreground, out _)) == focus
            && Native.GetForegroundWindow() == foreground;

    /// <summary>True when <paramref name="window"/> is a Windows 11 Notepad window requiring conservative timing.</summary>
    public static bool IsWindows11Notepad(IntPtr window) => NativeInput.IsWindows11NotepadWindow(window);

    /// <summary>
    /// True when <paramref name="window"/> is a Windows Terminal window. Terminal trims trailing whitespace from a one-line
    /// paste (its <c>trimPaste</c> setting, on by default), so the space given back after a pasted snippet would be lost.
    /// Asked by the worker once per insertion, never per key.
    /// </summary>
    public static bool IsWindowsTerminal(IntPtr window)
        => InjectionPolicy.IsWindowsTerminalClass(NativeInput.TryGetWindowClassName(window));

    /// <summary>
    /// True when <paramref name="window"/> is the console host's window (conhost), which also acts on control characters
    /// that are typed. Asked by the worker once per insertion, never per key.
    /// </summary>
    public static bool IsConsole(IntPtr window)
        => InjectionPolicy.IsConsoleClass(NativeInput.TryGetWindowClassName(window));
}
