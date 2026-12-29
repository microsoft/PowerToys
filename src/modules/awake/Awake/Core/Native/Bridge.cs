// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Awake.Core.Native.Kernel32;
using Awake.Core.Native.Ntdll;
using Awake.Core.Native.Powrprof;
using Awake.Core.Native.Shell32;
using Awake.Core.Native.User32;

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
        internal static partial nint OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, int dwProcessId);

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

        [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial uint RegisterWindowMessageW(string lpString);

        [LibraryImport("user32.dll")]
        internal static partial nint RegisterSuspendResumeNotification(nint hRecipient, uint flags);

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

        [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool AppendMenuW(nint hMenu, uint uFlags, nuint uIDNewItem, string? lpNewItem);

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
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SetForegroundWindow(nint hWnd);

        [LibraryImport("user32.dll")]
        internal static partial short GetAsyncKeyState(int vKey);

        [LibraryImport("user32.dll")]
        internal static partial int GetSystemMetrics(int nIndex);

        // imm32
        [LibraryImport("imm32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool ImmDisableIME(uint idThread);

        // uxtheme: dark menus. These functions have a number instead of a name.
        [LibraryImport("uxtheme.dll", EntryPoint = "#104")]
        internal static partial void RefreshImmersiveColorPolicyState();

        [LibraryImport("uxtheme.dll", EntryPoint = "#135")]
        internal static partial void SetPreferredAppMode(int appMode);

        [LibraryImport("uxtheme.dll", EntryPoint = "#136")]
        internal static partial void FlushMenuThemes();

        // shell32
        [LibraryImport("shell32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool Shell_NotifyIconW(uint dwMessage, in NotifyIconData lpData);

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
    }
}
