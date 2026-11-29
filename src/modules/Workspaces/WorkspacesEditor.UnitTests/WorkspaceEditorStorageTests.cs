// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WorkspacesCsharpLibrary.Data;
using WorkspacesEditor.Messages;
using WorkspacesEditor.Models;
using WorkspacesEditor.Services;
using WorkspacesEditor.Utils;
using WorkspacesEditor.ViewModels;

namespace WorkspacesEditor.UnitTests;

[STATestClass]
[DoNotParallelize]
public sealed class WorkspaceEditorStorageTests : IDisposable
{
    private ProtectedWorkspaceStore _store;
    private WorkspacesEditorIO _io;
    private MainViewModel _vm;
    private Project _draft;
    private int _back;

    [TestInitialize]
    public void Initialize()
    {
        _store = new ProtectedWorkspaceStore();
        _io = new WorkspacesEditorIO(_store.Repository, (_, _, _) => Task.FromResult(new WorkspacesEditorIO.ToolResult(false)));
        _vm = new MainViewModel(_io, new WorkspacesSettings(), _ => { }, new NoShortcuts(), null, _ => { }, _ => { });
        StrongReferenceMessenger.Default.Register<NavigateToEditorMessage>(this, (_, message) => _draft = message.Project);
        StrongReferenceMessenger.Default.Register<GoBackMessage>(this, (_, _) => _back++);
    }

    [TestCleanup]
    public void Dispose()
    {
        _vm?.Dispose();
        StrongReferenceMessenger.Default.UnregisterAll(this);
        GC.SuppressFinalize(this);
    }

    [TestMethod]
    public async Task SaveMergesOnlyConcurrentLaunchHistoryAndUpdatesTheCanonicalModel()
    {
        var first = ProtectedWorkspaceStore.Project("First", 1, 0);
        var second = ProtectedWorkspaceStore.Project("Second", 2, 0);
        _store.SetProjects(first, second);
        await _vm.ReloadWorkspaces();
        await _vm.EditProject(_vm.Workspaces[1]);
        _draft.Name = "Edited";
        var latest = _store.Projects;
        latest[0] = latest[0] with { LastLaunchedTime = 100 };
        latest[1] = latest[1] with { LastLaunchedTime = 300 };
        _store.SetRows(latest.ToArray());

        await _vm.SaveOrAddProject(_draft);

        Assert.IsFalse(_vm.SaveFailed);
        Assert.IsFalse(_vm.WorkspaceSaveConflict);
        Assert.AreEqual("Edited", _store.Projects[1].Name);
        Assert.AreEqual(100L, _store.Projects[0].LastLaunchedTime);
        Assert.AreEqual(300L, _vm.Workspaces[1].LastLaunchedTime);
        Assert.AreEqual(1, _store.Writes);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ConfigurationConflictRetainsDraftUntilExplicitDiscardAndReload(bool deleting)
    {
        _store.SetProjects(ProtectedWorkspaceStore.Project("First"));
        await _vm.ReloadWorkspaces();
        await _vm.EditProject(_vm.Workspaces.Single());
        Project retained = _draft;
        _draft.Name = "Local draft";
        var external = _store.Projects.Single() with { Name = "External" };
        _store.SetRows(external);
        if (deleting)
        {
            await _vm.DeleteProjectById(_draft.Id);
        }
        else
        {
            await _vm.SaveOrAddProject(_draft);
        }

        Assert.IsTrue(_vm.WorkspaceSaveConflict);
        Assert.IsFalse(_vm.SaveFailed);
        Assert.AreSame(retained, _draft);
        Assert.AreEqual("First", _vm.Workspaces.Single().Name);
        _store.Failure = "ServiceUnavailable";
        await _vm.DiscardAndReloadWorkspace();
        Assert.IsTrue(_vm.WorkspaceReadFailed);
        Assert.AreSame(retained, _draft);
        _store.Failure = null;
        await _vm.ReloadWorkspaces();
        Assert.AreSame(retained, _draft);
        Assert.AreEqual("First", _vm.Workspaces.Single().Name, "A read retry must not advance the edit baseline.");
        await _vm.DiscardAndReloadWorkspace();
        Assert.AreNotSame(retained, _draft);
        Assert.AreEqual("External", _draft.Name);
        _draft.Name = "Saved after reload";
        await _vm.SaveOrAddProject(_draft);
        Assert.AreEqual("Saved after reload", _store.Projects.Single().Name);
    }

    [TestMethod]
    public async Task FailedLoadKeepsLastGoodSnapshotAndNeverReportsAnEmptySuccess()
    {
        _store.Failure = "NotProvisioned";
        await _vm.ReloadWorkspaces();
        Assert.IsTrue(_vm.WorkspaceReadFailed);
        Assert.IsFalse(_vm.IsWorkspacesViewEmpty);
        Assert.AreEqual("NotProvisioned", _vm.LastFailure.Stage);
        _store.Failure = null;
        _store.SetProjects(ProtectedWorkspaceStore.Project("Usable"));
        await _vm.ReloadWorkspaces();
        Project original = _vm.Workspaces.Single();
        _store.Bytes = [123];
        await _vm.ReloadWorkspaces();
        Assert.IsTrue(_vm.WorkspaceReadFailed);
        Assert.AreSame(original, _vm.Workspaces.Single());
    }

    [TestMethod]
    public async Task DiscardAfterExternalDeletionReturnsToUpdatedOverview()
    {
        _store.SetProjects(ProtectedWorkspaceStore.Project("Original"));
        await _vm.ReloadWorkspaces();
        await _vm.EditProject(_vm.Workspaces.Single());
        _draft.Name = "Local";
        _store.SetRows();
        await _vm.SaveOrAddProject(_draft);
        Assert.IsTrue(_vm.WorkspaceSaveConflict);
        await _vm.DiscardAndReloadWorkspace();
        Assert.IsEmpty(_vm.Workspaces);
        Assert.AreEqual(1, _back);
    }

    [TestMethod]
    public async Task PendingSavePreventsDuplicateMutationAndDoesNotBlockTheCaller()
    {
        _store.SetProjects(ProtectedWorkspaceStore.Project("Original"));
        await _vm.ReloadWorkspaces();
        await _vm.EditProject(_vm.Workspaces.Single());
        _draft.Name = "Saved";
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _store.BeforeWriteAsync = () => completion.Task;
        Task save = _vm.SaveOrAddProject(_draft);
        Assert.IsFalse(save.IsCompleted);
        Assert.IsTrue(_vm.IsSaving);
        Assert.IsFalse(_vm.CanSaveDraft);
        await _vm.DeleteProjectById(_draft.Id);
        await _vm.SaveOrAddProject(_draft);
        Assert.AreEqual("Original", _vm.Workspaces.Single().Name);
        completion.SetResult();
        await save;
        Assert.AreEqual(1, _store.Writes);
        Assert.AreEqual("Saved", _vm.Workspaces.Single().Name);
        Assert.IsFalse(_vm.IsSaving);
    }

    [TestMethod]
    public async Task ProtectedReadsWaitForThePendingCommitOnTheSameRepositoryClient()
    {
        _store.SetProjects(ProtectedWorkspaceStore.Project("Original"));
        await _vm.ReloadWorkspaces();
        var original = _vm.Workspaces.Single();
        var edited = new Project(original) { Name = "Saved" };
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _store.BeforeWriteAsync = () => completion.Task;
        Task save = _io.PersistChangeAsync(original, edited);
        Task read = _io.CanReadWorkspacesAsync();
        Assert.IsFalse(save.IsCompleted);
        Assert.IsFalse(read.IsCompleted);
        completion.SetResult();
        await Task.WhenAll(save, read);
        Assert.AreEqual(1, _store.Writes);
        Assert.AreEqual("Saved", _store.Projects.Single().Name);
    }

    [TestMethod]
    public async Task UnknownCommitRetryQueriesTheOriginalOperationWithoutWritingAgain()
    {
        _store.SetProjects(ProtectedWorkspaceStore.Project("Original"));
        await _vm.ReloadWorkspaces();
        await _vm.EditProject(_vm.Workspaces.Single());
        _draft.Name = "Saved";
        _store.LoseResponse = true;
        _store.QueryUnavailable = true;
        await _vm.SaveOrAddProject(_draft);
        Assert.IsTrue(_vm.SaveFailed);
        Assert.AreEqual("Original", _vm.Workspaces.Single().Name);
        Assert.AreEqual("Saved", _store.Projects.Single().Name);
        _store.QueryUnavailable = false;
        await _vm.SaveOrAddProject(_draft);
        Assert.IsFalse(_vm.SaveFailed);
        Assert.AreEqual(1, _store.Writes);
        Assert.IsTrue(_store.Queries >= 2);
        Assert.AreEqual("Saved", _vm.Workspaces.Single().Name);
    }

    [TestMethod]
    public async Task MigrationCleanupRetryDoesNotReimportOrRewriteProtectedData()
    {
        _store.Initialized = false;
        _store.SourceDeleted = false;
        _store.SetProjects(ProtectedWorkspaceStore.Project("Migrated"));
        await _vm.ReloadWorkspaces();
        Assert.IsTrue(_vm.IsSourceCleanupPending);
        Assert.AreEqual("Migrated", _vm.Workspaces.Single().Name);
        Assert.AreEqual(1, _store.Writes);
        _store.SourceDeleted = true;
        await _vm.RetrySourceCleanupCommand.ExecuteAsync(null);
        Assert.IsFalse(_vm.IsSourceCleanupPending);
        Assert.IsTrue(_store.CleanupAcknowledged);
        Assert.AreEqual(1, _store.Writes);
    }

    private sealed class NoShortcuts : IWorkspaceShortcutService
    {
        public bool Exists(Project project) => false;

        public void Apply(Project project, string previousName = null)
        {
        }

        public void Remove(Project project)
        {
        }
    }
}
