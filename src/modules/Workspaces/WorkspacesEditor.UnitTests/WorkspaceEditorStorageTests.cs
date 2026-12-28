// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WorkspacesEditor.Messages;
using WorkspacesEditor.Models;
using WorkspacesEditor.Services;
using WorkspacesEditor.Utils;
using WorkspacesEditor.ViewModels;

namespace WorkspacesEditor.UnitTests;

[TestClass]
public sealed class WorkspaceEditorStorageTests
{
    private DirectoryInfo _folder;
    private string _path;
    private WorkspacesEditorIO _io;

    [TestInitialize]
    public void Initialize()
    {
        _folder = Directory.CreateTempSubdirectory("PowerToys-EditorStore-");
        _path = Path.Combine(_folder.FullName, "workspaces.json");
        _io = new WorkspacesEditorIO(Path.Combine(_folder.FullName, "temp-workspaces.json"), (_, _) => Task.FromResult(false));
    }

    [TestCleanup]
    public void Cleanup()
    {
        StrongReferenceMessenger.Default.UnregisterAll(this);
        _folder.Delete(recursive: true);
    }

    [TestMethod]
    [DataRow(false, WindowPositionKind.Custom)]
    [DataRow(true, WindowPositionKind.Custom)]
    [DataRow(false, WindowPositionKind.Maximized)]
    [DataRow(true, WindowPositionKind.Maximized)]
    [DataRow(false, WindowPositionKind.Minimized)]
    [DataRow(true, WindowPositionKind.Minimized)]
    public void SaveOrBackThenReopenUsesOnlyCommittedDraftProperties(bool save, WindowPositionKind state)
    {
        var first = TestHelpers.CreateProject("Original", 123, 456, "Editor", "Other app", "Removed app");
        var peer = TestHelpers.CreateProject("Untouched", 789, 0, "Peer app");
        _io.SerializeWorkspaces([first, peer]);
        byte[] before = File.ReadAllBytes(_path);
        JsonNode peerBefore = JsonNode.Parse(before)["workspaces"][1].DeepClone();
        using (var vm = CreateViewModel())
        {
            Project draft = null;
            StrongReferenceMessenger.Default.Register<NavigateToEditorMessage>(this, (_, message) => draft = message.Project);
            vm.ReloadWorkspacesCommand.Execute(null);
            vm.EditProject(vm.Workspaces.Single(project => project.Id == first.Id));
            Assert.IsNotNull(draft);
            draft.Name = "Renamed";
            draft.MoveExistingWindows = true;
            var app = draft.Applications[0];
            app.CommandLineArguments = "--file \"owned fixture.txt\"";
            app.IsElevated = true;
            app.UpdatePositionX("177");
            app.UpdatePositionY("-83");
            app.UpdatePositionWidth("810");
            app.UpdatePositionHeight("510");
            app.PositionComboboxIndex = (int)state;
            draft.Applications[1].PositionComboboxIndex = state switch
            {
                WindowPositionKind.Maximized => (int)WindowPositionKind.Minimized,
                WindowPositionKind.Minimized => (int)WindowPositionKind.Maximized,
                _ => (int)WindowPositionKind.Custom,
            };
            draft.Applications[2].IsIncluded = false;
            Assert.IsTrue(vm.CanSaveDraft);

            if (save)
            {
                vm.SaveOrAddProject(draft);
            }
            else
            {
                vm.SwitchToMainView();
                CollectionAssert.AreEqual(before, File.ReadAllBytes(_path), "Back must not write unsaved properties.");
            }

            Assert.IsFalse(vm.CanSaveDraft, "Both actions must end the editing session.");
            Assert.IsFalse(vm.SaveFailed);
            Assert.IsFalse(vm.WorkspaceSaveConflict);
            StrongReferenceMessenger.Default.UnregisterAll(this);
        }

        using var reopened = CreateViewModel();
        reopened.ReloadWorkspacesCommand.Execute(null);
        var project = reopened.Workspaces.Single(project => project.Id == first.Id);
        Assert.AreEqual(save ? "Renamed" : "Original", project.Name);
        Assert.AreEqual(123L, project.CreationTime);
        Assert.AreEqual(456L, project.LastLaunchedTime);
        Assert.AreEqual(save, project.MoveExistingWindows);
        Assert.HasCount(save ? 2 : 3, project.Applications);
        var persisted = project.Applications[0];
        Assert.AreEqual(save ? "--file \"owned fixture.txt\"" : string.Empty, persisted.CommandLineArguments);
        Assert.AreEqual(save, persisted.IsElevated);
        Assert.AreEqual(save ? 177 : 0, persisted.Position.X);
        Assert.AreEqual(save ? -83 : 0, persisted.Position.Y);
        Assert.AreEqual(save ? 810 : 640, persisted.Position.Width);
        Assert.AreEqual(save ? 510 : 480, persisted.Position.Height);
        Assert.AreEqual(save ? (int)state : (int)WindowPositionKind.Custom, persisted.PositionComboboxIndex);
        Assert.AreEqual(save && state == WindowPositionKind.Minimized, persisted.Minimized);
        Assert.AreEqual(save && state == WindowPositionKind.Maximized, persisted.Maximized);
        Assert.AreEqual(!save || state == WindowPositionKind.Custom, persisted.EditPositionEnabled);
        Assert.IsTrue(project.CanBeSaved);
        Assert.AreSame(project, persisted.Parent);
        Assert.AreEqual(save && state == WindowPositionKind.Maximized, project.Applications[1].Minimized);
        Assert.AreEqual(save && state == WindowPositionKind.Minimized, project.Applications[1].Maximized);
        Assert.AreEqual(640, project.Applications[1].Position.Width);
        Assert.AreEqual(480, project.Applications[1].Position.Height);
        Assert.IsTrue(JsonNode.DeepEquals(peerBefore, JsonNode.Parse(File.ReadAllBytes(_path))["workspaces"][1]));
    }

    [TestMethod]
    [DataRow(0, "Recent|Created|Alphabetical")]
    [DataRow(1, "Created|Alphabetical|Recent")]
    [DataRow(2, "Alphabetical|Created|Recent")]
    public void SortSelectionRoundTripsThroughSettingsAndANewViewModel(int index, string expectedNames)
    {
        _io.SerializeWorkspaces(
        [
            TestHelpers.CreateProject("Created", 30, 20, "App"),
            TestHelpers.CreateProject("Recent", 10, 30, "App"),
            TestHelpers.CreateProject("Alphabetical", 20, 10, "App"),
        ]);
        string settingsPath = Path.Combine(_folder.FullName, "settings.json");
        var settings = new WorkspacesSettings();
        settings.Properties.SortBy = (WorkspacesProperties.SortByProperty)((index + 1) % 3);
        using (var vm = new MainViewModel(_io, settings, value => File.WriteAllText(settingsPath, value.ToJsonString()), new NoShortcuts(), null, _ => { }, _ => { }))
        {
            vm.ReloadWorkspacesCommand.Execute(null);
            vm.OrderByIndex = index;
            Assert.AreEqual(expectedNames, string.Join("|", vm.WorkspacesView.Select(project => project.Name)));
        }

        Assert.AreEqual(index, JsonNode.Parse(File.ReadAllText(settingsPath))["properties"]["sortby"].GetValue<int>());
        var reloaded = JsonSerializer.Deserialize<WorkspacesSettings>(File.ReadAllText(settingsPath));
        using var reopened = new MainViewModel(_io, reloaded, _ => { }, new NoShortcuts(), null, _ => { }, _ => { });
        reopened.ReloadWorkspacesCommand.Execute(null);
        Assert.AreEqual(index, reopened.OrderByIndex);
        Assert.AreEqual(expectedNames, string.Join("|", reopened.WorkspacesView.Select(project => project.Name)));
    }

    [TestMethod]
    public void SavingThroughTheEditorDoesNotUndoNativeMetadataUpdates()
    {
        var first = TestHelpers.CreateProject("First", 1, 0, "One");
        var second = TestHelpers.CreateProject("Second", 2, 0, "Two");
        _io.SerializeWorkspaces([first, second]);
        using var vm = new MainViewModel(_io, new WorkspacesSettings(), _ => { }, new NoShortcuts(), null, _ => { }, _ => { });
        Project draft = null;
        StrongReferenceMessenger.Default.Register<NavigateToEditorMessage>(this, (_, message) => draft = message.Project);
        Assert.IsTrue(_io.ParseWorkspaces(vm).Result);
        vm.OrderByIndex = 0;
        vm.EditProject(vm.Workspaces.Single(project => project.Id == second.Id));
        Assert.IsNotNull(draft);

        var native = JsonNode.Parse(File.ReadAllText(_path));
        var other = native["workspaces"][0];
        other["last-launched-time"] = 100;
        other["applications"][0]["application-path"] = "new-install.exe";
        other["applications"][0]["package-full-name"] = "native-package";
        other["applications"][0]["id"] = Guid.NewGuid().ToString("B");
        native["workspaces"][1]["last-launched-time"] = 300;
        native["workspaces"][1]["applications"][0]["application-path"] = "second-install.exe";
        File.WriteAllText(_path, native.ToJsonString());

        draft.Name = "Edited";
        vm.SaveOrAddProject(draft);

        Assert.IsFalse(vm.SaveFailed);
        var saved = JsonNode.Parse(File.ReadAllText(_path))["workspaces"].AsArray();
        Assert.IsTrue(JsonNode.DeepEquals(other, saved[0]));
        Assert.AreEqual("Edited", saved[1]["name"].GetValue<string>());
        Assert.AreEqual("second-install.exe", vm.Workspaces.Single(project => project.Id == second.Id).Applications[0].AppPath);
        Assert.AreEqual(300L, vm.WorkspacesView[0].LastLaunchedTime);
        Assert.AreEqual(second.Id, vm.WorkspacesView[0].Id);
        Assert.AreEqual(300L, saved[1]["last-launched-time"].GetValue<long>());
    }

    [TestMethod]
    public void AnAppSavedAsElevatedCanBeSwitchedToNormalLaunchAndBackAgain()
    {
        var workspace = TestHelpers.CreateProject("Work", 1, 0, "Tool");
        workspace.Applications[0].IsElevated = true;
        _io.SerializeWorkspaces([workspace]);
        using var vm = new MainViewModel(_io, new WorkspacesSettings(), _ => { }, new NoShortcuts(), null, _ => { }, _ => { });
        Project draft = null;
        StrongReferenceMessenger.Default.Register<NavigateToEditorMessage>(this, (_, message) => draft = message.Project);
        Assert.IsTrue(_io.ParseWorkspaces(vm).Result);
        vm.EditProject(vm.Workspaces.Single());
        Assert.IsTrue(draft.Applications[0].CanLaunchElevated);

        draft.Applications[0].IsElevated = false;
        vm.SaveOrAddProject(draft);

        Assert.IsFalse(vm.SaveFailed);
        var saved = JsonNode.Parse(File.ReadAllText(_path))["workspaces"][0]["applications"][0];
        Assert.IsFalse(saved["is-elevated"].GetValue<bool>());
        Assert.IsTrue(saved["can-launch-elevated"].GetValue<bool>());
    }

    [TestMethod]
    public void FailedInitialAndSubsequentLoadsCanBeRetriedWithoutAnEmptyWorkspaceMessage()
    {
        using var vm = CreateViewModel();
        File.WriteAllText(_path, "{");
        vm.ReloadWorkspacesCommand.Execute(null);
        Assert.IsTrue(vm.WorkspaceReadFailed);
        Assert.IsFalse(vm.IsWorkspacesViewEmpty);
        Assert.IsFalse(vm.SaveFailed);

        File.Delete(_path);
        vm.ReloadWorkspacesCommand.Execute(null);
        Assert.IsFalse(vm.WorkspaceReadFailed);
        Assert.IsTrue(vm.IsWorkspacesViewEmpty);
        var first = TestHelpers.CreateProject("First", 0, 0, "App");
        _io.SerializeWorkspaces([first]);
        vm.ReloadWorkspacesCommand.Execute(null);
        var canonical = vm.Workspaces.Single();

        var damaged = JsonNode.Parse(File.ReadAllText(_path));
        damaged["workspaces"].AsArray().Add(new JsonObject { ["id"] = Guid.NewGuid().ToString("B") });
        File.WriteAllText(_path, damaged.ToJsonString());
        vm.ReloadWorkspacesCommand.Execute(null);
        Assert.IsTrue(vm.WorkspaceReadFailed);
        Assert.AreSame(canonical, vm.WorkspacesView.Single());
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void ReadRetryPreservesDraftAndExplicitDiscardReopensTheLatestVersion(bool deleting, bool lockDuringDiscard)
    {
        var first = TestHelpers.CreateProject("First", 0, 0, "App");
        _io.SerializeWorkspaces([first]);
        using var vm = CreateViewModel();
        Project draft = null;
        StrongReferenceMessenger.Default.Register<NavigateToEditorMessage>(this, (_, message) => draft = message.Project);
        vm.ReloadWorkspacesCommand.Execute(null);
        vm.EditProject(vm.Workspaces.Single());
        var originalDraft = draft;
        draft.Name = "Local draft";
        var external = JsonNode.Parse(File.ReadAllText(_path));
        external["workspaces"][0]["name"] = "External change";
        File.WriteAllText(_path, external.ToJsonString());
        byte[] externalBytes = File.ReadAllBytes(_path);
        if (deleting)
        {
            vm.DeleteProjectById(draft.Id);
        }
        else
        {
            vm.SaveOrAddProject(draft);
        }

        Assert.IsTrue(vm.WorkspaceSaveConflict);
        Assert.IsFalse(vm.CanSaveDraft);
        Assert.IsFalse(vm.CanDeleteDraft);
        Assert.IsFalse(vm.SaveFailed);
        Assert.AreSame(originalDraft, draft);
        CollectionAssert.AreEqual(externalBytes, File.ReadAllBytes(_path));
        if (!lockDuringDiscard)
        {
            File.WriteAllText(_path, "{");
        }

        using (var locked = lockDuringDiscard ? File.Open(_path, FileMode.Open, FileAccess.Read, FileShare.None) : null)
        {
            vm.DiscardAndReloadWorkspaceCommand.Execute(null);
        }

        Assert.IsTrue(vm.WorkspaceReadFailed);
        Assert.IsTrue(vm.WorkspaceSaveConflict);
        Assert.AreSame(originalDraft, draft);
        Assert.AreEqual("Local draft", draft.Name);
        Assert.AreEqual("First", vm.Workspaces.Single().Name);
        Assert.IsFalse(vm.CanSaveDraft);
        Assert.IsFalse(vm.CanDeleteDraft);
        if (lockDuringDiscard)
        {
            CollectionAssert.AreEqual(externalBytes, File.ReadAllBytes(_path));
        }
        else
        {
            Assert.AreEqual("{", File.ReadAllText(_path));
        }

        File.WriteAllText(_path, external.ToJsonString());
        vm.ReloadWorkspacesCommand.Execute(null);
        Assert.IsFalse(vm.WorkspaceReadFailed);
        Assert.IsTrue(vm.WorkspaceSaveConflict);
        Assert.AreSame(originalDraft, draft);
        Assert.AreEqual("First", vm.Workspaces.Single().Name);
        Assert.IsFalse(vm.CanSaveDraft);
        Assert.IsFalse(vm.CanDeleteDraft);
        CollectionAssert.AreEqual(externalBytes, File.ReadAllBytes(_path));
        vm.DiscardAndReloadWorkspaceCommand.Execute(null);
        Assert.IsFalse(vm.WorkspaceSaveConflict);
        Assert.AreNotSame(originalDraft, draft);
        Assert.AreEqual("External change", draft.Name);
        Assert.IsTrue(vm.CanSaveDraft);
        Assert.IsTrue(vm.CanDeleteDraft);
        CollectionAssert.AreEqual(externalBytes, File.ReadAllBytes(_path));
        draft.Name = "Saved after reload";
        vm.SaveOrAddProject(draft);
        Assert.IsFalse(vm.SaveFailed);
        Assert.IsFalse(vm.WorkspaceSaveConflict);
        Assert.AreEqual("Saved after reload", JsonNode.Parse(File.ReadAllText(_path))["workspaces"][0]["name"].GetValue<string>());
    }

    [TestMethod]
    public void DiscardAfterExternalDeletionReturnsToTheUpdatedOverview()
    {
        var first = TestHelpers.CreateProject("First", 0, 0, "App");
        _io.SerializeWorkspaces([first]);
        using var vm = CreateViewModel();
        Project draft = null;
        int goBack = 0;
        StrongReferenceMessenger.Default.Register<NavigateToEditorMessage>(this, (_, message) => draft = message.Project);
        StrongReferenceMessenger.Default.Register<GoBackMessage>(this, (_, _) => goBack++);
        vm.ReloadWorkspacesCommand.Execute(null);
        vm.EditProject(vm.Workspaces.Single());
        draft.Name = "My changes";
        File.Delete(_path);
        vm.SaveOrAddProject(draft);
        Assert.IsTrue(vm.WorkspaceSaveConflict);
        Assert.AreEqual(0, goBack);
        vm.DiscardAndReloadWorkspaceCommand.Execute(null);
        Assert.IsFalse(vm.WorkspaceSaveConflict);
        Assert.IsFalse(vm.WorkspaceReadFailed);
        Assert.IsEmpty(vm.Workspaces);
        Assert.AreEqual(1, goBack);
        Assert.IsFalse(File.Exists(_path));
    }

    [TestMethod]
    public void ReopeningAfterDiscardAndFailedRefreshUsesANewBaseline()
    {
        _io.SerializeWorkspaces([TestHelpers.CreateProject("Original", 0, 0, "App")]);
        using var vm = CreateViewModel();
        Project draft = null;
        StrongReferenceMessenger.Default.Register<NavigateToEditorMessage>(this, (_, message) => draft = message.Project);
        vm.ReloadWorkspacesCommand.Execute(null);
        var oldCard = vm.Workspaces.Single();
        vm.EditProject(oldCard);
        var latest = JsonNode.Parse(File.ReadAllText(_path));
        latest["workspaces"][0]["name"] = "Current";
        File.WriteAllText(_path, latest.ToJsonString());
        draft.Name = "Unsaved";
        vm.SaveProject(draft);
        Assert.IsTrue(vm.WorkspaceSaveConflict);
        File.WriteAllText(_path, "{");
        vm.SwitchToMainView();
        Assert.IsTrue(vm.WorkspaceReadFailed);
        Assert.AreSame(oldCard, vm.Workspaces.Single());

        File.WriteAllText(_path, latest.ToJsonString());
        vm.EditProject(oldCard);
        Assert.AreEqual("Current", draft.Name);
        Assert.IsFalse(vm.WorkspaceReadFailed);
        draft.Name = "Changed";
        vm.SaveProject(draft);
        Assert.IsFalse(vm.WorkspaceSaveConflict);
        Assert.AreEqual("Changed", vm.Workspaces.Single().Name);
    }

    [TestMethod]
    public void DiscardAfterAnAddCollisionLoadsTheExistingWorkspace()
    {
        using var vm = CreateViewModel();
        Project draft = null;
        StrongReferenceMessenger.Default.Register<NavigateToEditorMessage>(this, (_, message) => draft = message.Project);
        var newProject = TestHelpers.CreateProject("New", 0, 0, "App");
        vm.EditProject(newProject, true);
        draft.Name = "Local";
        _io.SerializeWorkspaces([new Project(newProject) { Name = "Other workspace" }]);
        vm.SaveOrAddProject(draft);
        Assert.IsTrue(vm.WorkspaceSaveConflict);
        Assert.AreEqual("Local", draft.Name);
        Assert.IsEmpty(vm.Workspaces);
        vm.DiscardAndReloadWorkspaceCommand.Execute(null);
        Assert.AreEqual("Other workspace", vm.Workspaces.Single().Name);
        Assert.AreEqual("Other workspace", draft.Name);
        Assert.IsFalse(vm.WorkspaceSaveConflict);
    }

    [TestMethod]
    public void ShortcutCleanupGetsIdsOnlyFromAnUnambiguousSavedList()
    {
        Assert.IsEmpty(_io.GetStoredWorkspaceIds());
        var id = Guid.NewGuid();
        var rows = new JsonArray(new JsonObject { ["id"] = id.ToString("D"), ["future-format"] = true });
        var document = new JsonObject { ["workspaces"] = rows };
        File.WriteAllText(_path, document.ToJsonString());
        CollectionAssert.AreEqual(new[] { id.ToString("B") }, _io.GetStoredWorkspaceIds().ToArray());

        rows.Add(new JsonObject { ["id"] = id.ToString("B") });
        File.WriteAllText(_path, document.ToJsonString());
        Assert.IsNull(_io.GetStoredWorkspaceIds());
        rows[1] = new JsonObject { ["name"] = "Missing ID" };
        File.WriteAllText(_path, document.ToJsonString());
        Assert.IsNull(_io.GetStoredWorkspaceIds());
    }

    [TestMethod]
    public void DeleteProjectRemovesOnlyTheSelectedWorkspaceAndPreservesPeers()
    {
        var first = TestHelpers.CreateProject("First", 10, 0, "One");
        var middle = TestHelpers.CreateProject("Middle", 20, 0, "Two");
        var last = TestHelpers.CreateProject("Last", 30, 0, "Three");
        _io.SerializeWorkspaces([first, middle, last]);
        var before = JsonNode.Parse(File.ReadAllBytes(_path))["workspaces"].AsArray();
        var firstBefore = before[0].DeepClone();
        var lastBefore = before[2].DeepClone();

        using var vm = CreateViewModel();
        vm.ReloadWorkspacesCommand.Execute(null);
        vm.EditProject(vm.Workspaces.Single(project => project.Id == middle.Id));
        vm.DeleteProjectById(middle.Id);

        Assert.IsFalse(vm.SaveFailed);
        Assert.IsFalse(vm.WorkspaceSaveConflict);
        CollectionAssert.AreEquivalent(new[] { first.Id, last.Id }, vm.Workspaces.Select(project => project.Id).ToArray());
        var after = JsonNode.Parse(File.ReadAllBytes(_path))["workspaces"].AsArray();
        Assert.AreEqual(2, after.Count);
        Assert.IsTrue(JsonNode.DeepEquals(firstBefore, after[0]));
        Assert.IsTrue(JsonNode.DeepEquals(lastBefore, after[1]));
    }

    [TestMethod]
    public void StartupReadFailureOnLockedFileCanBeRetriedWithoutChangingBytes()
    {
        var saved = TestHelpers.CreateProject("Locked", 10, 0, "App");
        _io.SerializeWorkspaces([saved]);
        byte[] original = File.ReadAllBytes(_path);

        using var vm = CreateViewModel();
        using (var locked = File.Open(_path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            vm.ReloadWorkspacesCommand.Execute(null);
            Assert.IsTrue(vm.WorkspaceReadFailed);
            Assert.IsFalse(vm.IsWorkspacesViewEmpty);
            Assert.IsEmpty(vm.Workspaces);
        }

        vm.ReloadWorkspacesCommand.Execute(null);
        Assert.IsFalse(vm.WorkspaceReadFailed);
        Assert.AreEqual(saved.Id, vm.Workspaces.Single().Id);
        CollectionAssert.AreEqual(original, File.ReadAllBytes(_path));
    }

    [TestMethod]
    public void DraftValidityTracksEmptyNameAndMissingMonitorForSaveAndLaunchAndEdit()
    {
        var project = TestHelpers.CreateProject("Valid", 10, 0, "App");
        _io.SerializeWorkspaces([project]);
        byte[] original = File.ReadAllBytes(_path);

        using var vm = CreateViewModel();
        Project draft = null;
        StrongReferenceMessenger.Default.Register<NavigateToEditorMessage>(this, (_, message) => draft = message.Project);
        vm.ReloadWorkspacesCommand.Execute(null);
        vm.EditProject(vm.Workspaces.Single());
        Assert.IsNotNull(draft);
        Assert.IsTrue(vm.CanSaveDraft);
        Assert.IsTrue(vm.CanLaunchAndEdit);

        draft.Name = string.Empty;
        Assert.IsFalse(vm.CanSaveDraft);
        Assert.IsFalse(vm.CanLaunchAndEdit);

        draft.Name = "Valid";
        Assert.IsTrue(vm.CanSaveDraft);
        Assert.IsTrue(vm.CanLaunchAndEdit);

        draft.Applications[0].MonitorNumber = int.MaxValue;
        Assert.IsTrue(draft.HasUnresolvedMonitors);
        Assert.IsFalse(vm.CanSaveDraft);
        Assert.IsFalse(vm.CanLaunchAndEdit);
        CollectionAssert.AreEqual(original, File.ReadAllBytes(_path));
    }

    private MainViewModel CreateViewModel() => new(_io, new WorkspacesSettings(), _ => { }, new NoShortcuts(), null, _ => { }, _ => { });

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
