// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.ObjectModel;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WorkspacesEditor.Models;
using WorkspacesEditor.ViewModels;

namespace WorkspacesEditor.UnitTests
{
    /// <summary>
    /// Tests for MainViewModel search and filter logic.
    /// The search filters workspaces by name and app name (case-insensitive, partial match).
    /// This behavior must be preserved after the WinUI migration.
    /// </summary>
    [TestClass]
    public class EditorViewModelSearchAndFilterTests
    {
        [TestMethod]
        [TestCategory("ViewModel.Search")]
        public void SearchTerm_Empty_ReturnsAllWorkspaces()
        {
            using var vm = TestHelpers.CreateViewModel();
            vm.Workspaces = new ObservableCollection<Project>
            {
                TestHelpers.CreateProject("DevSetup", 0, 0, "VS Code", "Terminal"),
                TestHelpers.CreateProject("Browsing", 0, 0, "Edge", "Notepad"),
            };

            vm.SearchTerm = string.Empty;
            Assert.AreEqual(2, vm.WorkspacesView.Count);
        }

        [TestMethod]
        [TestCategory("ViewModel.Search")]
        public void SearchTerm_Null_ReturnsAllWorkspaces()
        {
            using var vm = TestHelpers.CreateViewModel();
            vm.Workspaces = new ObservableCollection<Project>
            {
                TestHelpers.CreateProject("DevSetup", 0, 0, "VS Code"),
                TestHelpers.CreateProject("Browsing", 0, 0, "Edge"),
            };

            vm.SearchTerm = null;
            vm.RefreshWorkspacesView();
            Assert.AreEqual(2, vm.WorkspacesView.Count);
        }

        [TestMethod]
        [TestCategory("ViewModel.Search")]
        public void SearchTerm_MatchesWorkspaceName_ReturnsMatching()
        {
            using var vm = TestHelpers.CreateViewModel();
            vm.Workspaces = new ObservableCollection<Project>
            {
                TestHelpers.CreateProject("DevSetup", 0, 0, "VS Code"),
                TestHelpers.CreateProject("Browsing", 0, 0, "Edge"),
                TestHelpers.CreateProject("DesignWork", 0, 0, "Figma"),
            };

            vm.SearchTerm = "Dev";
            var results = vm.WorkspacesView.ToList();

            Assert.AreEqual(1, results.Count);
            Assert.AreEqual("DevSetup", results[0].Name);
        }

        [TestMethod]
        [TestCategory("ViewModel.Search")]
        public void SearchTerm_MatchesAppName_ReturnsWorkspaceContainingApp()
        {
            using var vm = TestHelpers.CreateViewModel();
            vm.Workspaces = new ObservableCollection<Project>
            {
                TestHelpers.CreateProject("DevSetup", 0, 0, "VS Code", "Terminal"),
                TestHelpers.CreateProject("Browsing", 0, 0, "Edge", "Notepad"),
            };

            vm.SearchTerm = "Terminal";
            var results = vm.WorkspacesView.ToList();

            Assert.AreEqual(1, results.Count);
            Assert.AreEqual("DevSetup", results[0].Name);
        }

        [TestMethod]
        [TestCategory("ViewModel.Search")]
        public void SearchTerm_CaseInsensitive_MatchesRegardlessOfCase()
        {
            using var vm = TestHelpers.CreateViewModel();
            vm.Workspaces = new ObservableCollection<Project>
            {
                TestHelpers.CreateProject("DevSetup", 0, 0, "VS Code"),
                TestHelpers.CreateProject("Browsing", 0, 0, "Edge"),
            };

            vm.SearchTerm = "devsetup";
            Assert.AreEqual(1, vm.WorkspacesView.Count);
        }

        [TestMethod]
        [TestCategory("ViewModel.Search")]
        public void SearchTerm_NoMatch_ReturnsEmpty()
        {
            using var vm = TestHelpers.CreateViewModel();
            vm.Workspaces = new ObservableCollection<Project>
            {
                TestHelpers.CreateProject("DevSetup", 0, 0, "VS Code"),
                TestHelpers.CreateProject("Browsing", 0, 0, "Edge"),
            };

            vm.SearchTerm = "NonExistent";
            Assert.AreEqual(0, vm.WorkspacesView.Count);
        }

        [TestMethod]
        [TestCategory("ViewModel.Search")]
        public void SearchTerm_PartialMatch_MatchesSubstring()
        {
            using var vm = TestHelpers.CreateViewModel();
            vm.Workspaces = new ObservableCollection<Project>
            {
                TestHelpers.CreateProject("MyDevelopmentSetup", 0, 0, "VS Code"),
                TestHelpers.CreateProject("Browsing", 0, 0, "Edge"),
            };

            vm.SearchTerm = "Develop";
            Assert.AreEqual(1, vm.WorkspacesView.Count);
        }

        [TestMethod]
        [TestCategory("ViewModel.Search")]
        public void SearchTerm_MatchesMultiple_ReturnsAll()
        {
            using var vm = TestHelpers.CreateViewModel();
            vm.Workspaces = new ObservableCollection<Project>
            {
                TestHelpers.CreateProject("DevSetup1", 0, 0, "VS Code"),
                TestHelpers.CreateProject("DevSetup2", 0, 0, "Terminal"),
                TestHelpers.CreateProject("Browsing", 0, 0, "Edge"),
            };

            vm.SearchTerm = "Dev";
            Assert.AreEqual(2, vm.WorkspacesView.Count);
        }

        [TestMethod]
        [TestCategory("ViewModel.Search")]
        public void SearchTerm_Changed_RaisesPropertyChangedForWorkspacesView()
        {
            using var vm = TestHelpers.CreateViewModel();
            vm.Workspaces = new ObservableCollection<Project>
            {
                TestHelpers.CreateProject("Test", 0, 0, "App"),
            };

            var changedProps = new System.Collections.Generic.List<string>();
            vm.PropertyChanged += (s, e) => changedProps.Add(e.PropertyName);

            vm.SearchTerm = "Test";
            Assert.IsTrue(changedProps.Contains("WorkspacesView"), $"Expected WorkspacesView in [{string.Join(", ", changedProps)}]");
        }

        [TestMethod]
        [TestCategory("ViewModel.Search")]
        public void SearchTerm_EmptyCollection_ReturnsEmptyAndSetsFlag()
        {
            using var vm = TestHelpers.CreateViewModel();
            vm.Workspaces = new ObservableCollection<Project>();

            vm.SearchTerm = "anything";
            Assert.AreEqual(0, vm.WorkspacesView.Count);
            Assert.IsTrue(vm.IsWorkspacesViewEmpty);
        }

        [TestMethod]
        [TestCategory("ViewModel.Search")]
        public void SearchTerm_MatchesAppNameCaseInsensitive_ReturnsWorkspace()
        {
            using var vm = TestHelpers.CreateViewModel();
            vm.Workspaces = new ObservableCollection<Project>
            {
                TestHelpers.CreateProject("MySetup", 0, 0, "Visual Studio Code"),
            };

            vm.SearchTerm = "visual studio";
            Assert.AreEqual(1, vm.WorkspacesView.Count);
        }

        [TestMethod]
        [TestCategory("ViewModel.Search")]
        public void SearchWorkspaces_NullAppNameOrNullApplications_DoesNotThrowAndMatchesByOtherFields()
        {
            using var vm = TestHelpers.CreateViewModel();
            var nullAppNameProject = TestHelpers.CreateProject("DevSetup", 0, 0, "VS Code");
            nullAppNameProject.Applications[0].AppName = null;

            var nullAppsProject = TestHelpers.CreateProject("NullApps", 0, 0);
            nullAppsProject.Applications = null;

            var appMatchProject = TestHelpers.CreateProject("Browsing", 0, 0, "Code Editor");

            vm.Workspaces = new ObservableCollection<Project>
            {
                nullAppNameProject,
                nullAppsProject,
                appMatchProject,
            };

            var devMatches = vm.SearchWorkspaces("Dev").ToList();
            Assert.AreEqual(1, devMatches.Count);
            Assert.AreEqual("DevSetup", devMatches[0].Name);

            var codeMatches = vm.SearchWorkspaces("Code").ToList();
            Assert.AreEqual(1, codeMatches.Count);
            Assert.AreEqual("Browsing", codeMatches[0].Name);
        }

        [TestMethod]
        [TestCategory("ViewModel.Search")]
        [DataRow("aTlAs", "Atlas Fixture")]
        [DataRow("eDiToR fIxTuRe", "Atlas Fixture|Zebra Workspace")]
        [DataRow("no-such-workspace", "")]
        public void SearchWorkspaces_SuggestionsMatchOnceInNameOrderWithoutChangingCards(string query, string expectedNames)
        {
            using var vm = TestHelpers.CreateViewModel();
            vm.Workspaces = new ObservableCollection<Project>
            {
                TestHelpers.CreateProject("Zebra Workspace", 0, 30, "Editor Fixture"),
                TestHelpers.CreateProject("Atlas Fixture", 0, 20, "Editor Fixture", "Editor Fixture"),
                TestHelpers.CreateProject("Browsing", 0, 10, "Browser"),
            };
            vm.RefreshWorkspacesView();
            var cards = vm.WorkspacesView.ToArray();
            var stored = vm.Workspaces.ToArray();

            var suggestions = vm.SearchWorkspaces(query).ToArray();

            Assert.AreEqual(expectedNames, string.Join("|", suggestions.Select(project => project.Name)));
            Assert.AreEqual(suggestions.Length, suggestions.Select(project => project.Id).Distinct().Count());
            CollectionAssert.AreEqual(cards, vm.WorkspacesView.ToArray(), "Suggestions must not filter or reorder the cards.");
            CollectionAssert.AreEqual(stored, vm.Workspaces.ToArray(), "Searching must not mutate the workspace collection.");
        }

        [TestMethod]
        [TestCategory("ViewModel.Search")]
        public void SearchWorkspaces_EmptyOrWhitespaceQuery_ReturnsEmpty()
        {
            using var vm = TestHelpers.CreateViewModel();
            vm.Workspaces = new ObservableCollection<Project>
            {
                TestHelpers.CreateProject("DevSetup", 0, 0, "VS Code"),
            };

            Assert.AreEqual(0, vm.SearchWorkspaces(null).Count());
            Assert.AreEqual(0, vm.SearchWorkspaces(string.Empty).Count());
            Assert.AreEqual(0, vm.SearchWorkspaces("   ").Count());
        }

        [TestMethod]
        [TestCategory("ViewModel.Search")]
        public void SearchTerm_NoMatchWithExistingWorkspaces_SetsNoWorkspacesMatchDistinctFromEmptyCollection()
        {
            using var emptyVm = TestHelpers.CreateViewModel();
            emptyVm.Workspaces = new ObservableCollection<Project>();
            emptyVm.RefreshWorkspacesView();
            string emptyListMessage = emptyVm.EmptyWorkspacesViewMessage;
            Assert.IsTrue(emptyVm.IsWorkspacesViewEmpty);

            using var filteredVm = TestHelpers.CreateViewModel();
            filteredVm.Workspaces = new ObservableCollection<Project>
            {
                TestHelpers.CreateProject("DevSetup", 0, 0, "VS Code"),
            };
            filteredVm.SearchTerm = "zzz-no-match";
            Assert.IsTrue(filteredVm.IsWorkspacesViewEmpty);
            Assert.AreEqual(0, filteredVm.WorkspacesView.Count);
            Assert.IsFalse(string.IsNullOrWhiteSpace(filteredVm.EmptyWorkspacesViewMessage));
            Assert.AreNotEqual(emptyListMessage, filteredVm.EmptyWorkspacesViewMessage);
        }

        [TestMethod]
        [TestCategory("ViewModel.Search")]
        public void SearchTerm_NoMatch_UpdatesEmptyMessageBeforeRaisingIsWorkspacesViewEmptyChanged()
        {
            using var vm = TestHelpers.CreateViewModel();
            vm.Workspaces = new ObservableCollection<Project>
            {
                TestHelpers.CreateProject("DevSetup", 0, 0, "VS Code"),
            };
            vm.RefreshWorkspacesView();

            string messageWhenEmptyFlagChanged = null;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.IsWorkspacesViewEmpty) && vm.IsWorkspacesViewEmpty)
                {
                    messageWhenEmptyFlagChanged = vm.EmptyWorkspacesViewMessage;
                }
            };

            vm.SearchTerm = "zzz-no-match";

            Assert.IsFalse(string.IsNullOrWhiteSpace(messageWhenEmptyFlagChanged));
            Assert.AreEqual(vm.EmptyWorkspacesViewMessage, messageWhenEmptyFlagChanged);
        }

        [TestMethod]
        [TestCategory("ViewModel.Search")]
        public void SwitchToMainView_ClearsActiveSearchTermAndRestoresAllWorkspaces()
        {
            using var vm = TestHelpers.CreateViewModel();
            var dev = TestHelpers.CreateProject("DevSetup", 0, 0, "VS Code");
            var browsing = TestHelpers.CreateProject("Browsing", 0, 0, "Edge");
            vm.Workspaces = new ObservableCollection<Project> { dev, browsing };

            vm.SearchTerm = "Dev";
            Assert.AreEqual(1, vm.WorkspacesView.Count);

            vm.EditProject(dev);
            vm.SwitchToMainView();

            Assert.AreEqual(string.Empty, vm.SearchTerm);
            Assert.AreEqual(2, vm.WorkspacesView.Count);
        }
    }
}
