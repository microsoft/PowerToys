// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// One launched instance of the program under test, observed from the outside.
    /// </summary>
    internal sealed unsafe class TargetProcess : IDisposable
    {
        /// <summary>The name of the event the PowerToys runner signals to stop Awake.</summary>
        internal const string ExitEventName = "Local\\PowerToysAwakeExitEvent-c0d5e305-35fc-4fb5-83ec-f6070cfaf7fe";

        private nint _process;

        private TargetProcess(nint process, uint processId, long launchTimestamp, bool exitEventExistedBefore)
        {
            _process = process;
            ProcessId = processId;
            LaunchTimestamp = launchTimestamp;
            ExitEventExistedBefore = exitEventExistedBefore;
        }

        internal uint ProcessId { get; }

        internal nint Handle => _process;

        /// <summary>
        /// Gets the timestamp taken immediately before CreateProcess was called. Every startup time is
        /// measured from here, so process creation itself (image mapping, antivirus scan) is included.
        /// </summary>
        internal long LaunchTimestamp { get; }

        /// <summary>
        /// Gets a value indicating whether the exit event existed before the launch. It then belongs
        /// to someone else, and its existence says nothing about this process.
        /// </summary>
        internal bool ExitEventExistedBefore { get; }

        internal bool HasExited => Native.WaitForSingleObject(_process, 0) == Native.WaitObject0;

        internal uint ExitCode
        {
            get
            {
                uint code;
                return Native.GetExitCodeProcess(_process, &code) ? code : uint.MaxValue;
            }
        }

        /// <summary>
        /// Starts the target the way the PowerToys runner does: CreateProcess with the bare file name
        /// as argv[0], from a parent that has no console.
        /// </summary>
        /// <param name="executablePath">Full path of the executable.</param>
        /// <param name="arguments">Command-line arguments.</param>
        /// <param name="standardOutput">An inheritable handle that receives stdout and stderr, or 0.</param>
        /// <param name="creationFlags">Additional process creation flags.</param>
        internal static TargetProcess Launch(string executablePath, string arguments, nint standardOutput = 0, uint creationFlags = 0)
        {
            string commandLine = Path.GetFileName(executablePath);
            if (arguments.Length > 0)
            {
                commandLine = commandLine + " " + arguments;
            }

            char[] commandLineBuffer = (commandLine + '\0').ToCharArray();
            string? workingDirectory = Path.GetDirectoryName(executablePath);

            Native.STARTUPINFOW startupInfo = default;
            startupInfo.Cb = (uint)sizeof(Native.STARTUPINFOW);
            bool inheritHandles = false;
            if (standardOutput != 0)
            {
                startupInfo.Flags = Native.StartfUseStdHandles;
                startupInfo.StdOutput = standardOutput;
                startupInfo.StdError = standardOutput;
                inheritHandles = true;
            }

            bool exitEventExistedBefore = ExitEventExists();

            Native.PROCESS_INFORMATION processInformation;
            bool created;
            long launchTimestamp;
            fixed (char* commandLinePointer = commandLineBuffer)
            {
                launchTimestamp = Clock.Now;
                created = Native.CreateProcessW(executablePath, commandLinePointer, 0, 0, inheritHandles, creationFlags, 0, workingDirectory, &startupInfo, &processInformation);
            }

            if (!created)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not start " + executablePath);
            }

            _ = Native.CloseHandle(processInformation.Thread);
            return new TargetProcess(processInformation.Process, processInformation.ProcessId, launchTimestamp, exitEventExistedBefore);
        }

        /// <summary>
        /// Finds the target's top-level window of the given class.
        /// </summary>
        internal nint FindWindow(string className)
        {
            nint window = 0;
            while ((window = Native.FindWindowExW(0, window, className, null)) != 0)
            {
                uint owner;
                _ = Native.GetWindowThreadProcessId(window, &owner);
                if (owner == ProcessId)
                {
                    return window;
                }
            }

            return 0;
        }

        /// <summary>
        /// Finds a visible popup menu (window class #32768) that belongs to the target.
        /// </summary>
        internal nint FindVisibleMenu()
        {
            nint window = 0;
            while ((window = Native.FindWindowExW(0, window, "#32768", null)) != 0)
            {
                uint owner;
                _ = Native.GetWindowThreadProcessId(window, &owner);
                if (owner == ProcessId && Native.IsWindowVisible(window))
                {
                    return window;
                }
            }

            return 0;
        }

        /// <summary>
        /// Asks the shell whether it knows a notification-area icon with this window and ID.
        /// </summary>
        internal static bool IsTrayIconRegistered(nint window, uint iconId)
        {
            Native.RECT area;
            return TryGetTrayIconArea(window, iconId, &area);
        }

        /// <summary>
        /// Asks the shell where on the screen the notification-area icon is. For an icon among the
        /// hidden ones the shell names the place of the button that shows them, until they are shown.
        /// </summary>
        internal static bool TryGetTrayIconArea(nint window, uint iconId, Native.RECT* area)
        {
            Native.NOTIFYICONIDENTIFIER identifier = default;
            identifier.CbSize = (uint)sizeof(Native.NOTIFYICONIDENTIFIER);
            identifier.Hwnd = window;
            identifier.Id = iconId;
            return Native.Shell_NotifyIconGetRect(&identifier, area) == 0;
        }

        /// <summary>
        /// Reads the execution state the kernel currently honors (ES_SYSTEM_REQUIRED = 1, ES_DISPLAY_REQUIRED = 2).
        /// This is the ground truth of "is the machine being kept awake", for all processes together.
        /// </summary>
        internal static uint ReadSystemExecutionState()
        {
            uint state;
            return Native.CallNtPowerInformation(Native.SystemExecutionStateLevel, 0, 0, &state, sizeof(uint)) == 0 ? state : 0;
        }

        /// <summary>
        /// Signals the exit event exactly like the runner's Awake module does when the utility is disabled.
        /// </summary>
        internal static void SignalExitEvent()
        {
            nint exitEvent = Native.CreateEventW(0, false, false, ExitEventName);
            if (exitEvent == 0)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not create the Awake exit event");
            }

            _ = Native.SetEvent(exitEvent);
            _ = Native.ResetEvent(exitEvent);
            _ = Native.CloseHandle(exitEvent);
        }

        /// <summary>
        /// Returns whether the exit event exists. Until the target has created it, a request of the
        /// runner to exit finds nobody: the runner sets the event and resets it right away.
        /// </summary>
        internal static bool ExitEventExists()
        {
            nint exitEvent = Native.OpenEventW(Native.Synchronize, false, ExitEventName);
            if (exitEvent == 0)
            {
                return false;
            }

            _ = Native.CloseHandle(exitEvent);
            return true;
        }

        internal bool WaitForExit(int milliseconds)
        {
            return Native.WaitForSingleObject(_process, (uint)milliseconds) == Native.WaitObject0;
        }

        internal void Kill()
        {
            if (_process != 0 && !HasExited)
            {
                _ = Native.TerminateProcess(_process, 0xDEAD);
                _ = Native.WaitForSingleObject(_process, 5000);
            }
        }

        public void Dispose()
        {
            if (_process != 0)
            {
                Kill();
                _ = Native.CloseHandle(_process);
                _process = 0;
            }

            GC.SuppressFinalize(this);
        }
    }
}
