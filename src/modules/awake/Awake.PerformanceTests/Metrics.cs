// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.PerformanceTests
{
    internal static class Metrics
    {
        internal const string WindowMs = "window_ms";
        internal const string TrayMs = "tray_ms";
        internal const string AwakeMs = "awake_ms";
        internal const string ReadyMs = "ready_ms";
        internal const string ExitEventMs = "exit_event_ms";
        internal const string SettledMs = "settled_ms";
        internal const string StartupCpuMs = "startup_cpu_ms";
        internal const string StartupPageFaults = "startup_page_faults";
        internal const string StartupHardFaults = "startup_hard_faults";
        internal const string StartupReadKb = "startup_read_kb";
        internal const string StartupIoOperations = "startup_io_ops";
        internal const string PeakWorkingSetMb = "peak_working_set_mb";
        internal const string ExitMs = "exit_ms";
        internal const string ExitBoundMs = "exit_bound_ms";

        internal const string PrivateBytesMb = "private_bytes_mb";
        internal const string WorkingSetMb = "working_set_mb";
        internal const string PrivateWorkingSetMb = "private_working_set_mb";
        internal const string Threads = "threads";
        internal const string Handles = "handles";
        internal const string UserObjects = "user_objects";
        internal const string GdiObjects = "gdi_objects";
        internal const string MappedFiles = "mapped_files";
        internal const string ApplicationFiles = "app_files";
        internal const string ApplicationFilesMb = "app_files_mb";

        internal const string IdleCpuMsPerMinute = "idle_cpu_ms_per_min";
        internal const string IdleSwitchesPerMinute = "idle_switches_per_min";
        internal const string IdlePageFaultsPerMinute = "idle_page_faults_per_min";
        internal const string ShellCpuMsPerMinute = "shell_cpu_ms_per_min";

        internal const string ActivateMs = "activate_ms";
        internal const string DeactivateMs = "deactivate_ms";
        internal const string MenuMs = "menu_ms";
        internal const string TotalMs = "total_ms";
        internal const string CpuMs = "cpu_ms";

        private static readonly MetricDefinition[] _all =
        {
            new MetricDefinition(WindowMs, "Tray window created", "ms", 1),
            new MetricDefinition(TrayMs, "Tray icon registered with the shell", "ms", 1),
            new MetricDefinition(AwakeMs, "Kernel honors the keep-awake request", "ms", 1),
            new MetricDefinition(ReadyMs, "Fully ready (icon shown and machine protected)", "ms", 1),
            new MetricDefinition(ExitEventMs, "Exit event exists (a request to exit is heard from here on)", "ms", 1),
            new MetricDefinition(SettledMs, "Startup work finished (process goes idle)", "ms", 0),
            new MetricDefinition(StartupCpuMs, "CPU time spent starting", "ms", 1),
            new MetricDefinition(StartupPageFaults, "Page faults while starting", "faults", 0),
            new MetricDefinition(StartupHardFaults, "Hard page faults while starting (disk reads)", "faults", 0),
            new MetricDefinition(StartupReadKb, "File data read while starting", "KB", 0),
            new MetricDefinition(StartupIoOperations, "I/O operations while starting", "ops", 0),
            new MetricDefinition(PeakWorkingSetMb, "Peak working set", "MB", 1),
            new MetricDefinition(ExitMs, "Exit after the runner's exit signal", "ms", 1),
            new MetricDefinition(ExitBoundMs, "Exit after the bound process ended", "ms", 1),
            new MetricDefinition(PrivateBytesMb, "Private bytes (committed memory)", "MB", 2),
            new MetricDefinition(WorkingSetMb, "Working set", "MB", 2),
            new MetricDefinition(PrivateWorkingSetMb, "Private working set", "MB", 2),
            new MetricDefinition(Threads, "Threads", "threads", 0),
            new MetricDefinition(Handles, "Kernel handles", "handles", 0),
            new MetricDefinition(UserObjects, "USER objects", "objects", 0),
            new MetricDefinition(GdiObjects, "GDI objects", "objects", 0),
            new MetricDefinition(MappedFiles, "Files mapped into the process", "files", 0),
            new MetricDefinition(ApplicationFiles, "Application files mapped (own binaries)", "files", 0),
            new MetricDefinition(ApplicationFilesMb, "Size of the application files mapped", "MB", 2),
            new MetricDefinition(IdleCpuMsPerMinute, "CPU time while idle", "ms/min", 2),
            new MetricDefinition(IdleSwitchesPerMinute, "Context switches while idle (wake-ups)", "per min", 1),
            new MetricDefinition(IdlePageFaultsPerMinute, "Page faults while idle", "per min", 1),
            new MetricDefinition(ShellCpuMsPerMinute, "Explorer CPU time in the same period", "ms/min", 1),
            new MetricDefinition(ActivateMs, "Until the machine is protected", "ms", 1),
            new MetricDefinition(DeactivateMs, "Until the protection is released", "ms", 1),
            new MetricDefinition(MenuMs, "Until the menu is on screen", "ms", 1),
            new MetricDefinition(TotalMs, "Process start to process exit", "ms", 1),
            new MetricDefinition(CpuMs, "CPU time", "ms", 1),
        };

        internal static MetricDefinition Get(string id)
        {
            foreach (MetricDefinition definition in _all)
            {
                if (definition.Id == id)
                {
                    return definition;
                }
            }

            return new MetricDefinition(id, id, string.Empty, 2);
        }
    }
}
