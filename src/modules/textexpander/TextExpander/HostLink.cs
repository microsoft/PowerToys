// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Links this process lifetime to the PowerToys runner: stops when the named exit event is signaled or the
/// host process exits. Either request posts the ordinary shutdown message to our own message window, so the
/// exit unwinds through the normal path that waits for the expansion worker and restores the clipboard.
/// A host that exited before the link was made counts as exited, so an engine still starting when the runner
/// closes doesn't go on without it.
/// </summary>
internal sealed class HostLink : IDisposable
{
    /// <summary>Overrides <see cref="DefaultExitEventName"/>, for testing or a renamed module.</summary>
    public const string ExitEventSwitch = "--exit-event:";

    /// <summary>Explicit form of the host process id; PowerToys passes a bare pid, which is also accepted.</summary>
    public const string HostPidSwitch = "--host-pid:";

    /// <summary>
    /// Default name of the shutdown event; must match <c>TEXT_EXPANDER_EXIT_EVENT</c> in
    /// <c>src/common/interop/shared_constants.h</c>. The GUID suffix makes the name hard to guess, so another
    /// same-user process can't create it first and own its DACL; <c>Local\</c> keeps one session's shutdown
    /// from stopping another's.
    /// </summary>
    public const string DefaultExitEventName =
        @"Local\PowerToysTextExpanderExitEvent-3f6c1b48-9d02-4a17-8e5b-7c0a2d64f91e";

    /// <summary>
    /// Scopes the single-instance mutex, so an instance run by a host can coexist with a differently scoped one
    /// instead of silently exiting. Two engines both expand the same trigger, so leave it unset unless one of
    /// each is genuinely wanted.
    /// </summary>
    public const string InstanceSwitch = "--instance:";

    /// <summary>
    /// Returns the suffix to append to the single-instance mutex name, or an empty string for the
    /// shared default.
    /// </summary>
    internal static string ParseInstanceSuffix(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        foreach (string arg in args)
        {
            if (arg.StartsWith(InstanceSwitch, StringComparison.OrdinalIgnoreCase))
            {
                string suffix = arg[InstanceSwitch.Length..].Trim();

                // Backslashes would change the kernel namespace (Global\ vs Local\) rather than
                // name an instance within it.
                if (suffix.Length > 0 && !suffix.Contains('\\'))
                {
                    return "." + suffix;
                }
            }
        }

        return string.Empty;
    }

    private readonly EventWaitHandle? _exitEvent;
    private readonly ManualResetEvent? _hostExited;
    private readonly ManualResetEvent _disposing = new(false);
    private Thread? _watcher;
    private int _requested;

    public string ExitEventName { get; }

    /// <summary>Gets the host process being watched, or null when running unhosted.</summary>
    public int? HostProcessId { get; }

    /// <summary>
    /// Gets a value indicating whether the host process named on the command line had already exited when the link was
    /// made: no process has its id, or the one that has it started after this one and so can't be the host.
    /// </summary>
    public bool HostExited { get; }

    /// <summary>Gets a value indicating whether the link has asked this process to stop.</summary>
    public bool StopRequested => Volatile.Read(ref _requested) != 0;

    private HostLink(string exitEventName, EventWaitHandle? exitEvent, int? hostProcessId, ManualResetEvent? hostExited, bool hostAlreadyExited)
    {
        ExitEventName = exitEventName;
        _exitEvent = exitEvent;
        HostProcessId = hostProcessId;
        _hostExited = hostExited;
        HostExited = hostAlreadyExited;
    }

    /// <summary>
    /// Creates the link, or returns null when there is nothing to watch: no host process and no exit event. An engine
    /// that cannot be asked to stop is still a working engine, so this never blocks startup.
    /// </summary>
    public static HostLink? Create(string[] args) => Create(args, OwnStartTime());

    /// <summary>
    /// Creates the link for a process that started at <paramref name="startedAt"/> (a FILETIME, or null when unknown):
    /// a process with the host's id that started later took over the id of a host that has exited.
    /// </summary>
    internal static HostLink? Create(string[] args, long? startedAt)
    {
        string name = ParseExitEventName(args);

        EventWaitHandle? exitEvent = null;
        try
        {
            // Auto-reset and unset, matching the shim's CreateEvent; either side may create it first.
            exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, name, out _);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException or ArgumentException)
        {
            // The host process still tells when to stop.
        }

        int? hostPid = ParseHostProcessId(args);
        ManualResetEvent? hostExited = null;
        bool hostAlreadyExited = hostPid is int pid && !HostIsRunning(pid, startedAt, out hostExited);
        if (exitEvent is null && hostExited is null && !hostAlreadyExited)
        {
            return null;
        }

        return new HostLink(name, exitEvent, hostPid, hostExited, hostAlreadyExited);
    }

    /// <summary>
    /// Starts watching. <paramref name="requestShutdown"/> is invoked at most once, on a background thread, and must not
    /// block. A host that had already exited asks at once.
    /// </summary>
    public void Start(Action requestShutdown) => Start(requestShutdown, Timeout.Infinite, static () => { });

    /// <summary>
    /// Starts watching, as <see cref="Start(Action)"/> does. If the process is still running
    /// <paramref name="exitTimeoutMs"/> after it was asked to stop, <paramref name="forceExit"/> ends it, so nothing the
    /// engine waits on, such as a library on a drive that doesn't answer, keeps it running without its host.
    /// </summary>
    public void Start(Action requestShutdown, int exitTimeoutMs, Action forceExit)
    {
        ArgumentNullException.ThrowIfNull(requestShutdown);
        ArgumentNullException.ThrowIfNull(forceExit);

        _watcher = new Thread(() => Watch(requestShutdown, exitTimeoutMs, forceExit))
        {
            IsBackground = true,
            Name = "GTE Host Link",
        };
        _watcher.Start();
    }

    private void Watch(Action requestShutdown, int exitTimeoutMs, Action forceExit)
    {
        if (!HostExited)
        {
            // Index 0 is our own disposal, so Dispose unblocks the wait instead of leaving a thread
            // parked on a handle it is about to close.
            var handles = new List<WaitHandle>(3) { _disposing };
            if (_exitEvent is not null)
            {
                handles.Add(_exitEvent);
            }

            if (_hostExited is not null)
            {
                handles.Add(_hostExited);
            }

            try
            {
                if (WaitHandle.WaitAny(handles.ToArray()) == 0)
                {
                    return; // disposing
                }
            }
            catch (ObjectDisposedException)
            {
                // Raced with Dispose; nothing left to do.
                return;
            }
        }

        if (Interlocked.Exchange(ref _requested, 1) != 0)
        {
            return;
        }

        requestShutdown();
        if (exitTimeoutMs != Timeout.Infinite)
        {
            // A thread of its own that the link's disposal doesn't stop: what holds the engine up can come after it.
            new Thread(() =>
            {
                Thread.Sleep(exitTimeoutMs);
                forceExit();
            })
            {
                IsBackground = true,
                Name = "GTE Exit Deadline",
            }.Start();
        }
    }

    // ── Argument parsing ─────────────────────────────────────
    internal static string ParseExitEventName(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        foreach (string arg in args)
        {
            if (arg.StartsWith(ExitEventSwitch, StringComparison.OrdinalIgnoreCase))
            {
                string name = arg[ExitEventSwitch.Length..].Trim();
                if (name.Length > 0)
                {
                    return name;
                }
            }
        }

        return DefaultExitEventName;
    }

    /// <summary>
    /// Reads the host process id from <c>--host-pid:&lt;n&gt;</c> or the bare integer PowerToys passes;
    /// null when there is none.
    /// </summary>
    internal static int? ParseHostProcessId(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        foreach (string arg in args)
        {
            if (arg.StartsWith(HostPidSwitch, StringComparison.OrdinalIgnoreCase) && TryParsePid(arg[HostPidSwitch.Length..], out int explicitPid))
            {
                return explicitPid;
            }
        }

        foreach (string arg in args)
        {
            // Skip switches so "--user:1234" and friends can never be mistaken for a pid.
            if (arg.StartsWith('-') || arg.StartsWith('/'))
            {
                continue;
            }

            if (TryParsePid(arg, out int barePid))
            {
                return barePid;
            }
        }

        return null;
    }

    private static bool TryParsePid(string value, out int pid)
    {
        pid = 0;
        return int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out pid)
            && pid > 0;
    }

    // ── Host process ─────────────────────────────────────────

    /// <summary>
    /// Opens the host for waiting. Returns false when it has already exited: no process has its id, the process has
    /// exited, or the one with its id started after <paramref name="startedAt"/> and so took the id over. Otherwise
    /// <paramref name="exited"/> is set once the host exits, or is null when the host can't be opened for waiting,
    /// as when it belongs to another user, which never blocks startup.
    /// </summary>
    private static bool HostIsRunning(int pid, long? startedAt, out ManualResetEvent? exited)
    {
        exited = null;
        IntPtr raw = Native.OpenProcess(Native.SYNCHRONIZE | Native.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        int error = raw == IntPtr.Zero ? Marshal.GetLastWin32Error() : Native.ERROR_SUCCESS;
        if (error == Native.ERROR_ACCESS_DENIED)
        {
            // Waiting is all that's needed; without the start time, the id is taken to still be the host's.
            raw = Native.OpenProcess(Native.SYNCHRONIZE, false, (uint)pid);
            error = raw == IntPtr.Zero ? Marshal.GetLastWin32Error() : Native.ERROR_SUCCESS;
        }

        if (raw == IntPtr.Zero)
        {
            return error != Native.ERROR_INVALID_PARAMETER;
        }

        var safe = new SafeWaitHandle(raw, ownsHandle: true);
        if (safe.IsInvalid)
        {
            safe.Dispose();
            return true;
        }

        if (startedAt is long ownStart && Native.GetProcessTimes(raw, out long hostStart, out _, out _, out _) && hostStart > ownStart)
        {
            safe.Dispose();
            return false;
        }

        // Assigning SafeWaitHandle does NOT close the handle the constructor made -- in .NET
        // Core/5+ the setter is a plain field assignment, so the throwaway is only reclaimed by
        // its critical finalizer. Dispose it explicitly rather than leaking a kernel event.
        var wait = new ManualResetEvent(false);
        using (SafeWaitHandle placeholder = wait.SafeWaitHandle)
        {
            wait.SafeWaitHandle = safe;
        }

        if (wait.WaitOne(0))
        {
            wait.Dispose();
            return false;
        }

        exited = wait;
        return true;
    }

    /// <summary>When this process started, as a FILETIME, or null when it can't be read.</summary>
    private static long? OwnStartTime()
        => Native.GetProcessTimes(Native.GetCurrentProcess(), out long started, out _, out _, out _) ? started : null;

    public void Dispose()
    {
        try
        {
            _disposing.Set();
        }
        catch (ObjectDisposedException)
        {
        }

        _watcher?.Join(500);
        _watcher = null;

        _exitEvent?.Dispose();
        _hostExited?.Dispose();
        _disposing.Dispose();
    }
}
