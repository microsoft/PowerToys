// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.Core.Models
{
    internal enum TrayCommands : uint
    {
        TC_TURN_SCREEN_OFF = Native.Constants.WM_USER + 0x1,
        TC_DISPLAY_SETTING = Native.Constants.WM_USER + 0x2,
        TC_MODE_PASSIVE = Native.Constants.WM_USER + 0x3,
        TC_MODE_INDEFINITE = Native.Constants.WM_USER + 0x4,
        TC_MODE_EXPIRABLE = Native.Constants.WM_USER + 0x5,
        TC_ALLOW_DISPLAY_OFF_LOCKED = Native.Constants.WM_USER + 0x6,
        TC_MODE_TIMED = Native.Constants.WM_USER + 0x7,
        TC_SETTINGS = Native.Constants.WM_USER + 0x8,
        TC_OFF_AT_RESTART = Native.Constants.WM_USER + 0x9,
        TC_ALLOW_SLEEP_ON_BATTERY = Native.Constants.WM_USER + 0xA,
        TC_DISPLAY_ON = Native.Constants.WM_USER + 0xB,
        TC_DISPLAY_OFF = Native.Constants.WM_USER + 0xC,
        TC_STATUS = Native.Constants.WM_USER + 0xD,
        TC_SHORTCUT = Native.Constants.WM_USER + 0xE,
        TC_KEEP_AWAKE_LID_CLOSED = Native.Constants.WM_USER + 0xF,

        // Plus one and the number of the action.
        TC_END_ACTION = Native.Constants.WM_USER + 0x10,
        TC_EXIT = Native.Constants.WM_USER + 0x64,

        // Plus the place of the interval in the menu.
        TC_TIME = Native.Constants.WM_USER + 0x65,

        // Plus the hour of the day.
        TC_UNTIL = Native.Constants.WM_USER + 0x1000,
    }
}
