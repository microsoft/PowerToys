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
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerToys.ProtectedStorage;
using WorkspacesCsharpLibrary.Data;
using WorkspacesEditor.Messages;
using WorkspacesEditor.Models;
using WorkspacesEditor.Services;
using WorkspacesEditor.Utils;
using WorkspacesEditor.ViewModels;

namespace WorkspacesEditor.UnitTests;

[STATestClass]
[DoNotParallelize]
public class WorkspaceEditSessionTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task NavigatingDuringLaunchOrCaptureCannotReplaceTheNextDraft(bool waitDuringCapture)
    {
        using var session = new Session();
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Run = start =>
        {
            if (Session.IsLauncher(start))
            {
                return waitDuringCapture ? Task.FromResult(true) : completion.Task;
            }

            session.WriteCapture(start);
            return completion.Task;
        };
        var first = session.OpenExisting("First");
        var staleDraft = session.Draft;
        Task pending = session.ViewModel.LaunchAndEditAsync(staleDraft);
        if (waitDuringCapture)
        {
            await pending;
            pending = session.ViewModel.SnapWorkspaceAsync();
        }

        await session.ViewModel.SwitchToMainView();
        var second = session.OpenExisting("Second");
        var current = session.Draft;
        completion.SetResult(true);
        await pending;
        await session.ViewModel.SaveOrAddProject(staleDraft);
        Assert.AreSame(current, session.Draft);
        Assert.AreEqual(0, session.Writes.Count);
        Assert.AreEqual("First", first.Name);
        Assert.AreEqual("Second", second.Name);
        Assert.IsEmpty(session.Store.Previews);
        current.Name = "Edited second";
        await session.ViewModel.SaveOrAddProject(current);
        Assert.AreEqual("Edited second", second.Name);
        Assert.AreEqual(1, session.Writes.Count);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task LaunchUsesAnOpaquePreviewContainingCurrentIdsArgumentsAndLayout(bool isNew)
    {
        using var session = new Session();
        var original = ProtectedWorkspaceStore.Project("Original", 123, 45, "Existing app");
        if (!isNew)
        {
            session.ViewModel.Workspaces.Add(original);
        }

        await session.ViewModel.EditProject(original, isNew);
        var edited = session.Draft;
        edited.Applications[0].CommandLineArguments = "--edited";
        edited.MoveExistingWindows = true;
        string id = edited.Applications[0].Id;
        session.Run = start =>
        {
            if (Session.IsLauncher(start))
            {
                var preview = session.Store.Previews[session.LaunchReference(start)];
                Assert.AreEqual(original.Id, preview.Id);
                Assert.AreEqual(id, preview.Applications.Single().Id);
                Assert.AreEqual("--edited", preview.Applications[0].CommandLineArguments);
                Assert.IsTrue(preview.MoveExistingWindows);
                Assert.IsFalse(start.Arguments.Contains("--editor-draft", StringComparison.Ordinal));
            }
            else
            {
                session.WriteCapture(start, appId: id);
            }

            return Task.FromResult(true);
        };
        await session.ViewModel.LaunchAndEditAsync(edited);
        await session.ViewModel.SnapWorkspaceAsync();
        Assert.AreEqual(id, session.Draft.Applications[0].Id);
        Assert.AreEqual("--edited", session.Draft.Applications[0].CommandLineArguments);
        Assert.AreEqual(2, session.Draft.Monitors.Single().MonitorNumber);
        await session.ViewModel.SaveOrAddProject(session.Draft);
        var saved = session.Writes.Single().Single();
        Assert.AreEqual(2, saved.Applications.Single().MonitorNumber);
        if (!isNew)
        {
            Assert.AreEqual(123L, saved.CreationTime);
            Assert.AreEqual(45L, saved.LastLaunchedTime);
            Assert.AreSame(original, original.Applications.Single().Parent);
        }

        Assert.IsEmpty(session.Store.Previews);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RejectedCaptureCannotReadOrAdoptAnotherRequest(bool processSucceeded)
    {
        using var session = new Session();
        session.OpenExisting("Original");
        var edited = session.Draft;
        session.Run = start =>
        {
            if (Session.IsLauncher(start))
            {
                return Task.FromResult(true);
            }

            session.WriteCapture(start, projectId: Guid.NewGuid().ToString("B"));
            return Task.FromResult(processSucceeded);
        };
        await session.ViewModel.LaunchAndEditAsync(edited);
        await session.ViewModel.SnapWorkspaceAsync();
        Assert.AreSame(edited, session.Draft);
        Assert.IsFalse(session.ViewModel.IsLoading);
        Assert.IsTrue(session.ViewModel.HasStorageFailure);
        Assert.AreEqual(0, session.Writes.Count);
        Assert.IsEmpty(session.Store.Previews);
    }

    [TestMethod]
    [DataRow(@"C:\Users\Public\capture.json")]
    [DataRow("{\"id\":\"{00112233-4455-6677-8899-aabbccddeeff}\"}")]
    [DataRow("{00000000-0000-0000-0000-000000000000}")]
    [DataRow("{00112233-4455-6677-8899-aabbccddeeff}\n{10112233-4455-6677-8899-aabbccddeeff}")]
    public async Task CaptureOutputMustBeExactlyOneNonemptyOpaqueReference(string output)
    {
        var store = new ProtectedWorkspaceStore();
        var io = new WorkspacesEditorIO(store.Repository, (_, _, _) => Task.FromResult(new WorkspacesEditorIO.ToolResult(true, output)));
        var error = await Assert.ThrowsExactlyAsync<ProtectedStorageException>(() => io.CaptureAsync(Guid.NewGuid(), false, CancellationToken.None));
        Assert.AreEqual("CaptureFailed", error.ErrorCode);
        Assert.IsEmpty(store.Released);
    }

    [TestMethod]
    public async Task StaleCallbackAfterProtectedReadCannotReplaceCurrentDraft()
    {
        using var session = new Session();
        session.OpenExisting("Original");
        await session.ViewModel.LaunchAndEditAsync(session.Draft);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Store.BeforePreviewReadAsync = () => completion.Task;
        var pending = session.ViewModel.SnapWorkspaceAsync();
        await session.ViewModel.SwitchToMainView();
        session.OpenExisting("Next");
        var next = session.Draft;
        completion.SetResult();
        await pending;
        Assert.AreSame(next, session.Draft);
        Assert.IsEmpty(session.Store.Previews);
    }

    [TestMethod]
    public async Task EditsDuringCaptureSurviveAcceptanceAndRevert()
    {
        using var session = new Session();
        session.OpenExisting("Original");
        var source = session.Draft;
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Run = start =>
        {
            if (Session.IsLauncher(start))
            {
                return Task.FromResult(true);
            }

            session.WriteCapture(start, appId: source.Applications[0].Id);
            return completion.Task;
        };
        await session.ViewModel.LaunchAndEditAsync(source);
        Task pending = session.ViewModel.SnapWorkspaceAsync();
        Assert.IsFalse(session.ViewModel.CanLaunchAndEdit);
        source.Name = "During capture";
        source.MoveExistingWindows = true;
        source.IsShortcutNeeded = true;
        source.Applications[0].CommandLineTextChanged("--latest");
        source.Applications[0].IsElevated = true;
        source.Applications[0].UpdatePositionX("177");
        completion.SetResult(true);
        await pending;
        Assert.IsTrue(session.Draft.IsRevertEnabled);
        Assert.AreEqual("During capture", session.Draft.Name);
        Assert.IsTrue(session.Draft.MoveExistingWindows);
        Assert.IsTrue(session.Draft.IsShortcutNeeded);
        Assert.AreEqual("--latest", session.Draft.Applications[0].CommandLineArguments);
        Assert.AreEqual(177, session.Draft.Applications[0].Position.X);
        Assert.AreEqual(2, session.Draft.Applications[0].MonitorNumber);
        session.ViewModel.RevertLaunch();
        Assert.AreEqual("During capture", session.Draft.Name);
        Assert.AreEqual("--latest", session.Draft.Applications[0].CommandLineArguments);
        Assert.AreEqual(177, session.Draft.Applications[0].Position.X);
        Assert.AreEqual(source.Applications[0].MonitorNumber, session.Draft.Applications[0].MonitorNumber);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CancelOrShutdownRejectsAndReleasesLateCapture(bool shutdown)
    {
        using var session = new Session();
        session.ViewModel.EnterSnapshotMode(false);
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Run = start =>
        {
            session.WriteCapture(start);
            return completion.Task;
        };
        var pending = session.ViewModel.SnapWorkspaceAsync();
        if (shutdown)
        {
            session.ViewModel.Dispose();
        }
        else
        {
            await session.ViewModel.CancelSnapshot();
        }

        Assert.IsTrue(session.CaptureToken.IsCancellationRequested);
        completion.SetResult(true);
        await pending;
        Assert.IsNull(session.Draft);
        Assert.IsEmpty(session.Store.Previews);
        Assert.IsFalse(session.ViewModel.IsLoading);
    }

    [TestMethod]
    public async Task CancelBeforeCaptureDoesNotStartTheTool()
    {
        using var session = new Session();
        session.Run = _ => throw new AssertFailedException("A cancelled capture must not start.");
        session.ViewModel.EnterSnapshotMode(false);
        await session.ViewModel.CancelSnapshot();
        await session.ViewModel.SnapWorkspaceAsync();
        Assert.IsNull(session.Draft);
    }

    [TestMethod]
    public async Task ConcurrentEditSessionsGiveEachLauncherItsOwnPreview()
    {
        using var session = new Session();
        var waiting = new List<TaskCompletionSource<bool>>();
        var inputs = new List<Guid>();
        session.Run = start =>
        {
            inputs.Add(session.LaunchReference(start));
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            waiting.Add(completion);
            return completion.Task;
        };
        var first = session.OpenExisting("First");
        Task firstLaunch = session.ViewModel.LaunchAndEditAsync(session.Draft);
        await session.ViewModel.SwitchToMainView();
        var second = session.OpenExisting("Second");
        Task secondLaunch = session.ViewModel.LaunchAndEditAsync(session.Draft);
        Assert.AreEqual(2, inputs.Count);
        Assert.AreNotEqual(inputs[0], inputs[1]);
        Assert.AreEqual(first.Id, session.Store.Previews[inputs[0]].Id);
        Assert.AreEqual(second.Id, session.Store.Previews[inputs[1]].Id);
        waiting[1].SetResult(true);
        await secondLaunch;
        Assert.IsFalse(session.Store.Previews.ContainsKey(inputs[1]));
        Assert.IsTrue(session.Store.Previews.ContainsKey(inputs[0]));
        waiting[0].SetResult(true);
        await firstLaunch;
        Assert.IsEmpty(session.Store.Previews);
        Assert.AreEqual(1, session.SnapshotRequests);
    }

    [TestMethod]
    public async Task InvalidSavedMonitorCanBeRecapturedWithoutLaunching()
    {
        using var session = new Session();
        var original = session.OpenExisting("Old layout");
        original.Applications[0].MonitorNumber = 99;
        await session.ViewModel.EditProject(original);
        session.Run = start =>
        {
            Assert.IsFalse(Session.IsLauncher(start));
            session.WriteCapture(start, appId: session.Draft.Applications[0].Id);
            return Task.FromResult(true);
        };
        Assert.IsFalse(session.ViewModel.CanLaunchAndEdit);
        Assert.IsTrue(session.ViewModel.CanRecaptureCurrentLayout);
        await session.ViewModel.LaunchAndEditAsync(session.Draft);
        Assert.AreEqual(0, session.SnapshotRequests);
        session.ViewModel.RecaptureCurrentLayout(session.Draft);
        Assert.IsFalse(session.ViewModel.CanRecaptureCurrentLayout);
        await session.ViewModel.SnapWorkspaceAsync();
        Assert.IsTrue(session.ViewModel.CanLaunchAndEdit);
        await session.ViewModel.SaveOrAddProject(session.Draft);
        Assert.AreEqual(2, original.Applications.Single().MonitorNumber);
    }

    [TestMethod]
    public async Task RepeatedLaunchAndCaptureClicksStartOneOperationAndKeepLaterEdits()
    {
        using var session = new Session();
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int launches = 0;
        int captures = 0;
        session.Run = start =>
        {
            if (Session.IsLauncher(start))
            {
                launches++;
                return completion.Task;
            }

            captures++;
            session.WriteCapture(start, appId: session.Draft.Applications[0].Id);
            return Task.FromResult(true);
        };
        session.OpenExisting("First");
        var draft = session.Draft;
        var initial = session.ViewModel.LaunchAndEditAsync(draft);
        await session.ViewModel.LaunchAndEditAsync(draft);
        draft.Name = "Edited while launching";
        draft.Applications[0].IsIncluded = false;
        completion.SetResult(true);
        await initial;
        await session.ViewModel.SnapWorkspaceAsync();
        await session.ViewModel.SnapWorkspaceAsync();
        Assert.AreEqual(1, launches);
        Assert.AreEqual(1, captures);
        Assert.AreEqual("Edited while launching", session.Draft.Name);
        Assert.IsFalse(session.Draft.Applications[0].IsIncluded);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CancelledOrFailedCaptureRefreshesDeferredProtectedOverview(bool cancel)
    {
        using var session = new Session();
        var original = session.OpenExisting("Before launch");
        await session.ViewModel.SwitchToMainView();
        var updated = WorkspacesEditorIO.ToWrapper(original) with { Name = "Updated in protected storage" };
        session.Store.SetRows(updated);
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Run = start => Session.IsLauncher(start) ? completion.Task : Task.FromResult(false);
        var launch = session.ViewModel.LaunchProjectAsync(original);
        session.ViewModel.EnterSnapshotMode(false);
        completion.SetResult(true);
        await launch;
        Assert.AreEqual("Before launch", session.ViewModel.Workspaces.Single().Name);
        if (cancel)
        {
            await session.ViewModel.CancelSnapshot();
        }
        else
        {
            await session.ViewModel.SnapWorkspaceAsync();
        }

        Assert.AreEqual("Updated in protected storage", session.ViewModel.Workspaces.Single().Name);
    }

    [TestMethod]
    public async Task LaunchAvailabilityNotifiesOnDraftAndOperationChanges()
    {
        using var session = new Session();
        session.OpenExisting("Ready");
        var changes = new List<bool>();
        session.ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.CanLaunchAndEdit))
            {
                changes.Add(session.ViewModel.CanLaunchAndEdit);
            }
        };
        session.Draft.Name = string.Empty;
        Assert.IsFalse(changes.Last());
        session.Draft.Name = "Ready";
        Assert.IsTrue(changes.Last());
        var waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Run = _ => waiting.Task;
        var launch = session.ViewModel.LaunchAndEditAsync(session.Draft);
        Assert.IsFalse(changes.Last());
        waiting.SetResult(false);
        await launch;
        Assert.IsTrue(changes.Last());
    }

    [TestMethod]
    public async Task FailedLaunchRetainsDraftReportsFailureAndNeverRequestsCapture()
    {
        using var session = new Session();
        session.OpenExisting("Original");
        var draft = session.Draft;
        session.Run = _ => Task.FromResult(false);
        await session.ViewModel.LaunchAndEditAsync(draft);
        Assert.AreSame(draft, session.Draft);
        Assert.AreEqual(0, session.SnapshotRequests);
        Assert.AreEqual("LaunchFailed", session.ViewModel.LastFailure.Stage);
        Assert.IsTrue(session.ViewModel.CanLaunchAndEdit);
        Assert.IsEmpty(session.Store.Previews);
    }

    [TestMethod]
    public async Task CanceledLaunchReturnsCleanlyWithoutErrorBannerOrCapture()
    {
        using var session = new Session();
        var original = session.OpenExisting("Original");
        var draft = session.Draft;
        session.LaunchExitCode = 12;
        session.Run = _ => Task.FromResult(false);

        await session.ViewModel.LaunchAndEditAsync(draft);
        Assert.AreSame(draft, session.Draft);
        Assert.AreEqual(0, session.SnapshotRequests);
        Assert.IsNull(session.ViewModel.LastFailure);
        Assert.IsFalse(session.ViewModel.HasStorageFailure);
        Assert.IsTrue(session.ViewModel.CanLaunchAndEdit);
        Assert.IsEmpty(session.Store.Previews);

        await session.ViewModel.SwitchToMainView();
        await session.ViewModel.LaunchProjectAsync(original);
        Assert.IsNull(session.ViewModel.LastFailure);
        Assert.IsFalse(session.ViewModel.HasStorageFailure);
    }

    [TestMethod]
    public async Task BusyLaunchReportsLaunchBusyInsteadOfGenericLaunchFailure()
    {
        using var session = new Session();
        session.OpenExisting("Original");
        var draft = session.Draft;
        session.LaunchExitCode = 5;
        session.Run = _ => Task.FromResult(false);

        await session.ViewModel.LaunchAndEditAsync(draft);
        Assert.AreSame(draft, session.Draft);
        Assert.AreEqual(0, session.SnapshotRequests);
        Assert.AreEqual("LaunchBusy", session.ViewModel.LastFailure.Stage);
        Assert.IsTrue(session.ViewModel.CanLaunchAndEdit);
        Assert.IsEmpty(session.Store.Previews);
    }

    [TestMethod]
    public async Task FailedSaveAddAndDeleteRetainDraftAndCanBeRetried()
    {
        using var session = new Session();
        var original = session.OpenExisting("Original");
        session.FailWrite = true;
        var edited = session.Draft;
        edited.Name = "Renamed";
        edited.Applications[0].AppName = "Changed";
        await session.ViewModel.SaveOrAddProject(edited);
        Assert.IsTrue(session.ViewModel.SaveFailed);
        Assert.AreEqual("Original", original.Name);
        Assert.AreEqual("App", original.Applications[0].AppName);
        await session.ViewModel.DeleteProjectById(original.Id);
        Assert.AreSame(original, session.ViewModel.Workspaces.Single());
        Assert.AreEqual(0, session.ShortcutChanges);
        Assert.AreEqual(0, session.BackNavigations);
        session.FailWrite = false;
        await session.ViewModel.SaveOrAddProject(edited);
        Assert.AreEqual("Renamed", original.Name);
        Assert.AreEqual(1, session.ShortcutChanges);
        Assert.AreEqual(1, session.BackNavigations);
        await session.ViewModel.EditProject(ProtectedWorkspaceStore.Project("New"), true);
        var created = session.Draft;
        session.FailWrite = true;
        await session.ViewModel.SaveOrAddProject(created);
        Assert.IsTrue(session.ViewModel.SaveFailed);
        Assert.AreEqual(1, session.ViewModel.Workspaces.Count);
        session.FailWrite = false;
        await session.ViewModel.SaveOrAddProject(created);
        Assert.AreEqual(2, session.ViewModel.Workspaces.Count);
        Assert.AreEqual(2, session.BackNavigations);
    }

    [TestMethod]
    public async Task CancelSnapshot_ClosesSnapshotWindowBeforeRestoringMainWindowAndAllowsReentry()
    {
        using var session = new Session();

        session.ViewModel.EnterSnapshotMode(false);
        await session.ViewModel.CancelSnapshot();
        await session.ViewModel.CancelSnapshot();

        CollectionAssert.AreEqual(new List<string> { "minimize", "show", "close", "restore" }, session.SnapshotMessages);

        session.ViewModel.EnterSnapshotMode(false);
        Assert.AreEqual(2, session.SnapshotRequests);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task EndEditSession_WhileInSnapshotMode_ClosesSnapshotWindowAndReenablesActions(bool switchToMain)
    {
        using var session = new Session();
        session.OpenExisting("Original");
        var other = ProtectedWorkspaceStore.Project("Other");
        session.ViewModel.Workspaces.Add(other);

        session.Draft.Applications[0].MonitorNumber = 99;
        Assert.IsTrue(session.ViewModel.CanRecaptureCurrentLayout);

        session.ViewModel.RecaptureCurrentLayout(session.Draft);
        Assert.IsFalse(session.ViewModel.CanRecaptureCurrentLayout);

        if (switchToMain)
        {
            await session.ViewModel.SwitchToMainView();
        }
        else
        {
            await session.ViewModel.EditProject(other);
        }

        Assert.AreEqual(1, session.SnapshotMessages.Count(m => m == "close"));

        session.ViewModel.EnterSnapshotMode(false);
        Assert.AreEqual(2, session.SnapshotRequests);
    }

    [TestMethod]
    public async Task CancelSnapshot_FromLaunchAndEdit_PreservesDraftAndReenablesLaunchAndEdit()
    {
        using var session = new Session();
        session.Run = _ => Task.FromResult(true);
        session.OpenExisting("Work");
        var activeDraft = session.Draft;

        await session.ViewModel.LaunchAndEditAsync(activeDraft);
        Assert.IsFalse(session.ViewModel.CanLaunchAndEdit);

        await session.ViewModel.CancelSnapshot();

        CollectionAssert.AreEqual(new List<string> { "minimize", "show", "close", "restore" }, session.SnapshotMessages);
        Assert.AreSame(activeDraft, session.Draft);
        Assert.IsTrue(session.ViewModel.CanLaunchAndEdit);
    }

    [TestMethod]
    public async Task SnapWorkspaceAsync_SendsCloseSnapshotWindowBeforeRestoreWindow()
    {
        using var session = new Session();
        session.Run = start =>
        {
            session.WriteCapture(start);
            return Task.FromResult(true);
        };

        session.ViewModel.EnterSnapshotMode(false);
        await session.ViewModel.SnapWorkspaceAsync();

        CollectionAssert.AreEqual(new List<string> { "minimize", "show", "close", "restore" }, session.SnapshotMessages);
    }

    [TestMethod]
    public void EnterSnapshotMode_WhenNotAlreadyCapturing_DoesNotSendCloseSnapshotWindow()
    {
        using var session = new Session();

        session.ViewModel.EnterSnapshotMode(false);

        CollectionAssert.AreEqual(new List<string> { "minimize", "show" }, session.SnapshotMessages);
    }

    private sealed class Session : IWorkspaceShortcutService, IDisposable
    {
        internal Session()
        {
            var storage = new WorkspacesEditorIO(Store.Repository, async (start, _, token) =>
            {
                if (!IsLauncher(start))
                {
                    CaptureToken = token;
                }

                bool success = await Run(start);
                return new WorkspacesEditorIO.ToolResult(success, _captureOutput, IsLauncher(start) ? LaunchExitCode : null);
            });
            Run = start =>
            {
                if (!IsLauncher(start))
                {
                    WriteCapture(start, appId: Draft?.Applications[0].Id);
                }

                return Task.FromResult(true);
            };
            ViewModel = new MainViewModel(storage, new WorkspacesSettings(), _ => { }, this, RecordWrite, _ => { }, _ => { });
            StrongReferenceMessenger.Default.Register<NavigateToEditorMessage>(this, (_, message) => Draft = message.Project);
            StrongReferenceMessenger.Default.Register<GoBackMessage>(this, (_, _) => BackNavigations++);
            StrongReferenceMessenger.Default.Register<MinimizeWindowMessage>(this, (_, _) => SnapshotMessages.Add("minimize"));
            StrongReferenceMessenger.Default.Register<ShowSnapshotWindowMessage>(this, (_, _) =>
            {
                SnapshotRequests++;
                SnapshotMessages.Add("show");
            });
            StrongReferenceMessenger.Default.Register<CloseSnapshotWindowMessage>(this, (_, _) => SnapshotMessages.Add("close"));
            StrongReferenceMessenger.Default.Register<RestoreWindowMessage>(this, (_, _) => SnapshotMessages.Add("restore"));
        }

        private string _captureOutput = string.Empty;

        internal ProtectedWorkspaceStore Store { get; } = new();

        internal MainViewModel ViewModel { get; }

        internal Project Draft { get; private set; }

        internal Func<ProcessStartInfo, Task<bool>> Run { get; set; }

        internal int? LaunchExitCode { get; set; }

        internal CancellationToken CaptureToken { get; private set; }

        internal List<List<Project>> Writes { get; } = [];

        internal bool FailWrite { get; set; }

        internal int ShortcutChanges { get; private set; }

        internal int BackNavigations { get; private set; }

        internal int SnapshotRequests { get; private set; }

        internal List<string> SnapshotMessages { get; } = [];

        internal static bool IsLauncher(ProcessStartInfo start) => Path.GetFileName(start.FileName) == "PowerToys.WorkspacesLauncher.exe";

        internal Project OpenExisting(string name)
        {
            var original = ProtectedWorkspaceStore.Project(name);
            ViewModel.Workspaces.Add(original);
            var editing = ViewModel.EditProject(original);
            Assert.IsTrue(editing.IsCompletedSuccessfully);
            return original;
        }

        internal Guid LaunchReference(ProcessStartInfo start)
        {
            const string prefix = "--preview=";
            string[] arguments = start.Arguments.Split(' ');
            Assert.AreEqual(3, arguments.Length);
            StringAssert.StartsWith(arguments[2], prefix);
            Assert.IsTrue(Guid.TryParseExact(arguments[2][prefix.Length..], "D", out Guid id));
            return id;
        }

        internal void WriteCapture(ProcessStartInfo start, string projectId = null, string appId = null)
        {
            var data = WorkspacesEditorIO.ToWrapper(ProtectedWorkspaceStore.Project("Capture"));
            data.Id = projectId ?? start.Arguments.Split(' ')[0];
            var app = data.Applications[0];
            app.Id = appId ?? app.Id;
            app.Application = "Captured app";
            app.Monitor = 2;
            data.Applications[0] = app;
            var monitor = data.MonitorConfiguration[0];
            monitor.MonitorNumber = 2;
            data.MonitorConfiguration[0] = monitor;
            _captureOutput = Store.Capture(data).ToString("B");
        }

        public bool Exists(Project project) => false;

        public void Apply(Project project, string previousName = null) => ShortcutChanges++;

        public void Remove(Project project) => ShortcutChanges++;

        public void Dispose()
        {
            ViewModel.Dispose();
            StrongReferenceMessenger.Default.UnregisterAll(this);
        }

        private void RecordWrite(List<Project> projects)
        {
            if (FailWrite)
            {
                throw new IOException("Simulated storage failure.");
            }

            Writes.Add(projects);
        }
    }
}
