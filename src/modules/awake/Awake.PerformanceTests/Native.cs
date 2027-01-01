// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// The Win32 surface the harness needs. Everything here observes the target from the outside;
    /// nothing is injected into it.
    /// </summary>
    internal static unsafe partial class Native
    {
        internal const uint ProcessQueryLimitedInformation = 0x1000;
        internal const uint Synchronize = 0x00100000;

        internal const uint CreateSuspended = 0x00000004;
        internal const uint DetachedProcess = 0x00000008;
        internal const uint CreateNoWindow = 0x08000000;
        internal const uint StartfUseStdHandles = 0x00000100;

        internal const uint WaitObject0 = 0;
        internal const uint WaitTimeout = 258;
        internal const uint Infinite = 0xFFFFFFFF;

        internal const uint MemCommit = 0x1000;
        internal const uint MemImage = 0x1000000;
        internal const uint MemMapped = 0x40000;

        internal const uint WmNull = 0x0000;
        internal const uint WmCancelMode = 0x001F;
        internal const uint WmCommand = 0x0111;
        internal const uint WmTimer = 0x0113;
        internal const uint WmUser = 0x0400;

        /// <summary>EVENT_SYSTEM_MENUPOPUPSTART: a popup menu has been displayed.</summary>
        internal const uint EventSystemMenuPopupStart = 0x0006;
        internal const uint WinEventOutOfContext = 0x0000;

        internal const uint InputMouse = 0;
        internal const uint MouseEventMove = 0x0001;
        internal const uint MouseEventAbsolute = 0x8000;
        internal const uint MouseEventVirtualDesk = 0x4000;
        internal const uint MouseEventRightDown = 0x0008;
        internal const uint MouseEventRightUp = 0x0010;
        internal const uint PmRemove = 0x0001;

        // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
        internal const nint DpiAwarenessPerMonitorV2 = -4;

        internal const uint GrGdiObjects = 0;
        internal const uint GrUserObjects = 1;

        internal const int SystemProcessInformation = 5;
        internal const int SystemMemoryListInformation = 80;
        internal const int MemoryPurgeStandbyList = 4;
        internal const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);

        internal const int SystemExecutionStateLevel = 16;

        /// <summary>ES_SYSTEM_REQUIRED as reported by CallNtPowerInformation(SystemExecutionState).</summary>
        internal const uint ExecutionStateSystemRequired = 0x1;

        /// <summary>ES_DISPLAY_REQUIRED as reported by CallNtPowerInformation(SystemExecutionState).</summary>
        internal const uint ExecutionStateDisplayRequired = 0x2;

        internal const uint CreateWaitableTimerHighResolution = 0x2;
        internal const uint TimerAllAccess = 0x1F0003;

        internal const uint TokenAdjustPrivileges = 0x0020;
        internal const uint TokenQuery = 0x0008;
        internal const uint SePrivilegeEnabled = 0x2;

        [StructLayout(LayoutKind.Sequential)]
        internal struct STARTUPINFOW
        {
            public uint Cb;
            public nint Reserved;
            public nint Desktop;
            public nint Title;
            public uint X;
            public uint Y;
            public uint XSize;
            public uint YSize;
            public uint XCountChars;
            public uint YCountChars;
            public uint FillAttribute;
            public uint Flags;
            public ushort ShowWindow;
            public ushort CbReserved2;
            public nint Reserved2;
            public nint StdInput;
            public nint StdOutput;
            public nint StdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PROCESS_INFORMATION
        {
            public nint Process;
            public nint Thread;
            public uint ProcessId;
            public uint ThreadId;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct IO_COUNTERS
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PROCESS_MEMORY_COUNTERS_EX
        {
            public uint Cb;
            public uint PageFaultCount;
            public nuint PeakWorkingSetSize;
            public nuint WorkingSetSize;
            public nuint QuotaPeakPagedPoolUsage;
            public nuint QuotaPagedPoolUsage;
            public nuint QuotaPeakNonPagedPoolUsage;
            public nuint QuotaNonPagedPoolUsage;
            public nuint PagefileUsage;
            public nuint PeakPagefileUsage;
            public nuint PrivateUsage;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MEMORY_BASIC_INFORMATION
        {
            public nint BaseAddress;
            public nint AllocationBase;
            public uint AllocationProtect;
            public ushort PartitionId;
            public nuint RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct NOTIFYICONIDENTIFIER
        {
            public uint CbSize;
            public nint Hwnd;
            public uint Id;
            public Guid GuidItem;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MSG
        {
            public nint Hwnd;
            public uint Message;
            public nuint WParam;
            public nint LParam;
            public uint Time;
            public POINT Point;
            public uint Private;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MOUSEINPUT
        {
            public int Dx;
            public int Dy;
            public uint MouseData;
            public uint Flags;
            public uint Time;
            public nuint ExtraInfo;
        }

        /// <summary>INPUT for mouse input. The mouse member is the largest of the union, so it gives the structure its size.</summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct INPUT
        {
            public uint Type;
            public MOUSEINPUT Mouse;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        internal struct LUID_AND_ATTRIBUTES
        {
            public long Luid;
            public uint Attributes;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        internal struct TOKEN_PRIVILEGES
        {
            public uint PrivilegeCount;
            public LUID_AND_ATTRIBUTES Privilege;
        }

        [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool CreateProcessW(
            string? applicationName,
            char* commandLine,
            nint processAttributes,
            nint threadAttributes,
            [MarshalAs(UnmanagedType.Bool)] bool inheritHandles,
            uint creationFlags,
            nint environment,
            string? currentDirectory,
            STARTUPINFOW* startupInfo,
            PROCESS_INFORMATION* processInformation);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        internal static partial nint OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool CloseHandle(nint handle);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        internal static partial uint WaitForSingleObject(nint handle, uint milliseconds);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool TerminateProcess(nint process, uint exitCode);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetExitCodeProcess(nint process, uint* exitCode);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetProcessTimes(nint process, long* creationTime, long* exitTime, long* kernelTime, long* userTime);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool QueryProcessCycleTime(nint process, ulong* cycleTime);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool QueryThreadCycleTime(nint thread, ulong* cycleTime);

        [LibraryImport("kernel32.dll")]
        internal static partial nint GetCurrentThread();

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetProcessIoCounters(nint process, IO_COUNTERS* counters);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetProcessHandleCount(nint process, uint* handleCount);

        [LibraryImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetProcessMemoryInfo(nint process, PROCESS_MEMORY_COUNTERS_EX* counters, uint size);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        internal static partial nuint VirtualQueryEx(nint process, nint address, MEMORY_BASIC_INFORMATION* buffer, nuint length);

        [LibraryImport("kernel32.dll", EntryPoint = "K32GetMappedFileNameW", SetLastError = true)]
        internal static partial uint GetMappedFileNameW(nint process, nint address, char* fileName, uint size);

        [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        internal static partial uint QueryDosDeviceW(string deviceName, char* targetPath, uint max);

        [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        internal static partial nint CreateEventW(nint eventAttributes, [MarshalAs(UnmanagedType.Bool)] bool manualReset, [MarshalAs(UnmanagedType.Bool)] bool initialState, string name);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SetEvent(nint handle);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool ResetEvent(nint handle);

        [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        internal static partial nint OpenEventW(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, string name);

        [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        internal static partial nint OpenMutexW(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, string name);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        internal static partial nint CreateWaitableTimerExW(nint timerAttributes, nint timerName, uint flags, uint desiredAccess);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SetWaitableTimer(nint timer, long* dueTime, int period, nint completionRoutine, nint argToCompletionRoutine, [MarshalAs(UnmanagedType.Bool)] bool resume);

        [LibraryImport("kernel32.dll")]
        internal static partial nint GetCurrentProcess();

        [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial nint FindWindowExW(nint parent, nint childAfter, string? className, string? windowName);

        [LibraryImport("user32.dll")]
        internal static partial uint GetWindowThreadProcessId(nint hwnd, uint* processId);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool IsWindowVisible(nint hwnd);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool IsWindow(nint hwnd);

        [LibraryImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool PostMessageW(nint hwnd, uint message, nuint wParam, nint lParam);

        [LibraryImport("user32.dll", SetLastError = true)]
        internal static partial nint SendMessageTimeoutW(nint hwnd, uint message, nuint wParam, nint lParam, uint flags, uint timeout, nuint* result);

        [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
        internal static partial nint FindWindowW(string? className, string? windowName);

        [LibraryImport("user32.dll")]
        internal static partial uint GetGuiResources(nint process, uint flags);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetWindowRect(nint hwnd, RECT* rectangle);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool GetCursorPos(POINT* point);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SetCursorPos(int x, int y);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool SetProcessDpiAwarenessContext(nint context);

        [LibraryImport("user32.dll")]
        internal static partial int GetSystemMetrics(int index);

        [LibraryImport("user32.dll", SetLastError = true)]
        internal static partial uint SendInput(uint count, INPUT* inputs, int size);

        [LibraryImport("user32.dll", SetLastError = true)]
        internal static partial nint SetWinEventHook(uint eventMin, uint eventMax, nint module, delegate* unmanaged<nint, uint, nint, int, int, uint, uint, void> callback, uint processId, uint threadId, uint flags);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool UnhookWinEvent(nint hook);

        [LibraryImport("user32.dll")]
        internal static partial int GetMessageW(MSG* message, nint hwnd, uint filterMin, uint filterMax);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool PeekMessageW(MSG* message, nint hwnd, uint filterMin, uint filterMax, uint remove);

        [LibraryImport("user32.dll")]
        internal static partial nint DispatchMessageW(MSG* message);

        [LibraryImport("user32.dll")]
        internal static partial nuint SetTimer(nint hwnd, nuint id, uint elapse, nint timerProcedure);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool KillTimer(nint hwnd, nuint id);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool PostThreadMessageW(uint threadId, uint message, nuint wParam, nint lParam);

        [LibraryImport("kernel32.dll")]
        internal static partial uint GetCurrentThreadId();

        [LibraryImport("shell32.dll")]
        internal static partial int Shell_NotifyIconGetRect(NOTIFYICONIDENTIFIER* identifier, RECT* iconLocation);

        [LibraryImport("powrprof.dll")]
        internal static partial int CallNtPowerInformation(int informationLevel, nint inputBuffer, uint inputBufferLength, uint* outputBuffer, uint outputBufferLength);

        [LibraryImport("ntdll.dll")]
        internal static partial int NtQuerySystemInformation(int systemInformationClass, void* systemInformation, uint systemInformationLength, uint* returnLength);

        [LibraryImport("ntdll.dll")]
        internal static partial int NtSetSystemInformation(int systemInformationClass, void* systemInformation, uint systemInformationLength);

        [LibraryImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool OpenProcessToken(nint process, uint desiredAccess, nint* token);

        [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool LookupPrivilegeValueW(string? systemName, string name, long* luid);

        [LibraryImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool AdjustTokenPrivileges(nint token, [MarshalAs(UnmanagedType.Bool)] bool disableAllPrivileges, TOKEN_PRIVILEGES* newState, uint bufferLength, nint previousState, nint returnLength);
    }
}
