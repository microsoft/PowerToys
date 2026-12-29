// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using ManagedCommon;
using PowerToys.ProtectedStorage;
using WorkspacesCsharpLibrary.Data;
using WorkspacesCsharpLibrary.Utils;
using WorkspacesEditor.Models;
using WorkspacesEditor.ViewModels;

namespace WorkspacesEditor.Utils
{
    /// <summary>
    /// Serializes protected repository operations without blocking the dispatcher. Native tools
    /// exchange service-owned preview references, never editor-writable workspace or draft files.
    /// </summary>
    public class WorkspacesEditorIO
    {
        private readonly Func<ProcessStartInfo, TimeSpan?, CancellationToken, Task<ToolResult>> _runProcess;
        private readonly WorkspacesRepository _repository;
        private readonly AsyncOperationQueue _storageQueue = new();
        private WorkspaceSnapshot _snapshot;

        public WorkspacesEditorIO()
            : this(new WorkspacesRepository(), RunProcessAsync)
        {
        }

        internal WorkspacesEditorIO(WorkspacesRepository repository, Func<ProcessStartInfo, TimeSpan?, CancellationToken, Task<ToolResult>> runProcess)
        {
            _repository = repository;
            _runProcess = runProcess;
        }

        internal sealed record ToolResult(bool Succeeded, string Output = "", int? ExitCode = null);

        internal enum LaunchOutcome
        {
            Succeeded,
            Canceled,
            Busy,
            Failed,
        }

        internal async Task<LaunchOutcome> LaunchAsync(string projectId, InvokePoint invokePoint, Guid? previewId = null)
        {
            string arguments = $"{projectId} {(int)invokePoint}";
            if (previewId is Guid id)
            {
                // Protected Storage transient IDs must be 36-character unbraced ("D") GUIDs.
                arguments += $" --preview={id:D}";
            }

            var result = await RunToolAsync("PowerToys.WorkspacesLauncher.exe", arguments, null, CancellationToken.None);
            if (result.Succeeded)
            {
                return LaunchOutcome.Succeeded;
            }

            return result.ExitCode switch
            {
                12 => LaunchOutcome.Canceled,
                5 => LaunchOutcome.Busy,
                _ => LaunchOutcome.Failed,
            };
        }

        internal async Task<Guid> CaptureAsync(Guid requestId, bool recapturing, CancellationToken cancellationToken)
        {
            // Read the reference even after cancellation so a late successful result can be released.
            var result = await RunToolAsync("PowerToys.WorkspacesSnapshotTool.exe", $"{RequestToken(requestId)} {(int)(recapturing ? InvokePoint.LaunchAndEdit : InvokePoint.EditorButton)}", TimeSpan.FromMinutes(2), cancellationToken);
            bool hasReference = Guid.TryParse(result.Output.Trim(), out Guid previewId) && previewId != Guid.Empty;
            if (!result.Succeeded || !hasReference)
            {
                if (hasReference)
                {
                    try
                    {
                        await ReleasePreviewAsync(previewId);
                    }
                    catch (Exception exception)
                    {
                        Logger.LogWarning($"Failed capture preview will expire: {exception.Message}");
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                throw new ProtectedStorageException("CaptureFailed");
            }

            return previewId;
        }

        private static string RequestToken(Guid requestId) => requestId.ToString("B").ToUpperInvariant();

        private Task<ToolResult> RunToolAsync(string executable, string arguments, TimeSpan? timeout, CancellationToken cancellationToken)
        {
            string editorDirectory = Path.GetDirectoryName(Environment.ProcessPath);
            string tool = Path.Combine(Path.GetDirectoryName(editorDirectory), executable);
            if (!File.Exists(tool))
            {
                tool = Path.Combine(editorDirectory, executable);
            }

            var startInfo = ModuleProcess.CreateStartInfo(tool, arguments);
            startInfo.WorkingDirectory = Path.GetDirectoryName(tool);
            startInfo.RedirectStandardOutput = executable == "PowerToys.WorkspacesSnapshotTool.exe";
            return _runProcess(startInfo, timeout, cancellationToken);
        }

        private static async Task<ToolResult> RunProcessAsync(ProcessStartInfo startInfo, TimeSpan? timeout, CancellationToken cancellationToken)
        {
            using var process = new Process { StartInfo = startInfo };
            try
            {
                process.Start();
                Task<string> output = startInfo.RedirectStandardOutput ? process.StandardOutput.ReadToEndAsync(CancellationToken.None) : Task.FromResult(string.Empty);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                if (timeout.HasValue)
                {
                    deadline.CancelAfter(timeout.Value);
                }

                try
                {
                    await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (deadline.IsCancellationRequested)
                {
                    if (!process.HasExited)
                    {
                        process.Kill();
                    }

                    await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                    return new ToolResult(process.ExitCode == 0, await output.ConfigureAwait(false), process.ExitCode);
                }

                return new ToolResult(process.ExitCode == 0, await output.ConfigureAwait(false), process.ExitCode);
            }
            catch (Exception ex)
            {
                Logger.LogError($"Failed to run workspace tool {startInfo.FileName}", ex);
                return new ToolResult(false);
            }
        }

        // Repository pending operation IDs and preview revisions belong to this serialized client.
        private Task<T> WithStorageAsync<T>(Func<Task<T>> operation) => _storageQueue.RunAsync(operation);

        public Task ParseWorkspacesAsync(MainViewModel mainViewModel, bool initialize = false, Func<bool> canApply = null) => WithStorageAsync(async () =>
        {
            var loaded = initialize ? await _repository.EnsureReadyAsync() : await _repository.LoadAsync();
            var projects = loaded.Projects.Select(Project.FromStorage).ToList();
            if (canApply != null && !canApply())
            {
                return false;
            }

            _snapshot = loaded;
            mainViewModel.IsSourceCleanupPending = loaded.SourceCleanupPending;
            mainViewModel.Workspaces.Clear();
            foreach (var project in projects)
            {
                mainViewModel.Workspaces.Add(project);
            }

            return true;
        });

        internal Task CanReadWorkspacesAsync() => WithStorageAsync(() => _repository.LoadAsync());

        internal Task<Project> AcceptCaptureAsync(Guid requestId, Guid previewId) => WithStorageAsync(async () =>
        {
            var captured = await _repository.ReadPreviewAsync(previewId);
            if (!Guid.TryParse(captured.Id, out var actualId) || actualId != requestId)
            {
                throw new ProtectedStorageException("InvalidPayload");
            }

            return new Project(captured);
        });

        internal async Task<IEnumerable<string>> GetStoredWorkspaceIdsAsync()
        {
            try
            {
                var current = await WithStorageAsync(() => _repository.LoadAsync());
                return current.Projects.Select(project => Guid.Parse(project.Id).ToString("B")).ToArray();
            }
            catch (Exception ex)
            {
                Logger.LogError("Could not verify the stored workspace IDs.", ex);
                return null;
            }
        }

        internal Task PersistChangeAsync(Project original, Project replacement) => WithStorageAsync(async () =>
        {
            if (_snapshot == null)
            {
                throw new ProtectedStorageException("NotProvisioned");
            }

            var candidates = _snapshot.Projects.ToList();
            var id = Guid.Parse((original ?? replacement).Id);
            int index = candidates.FindIndex(project => Guid.Parse(project.Id) == id);
            if ((original == null && index >= 0) || (original != null && index < 0))
            {
                throw new ProtectedStorageException("RevisionConflict");
            }

            if (original == null)
            {
                candidates.Add(ToWrapper(replacement));
            }
            else if (replacement == null)
            {
                candidates.RemoveAt(index);
            }
            else
            {
                candidates[index] = ToWrapper(replacement);
            }

            _snapshot = await _repository.SaveWithLaunchHistoryAsync(candidates, _snapshot);
            if (replacement != null)
            {
                replacement.UpdateLastLaunchedTime(_snapshot.Projects.Single(project => Guid.Parse(project.Id) == id).LastLaunchedTime);
            }

            return true;
        });

        internal Task<Guid> CreatePreviewAsync(Project project) => WithStorageAsync(() => _repository.CreatePreviewAsync(ToWrapper(project)));

        internal Task ReleasePreviewAsync(Guid id) => WithStorageAsync(async () =>
        {
            await _repository.ReleasePreviewAsync(id);
            return true;
        });

        internal Task<bool> RetrySourceCleanupAsync() => WithStorageAsync(() => _repository.RetrySourceCleanupAsync());

        internal void RefreshLaunchHistory(IEnumerable<Project> projects)
        {
            if (_snapshot == null)
            {
                return;
            }

            var history = _snapshot.Projects.ToDictionary(project => Guid.Parse(project.Id), project => project.LastLaunchedTime);
            foreach (var project in projects)
            {
                if (history.TryGetValue(Guid.Parse(project.Id), out long launched))
                {
                    project.UpdateLastLaunchedTime(launched);
                }
            }
        }

        internal static ProjectWrapper ToWrapper(Project project)
        {
            ProjectWrapper wrapper = new()
            {
                Id = project.Id,
                Name = project.Name,
                CreationTime = project.CreationTime,
                LastLaunchedTime = project.LastLaunchedTime,
                IsShortcutNeeded = project.IsShortcutNeeded,
                MoveExistingWindows = project.MoveExistingWindows,
                Applications = [],
                MonitorConfiguration = [],
            };

            foreach (Application app in project.Applications.Where(app => app.IsIncluded))
            {
                ApplicationWrapper appWrapper = new()
                {
                    Id = app.Id,
                    Application = app.AppName,
                    ApplicationPath = app.AppPath,
                    Title = app.AppTitle,
                    PackageFullName = app.PackageFullName,
                    AppUserModelId = app.AppUserModelId,
                    PwaAppId = app.PwaAppId,
                    CommandLineArguments = app.CommandLineArguments,
                    IsElevated = app.IsElevated,
                    CanLaunchElevated = app.CanLaunchElevated,
                    Maximized = app.Maximized,
                    Minimized = app.Minimized,
                    Position = new ApplicationWrapper.WindowPositionWrapper()
                    {
                        X = app.Position.X,
                        Y = app.Position.Y,
                        Width = app.Position.Width,
                        Height = app.Position.Height,
                    },
                    Monitor = app.MonitorNumber,
                    Version = app.Version,
                };
                wrapper.Applications.Add(appWrapper);
            }

            foreach (MonitorSetup monitor in project.Monitors)
            {
                MonitorConfigurationWrapper monitorWrapper = new()
                {
                    Id = monitor.MonitorName,
                    InstanceId = monitor.MonitorInstanceId,
                    MonitorNumber = monitor.MonitorNumber,
                    Dpi = monitor.Dpi,
                    MonitorRectDpiAware = new MonitorConfigurationWrapper.MonitorRectWrapper()
                    {
                        Left = (int)monitor.MonitorDpiAwareBounds.X,
                        Top = (int)monitor.MonitorDpiAwareBounds.Y,
                        Width = (int)monitor.MonitorDpiAwareBounds.Width,
                        Height = (int)monitor.MonitorDpiAwareBounds.Height,
                    },
                    MonitorRectDpiUnaware = new MonitorConfigurationWrapper.MonitorRectWrapper()
                    {
                        Left = (int)monitor.MonitorDpiUnawareBounds.X,
                        Top = (int)monitor.MonitorDpiUnawareBounds.Y,
                        Width = (int)monitor.MonitorDpiUnawareBounds.Width,
                        Height = (int)monitor.MonitorDpiUnawareBounds.Height,
                    },
                };
                wrapper.MonitorConfiguration.Add(monitorWrapper);
            }

            return wrapper;
        }
    }
}
