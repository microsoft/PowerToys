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
        internal const uint WM_CREATE = 0x0001;
        internal const uint WM_ACTIVATE = 0x0006;
        internal const uint WM_SETREDRAW = 0x000B;
        internal const uint WM_CLOSE = 0x0010;
        internal const uint WM_ERASEBKGND = 0x0014;
        internal const uint WM_DRAWITEM = 0x002B;
        internal const uint WM_MEASUREITEM = 0x002C;
        internal const uint WM_SETFONT = 0x0030;
        internal const uint WM_NOTIFY = 0x004E;
        internal const uint WM_NCCALCSIZE = 0x0083;
        internal const uint WM_DPICHANGED = 0x02E0;
        internal const uint WM_GETTEXT = 0x000D;
        internal const uint WM_QUIT = 0x0012;
        internal const uint WM_ENDSESSION = 0x0016;
        internal const uint WM_SETTINGCHANGE = 0x001A;
        internal const uint WM_TIMECHANGE = 0x001E;
        internal const uint WM_CONTEXTMENU = 0x007B;
        internal const uint WM_DISPLAYCHANGE = 0x007E;
        internal const uint WM_NCACTIVATE = 0x0086;
        internal const uint WM_KEYDOWN = 0x0100;
        internal const uint WM_CHAR = 0x0102;
        internal const uint WM_SYSCOMMAND = 0x0112;
        internal const uint WM_CHANGEUISTATE = 0x0127;
        internal const uint WM_TIMER = 0x0113;
        internal const uint WM_MOUSEMOVE = 0x0200;
        internal const uint WM_MOUSEWHEEL = 0x020A;
        internal const uint WM_ENTERIDLE = 0x0121;
        internal const int WM_LBUTTONDOWN = 0x0201;
        internal const int WM_LBUTTONDBLCLK = 0x0203;
        internal const int WM_RBUTTONDOWN = 0x0204;
        internal const uint WM_POWERBROADCAST = 0x0218;
        internal const uint WM_WTSSESSION_CHANGE = 0x02B1;

        // Power Broadcast Event Types
        internal const int PBT_APMRESUMEAUTOMATIC = 0x0012;
        internal const int PBT_APMRESUMESUSPEND = 0x0007;
        internal const int PBT_APMPOWERSTATUSCHANGE = 0x000A;
        internal const int PBT_POWERSETTINGCHANGE = 0x8013;

        // Power Status
        internal const byte AC_LINE_OFFLINE = 0x00;
        internal const byte BATTERY_FLAG_NO_BATTERY = 0x80;

        // Message Parameters
        internal const uint SC_CLOSE = 0xF060;
        internal const uint SC_MONITORPOWER = 0xF170;
        internal const uint SPI_SETWORKAREA = 0x002F;
        internal const uint SMTO_ABORTIFHUNG = 0x0002;
        internal const uint MSGFLT_ALLOW = 1;

        internal const int WHEEL_DELTA = 120;
        internal const uint WA_INACTIVE = 0;
        internal const uint UIS_INITIALIZE = 3;

        // Buttons and Texts
        internal const uint BM_SETCHECK = 0x00F1;
        internal const uint BM_CLICK = 0x00F5;
        internal const uint BM_SETDONTCLICK = 0x00F8;
        internal const uint BS_CHECKBOX = 0x00000002;
        internal const uint BS_RADIOBUTTON = 0x00000004;
        internal const uint SS_OWNERDRAW = 0x0000000D;
        internal const uint IDOK = 1;
        internal const uint IDCANCEL = 2;
        internal const int NM_CUSTOMDRAW = -12;
        internal const nint CDRF_SKIPDEFAULT = 0x00000004;
        internal const uint CDIS_SELECTED = 0x0001;
        internal const uint CDIS_FOCUS = 0x0010;
        internal const uint CDIS_HOT = 0x0040;
        internal const uint CDIS_SHOWKEYBOARDCUES = 0x0200;

        // Tooltips
        internal const uint TTS_NOPREFIX = 0x02;
        internal const uint TTF_IDISHWND = 0x0001;
        internal const uint TTF_CENTERTIP = 0x0002;
        internal const uint TTF_RTLREADING = 0x0004;
        internal const uint TTF_SUBCLASS = 0x0010;
        internal const uint TTM_SETMAXTIPWIDTH = WM_USER + 24;
        internal const uint TTM_ADDTOOLW = WM_USER + 50;
        internal const uint TTM_UPDATETIPTEXTW = WM_USER + 57;

        // Virtual Keys
        internal const int VK_RETURN = 0x0D;
        internal const int VK_ESCAPE = 0x1B;
        internal const int VK_SPACE = 0x20;
        internal const int VK_UP = 0x26;
        internal const int VK_DOWN = 0x28;
        internal const int KF_REPEAT = 0x4000;

        // Session Changes
        internal const int WTS_SESSION_LOCK = 0x7;
        internal const int WTS_SESSION_UNLOCK = 0x8;

        // Windows and Waiting
        internal const uint WS_POPUP = 0x80000000;
        internal const uint WS_CHILD = 0x40000000;
        internal const uint WS_VISIBLE = 0x10000000;
        internal const uint WS_CLIPCHILDREN = 0x02000000;
        internal const uint WS_CAPTION = 0x00C00000;
        internal const uint WS_DISABLED = 0x08000000;
        internal const uint WS_TABSTOP = 0x00010000;
        internal const uint WS_EX_TOPMOST = 0x00000008;
        internal const uint WS_EX_TOOLWINDOW = 0x00000080;
        internal const uint WS_EX_APPWINDOW = 0x00040000;
        internal const uint WS_EX_COMPOSITED = 0x02000000;
        internal const uint WS_EX_NOACTIVATE = 0x08000000;
        internal const int GWL_STYLE = -16;
        internal const int GWL_EXSTYLE = -20;
        internal const uint GW_OWNER = 4;
        internal const int SW_SHOWNA = 8;
        internal const uint RDW_INVALIDATE = 0x0001;
        internal const uint RDW_ERASE = 0x0004;
        internal const uint RDW_ALLCHILDREN = 0x0080;
        internal const uint RDW_UPDATENOW = 0x0100;
        internal const nint IDC_ARROW = 32512;
        internal const uint PM_REMOVE = 0x0001;
        internal const uint QS_ALLINPUT = 0x04FF;
        internal const uint MWMO_INPUTAVAILABLE = 0x0004;
        internal const uint WAIT_TIMEOUT = 0x00000102;
        internal const uint WAIT_FAILED = 0xFFFFFFFF;
        internal const uint INFINITE = 0xFFFFFFFF;
        internal const uint SYNCHRONIZE = 0x00100000;
        internal const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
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
        internal const uint MF_CHECKED = 0x00000008;
        internal const uint MF_GRAYED = 0x00000001;
        internal const uint MFT_OWNERDRAW = 0x00000100;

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
        internal const uint NIIF_WARNING = 0x00000002;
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
        internal const int SM_CYSCREEN = 1;
        internal const int SM_CYFULLSCREEN = 17;
        internal const int SM_MENUDROPALIGNMENT = 40;
        internal const int SM_CXSMICON = 49;
        internal const uint SHGFI_SMALLICON = 0x00000001;
        internal const uint SHGFI_PIDL = 0x00000008;
        internal const uint SHGFI_ICON = 0x00000100;
        internal const uint SHGFI_DISPLAYNAME = 0x00000200;

        // Colors
        internal const uint SPI_GETHIGHCONTRAST = 0x0042;
        internal const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
        internal const uint HCF_HIGHCONTRASTON = 0x00000001;
        internal const int COLOR_WINDOW = 5;
        internal const int COLOR_WINDOWTEXT = 8;
        internal const int COLOR_HIGHLIGHT = 13;
        internal const int COLOR_HIGHLIGHTTEXT = 14;
        internal const int COLOR_GRAYTEXT = 17;

        // Drawing
        internal const uint DWMWA_CLOAK = 13;
        internal const uint DWMWA_CLOAKED = 14;
        internal const int DWM_CLOAKED_SHELL = 2;
        internal const uint DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        internal const uint DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        internal const uint DWMWA_BORDER_COLOR = 34;
        internal const uint DWMWA_SYSTEMBACKDROP_TYPE = 38;
        internal const int DWMWA_COLOR_DEFAULT = -1;
        internal const int DWMWCP_ROUND = 2;
        internal const int DWMWCP_ROUNDSMALL = 3;
        internal const int DWMSBT_TRANSIENTWINDOW = 3;
        internal const int BPBF_TOPDOWNDIB = 2;
        internal const uint DTT_TEXTCOLOR = 1 << 0;
        internal const uint DTT_CALCRECT = 1 << 9;
        internal const uint DTT_COMPOSITED = 1 << 13;
        internal const uint DT_CENTER = 0x00000001;
        internal const uint DT_RIGHT = 0x00000002;
        internal const uint DT_VCENTER = 0x00000004;
        internal const uint DT_WORDBREAK = 0x00000010;
        internal const uint DT_SINGLELINE = 0x00000020;
        internal const uint DT_CALCRECT = 0x00000400;
        internal const uint DT_NOPREFIX = 0x00000800;
        internal const uint DT_EDITCONTROL = 0x00002000;
        internal const uint DT_END_ELLIPSIS = 0x00008000;
        internal const uint DT_RTLREADING = 0x00020000;
        internal const uint DT_WORD_ELLIPSIS = 0x00040000;
        internal const uint DI_NORMAL = 0x0003;
        internal const uint CLEARTYPE_QUALITY = 5;
        internal const int PixelFormat32bppPARGB = 0x000E200B;
        internal const int SmoothingModeAntiAlias = 4;
        internal const int PixelOffsetModeHalf = 4;
        internal const int UnitPixel = 2;

        // Track Popup Menu Flags
        internal const uint TPM_RIGHTBUTTON = 0x0002;
        internal const uint TPM_CENTERALIGN = 0x0004;
        internal const uint TPM_RIGHTALIGN = 0x0008;
        internal const uint TPM_BOTTOMALIGN = 0x0020;
        internal const uint TPM_VERTICAL = 0x0040;
        internal const uint TPM_WORKAREA = 0x10000;

        // Menu Item Info Flags
        internal const uint MIIM_STATE = 0x00000001;
        internal const uint MIIM_ID = 0x00000002;
        internal const uint MIIM_SUBMENU = 0x00000004;
        internal const uint MIIM_DATA = 0x00000020;
        internal const uint MIIM_STRING = 0x00000040;
        internal const uint MIIM_FTYPE = 0x00000100;

        // Menu Info Flags
        internal const uint MNS_AUTO_DISMISS = 0x10000000;
        internal const uint MNS_NOCHECK = 0x80000000;
        internal const uint MIM_BACKGROUND = 0x00000002;
        internal const uint MIM_STYLE = 0x00000010;
        internal const uint MIM_APPLYTOSUBMENUS = 0x80000000;

        // Hooks
        internal const int WH_CALLWNDPROC = 4;

        // Owner-drawn Items
        internal const uint ODS_SELECTED = 0x0001;

        // Attach Console
        internal const uint ATTACH_PARENT_PROCESS = 0xFFFFFFFF;

        // Power Settings
        internal const int ERROR_FILE_NOT_FOUND = 2;
        internal const uint ACCESS_AC_POWER_SETTING_INDEX = 0;
        internal const uint ACCESS_DC_POWER_SETTING_INDEX = 1;
        internal static readonly System.Guid GUID_ACTIVE_POWERSCHEME = new("31F9F286-5084-42FE-B720-2B0264993763");
        internal static readonly System.Guid GUID_SYSTEM_BUTTON_SUBGROUP = new("4F971E89-EEBD-4455-A8DE-9E59040E7347");
        internal static readonly System.Guid GUID_LIDCLOSE_ACTION = new("5CA83367-6E45-459F-A27B-476B1D01C936");
    }
}
