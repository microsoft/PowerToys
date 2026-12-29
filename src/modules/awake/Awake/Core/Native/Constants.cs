// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.Core.Native
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("StyleCop.CSharp.NamingRules", "SA1310:Field names should not contain underscore", Justification = "Win32 API convention.")]
    internal sealed class Constants
    {
        // Window Messages
        internal const uint WM_COMMAND = 0x0111;
        internal const uint WM_USER = 0x0400U;
        internal const uint WM_NULL = 0x0000;
        internal const uint WM_CLOSE = 0x0010;
        internal const uint WM_GETTEXT = 0x000D;
        internal const uint WM_QUIT = 0x0012;
        internal const uint WM_ENDSESSION = 0x0016;
        internal const uint WM_SETTINGCHANGE = 0x001A;
        internal const uint WM_TIMECHANGE = 0x001E;
        internal const uint WM_CONTEXTMENU = 0x007B;
        internal const uint WM_DISPLAYCHANGE = 0x007E;
        internal const uint WM_SYSCOMMAND = 0x0112;
        internal const uint WM_TIMER = 0x0113;
        internal const uint WM_MOUSEMOVE = 0x0200;
        internal const uint WM_ENTERIDLE = 0x0121;
        internal const int WM_LBUTTONDOWN = 0x0201;
        internal const int WM_RBUTTONDOWN = 0x0204;
        internal const uint WM_POWERBROADCAST = 0x0218;
        internal const uint WM_WTSSESSION_CHANGE = 0x02B1;

        // Power Broadcast Event Types
        internal const int PBT_APMRESUMEAUTOMATIC = 0x0012;
        internal const int PBT_APMRESUMESUSPEND = 0x0007;
        internal const int PBT_APMPOWERSTATUSCHANGE = 0x000A;

        // Power Status
        internal const byte AC_LINE_OFFLINE = 0x00;
        internal const byte BATTERY_FLAG_NO_BATTERY = 0x80;

        // Message Parameters
        internal const uint SC_CLOSE = 0xF060;
        internal const uint SC_MONITORPOWER = 0xF170;
        internal const uint SPI_SETWORKAREA = 0x002F;
        internal const nint ENDSESSION_CLOSEAPP = 0x00000001;
        internal const uint SMTO_ABORTIFHUNG = 0x0002;
        internal const uint MSGFLT_ALLOW = 1;

        // Virtual Keys
        internal const int VK_RETURN = 0x0D;
        internal const int VK_ESCAPE = 0x1B;

        // Session Changes
        internal const int WTS_SESSION_LOCK = 0x7;
        internal const int WTS_SESSION_UNLOCK = 0x8;

        // Windows and Waiting
        internal const uint WS_POPUP = 0x80000000;
        internal const uint PM_REMOVE = 0x0001;
        internal const uint QS_ALLINPUT = 0x04FF;
        internal const uint MWMO_INPUTAVAILABLE = 0x0004;
        internal const uint WAIT_TIMEOUT = 0x00000102;
        internal const uint WAIT_FAILED = 0xFFFFFFFF;
        internal const uint INFINITE = 0xFFFFFFFF;
        internal const uint SYNCHRONIZE = 0x00100000;
        internal const nint INVALID_HANDLE_VALUE = -1;
        internal const uint FILE_NOTIFY_CHANGE_FILE_NAME = 0x00000001;
        internal const uint FILE_NOTIFY_CHANGE_LAST_WRITE = 0x00000010;

        // Power Requests
        internal const int PowerRequestDisplayRequired = 0;
        internal const int PowerRequestSystemRequired = 1;
        internal const uint POWER_REQUEST_CONTEXT_SIMPLE_STRING = 0x00000001;
        internal const uint DEVICE_NOTIFY_WINDOW_HANDLE = 0;

        // Menu Flags
        internal const uint MF_SEPARATOR = 0x00000800;
        internal const uint MF_POPUP = 0x00000010;
        internal const uint MF_CHECKED = 0x00000008;
        internal const uint MF_GRAYED = 0x00000001;
        internal const uint MFT_RADIOCHECK = 0x00000200;

        // Standard Handles
        internal const int STD_INPUT_HANDLE = -10;
        internal const int STD_OUTPUT_HANDLE = -11;
        internal const int STD_ERROR_HANDLE = -12;

        // Console Modes
        internal const uint ENABLE_PROCESSED_INPUT = 0x0001;
        internal const uint ENABLE_WINDOW_INPUT = 0x0008;
        internal const uint ENABLE_EXTENDED_FLAGS = 0x0080;
        internal const uint ENABLE_PROCESSED_OUTPUT = 0x0001;
        internal const uint ENABLE_VIRTUAL_TERMINAL_PROCESSING = 0x0004;

        // Generic Access Rights
        internal const uint GENERIC_WRITE = 0x40000000;
        internal const uint GENERIC_READ = 0x80000000;

        // Notification Icons
        internal const int NIF_ICON = 0x00000002;
        internal const int NIF_MESSAGE = 0x00000001;
        internal const int NIF_TIP = 0x00000004;
        internal const uint NIF_INFO = 0x00000010;
        internal const int NIF_SHOWTIP = 0x00000080;
        internal const int NIM_ADD = 0x00000000;
        internal const int NIM_DELETE = 0x00000002;
        internal const int NIM_MODIFY = 0x00000001;
        internal const int NIM_SETFOCUS = 0x00000003;
        internal const int NIM_SETVERSION = 0x00000004;
        internal const int NOTIFYICON_VERSION_4 = 4;
        internal const uint NIN_SELECT = WM_USER + 0;
        internal const uint NIN_KEYSELECT = WM_USER + 1;
        internal const uint NIN_BALLOONUSERCLICK = WM_USER + 5;
        internal const uint NIN_POPUPOPEN = WM_USER + 6;
        internal const uint NIN_POPUPCLOSE = WM_USER + 7;

        // Icons and Displays
        internal const uint IMAGE_ICON = 1;
        internal const uint LR_LOADFROMFILE = 0x00000010;
        internal const uint MONITOR_DEFAULTTOPRIMARY = 1;
        internal const int SM_MENUDROPALIGNMENT = 40;
        internal const int SM_CXSMICON = 49;

        // Track Popup Menu Flags
        internal const uint TPM_RIGHTBUTTON = 0x0002;
        internal const uint TPM_RIGHTALIGN = 0x0008;
        internal const uint TPM_WORKAREA = 0x10000;

        // Menu Item Info Flags
        internal const uint MNS_AUTO_DISMISS = 0x10000000;
        internal const uint MIM_STYLE = 0x00000010;

        // Attach Console
        internal const uint ATTACH_PARENT_PROCESS = 0xFFFFFFFF;
    }
}
