// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

using HostsUILib.Helpers;
using HostsUILib.Models;
using HostsUILib.Settings;
using HostsUILib.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace Hosts.Tests
{
    [TestClass]
    public class MainViewModelHostTest
    {
        [TestMethod]
        public void DisabledByPolicy_DoesNotReadHostsFile()
        {
            var hostsService = new Mock<IHostsService>();
            var viewModel = CreateViewModel(hostsService, new FakeElevationHelper(isElevated: true), isDisabledByPolicy: true);

            viewModel.ReadHosts();

            Assert.IsTrue(viewModel.IsDisabledByPolicy);
            Assert.IsFalse(viewModel.ShowElevationPrompt);
            hostsService.Verify(s => s.ReadAsync(), Times.Never);
        }

        [TestMethod]
        public void OptionalHostMembers_CanBeOmitted()
        {
            var viewModel = CreateViewModel(new Mock<IHostsService>(), new FakeElevationHelper(isElevated: false), isDisabledByPolicy: false);

            Assert.IsFalse(viewModel.CanOpenSettings);
            Assert.IsFalse(viewModel.CanQuit);
            Assert.IsFalse(viewModel.ShowElevationPrompt);

            viewModel.OpenSettings();
            viewModel.Quit();
            viewModel.RequestElevation();
        }

        [TestMethod]
        public void NotElevated_HostCanElevate_ShowsPromptAndRequestsElevation()
        {
            var elevationHelper = new FakeElevationHelper(isElevated: false, canRequestElevation: true);
            var viewModel = CreateViewModel(new Mock<IHostsService>(), elevationHelper, isDisabledByPolicy: false);

            Assert.IsTrue(viewModel.ShowElevationPrompt);

            viewModel.RequestElevationCommand.Execute(null);

            Assert.AreEqual(1, elevationHelper.RequestCount);
        }

        [TestMethod]
        public void Elevated_HidesElevationPrompt()
        {
            var viewModel = CreateViewModel(new Mock<IHostsService>(), new FakeElevationHelper(isElevated: true, canRequestElevation: true), isDisabledByPolicy: false);

            Assert.IsFalse(viewModel.ShowElevationPrompt);
        }

        [TestMethod]
        public void HostDelegates_AreInvoked()
        {
            var settingsOpened = 0;
            var quit = 0;
            var viewModel = new MainViewModel(
                new Mock<IHostsService>().Object,
                new Mock<IUserSettings>().Object,
                new Mock<IDuplicateService>().Object,
                null,
                () => settingsOpened++,
                new FakeElevationHelper(isElevated: true),
                () => quit++,
                () => false,
                null);

            Assert.IsTrue(viewModel.CanOpenSettings);
            Assert.IsTrue(viewModel.CanQuit);

            viewModel.OpenSettingsCommand.Execute(null);
            viewModel.Quit();

            Assert.AreEqual(1, settingsOpened);
            Assert.AreEqual(1, quit);
        }

        [TestMethod]
        public void UpdateInPlace_KeepsExistingEntriesAndAppliesChanges()
        {
            var target = new ObservableCollection<Entry>(CreateEntries("10.0.0.1 a.example", "10.0.0.2 b.example", "10.0.0.3 c.example"));
            var first = target[0];
            var second = target[1];
            var changed = new List<string>();
            first.PropertyChanged += (s, e) => changed.Add(e.PropertyName);

            MainViewModel.UpdateInPlace(target, CreateEntries("10.0.0.1 a.example", "# 10.0.0.9 b2.example # moved"), (s, e) => { });

            Assert.AreEqual(2, target.Count);
            Assert.AreSame(first, target[0]);
            Assert.AreSame(second, target[1]);
            Assert.AreEqual(0, changed.Count, "An unchanged entry must not raise PropertyChanged.");
            Assert.AreEqual("10.0.0.9", second.Address);
            Assert.AreEqual("b2.example", second.Hosts);
            Assert.AreEqual("moved", second.Comment);
            Assert.IsFalse(second.Active);

            var added = CreateEntries("10.0.0.1 a.example", "# 10.0.0.9 b2.example # moved", "10.0.0.4 d.example");
            var addedChanges = 0;
            MainViewModel.UpdateInPlace(target, added, (s, e) => addedChanges++);
            target[2].Active = false;

            Assert.AreEqual(3, target.Count);
            Assert.AreSame(added[2], target[2]);
            Assert.AreEqual(1, addedChanges, "Added entries must be wired to the change handler.");
        }

        [STATestMethod]
        public void LoadEntries_ReloadRefreshesActiveFilter_WithoutWritingHostsFile()
        {
            using var activationContext = new WinUIActivationContext();
            WinUIActivationContext.WriteDiagnostics();
            var dispatcherController = DispatcherQueueController.CreateOnCurrentThread();
            try
            {
                using var xamlManager = WindowsXamlManager.InitializeForCurrentThread();
                var hostsService = new Mock<IHostsService>();
                var duplicateService = new Mock<IDuplicateService>();
                duplicateService.Setup(s => s.Initialize(It.IsAny<IList<Entry>>()))
                    .Callback(() => Assert.IsTrue(dispatcherController.DispatcherQueue.HasThreadAccess, "Duplicate snapshots must be captured on the UI thread."));
                var viewModel = CreateViewModel(hostsService, new FakeElevationHelper(isElevated: true), isDisabledByPolicy: false, duplicateService);
                viewModel.ActiveFilter = true;
                var originalEntries = CreateEntries("10.0.0.1 a.example", "# 10.0.0.2 b.example", "10.0.0.3 c.example");
                viewModel.LoadEntries(new HostsData(originalEntries, "# original", false));
                var entriesView = viewModel.Entries;
                var active = (Entry)entriesView[0];
                var inactive = originalEntries[1];
                Assert.AreEqual(2, entriesView.Count);
                Assert.AreSame(originalEntries[0], entriesView[0]);
                Assert.AreSame(originalEntries[2], entriesView[1]);

                viewModel.LoadEntries(new HostsData(CreateEntries("# 10.0.0.9 a2.example", "10.0.0.2 b2.example"), "# updated", true));

                Assert.AreSame(entriesView, viewModel.Entries);
                Assert.AreSame(inactive, entriesView[0]);
                Assert.AreEqual(1, entriesView.Count);
                Assert.AreEqual("b2.example", inactive.Hosts);
                Assert.IsFalse(active.Active);
                Assert.AreEqual("10.0.0.9", active.Address);
                Assert.AreEqual("# updated", viewModel.AdditionalLines);
                Assert.IsTrue(viewModel.ShowSplittedEntriesTooltip);
                hostsService.Verify(s => s.WriteAsync(It.IsAny<string>(), It.IsAny<IEnumerable<Entry>>()), Times.Never);
                duplicateService.Verify(s => s.Initialize(It.IsAny<IList<Entry>>()), Times.Exactly(2));
            }
            finally
            {
                dispatcherController.ShutdownQueue();
            }
        }

        [TestMethod]
        public void ActiveFilter_ShowsEntriesInTheChosenState()
        {
            var viewModel = CreateViewModel(new Mock<IHostsService>(), new FakeElevationHelper(isElevated: true), isDisabledByPolicy: false);
            var active = new Entry(0, "10.0.0.1 a.example");
            var inactive = new Entry(1, "# 10.0.0.2 b.example");

            Assert.IsNull(viewModel.CreateFilter());

            viewModel.ActiveFilter = false;

            Assert.IsTrue(viewModel.Filtered);
            Assert.IsFalse(viewModel.CreateFilter()(active));
            Assert.IsTrue(viewModel.CreateFilter()(inactive));

            viewModel.ActiveFilter = true;

            Assert.IsTrue(viewModel.CreateFilter()(active));
            Assert.IsFalse(viewModel.CreateFilter()(inactive));

            viewModel.ClearFilters();

            Assert.IsNull(viewModel.ActiveFilter);
            Assert.IsFalse(viewModel.Filtered);
        }

        private static List<Entry> CreateEntries(params string[] lines)
        {
            return lines.Select((line, id) => new Entry(id, line)).ToList();
        }

        private static MainViewModel CreateViewModel(Mock<IHostsService> hostsService, IElevationHelper elevationHelper, bool isDisabledByPolicy, Mock<IDuplicateService> duplicateService = null)
        {
            return new MainViewModel(
                hostsService.Object,
                new Mock<IUserSettings>().Object,
                (duplicateService ?? new Mock<IDuplicateService>()).Object,
                null,
                null,
                elevationHelper,
                null,
                () => isDisabledByPolicy,
                null);
        }

        private sealed class FakeElevationHelper(bool isElevated, bool canRequestElevation = false) : IElevationHelper
        {
            public int RequestCount { get; private set; }

            public bool IsElevated => isElevated;

            public bool CanRequestElevation => canRequestElevation;

            public void RequestElevation() => RequestCount++;
        }
    }
}
