// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Awake.Core.Native.Gdi32;
using Awake.Core.Native.Kernel32;
using Awake.Core.Native.Ntdll;
using Awake.Core.Native.Powrprof;
using Awake.Core.Native.Shell32;
using Awake.Core.Native.User32;

// Nothing in Awake relies on the runtime to convert data on the way to or from native code.
// Saying so lets the runtime, and compilers that work ahead of time, call native functions directly.
[assembly: DisableRuntimeMarshalling]

// Everything Awake calls is part of Windows. Its libraries are taken from the system folder and
// from nowhere else: nothing is looked for next to the executable first, and a library of the
// same name that somebody put there is never loaded.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Awake.Core.Native
{
    /// <summary>
    /// The Win32 entry points Awake talks to.
    /// </summary>
    /// <remarks>
    /// Every signature is blittable: integers, handles and pointers only. The runtime can then call
    /// straight into the operating system instead of generating and compiling a marshalling stub the
    /// first time each function is used, which matters because nearly all of them are first used
    /// while Awake starts. Strings are passed as pointers to pinned, null-terminated UTF-16 text and
    /// BOOL results are returned as <see cref="int"/>. For the same reason no function is declared
    /// with <c>SetLastError</c>, which would wrap it in a generated method: where the error code of
    /// a failed call matters, it is read with <see cref="Marshal.GetLastSystemError"/> on the spot.
    /// </remarks>
    internal static unsafe partial class Bridge
    {
        // kernel32: console
        [LibraryImport("kernel32.dll")]
        internal static partial int AttachConsole(uint dwProcessId);

        [LibraryImport("kernel32.dll")]
        internal static partial int AllocConsole();

        [LibraryImport("kernel32.dll")]
        internal static partial int FreeConsole();

        [LibraryImport("kernel32.dll")]
        internal static partial int SetStdHandle(int nStdHandle, nint hHandle);

        [LibraryImport("kernel32.dll")]
        internal static partial int SetConsoleCtrlHandler(delegate* unmanaged<uint, int> handlerRoutine, int add);

        [LibraryImport("kernel32.dll")]
        internal static partial int WriteConsoleW(nint hConsoleOutput, char* lpBuffer, uint nNumberOfCharsToWrite, uint* lpNumberOfCharsWritten, void* lpReserved);

        // kernel32: files
        [LibraryImport("kernel32.dll")]
        internal static partial nint CreateFileW(char* lpFileName, uint dwDesiredAccess, uint dwShareMode, void* lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, nint hTemplateFile);

        [LibraryImport("kernel32.dll")]
        internal static partial int ReadFile(nint hFile, byte* lpBuffer, uint nNumberOfBytesToRead, uint* lpNumberOfBytesRead, void* lpOverlapped);

        [LibraryImport("kernel32.dll")]
        internal static partial int WriteFile(nint hFile, byte* lpBuffer, uint nNumberOfBytesToWrite, uint* lpNumberOfBytesWritten, void* lpOverlapped);

        [LibraryImport("kernel32.dll")]
        internal static partial int GetFileInformationByHandle(nint hFile, uint* lpFileInformation);

        [LibraryImport("kernel32.dll")]
        internal static partial int GetFileAttributesExW(char* lpFileName, int fInfoLevelId, uint* lpFileInformation);

        [LibraryImport("kernel32.dll")]
        internal static partial int CloseHandle(nint hObject);

        [LibraryImport("kernel32.dll")]
        internal static partial nint FindFirstChangeNotificationW(char* lpPathName, int bWatchSubtree, uint dwNotifyFilter);

        [LibraryImport("kernel32.dll")]
        internal static partial int FindNextChangeNotification(nint hChangeHandle);

        [LibraryImport("kernel32.dll")]
        internal static partial int FindCloseChangeNotification(nint hChangeHandle);

        [LibraryImport("kernel32.dll")]
        internal static partial int FileTimeToLocalFileTime(long* lpFileTime, long* lpLocalFileTime);

        // kernel32: power requests
        [LibraryImport("kernel32.dll")]
        internal static partial nint PowerCreateRequest(ReasonContext* context);

        [LibraryImport("kernel32.dll")]
        internal static partial int PowerSetRequest(nint powerRequest, int requestType);

        [LibraryImport("kernel32.dll")]
        internal static partial int PowerClearRequest(nint powerRequest, int requestType);

        // kernel32: processes, libraries and synchronization
        [LibraryImport("kernel32.dll")]
        internal static partial nint CreateMutexW(void* lpMutexAttributes, int bInitialOwner, char* lpName);

        [LibraryImport("kernel32.dll")]
        internal static partial nint CreateEventW(void* lpEventAttributes, int bManualReset, int bInitialState, char* lpName);

        [LibraryImport("kernel32.dll")]
        internal static partial nint OpenProcess(uint dwDesiredAccess, int bInheritHandle, uint dwProcessId);

        [LibraryImport("kernel32.dll")]
        internal static partial nint GetCurrentProcess();

        [LibraryImport("kernel32.dll")]
        internal static partial uint GetCurrentProcessId();

        [LibraryImport("kernel32.dll")]
        internal static partial int GetProcessTimes(nint hProcess, long* lpCreationTime, long* lpExitTime, long* lpKernelTime, long* lpUserTime);

        [LibraryImport("kernel32.dll")]
        internal static partial void GetSystemTimePreciseAsFileTime(long* lpSystemTimeAsFileTime);

        [LibraryImport("kernel32.dll")]
        internal static partial uint WaitForSingleObject(nint hHandle, uint dwMilliseconds);

        [LibraryImport("kernel32.dll")]
        internal static partial int ReleaseMutex(nint hMutex);

        [LibraryImport("kernel32.dll")]
        internal static partial void Sleep(uint dwMilliseconds);

        [LibraryImport("kernel32.dll")]
        internal static partial nint GetModuleHandleW(char* lpModuleName);

        [LibraryImport("kernel32.dll")]
        internal static partial nint LoadLibraryExW(char* lpLibFileName, nint hFile, uint dwFlags);

        [LibraryImport("kernel32.dll")]
        internal static partial void* GetProcAddress(nint hModule, byte* lpProcName);

        // kernel32: thread pool. For a wait the kernel queues the callback when the handle is
        // signaled, so no thread of ours has to sit blocked on it.
        [LibraryImport("kernel32.dll")]
        internal static partial int TrySubmitThreadpoolCallback(delegate* unmanaged<nint, nint, void> pfns, void* pv, void* pcbe);

        [LibraryImport("kernel32.dll")]
        internal static partial nint CreateThreadpoolWait(delegate* unmanaged<nint, nint, nint, uint, void> pfnwa, void* pv, void* pcbe);

        [LibraryImport("kernel32.dll")]
        internal static partial void SetThreadpoolWait(nint pwa, nint h, void* pftTimeout);

        // user32: window and message loop
        [LibraryImport("user32.dll")]
        internal static partial ushort RegisterClassExW(WndClassEx* lpwcx);

        [LibraryImport("user32.dll")]
        internal static partial nint CreateWindowExW(uint dwExStyle, char* lpClassName, char* lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, nint hWndParent, nint hMenu, nint hInstance, void* lpParam);

        [LibraryImport("user32.dll")]
        internal static partial int DestroyWindow(nint hWnd);

        [LibraryImport("user32.dll")]
        internal static partial nint DefWindowProcW(nint hWnd, uint msg, nuint wParam, nint lParam);

        [LibraryImport("user32.dll")]
        internal static partial int GetMessageW(Msg* lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [LibraryImport("user32.dll")]
        internal static partial nint DispatchMessageW(Msg* lpMsg);

        [LibraryImport("user32.dll")]
        internal static partial int PostMessageW(nint hWnd, uint msg, nuint wParam, nint lParam);

        [LibraryImport("user32.dll")]
        internal static partial void PostQuitMessage(int nExitCode);

        [LibraryImport("user32.dll")]
        internal static partial uint RegisterWindowMessageW(char* lpString);

        [LibraryImport("user32.dll")]
        internal static partial nuint SetCoalescableTimer(nint hWnd, nuint nIDEvent, uint uElapse, void* lpTimerFunc, uint uToleranceDelay);

        [LibraryImport("user32.dll")]
        internal static partial int KillTimer(nint hWnd, nuint uIDEvent);

        // user32: tray menu and icons
        [LibraryImport("user32.dll")]
        internal static partial nint CreatePopupMenu();

        [LibraryImport("user32.dll")]
        internal static partial int InsertMenuItemW(nint hmenu, uint item, int fByPosition, MenuItemInfo* lpmi);

        [LibraryImport("user32.dll")]
        internal static partial int DestroyMenu(nint hMenu);

        [LibraryImport("user32.dll")]
        internal static partial int SetMenuInfo(nint hMenu, MenuInfo* lpcmi);

        [LibraryImport("user32.dll")]
        internal static partial int GetMenuItemCount(nint hMenu);

        [LibraryImport("user32.dll")]
        internal static partial int GetMenuStringW(nint hMenu, uint uIDItem, char* lpString, int cchMax, uint flags);

        [LibraryImport("user32.dll")]
        internal static partial int TrackPopupMenuEx(nint hMenu, uint uFlags, int x, int y, nint hWnd, TrackPopupMenuParameters* lptpm);

        [LibraryImport("user32.dll")]
        internal static partial int SetForegroundWindow(nint hWnd);

        [LibraryImport("user32.dll")]
        internal static partial nint GetForegroundWindow();

        [LibraryImport("user32.dll")]
        internal static partial nint FindWindowW(char* lpClassName, char* lpWindowName);

        [LibraryImport("user32.dll")]
        internal static partial int GetWindowRect(nint hWnd, Rect* lpRect);

        [LibraryImport("user32.dll")]
        internal static partial nint MonitorFromWindow(nint hwnd, uint dwFlags);

        [LibraryImport("user32.dll")]
        internal static partial int GetSystemMetricsForDpi(int nIndex, uint dpi);

        [LibraryImport("user32.dll")]
        internal static partial int GetKeyboardState(byte* lpKeyState);

        [LibraryImport("user32.dll")]
        internal static partial int GetCursorPos(Point* lpPoint);

        [LibraryImport("user32.dll")]
        internal static partial int GetSystemMetrics(int nIndex);

        [LibraryImport("user32.dll")]
        internal static partial nint LoadImageW(nint hInst, char* name, uint type, int cx, int cy, uint fuLoad);

        [LibraryImport("user32.dll")]
        internal static partial int DestroyIcon(nint hIcon);

        // user32 and gdi32: text, drawn where nobody sees it
        [LibraryImport("user32.dll")]
        internal static partial int SystemParametersInfoForDpi(uint uiAction, uint uiParam, void* pvParam, uint fWinIni, uint dpi);

        [LibraryImport("user32.dll")]
        internal static partial nint GetDC(nint hWnd);

        [LibraryImport("user32.dll")]
        internal static partial int ReleaseDC(nint hWnd, nint hDC);

        [LibraryImport("user32.dll")]
        internal static partial int DrawTextW(nint hdc, char* lpchText, int cchText, Rect* lprc, uint format);

        [LibraryImport("gdi32.dll")]
        internal static partial nint CreateCompatibleDC(nint hdc);

        [LibraryImport("gdi32.dll")]
        internal static partial nint CreateCompatibleBitmap(nint hdc, int cx, int cy);

        [LibraryImport("gdi32.dll")]
        internal static partial nint CreateFontIndirectW(LogFont* lplf);

        [LibraryImport("gdi32.dll")]
        internal static partial nint SelectObject(nint hdc, nint h);

        [LibraryImport("gdi32.dll")]
        internal static partial int DeleteObject(nint ho);

        [LibraryImport("gdi32.dll")]
        internal static partial int DeleteDC(nint hdc);

        // shcore
        [LibraryImport("shcore.dll")]
        internal static partial int GetDpiForMonitor(nint hmonitor, int dpiType, uint* dpiX, uint* dpiY);

        // comctl32, version 6: named in the application manifest
        [LibraryImport("comctl32.dll")]
        internal static partial int LoadIconWithScaleDown(nint hinst, char* pszName, int cx, int cy, nint* phico);

        // shell32
        [LibraryImport("shell32.dll")]
        internal static partial int Shell_NotifyIconW(uint dwMessage, NotifyIconData* lpData);

        [LibraryImport("shell32.dll")]
        internal static partial int Shell_NotifyIconGetRect(NotifyIconIdentifier* identifier, Rect* iconLocation);

        // imm32
        [LibraryImport("imm32.dll")]
        internal static partial int ImmDisableIME(uint idThread);

        // advapi32
        [LibraryImport("advapi32.dll")]
        internal static partial int RegOpenKeyExW(nint hKey, char* lpSubKey, uint ulOptions, uint samDesired, nint* phkResult);

        [LibraryImport("advapi32.dll")]
        internal static partial int RegQueryValueExW(nint hKey, char* lpValueName, uint* lpReserved, uint* lpType, byte* lpData, uint* lpcbData);

        [LibraryImport("advapi32.dll")]
        internal static partial int RegGetValueW(nint hKey, char* lpSubKey, char* lpValue, uint dwFlags, uint* pdwType, void* pvData, uint* pcbData);

        [LibraryImport("advapi32.dll")]
        internal static partial int RegCloseKey(nint hKey);

        // wtsapi32
        [LibraryImport("wtsapi32.dll")]
        internal static partial int WTSRegisterSessionNotification(nint hWnd, uint dwFlags);

        [LibraryImport("wtsapi32.dll")]
        internal static partial int WTSUnRegisterSessionNotification(nint hWnd);

        [LibraryImport("wtsapi32.dll")]
        internal static partial int WTSQuerySessionInformationW(nint hServer, int sessionId, int wtsInfoClass, void** ppBuffer, uint* pBytesReturned);

        [LibraryImport("wtsapi32.dll")]
        internal static partial void WTSFreeMemory(void* pMemory);

        // ntdll
        [LibraryImport("ntdll.dll")]
        internal static partial int NtQueryInformationProcess(nint processHandle, int processInformationClass, ProcessBasicInformation* processInformation, uint processInformationLength, uint* returnLength);

        // powrprof
        [LibraryImport("powrprof.dll")]
        internal static partial byte GetPwrCapabilities(SystemPowerCapabilities* lpSystemPowerCapabilities);
    }
}
