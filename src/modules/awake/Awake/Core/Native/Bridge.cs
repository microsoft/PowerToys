// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Awake.Core.Native.Dwmapi;
using Awake.Core.Native.Gdiplus;
using Awake.Core.Native.Kernel32;
using Awake.Core.Native.Ntdll;
using Awake.Core.Native.Powrprof;
using Awake.Core.Native.Shell32;
using Awake.Core.Native.User32;
using Awake.Core.Native.UxTheme;

[assembly: DisableRuntimeMarshalling]

// Everything Awake calls is part of Windows, so no library is looked for next to the executable.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Awake.Core.Native
{
    internal static unsafe partial class Bridge
    {
        // kernel32: console
        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool AttachConsole(uint dwProcessId);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool AllocConsole();

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool FreeConsole();

        [LibraryImport("kernel32.dll")]
        internal static partial nint GetStdHandle(int nStdHandle);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SetStdHandle(int nStdHandle, nint hHandle);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SetConsoleCtrlHandler(delegate* unmanaged<uint, int> handlerRoutine, [MarshalAs(UnmanagedType.Bool)] bool add);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetConsoleMode(nint hConsoleHandle, out uint lpMode);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SetConsoleMode(nint hConsoleHandle, uint dwMode);

        // kernel32: files
        [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial nint CreateFileW(string lpFileName, uint dwDesiredAccess, FileShare dwShareMode, nint lpSecurityAttributes, FileMode dwCreationDisposition, FileAttributes dwFlagsAndAttributes, nint hTemplateFile);

        [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial nint FindFirstChangeNotificationW(string lpPathName, [MarshalAs(UnmanagedType.Bool)] bool bWatchSubtree, uint dwNotifyFilter);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool FindNextChangeNotification(nint hChangeHandle);

        // kernel32: processes
        [LibraryImport("kernel32.dll")]
        internal static partial int GetApplicationUserModelId(nint hProcess, ref int applicationUserModelIdLength, Span<char> applicationUserModelId);

        [LibraryImport("kernel32.dll")]
        internal static partial nint OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, int dwProcessId);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool QueryFullProcessImageNameW(nint hProcess, uint dwFlags, Span<char> lpExeName, ref int lpdwSize);

        [LibraryImport("kernel32.dll")]
        internal static partial uint WaitForSingleObject(nint hHandle, uint dwMilliseconds);

        // kernel32: power requests
        [LibraryImport("kernel32.dll", SetLastError = true)]
        internal static partial nint PowerCreateRequest(in ReasonContext context);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool PowerSetRequest(nint powerRequest, int requestType);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetSystemPowerStatus(out SystemPowerStatus lpSystemPowerStatus);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool CloseHandle(nint hObject);

        // user32: window and message loop
        [LibraryImport("user32.dll")]
        internal static partial ushort RegisterClassExW(in WndClassEx lpwcx);

        [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        internal static partial nint CreateWindowExW(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

        [LibraryImport("user32.dll")]
        internal static partial nint DefWindowProcW(nint hWnd, uint msg, nuint wParam, nint lParam);

        [LibraryImport("user32.dll")]
        internal static partial nint GetWindowLongPtrW(nint hWnd, int nIndex);

        [LibraryImport("user32.dll")]
        internal static partial nint SetWindowLongPtrW(nint hWnd, int nIndex, nint dwNewLong);

        [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial uint RegisterWindowMessageW(string lpString);

        [LibraryImport("user32.dll")]
        internal static partial nint RegisterSuspendResumeNotification(nint hRecipient, uint flags);

        [LibraryImport("user32.dll")]
        internal static partial nint RegisterPowerSettingNotification(nint hRecipient, in Guid powerSettingGuid, uint flags);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool PeekMessageW(out Msg lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

        [LibraryImport("user32.dll")]
        internal static partial nint DispatchMessageW(in Msg lpMsg);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool PostMessageW(nint hWnd, uint msg, nuint wParam, nint lParam);

        [LibraryImport("user32.dll")]
        internal static partial nint SendMessageTimeoutW(nint hWnd, uint msg, nuint wParam, nint lParam, uint fuFlags, uint uTimeout, out nint lpdwResult);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool ChangeWindowMessageFilterEx(nint hWnd, uint message, uint action, nint pChangeFilterStruct);

        [LibraryImport("user32.dll")]
        internal static partial void PostQuitMessage(int nExitCode);

        [LibraryImport("user32.dll", SetLastError = true)]
        internal static partial uint MsgWaitForMultipleObjectsEx(int nCount, nint* pHandles, uint dwMilliseconds, uint dwWakeMask, uint dwFlags);

        [LibraryImport("user32.dll")]
        internal static partial nuint SetTimer(nint hWnd, nuint nIDEvent, uint uElapse, nint lpTimerFunc);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool KillTimer(nint hWnd, nuint uIDEvent);

        // user32: windows of other programs
        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool EnumWindows(delegate* unmanaged<nint, nint, int> lpEnumFunc, nint lParam);

        [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial nint FindWindowExW(nint hWndParent, nint hWndChildAfter, string lpszClass, string? lpszWindow);

        [LibraryImport("user32.dll")]
        internal static partial nint GetShellWindow();

        [LibraryImport("user32.dll")]
        internal static partial nint GetWindow(nint hWnd, uint uCmd);

        [LibraryImport("user32.dll")]
        internal static partial int GetWindowTextW(nint hWnd, Span<char> lpString, int nMaxCount);

        [LibraryImport("user32.dll")]
        internal static partial int GetClassNameW(nint hWnd, Span<char> lpClassName, int nMaxCount);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool IsWindowVisible(nint hWnd);

        // user32: tray icon
        [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial nint FindWindowW(string lpClassName, string? lpWindowName);

        [LibraryImport("user32.dll")]
        internal static partial nint MonitorFromWindow(nint hWnd, uint dwFlags);

        [LibraryImport("user32.dll")]
        internal static partial int GetSystemMetricsForDpi(int nIndex, uint dpi);

        [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        internal static partial nint LoadImageW(nint hInst, string name, uint type, int cx, int cy, uint fuLoad);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool DestroyIcon(nint hIcon);

        // user32: tray menu
        [LibraryImport("user32.dll")]
        internal static partial nint CreatePopupMenu();

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool InsertMenuItemW(nint hmenu, uint item, [MarshalAs(UnmanagedType.Bool)] bool fByPosition, in MenuItemInfo lpmi);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool DestroyMenu(nint hMenu);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SetMenuInfo(nint hMenu, in MenuInfo lpcmi);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool TrackPopupMenuEx(nint hMenu, uint uFlags, int x, int y, nint hWnd, nint lptpm);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool EndMenu();

        [LibraryImport("user32.dll")]
        internal static partial nint GetForegroundWindow();

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SetForegroundWindow(nint hWnd);

        [LibraryImport("user32.dll")]
        internal static partial short GetAsyncKeyState(int vKey);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetLastInputInfo(ref LastInputInfo plii);

        [LibraryImport("user32.dll")]
        internal static partial int GetSystemMetrics(int nIndex);

        [LibraryImport("user32.dll")]
        internal static partial uint GetWindowThreadProcessId(nint hWnd, out int lpdwProcessId);

        [LibraryImport("user32.dll")]
        internal static partial nint SetWindowsHookExW(int idHook, delegate* unmanaged<int, nint, nint, nint> lpfn, nint hmod, uint dwThreadId);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool UnhookWindowsHookEx(nint hhk);

        [LibraryImport("user32.dll")]
        internal static partial nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

        // user32: colors and icons
        [LibraryImport("user32.dll")]
        internal static partial uint GetSysColor(int nIndex);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SystemParametersInfoW(uint uiAction, uint uiParam, ref HighContrast pvParam, uint fWinIni);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SystemParametersInfoW(uint uiAction, uint uiParam, out int pvParam, uint fWinIni);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool DrawIconEx(nint hdc, int xLeft, int yTop, nint hIcon, int cxWidth, int cyWidth, uint istepIfAniCur, nint hbrFlickerFreeDraw, uint diFlags);

        // user32: flyout
        [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial nint LoadCursorW(nint hInstance, nint lpCursorName);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool DestroyWindow(nint hWnd);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool ShowWindow(nint hWnd, int nCmdShow);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool RedrawWindow(nint hWnd, nint lprcUpdate, nint hrgnUpdate, uint flags);

        [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SetWindowTextW(nint hWnd, string lpString);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool EnableWindow(nint hWnd, [MarshalAs(UnmanagedType.Bool)] bool bEnable);

        [LibraryImport("user32.dll")]
        internal static partial nint SendMessageW(nint hWnd, uint msg, nuint wParam, nint lParam);

        [LibraryImport("user32.dll")]
        internal static partial nint GetFocus();

        [LibraryImport("user32.dll")]
        internal static partial nint SetFocus(nint hWnd);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool IsDialogMessageW(nint hDlg, in Msg lpMsg);

        [LibraryImport("user32.dll")]
        internal static partial uint GetDoubleClickTime();

        [LibraryImport("user32.dll")]
        internal static partial nint WindowFromDC(nint hDC);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetClientRect(nint hWnd, out Rect lpRect);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetWindowRect(nint hWnd, out Rect lpRect);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool CalculatePopupWindowPosition(in Point anchorPoint, in Point windowSize, uint flags, in Rect excludeRect, out Rect popupWindowPosition);

        // imm32
        [LibraryImport("imm32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool ImmDisableIME(uint idThread);

        // dwmapi
        [LibraryImport("dwmapi.dll")]
        internal static partial int DwmSetWindowAttribute(nint hwnd, uint dwAttribute, in int pvAttribute, int cbAttribute);

        [LibraryImport("dwmapi.dll")]
        internal static partial int DwmGetWindowAttribute(nint hwnd, uint dwAttribute, out int pvAttribute, int cbAttribute);

        [LibraryImport("dwmapi.dll")]
        internal static partial int DwmExtendFrameIntoClientArea(nint hWnd, in Margins pMarInset);

        // gdi32
        [LibraryImport("gdi32.dll")]
        internal static partial nint CreateCompatibleDC(nint hdc);

        [LibraryImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool DeleteDC(nint hdc);

        [LibraryImport("gdi32.dll")]
        internal static partial nint CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, in uint lpBits);

        [LibraryImport("gdi32.dll")]
        internal static partial nint CreatePatternBrush(nint hbm);

        [LibraryImport("gdi32.dll")]
        internal static partial int GetClipBox(nint hdc, out Rect lprect);

        [LibraryImport("gdi32.dll")]
        internal static partial int ExcludeClipRect(nint hdc, int left, int top, int right, int bottom);

        [LibraryImport("gdi32.dll", StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetTextExtentPoint32W(nint hdc, string lpString, int c, out Point size);

        [LibraryImport("gdi32.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial nint CreateFontW(int cHeight, int cWidth, int cEscapement, int cOrientation, int cWeight, uint bItalic, uint bUnderline, uint bStrikeOut, uint iCharSet, uint iOutPrecision, uint iClipPrecision, uint iQuality, uint iPitchAndFamily, string pszFaceName);

        [LibraryImport("gdi32.dll")]
        internal static partial nint SelectObject(nint hdc, nint h);

        [LibraryImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool DeleteObject(nint ho);

        // gdiplus
        [LibraryImport("gdiplus.dll")]
        internal static partial void GdiplusStartup(out nint token, in StartupInput input, nint output);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdiplusShutdown(nint token);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipCreateBitmapFromScan0(int width, int height, int stride, int format, nint scan0, out nint bitmap);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipDisposeImage(nint image);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipGetImageGraphicsContext(nint image, out nint graphics);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipDeleteGraphics(nint graphics);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipGraphicsClear(nint graphics, uint color);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipTranslateWorldTransform(nint graphics, float dx, float dy, int order);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipSetSmoothingMode(nint graphics, int smoothingMode);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipSetPixelOffsetMode(nint graphics, int pixelOffsetMode);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipCreatePath(int fillMode, out nint path);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipDeletePath(nint path);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipAddPathArc(nint path, float x, float y, float width, float height, float startAngle, float sweepAngle);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipClosePathFigure(nint path);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipCreateSolidFill(uint color, out nint brush);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipDeleteBrush(nint brush);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipFillPath(nint graphics, nint brush, nint path);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipCreatePen1(uint color, float width, int unit, out nint pen);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipDeletePen(nint pen);

        [LibraryImport("gdiplus.dll")]
        internal static partial void GdipDrawPath(nint graphics, nint pen, nint path);

        // uxtheme
        [LibraryImport("uxtheme.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial int SetWindowTheme(nint hwnd, string? pszSubAppName, string? pszSubIdList);

        // uxtheme: drawing with transparency
        [LibraryImport("uxtheme.dll")]
        internal static partial int BufferedPaintInit();

        [LibraryImport("uxtheme.dll")]
        internal static partial int BufferedPaintUnInit();

        [LibraryImport("uxtheme.dll")]
        internal static partial nint BeginBufferedPaint(nint hdcTarget, in Rect prcTarget, int dwFormat, nint pPaintParams, out nint hdc);

        [LibraryImport("uxtheme.dll")]
        internal static partial int EndBufferedPaint(nint hBufferedPaint, [MarshalAs(UnmanagedType.Bool)] bool fUpdateTarget);

        [LibraryImport("uxtheme.dll")]
        internal static partial int GetBufferedPaintBits(nint hBufferedPaint, out nint buffer, out int rowWidth);

        [LibraryImport("uxtheme.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial nint OpenThemeData(nint hwnd, string pszClassList);

        [LibraryImport("uxtheme.dll")]
        internal static partial int CloseThemeData(nint hTheme);

        [LibraryImport("uxtheme.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial int DrawThemeTextEx(nint hTheme, nint hdc, int iPartId, int iStateId, string pszText, int cchText, uint dwTextFlags, ref Rect pRect, in DttOpts pOptions);

        // shell32
        [LibraryImport("shell32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool Shell_NotifyIconW(uint dwMessage, in NotifyIconData lpData);

        [LibraryImport("shell32.dll")]
        internal static partial nint SHGetFileInfoW(nint pszPath, uint dwFileAttributes, out ShFileInfo psfi, int cbFileInfo, uint uFlags);

        [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial int SHParseDisplayName(string pszName, nint pbc, out nint ppidl, uint sfgaoIn, out uint psfgaoOut);

        // shcore
        [LibraryImport("shcore.dll")]
        internal static partial int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        // wtsapi32
        [LibraryImport("wtsapi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool WTSRegisterSessionNotification(nint hWnd, uint dwFlags);

        [LibraryImport("wtsapi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool WTSUnRegisterSessionNotification(nint hWnd);

        [LibraryImport("wtsapi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool WTSQuerySessionInformationW(nint hServer, int sessionId, int wtsInfoClass, out int* ppBuffer, out int pBytesReturned);

        [LibraryImport("wtsapi32.dll")]
        internal static partial void WTSFreeMemory(int* pMemory);

        // ntdll
        [LibraryImport("ntdll.dll")]
        internal static partial int NtQueryInformationProcess(nint processHandle, int processInformationClass, out ProcessBasicInformation processInformation, int processInformationLength, out int returnLength);

        // powrprof
        [LibraryImport("powrprof.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        internal static partial bool GetPwrCapabilities(out SystemPowerCapabilities lpSystemPowerCapabilities);

        [LibraryImport("powrprof.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        internal static partial bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool bHibernate, [MarshalAs(UnmanagedType.U1)] bool bForce, [MarshalAs(UnmanagedType.U1)] bool bWakeEventsDisabled);

        [LibraryImport("powrprof.dll")]
        internal static partial uint PowerSettingAccessCheck(uint accessFlags, in Guid powerGuid);

        [LibraryImport("powrprof.dll")]
        internal static partial uint PowerGetActiveScheme(nint userRootPowerKey, out nint activePolicyGuid);

        [LibraryImport("powrprof.dll")]
        internal static partial uint PowerSetActiveScheme(nint userRootPowerKey, in Guid schemeGuid);

        [LibraryImport("powrprof.dll")]
        internal static partial uint PowerReadACValueIndex(nint rootPowerKey, in Guid schemeGuid, in Guid subGroupOfPowerSettingsGuid, in Guid powerSettingGuid, out uint acValueIndex);

        [LibraryImport("powrprof.dll")]
        internal static partial uint PowerReadDCValueIndex(nint rootPowerKey, in Guid schemeGuid, in Guid subGroupOfPowerSettingsGuid, in Guid powerSettingGuid, out uint dcValueIndex);

        [LibraryImport("powrprof.dll")]
        internal static partial uint PowerWriteACValueIndex(nint rootPowerKey, in Guid schemeGuid, in Guid subGroupOfPowerSettingsGuid, in Guid powerSettingGuid, uint acValueIndex);

        [LibraryImport("powrprof.dll")]
        internal static partial uint PowerWriteDCValueIndex(nint rootPowerKey, in Guid schemeGuid, in Guid subGroupOfPowerSettingsGuid, in Guid powerSettingGuid, uint dcValueIndex);
    }
}
