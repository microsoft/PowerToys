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
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SetStdHandle(int nStdHandle, nint hHandle);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SetConsoleCtrlHandler(delegate* unmanaged<ControlType, int> handlerRoutine, [MarshalAs(UnmanagedType.Bool)] bool add);

        // kernel32: files
        [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial nint CreateFileW(string lpFileName, uint dwDesiredAccess, FileShare dwShareMode, nint lpSecurityAttributes, FileMode dwCreationDisposition, FileAttributes dwFlagsAndAttributes, nint hTemplateFile);

        // kernel32: power requests
        [LibraryImport("kernel32.dll", SetLastError = true)]
        internal static partial nint PowerCreateRequest(in ReasonContext context);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool PowerSetRequest(nint powerRequest, int requestType);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool CloseHandle(nint hObject);

        // user32: window and message loop
        [LibraryImport("user32.dll")]
        internal static partial ushort RegisterClassExW(in WndClassEx lpwcx);

        [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        internal static partial nint CreateWindowExW(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool ShowWindow(nint hWnd, int nCmdShow);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool UpdateWindow(nint hWnd);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool DestroyWindow(nint hWnd);

        [LibraryImport("user32.dll")]
        internal static partial nint DefWindowProcW(nint hWnd, uint msg, nuint wParam, nint lParam);

        [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial uint RegisterWindowMessageW(string lpString);

        [LibraryImport("user32.dll")]
        internal static partial nint RegisterSuspendResumeNotification(nint hRecipient, uint flags);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetMessageW(out Msg lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool TranslateMessage(in Msg lpMsg);

        [LibraryImport("user32.dll")]
        internal static partial nint DispatchMessageW(in Msg lpMsg);

        [LibraryImport("user32.dll")]
        internal static partial nint SendMessageW(nint hWnd, uint msg, nuint wParam, nint lParam);

        [LibraryImport("user32.dll")]
        internal static partial void PostQuitMessage(int nExitCode);

        // user32: tray menu
        [LibraryImport("user32.dll")]
        internal static partial nint CreatePopupMenu();

        [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool InsertMenuW(nint hMenu, uint uPosition, uint uFlags, nuint uIDNewItem, string lpNewItem);

        [LibraryImport("user32.dll", SetLastError = true)]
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
        internal static partial bool SetForegroundWindow(nint hWnd);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetCursorPos(out Point lpPoint);

        // shell32
        [LibraryImport("shell32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool Shell_NotifyIconW(uint dwMessage, in NotifyIconData lpData);

        // wtsapi32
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
    }
}
