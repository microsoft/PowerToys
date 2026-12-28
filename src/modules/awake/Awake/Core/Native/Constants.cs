// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.Core.Native
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("StyleCop.CSharp.NamingRules", "SA1310:Field names should not contain underscore", Justification = "Win32 API convention.")]
    internal sealed class Constants
    {
        // Window Messages
        internal const uint WM_NULL = 0x0000;
        internal const uint WM_DESTROY = 0x0002;
        internal const uint WM_CLOSE = 0x0010;
        internal const uint WM_ENDSESSION = 0x0016;
        internal const uint WM_SETTINGCHANGE = 0x001A;
        internal const uint WM_TIMECHANGE = 0x001E;
        internal const uint WM_CONTEXTMENU = 0x007B;
        internal const uint WM_DISPLAYCHANGE = 0x007E;
        internal const uint WM_COMMAND = 0x0111;
        internal const uint WM_SYSCOMMAND = 0x0112;
        internal const uint WM_TIMER = 0x0113;
        internal const uint WM_MOUSEMOVE = 0x0200;
        internal const uint WM_LBUTTONDOWN = 0x0201;
        internal const uint WM_RBUTTONDOWN = 0x0204;
        internal const uint WM_POWERBROADCAST = 0x0218;
        internal const uint WM_WTSSESSION_CHANGE = 0x02B1;
        internal const uint WM_USER = 0x0400U;
        internal const uint WM_APP = 0x8000;

        // System commands (WM_SYSCOMMAND)
        internal const uint SC_CLOSE = 0xF060;

        // Why a session ends for an application (WM_ENDSESSION)
        internal const uint ENDSESSION_CLOSEAPP = 0x00000001;

        // System parameters (WM_SETTINGCHANGE, SystemParametersInfoForDpi)
        internal const uint SPI_GETNONCLIENTMETRICS = 0x0029;
        internal const uint SPI_SETWORKAREA = 0x002F;

        // Window styles
        internal const uint WS_POPUP = 0x80000000;

        // Keys. The virtual keys below this one are the buttons of the mouse.
        internal const int VK_BACK = 0x08;

        // Power Broadcast Event Types
        internal const int PBT_APMRESUMEAUTOMATIC = 0x0012;
        internal const int PBT_APMRESUMESUSPEND = 0x0007;
        internal const int PBT_APMPOWERSTATUSCHANGE = 0x000A;

        // Session change notifications (WM_WTSSESSION_CHANGE)
        internal const int WTS_SESSION_LOCK = 0x7;
        internal const int WTS_SESSION_UNLOCK = 0x8;
        internal const uint NOTIFY_FOR_THIS_SESSION = 0;

        // Menu items (MENUITEMINFO)
        internal const uint MIIM_STATE = 0x00000001;
        internal const uint MIIM_ID = 0x00000002;
        internal const uint MIIM_SUBMENU = 0x00000004;
        internal const uint MIIM_STRING = 0x00000040;
        internal const uint MIIM_FTYPE = 0x00000100;
        internal const uint MFT_STRING = 0x00000000;
        internal const uint MFT_RADIOCHECK = 0x00000200;
        internal const uint MFT_SEPARATOR = 0x00000800;
        internal const uint MFS_DISABLED = 0x00000003;
        internal const uint MFS_CHECKED = 0x00000008;

        // Power requests (POWER_REQUEST_TYPE, REASON_CONTEXT)
        internal const int PowerRequestDisplayRequired = 0;
        internal const int PowerRequestSystemRequired = 1;
        internal const uint POWER_REQUEST_CONTEXT_VERSION = 0;
        internal const uint POWER_REQUEST_CONTEXT_SIMPLE_STRING = 0x00000001;

        // Loading libraries
        internal const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x00000800;

        // Standard Handles
        internal const int STD_OUTPUT_HANDLE = -11;

        // Generic Access Rights
        internal const uint GENERIC_WRITE = 0x40000000;
        internal const uint GENERIC_READ = 0x80000000;
        internal const uint FILE_APPEND_DATA = 0x00000004;
        internal const uint SYNCHRONIZE = 0x00100000;

        // File sharing, creation and attributes
        internal const uint FILE_SHARE_READ = 0x00000001;
        internal const uint FILE_SHARE_WRITE = 0x00000002;
        internal const uint FILE_SHARE_DELETE = 0x00000004;
        internal const uint CREATE_ALWAYS = 2;
        internal const uint OPEN_EXISTING = 3;
        internal const uint OPEN_ALWAYS = 4;
        internal const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
        internal const nint INVALID_HANDLE_VALUE = -1;

        // Directory change notifications
        internal const uint FILE_NOTIFY_CHANGE_FILE_NAME = 0x00000001;
        internal const uint FILE_NOTIFY_CHANGE_SIZE = 0x00000008;
        internal const uint FILE_NOTIFY_CHANGE_LAST_WRITE = 0x00000010;
        internal const uint FILE_NOTIFY_CHANGE_CREATION = 0x00000040;

        // Win32 error codes
        internal const int ERROR_SUCCESS = 0;
        internal const int ERROR_FILE_NOT_FOUND = 2;
        internal const int ERROR_PATH_NOT_FOUND = 3;
        internal const int ERROR_ACCESS_DENIED = 5;
        internal const int ERROR_INVALID_DATA = 13;
        internal const int ERROR_WRITE_FAULT = 29;
        internal const int ERROR_SHARING_VIOLATION = 32;
        internal const int ERROR_LOCK_VIOLATION = 33;
        internal const int ERROR_ALREADY_EXISTS = 183;
        internal const int ERROR_USER_MAPPED_FILE = 1224;

        // Wait results
        internal const uint WAIT_OBJECT_0 = 0;
        internal const uint WAIT_ABANDONED = 0x00000080;
        internal const uint WAIT_TIMEOUT = 0x00000102;

        // Registry
        internal const nint HKEY_CURRENT_USER = unchecked((int)0x80000001);
        internal const nint HKEY_LOCAL_MACHINE = unchecked((int)0x80000002);
        internal const uint KEY_READ = 0x00020019;
        internal const uint RRF_RT_REG_SZ = 0x00000002;
        internal const uint RRF_RT_REG_DWORD = 0x00000010;

        // Notification Icons
        internal const uint NIF_MESSAGE = 0x00000001;
        internal const uint NIF_ICON = 0x00000002;
        internal const uint NIF_TIP = 0x00000004;
        internal const uint NIF_SHOWTIP = 0x00000080;
        internal const uint NIM_ADD = 0x00000000;
        internal const uint NIM_MODIFY = 0x00000001;
        internal const uint NIM_DELETE = 0x00000002;
        internal const uint NIM_SETFOCUS = 0x00000003;
        internal const uint NIM_SETVERSION = 0x00000004;
        internal const uint NOTIFYICON_VERSION_4 = 4;
        internal const uint NIN_KEYSELECT = WM_USER + 1;
        internal const uint NIN_POPUPOPEN = WM_USER + 6;
        internal const uint NIN_POPUPCLOSE = WM_USER + 7;

        // ImmDisableIME: every thread of the process
        internal const uint IME_DISABLE_FOR_PROCESS = 0xFFFFFFFF;

        // Icons, displays and system metrics
        internal const uint IMAGE_ICON = 1;
        internal const uint LR_LOADFROMFILE = 0x00000010;
        internal const int SM_MENUDROPALIGNMENT = 40;
        internal const int SM_CXSMICON = 49;
        internal const int SM_CYSMICON = 50;
        internal const nint IDI_APPLICATION = 32512;
        internal const uint USER_DEFAULT_SCREEN_DPI = 96;
        internal const uint MONITOR_DEFAULTTOPRIMARY = 1;
        internal const int MDT_EFFECTIVE_DPI = 0;

        // Track Popup Menu Flags
        internal const uint TPM_LEFTALIGN = 0x0000;
        internal const uint TPM_RIGHTBUTTON = 0x0002;
        internal const uint TPM_RIGHTALIGN = 0x0008;
        internal const uint TPM_BOTTOMALIGN = 0x0020;
        internal const uint TPM_VERTICAL = 0x0040;
        internal const uint TPM_RETURNCMD = 0x0100;

        // Menu Item Info Flags
        internal const uint MNS_AUTO_DISMISS = 0x10000000;
        internal const uint MIM_STYLE = 0x00000010;
        internal const uint MF_BYPOSITION = 0x00000400;

        // Draw Text Flags
        internal const uint DT_SINGLELINE = 0x00000020;

        // Timers
        internal const uint TIMERV_DEFAULT_COALESCING = 0;

        // Attach Console
        internal const uint ATTACH_PARENT_PROCESS = unchecked((uint)-1);
    }
}
