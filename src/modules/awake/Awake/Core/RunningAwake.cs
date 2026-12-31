// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Properties;

using static Awake.Core.Native.Constants;

namespace Awake.Core;

/// <summary>
/// The Awake that is already running. A later one makes it do what the arguments say, and exits.
/// </summary>
internal static unsafe class RunningAwake
{
    internal const uint Message = WM_USER + 1;

    private const int MaximumTextLength = 256;
    private const uint TimeoutMilliseconds = 5000;

    internal static bool Exists => Window != 0;

    internal static bool IsKeepingComputerAwake => Send(Message, (nuint)TrayCommands.TC_STATUS, 0, out nint isAwake) && isAwake != 0;

    private static nint Window => Bridge.FindWindowW(Constants.TrayWindowId, null);

    /// <summary>
    /// Changes the mode as the tray menu would.
    /// </summary>
    internal static void Change(TrayCommands mode, long value, bool? keepDisplayOn)
    {
        if (keepDisplayOn is bool isOn)
        {
            Send(Message, (nuint)(isOn ? TrayCommands.TC_DISPLAY_ON : TrayCommands.TC_DISPLAY_OFF), 0, out _);
        }

        Send(Message, (nuint)mode, (nint)value, out _);
    }

    /// <summary>
    /// Gets how things stand, as in the tooltip of the tray icon, or null when there is no answer.
    /// </summary>
    internal static string? GetState()
    {
        if (!Exists)
        {
            return $"{Constants.FullAppName}\n{Resources.AWAKE_SCREEN_OFF}";
        }

        char* text = stackalloc char[MaximumTextLength];
        return Send(WM_GETTEXT, MaximumTextLength, (nint)text, out _) ? new string(text) : null;
    }

    /// <summary>
    /// Does what a later Awake or the keyboard shortcut has sent, or tells whether this one keeps the computer awake.
    /// </summary>
    internal static nint OnMessage(TrayCommands command, long value)
    {
        switch (command)
        {
            case TrayCommands.TC_STATUS:
                return PowerRequest.IsSet ? 1 : 0;

            // Any program can send it, even to an Awake that runs as administrator.
            case TrayCommands.TC_MODE_PASSIVE or TrayCommands.TC_MODE_INDEFINITE or TrayCommands.TC_MODE_TIMED or TrayCommands.TC_MODE_EXPIRABLE or TrayCommands.TC_DISPLAY_ON or TrayCommands.TC_DISPLAY_OFF or TrayCommands.TC_SHORTCUT:
                Manager.OnTrayCommand(command, value);
                break;
        }

        return 0;
    }

    private static bool Send(uint message, nuint wParam, nint lParam, out nint result) =>
        Bridge.SendMessageTimeoutW(Window, message, wParam, lParam, SMTO_ABORTIFHUNG, TimeoutMilliseconds, out result) != 0;
}
