// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using EnvironmentVariablesUILib.Helpers;
using EnvironmentVariablesUILib.Models;
using EnvironmentVariablesUILib.UnitTests.TestSupport;
using EnvironmentVariablesUILib.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32;

namespace EnvironmentVariablesUILib.UnitTests.ViewModels
{
    [TestClass]
    [DoNotParallelize]
    public class MainViewModelTests
    {
        private static readonly bool[] EnabledTelemetry = { true };
        private static readonly bool[] DisabledTelemetry = { false };
        private static readonly string[] ExpansionInputs = { "%ROOT%", "user", "system" };
        private static readonly string[] ComposedPathExpansionInputs = { "%DRAFT%", "%USER%", "%BACKUP%", "%SYSTEM%" };
        private static readonly string[] AddedDefaultNames = { "Added", "Zed" };
        private static readonly string[] ReloadedUserNames = { "A", "C" };
        private static readonly string[] ReloadedDefaultNames = { "A", "C", "S" };
        private static readonly string[] DraftPathListEntries = { @"C:\One", @"C:\Two" };
        private static readonly NotifyCollectionChangedAction[] SingleRemoveAction = { NotifyCollectionChangedAction.Remove };
        private static readonly string[] EditedListEntries = { "%ROOT%", "tail" };
        private static readonly string[] ActiveProfileDeletes = { "TMP", "TMP_PowerToys_Active", "PATH", "PATH_PowerToys_Active" };
        private static readonly string[] AuthoredPathEntries = { "path1", "path2", "path3" };
        private static readonly (string Name, string Values, VariablesSetType ParentType)[] RetainedOldProjection =
        {
            ("TMP", "override", VariablesSetType.Duplicate),
            ("TMP_PowerToys_Old", "original", VariablesSetType.User),
        };

        [TestMethod]
        public void Reload_UpdatesExistingRowsInPlace()
        {
            using var fixture = new EnvironmentVariablesFixture();
            fixture.Environment.User["A"] = "one";
            fixture.Environment.User["B"] = "two";
            fixture.Environment.Machine["S"] = "system";
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            var userVariables = vm.UserDefaultSet.Variables;
            var a = userVariables.Single(x => x.Name == "A");
            var applied = vm.AppliedVariables;
            var appliedA = applied.Single(x => x.Name == "A");
            var appliedS = applied.Single(x => x.Name == "S");

            fixture.Environment.User["A"] = "changed";
            fixture.Environment.User.Remove("B");
            fixture.Environment.User["C"] = "three";
            vm.LoadEnvironmentVariables();

            Assert.AreSame(userVariables, vm.UserDefaultSet.Variables);
            CollectionAssert.AreEqual(ReloadedUserNames, userVariables.Select(x => x.Name).ToArray());
            Assert.AreSame(a, userVariables[0]);
            Assert.AreEqual("changed", a.Values);
            Assert.AreEqual("changed", a.ValuesList.Single().Text);
            Assert.AreSame(applied, vm.AppliedVariables);
            Assert.AreSame(appliedA, applied.Single(x => x.Name == "A"));
            Assert.AreSame(appliedS, applied.Single(x => x.Name == "S"));
            Assert.AreEqual("changed", appliedA.Values);
            Assert.IsFalse(applied.Any(x => x.Name == "B"));
            CollectionAssert.AreEquivalent(ReloadedDefaultNames, vm.DefaultVariables.Variables.Select(x => x.Name).ToArray());
        }

        [TestMethod]
        public void AddDefault_DraftListVariableInitializesValuesList()
        {
            using var fixture = new EnvironmentVariablesFixture();
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            var draft = new Variable(string.Empty, string.Empty, VariablesSetType.User)
            {
                Name = "PATH",
                Values = @"C:\One;C:\Two",
            };

            vm.AddDefaultVariable(draft, VariablesSetType.User);

            var added = vm.UserDefaultSet.Variables.Single(x => x.Name == "PATH");
            Assert.AreSame(draft, added);
            Assert.IsTrue(added.ShowAsList);
            CollectionAssert.AreEqual(DraftPathListEntries, added.ValuesList.Select(x => x.Text).ToArray());
        }

        [TestMethod]
        public void Reload_ProfileAppliedVariableDoesNotChurnIsAppliedFromProfileNotifications()
        {
            using var fixture = new EnvironmentVariablesFixture();
            LoadActive(fixture, out var vm);
            var userTmp = vm.UserDefaultSet.Variables.Single(x => x.Name == "TMP");
            Assert.IsTrue(userTmp.IsAppliedFromProfile);
            Assert.IsFalse(userTmp.IsEditable);
            var changedProperties = new List<string?>();
            userTmp.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

            vm.LoadEnvironmentVariables();

            Assert.AreSame(userTmp, vm.UserDefaultSet.Variables.Single(x => x.Name == "TMP"));
            Assert.IsTrue(userTmp.IsAppliedFromProfile);
            Assert.IsFalse(userTmp.IsEditable);
            Assert.AreEqual(0, changedProperties.Count);
        }

        [TestMethod]
        public void Reload_RemovingLeadingVariableEmitsRemoveWithoutMoveNotifications()
        {
            using var fixture = new EnvironmentVariablesFixture();
            fixture.Environment.User["A"] = "1";
            fixture.Environment.User["B"] = "2";
            fixture.Environment.User["C"] = "3";
            fixture.Environment.User["D"] = "4";
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            var userActions = new List<NotifyCollectionChangedAction>();
            var appliedActions = new List<NotifyCollectionChangedAction>();
            vm.UserDefaultSet.Variables.CollectionChanged += (_, args) => userActions.Add(args.Action);
            vm.AppliedVariables.CollectionChanged += (_, args) => appliedActions.Add(args.Action);

            fixture.Environment.User.Remove("A");
            vm.LoadEnvironmentVariables();

            CollectionAssert.AreEqual(SingleRemoveAction, userActions.ToArray());
            CollectionAssert.AreEqual(SingleRemoveAction, appliedActions.ToArray());
        }

        [TestMethod]
        public void SystemWrite_HostWriterIsUsedWhenNotElevated()
        {
            using var fixture = new EnvironmentVariablesFixture();
            fixture.Environment.Machine["S"] = "system";
            var host = new HostSystemWriter();
            var vm = fixture.CreateViewModel(elevationHelper: host);
            vm.LoadEnvironmentVariables();
            fixture.Environment.Operations.Clear();

            Assert.IsTrue(vm.CanWriteSystemVariables);
            Assert.IsFalse(vm.CanRequestElevation);
            Assert.IsTrue(vm.SystemDefaultSet.Variables.Single().IsEditable);

            vm.AddDefaultVariable(new Variable("ADDED", "%ROOT%", VariablesSetType.System), VariablesSetType.System);

            CollectionAssert.AreEqual(new[] { ("ADDED", "%ROOT%", RegistryValueKind.ExpandString) }, host.Writes);
            Assert.IsFalse(fixture.Environment.Operations.Any(x => x.Operation is "Write" or "Delete"));
            Assert.AreEqual(1, fixture.Environment.Notifications.Count);
        }

        [TestMethod]
        public void SystemWrite_DefaultHelperKeepsRegistryPathAndElevationGate()
        {
            using var fixture = new EnvironmentVariablesFixture();
            fixture.Environment.Machine["S"] = "system";
            var vm = fixture.CreateViewModel(elevated: false);
            vm.LoadEnvironmentVariables();

            Assert.IsFalse(vm.CanWriteSystemVariables);
            Assert.IsFalse(vm.SystemDefaultSet.Variables.Single().IsEditable);
        }

        [TestMethod]
        public void DisabledPolicy_LoadDoesNotReadEnvironmentOrProfiles()
        {
            using var fixture = new EnvironmentVariablesFixture();
            fixture.Environment.BeforeOperation = (_, _, _) => throw new AssertFailedException("Disabled editor must not access the registry.");
            fixture.Service.Read = () => throw new AssertFailedException("Disabled editor must not read profiles.");
            var vm = fixture.CreateViewModel(isDisabledByPolicy: true);

            vm.LoadEnvironmentVariables();

            Assert.IsTrue(vm.IsDisabledByPolicy);
            Assert.AreEqual(0, vm.UserDefaultSet.Variables.Count);
            Assert.AreEqual(0, vm.SystemDefaultSet.Variables.Count);
            Assert.AreEqual(0, vm.AppliedVariables.Count);
            Assert.IsNull(vm.AppliedProfile);
            Assert.AreEqual(0, fixture.Environment.Opens.Count);
            Assert.AreEqual(0, fixture.Environment.Notifications.Count);
            Assert.AreEqual(0, fixture.Service.Writes.Count);
            Assert.IsTrue(fixture.Work.IsQuiescent);
        }

        [TestMethod]
        [DataRow(false, false, false)]
        [DataRow(false, true, true)]
        [DataRow(true, false, false)]
        [DataRow(true, true, false)]
        public void ElevationRequest_RequiresUnelevatedOptedInHost(bool elevated, bool canRequest, bool expected)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var elevation = new RequestingElevation(elevated, canRequest);
            var vm = fixture.CreateViewModel(elevationHelper: elevation);

            vm.RequestElevation();

            Assert.AreEqual(elevated, vm.IsElevated);
            Assert.AreEqual(expected, vm.CanRequestElevation);
            Assert.AreEqual(expected ? 1 : 0, elevation.RequestCount);
            Assert.AreEqual(0, fixture.Environment.Opens.Count);
            Assert.AreEqual(0, fixture.Service.Writes.Count);
            Assert.IsTrue(fixture.Work.IsQuiescent);
        }

        [DataTestMethod]
        [DataRow(VariablesSetType.User, false, false, true)]
        [DataRow(VariablesSetType.User, false, true, false)]
        [DataRow(VariablesSetType.User, true, false, true)]
        [DataRow(VariablesSetType.User, true, true, false)]
        [DataRow(VariablesSetType.System, false, false, false)]
        [DataRow(VariablesSetType.System, false, true, false)]
        [DataRow(VariablesSetType.System, true, false, true)]
        [DataRow(VariablesSetType.System, true, true, false)]
        [DataRow(VariablesSetType.Profile, false, false, true)]
        [DataRow(VariablesSetType.Profile, false, true, false)]
        [DataRow(VariablesSetType.Profile, true, false, true)]
        [DataRow(VariablesSetType.Profile, true, true, false)]
        public void Editability_UsesCurrentConstructedElevationAndProfileOwnership(VariablesSetType type, bool elevated, bool owned, bool expected)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var vm = fixture.CreateViewModel(elevated);
            var variable = new Variable("TMP", "value", type);
            variable.IsAppliedFromProfile = owned;

            Assert.AreEqual(expected, variable.IsEditable);
            Assert.AreEqual(elevated, vm.IsElevated);
            Assert.AreEqual(0, fixture.Environment.Opens.Count);
        }

        [DataTestMethod]
        [DataRow(false, true)]
        [DataRow(true, false)]
        public void ElevationSnapshot_ExistingVmKeepsCaptureWhileVariableReadsLatestHolder(bool firstElevation, bool secondElevation)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var first = fixture.CreateViewModel(firstElevation);
            var systemVariable = new Variable("TMP", "value", VariablesSetType.System);
            Assert.AreEqual(firstElevation, systemVariable.IsEditable);

            var second = fixture.CreateViewModel(secondElevation);

            Assert.AreEqual(firstElevation, first.IsElevated);
            Assert.AreEqual(secondElevation, second.IsElevated);
            Assert.AreEqual(secondElevation, systemVariable.IsEditable);
            Assert.AreEqual(0, fixture.Environment.Opens.Count);
            Assert.AreEqual(0, fixture.Work.ActionCount);
            Assert.AreEqual(0, fixture.Work.SaveCount);
        }

        [DataTestMethod]
        [DataRow(EnvironmentState.Unchanged, false)]
        [DataRow(EnvironmentState.ChangedOnStartup, false)]
        [DataRow(EnvironmentState.EnvironmentMessageReceived, true)]
        [DataRow(EnvironmentState.ProfileNotApplicable, false)]
        [DataRow(EnvironmentState.ProfileNameInvalid, false)]
        [DataRow((EnvironmentState)999, false)]
        public void InfoBarButton_OnlyEnvironmentMessageReceivedIsVisible(EnvironmentState state, bool expected)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var vm = fixture.CreateViewModel();
            vm.EnvironmentState = state;

            Assert.AreEqual(expected, vm.IsInfoBarButtonVisible);
        }

        [DataTestMethod]
        [DataRow("list", false)]
        [DataRow("member", false)]
        [DataRow("variables", true)]
        [DataRow("variable-member", true)]
        public async Task ReloadNullShape_LogsRetainsOldStateAndPreservesOnlyReachedSubscription(string shape, bool subscribed)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var old = LoadActive(fixture, out var vm);
            fixture.Environment.User["TMP_PowerToys_Old"] = "original";
            vm.EnvironmentState = EnvironmentState.EnvironmentMessageReceived;
            var partial = Profile("Partial", true, "NEW", "new");
            if (shape == "variables")
            {
                partial.Variables = null!;
            }
            else if (shape == "variable-member")
            {
                partial.Variables.Add(null!);
            }

            fixture.Service.Read = () => shape switch
            {
                "list" => null!,
                "member" => new() { null! },
                _ => new() { partial },
            };

            vm.LoadEnvironmentVariables();

            Assert.AreSame(old, vm.AppliedProfile);
            Assert.IsTrue(old.IsEnabled);
            Assert.IsTrue(partial.IsEnabled);
            Assert.AreEqual(EnvironmentState.EnvironmentMessageReceived, vm.EnvironmentState);
            Assert.AreEqual(0, vm.Profiles.Count);
            Assert.AreEqual(0, fixture.Work.ActionCount);
            Assert.AreEqual(0, fixture.Work.SaveCount);
            Assert.AreEqual(0, fixture.Telemetry.Enabled.Count);
            var error = fixture.Logger.Entries.Single();
            Assert.AreEqual("Failed to load profiles.json file", error.Message);
            Assert.IsInstanceOfType<NullReferenceException>(error.Exception);
            Assert.AreEqual("override", fixture.Environment.User["TMP"]);
            Assert.AreEqual("original", fixture.Environment.User["TMP_PowerToys_Old"]);

            partial.IsEnabled = false;

            Assert.AreEqual(subscribed ? 1 : 0, fixture.Work.ActionCount);
            Assert.AreEqual(subscribed ? 1 : 0, fixture.Work.SaveCount);
            if (subscribed)
            {
                Assert.IsNull(vm.AppliedProfile);
                Assert.IsFalse(old.IsEnabled);
                CollectionAssert.AreEqual(DisabledTelemetry, fixture.Telemetry.Enabled.ToArray());
                await fixture.Work.CompleteActionAsync(0);
                Assert.AreEqual("original", fixture.Environment.User["TMP"]);
                Assert.IsFalse(fixture.Environment.User.ContainsKey("TMP_PowerToys_Old"));
                fixture.Work.DrainRefreshes();
                Assert.AreEqual("original", vm.AppliedVariables.Single(x => x.Name == "TMP").Values);
                await fixture.Work.CompleteSaveAsync(0);
                Assert.AreEqual(0, fixture.Service.Writes.Single().Length);
            }
            else
            {
                Assert.AreSame(old, vm.AppliedProfile);
                Assert.IsTrue(old.IsEnabled);
                Assert.AreEqual(0, fixture.Telemetry.Enabled.Count);
            }

            Assert.AreEqual(EnvironmentState.EnvironmentMessageReceived, vm.EnvironmentState);
            Assert.AreEqual(1, fixture.Logger.Entries.Count);
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task DefaultReadFailure_PropagatesOutsideLoadCatchAndRetainsAlreadySubmittedRejectionWork(bool failFinalRead)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var old = LoadActive(fixture, out var vm);
            fixture.Environment.User["TMP_PowerToys_Old"] = "original";
            vm.EnvironmentState = EnvironmentState.EnvironmentMessageReceived;
            var previousProfiles = vm.Profiles;
            var previousProjection = vm.AppliedVariables;
            var rejected = Profile(string.Empty, true, "NEW", "new");
            var serviceReads = 0;
            fixture.Service.Read = () =>
            {
                serviceReads++;
                return new() { rejected };
            };
            var machineOpens = 0;
            var failure = new InvalidOperationException("default read failed");
            fixture.Environment.BeforeOperation = (operation, hive, name) =>
            {
                if (operation == "Open" && hive == RegistryHive.LocalMachine)
                {
                    machineOpens++;
                    if (machineOpens == (failFinalRead ? 2 : 1))
                    {
                        throw failure;
                    }
                }
            };

            var observed = Assert.ThrowsException<InvalidOperationException>(() => vm.LoadEnvironmentVariables());
            fixture.Environment.BeforeOperation = null;

            Assert.AreSame(failure, observed);
            Assert.AreEqual(failFinalRead ? 2 : 1, machineOpens);
            Assert.AreEqual(failFinalRead ? 1 : 0, serviceReads);
            Assert.AreEqual(0, fixture.Logger.Entries.Count);
            Assert.AreSame(previousProjection, vm.AppliedVariables);
            Assert.AreEqual("override", fixture.Environment.User["TMP"]);
            Assert.AreEqual(failFinalRead ? 1 : 0, fixture.Work.ActionCount);
            Assert.AreEqual(failFinalRead ? 1 : 0, fixture.Work.SaveCount);
            if (failFinalRead)
            {
                Assert.IsNull(vm.AppliedProfile);
                Assert.IsFalse(old.IsEnabled);
                Assert.IsFalse(rejected.IsEnabled);
                Assert.AreSame(rejected, vm.Profiles.Single());
                Assert.AreEqual(EnvironmentState.ProfileNameInvalid, vm.EnvironmentState);
                CollectionAssert.AreEqual(DisabledTelemetry, fixture.Telemetry.Enabled.ToArray());
                await fixture.Work.CompleteActionAsync(0);
                Assert.AreEqual("original", fixture.Environment.User["TMP"]);
                Assert.AreSame(previousProjection, vm.AppliedVariables);
                fixture.Work.DrainRefreshes();
                Assert.AreEqual("original", vm.AppliedVariables.Single(x => x.Name == "TMP").Values);
                Assert.AreEqual(EnvironmentState.ProfileNameInvalid, vm.EnvironmentState);
                Assert.AreEqual(1, serviceReads);
                await fixture.Work.CompleteSaveAsync(0);
                Assert.AreSame(rejected, fixture.Service.Writes.Single().Single());
            }
            else
            {
                Assert.AreSame(old, vm.AppliedProfile);
                Assert.IsTrue(old.IsEnabled);
                Assert.IsTrue(rejected.IsEnabled);
                Assert.AreSame(previousProfiles, vm.Profiles);
                Assert.AreEqual(EnvironmentState.EnvironmentMessageReceived, vm.EnvironmentState);
                Assert.AreEqual(0, fixture.Telemetry.Enabled.Count);
            }
        }

        [DataTestMethod]
        [DataRow(VariablesSetType.User, false)]
        [DataRow(VariablesSetType.User, true)]
        [DataRow(VariablesSetType.System, false)]
        [DataRow(VariablesSetType.System, true)]
        public void AddDefault_WritesRequestedScopeBeforeAddingAndRefreshesOnlyOnSuccess(VariablesSetType type, bool failWrite)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var target = type == VariablesSetType.User ? fixture.Environment.User : fixture.Environment.Machine;
            var other = type == VariablesSetType.User ? fixture.Environment.Machine : fixture.Environment.User;
            target["Zed"] = "existing";
            other["Other"] = "untouched";
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            fixture.Environment.Expand = value => value == "%ROOT%" ? @"C:\Expanded" : value;
            var set = type == VariablesSetType.User ? vm.UserDefaultSet : vm.SystemDefaultSet;
            var previousProjection = vm.AppliedVariables;
            var draft = new Variable("Added", "%ROOT%", type);
            var writeSawUnchangedModel = false;
            fixture.Environment.BeforeOperation = (operation, hive, name) =>
            {
                if (operation == "Write" && name == "Added")
                {
                    writeSawUnchangedModel = set.Variables.Count == 1
                        && set.Variables[0].Name == "Zed"
                        && ReferenceEquals(previousProjection, vm.AppliedVariables);
                    if (failWrite)
                    {
                        throw new InvalidOperationException("write failed");
                    }
                }
            };

            vm.AddDefaultVariable(draft, type);

            Assert.IsTrue(writeSawUnchangedModel);
            var write = fixture.Environment.Operations.Single(x => x.Operation == "Write");
            Assert.AreEqual(type == VariablesSetType.User ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, write.Hive);
            Assert.AreEqual(((object)"%ROOT%", RegistryValueKind.ExpandString), write.Value);
            Assert.AreEqual(!failWrite, target.ContainsKey("Added"));
            Assert.AreEqual("untouched", other["Other"]);
            Assert.IsFalse(other.ContainsKey("Added"));
            Assert.AreEqual(failWrite ? 0 : 1, fixture.Environment.Notifications.Count);
            Assert.AreEqual(0, fixture.Work.ActionCount);
            Assert.AreEqual(0, fixture.Work.SaveCount);
            if (failWrite)
            {
                Assert.AreSame(previousProjection, vm.AppliedVariables);
                Assert.AreEqual(1, set.Variables.Count);
                Assert.IsFalse(vm.AppliedVariables.Any(x => x.Name == "Added"));
                Assert.AreEqual(1, fixture.Logger.Entries.Count);
            }
            else
            {
                Assert.AreSame(previousProjection, vm.AppliedVariables);
                CollectionAssert.AreEqual(AddedDefaultNames, set.Variables.Select(x => x.Name).ToArray());
                Assert.AreEqual("%ROOT%", set.Variables[0].Values);
                Assert.AreSame(draft, set.Variables[0]);
                Assert.AreEqual(@"C:\Expanded", vm.AppliedVariables.Single(x => x.Name == "Added").Values);
                Assert.AreEqual(0, fixture.Logger.Entries.Count);
            }
        }

        [TestMethod]
        public void AddDefault_NotificationFailureLeavesCommittedRawValueStaleUntilPublicReload()
        {
            using var fixture = new EnvironmentVariablesFixture();
            var files = new EnvironmentVariablesFixture.ScriptedProfileFileSystem();
            using var service = new EnvironmentVariablesService(files);
            const string json = "[]";
            const string raw = @"%ROOT%\added;;C:\Tail;";
            const string expanded = @"R:\Expanded\added;;C:\Tail;";
            files.Files[service.ProfilesJsonFilePath] = json;
            fixture.Environment.User["KEEP"] = "user sentinel";
            fixture.Environment.Machine["MachineOnly"] = "machine sentinel";
            var vm = fixture.CreateViewModel(service: service);
            vm.LoadEnvironmentVariables();
            fixture.Environment.Expand = value => value.Replace("%ROOT%", @"R:\Expanded", StringComparison.Ordinal);
            var userSet = vm.UserDefaultSet;
            var systemSet = vm.SystemDefaultSet;
            var oldUserVariables = userSet.Variables;
            var oldSystemVariables = systemSet.Variables;
            var oldUser = oldUserVariables.Single();
            var oldSystem = oldSystemVariables.Single();
            var oldDefaults = vm.DefaultVariables.Variables;
            var oldDefaultRows = oldDefaults.ToArray();
            var oldProjection = vm.AppliedVariables;
            var oldProjectedRows = oldProjection.ToArray();
            var oldProjectionValues = oldProjection.Select(x => (x.Name, x.Values, x.ParentType)).ToArray();
            var draft = new Variable("ADDED", raw, VariablesSetType.User);
            var rawEntries = raw.Split(';');
            var expandedEntries = expanded.Split(';');
            var failure = new System.IO.IOException("notification failed after committed default Add");
            var notifyAttempts = 0;
            Action failNotify = () =>
            {
                notifyAttempts++;
                Assert.AreEqual(raw, fixture.Environment.User["ADDED"]);
                Assert.AreEqual(1, fixture.Environment.Operations.Count(x => x.Operation == "Write"));
                var write = fixture.Environment.Operations.Single(x => x.Operation == "Write");
                Assert.AreEqual(RegistryHive.CurrentUser, write.Hive);
                Assert.AreEqual("ADDED", write.Name);
                Assert.AreEqual(((object)raw, RegistryValueKind.ExpandString), write.Value);
                Assert.AreEqual(5, fixture.Environment.Keys.Count);
                Assert.IsTrue(fixture.Environment.Keys.All(x => x.IsDisposed));
                throw failure;
            };
            fixture.Environment.BeforeNotify = failNotify;

            var observed = Assert.ThrowsException<System.IO.IOException>(() => vm.AddDefaultVariable(draft, VariablesSetType.User));

            Assert.AreSame(failure, observed);
            Assert.AreEqual(1, notifyAttempts);
            Assert.AreSame(failNotify, fixture.Environment.BeforeNotify);
            Assert.AreSame(userSet, vm.UserDefaultSet);
            Assert.AreSame(systemSet, vm.SystemDefaultSet);
            Assert.AreSame(oldUserVariables, userSet.Variables);
            Assert.AreSame(oldSystemVariables, systemSet.Variables);
            Assert.AreSame(oldUser, userSet.Variables.Single());
            Assert.AreSame(oldSystem, systemSet.Variables.Single());
            Assert.AreEqual(("KEEP", "user sentinel", VariablesSetType.User), (oldUser.Name, oldUser.Values, oldUser.ParentType));
            Assert.AreEqual(("MachineOnly", "machine sentinel", VariablesSetType.System), (oldSystem.Name, oldSystem.Values, oldSystem.ParentType));
            Assert.AreSame(oldDefaults, vm.DefaultVariables.Variables);
            CollectionAssert.AreEqual(oldDefaultRows, vm.DefaultVariables.Variables.ToArray());
            Assert.AreSame(oldProjection, vm.AppliedVariables);
            CollectionAssert.AreEqual(oldProjectedRows, vm.AppliedVariables.ToArray());
            CollectionAssert.AreEqual(oldProjectionValues, vm.AppliedVariables.Select(x => (x.Name, x.Values, x.ParentType)).ToArray());
            Assert.IsFalse(userSet.Variables.Any(x => x.Name == "ADDED"));
            Assert.IsFalse(vm.AppliedVariables.Any(x => x.Name == "ADDED"));
            Assert.AreEqual(raw, fixture.Environment.User["ADDED"]);
            Assert.AreEqual(raw, draft.Values);
            CollectionAssert.AreEqual(rawEntries, draft.ValuesList.Select(x => x.Text).ToArray());
            Assert.AreEqual(14, fixture.Environment.Operations.Count);
            Assert.AreEqual(5, fixture.Environment.Opens.Count);
            Assert.AreEqual(0, fixture.Environment.Notifications.Count);
            Assert.AreEqual(0, fixture.Logger.Entries.Count);
            Assert.AreEqual(0, fixture.Work.ActionCount);
            Assert.AreEqual(0, fixture.Work.SaveCount);
            Assert.AreEqual(0, fixture.Work.RefreshReceiptCount);
            Assert.AreEqual(0, fixture.Telemetry.Enabled.Count);
            Assert.AreEqual(0, fixture.Telemetry.Changed.Count);
            Assert.AreEqual("Exists,ReadAllText", string.Join(",", files.Calls.Select(x => x.Operation)));
            Assert.AreEqual(0, files.Writes.Count);
            Assert.AreEqual(json, files.Files[service.ProfilesJsonFilePath]);
            Assert.IsTrue(fixture.Work.IsQuiescent);

            vm.LoadEnvironmentVariables();

            Assert.IsTrue(vm.UserDefaultSet.Variables.Any(x => x.Name == "ADDED"), "Public reload must discover committed ADDED raw value.");
            Assert.IsTrue(vm.AppliedVariables.Any(x => x.Name == "ADDED"), "Public reload must project committed ADDED value.");
            Assert.AreEqual(1, vm.UserDefaultSet.Variables.Count(x => x.Name == "ADDED"));
            Assert.AreEqual(1, vm.AppliedVariables.Count(x => x.Name == "ADDED"));
            var loaded = vm.UserDefaultSet.Variables.Single(x => x.Name == "ADDED");
            var projected = vm.AppliedVariables.Single(x => x.Name == "ADDED");
            Assert.AreEqual((raw, VariablesSetType.User, false, true), (loaded.Values, loaded.ParentType, loaded.IsAppliedFromProfile, loaded.IsEditable));
            Assert.AreEqual((expanded, VariablesSetType.User, false, true), (projected.Values, projected.ParentType, projected.IsAppliedFromProfile, projected.IsEditable));
            CollectionAssert.AreEqual(rawEntries, loaded.ValuesList.Select(x => x.Text).ToArray());
            CollectionAssert.AreEqual(expandedEntries, projected.ValuesList.Select(x => x.Text).ToArray());
            Assert.AreNotSame(draft, loaded);
            Assert.AreNotSame(draft, projected);
            Assert.AreNotSame(loaded, projected);
            Assert.AreNotSame(draft.ValuesList, loaded.ValuesList);
            Assert.AreNotSame(loaded.ValuesList, projected.ValuesList);
            for (var index = 0; index < rawEntries.Length; index++)
            {
                Assert.AreNotSame(draft.ValuesList[index], loaded.ValuesList[index]);
                Assert.AreNotSame(loaded.ValuesList[index], projected.ValuesList[index]);
            }

            Assert.AreSame(userSet, vm.UserDefaultSet);
            Assert.AreSame(systemSet, vm.SystemDefaultSet);
            Assert.AreSame(oldUserVariables, userSet.Variables);
            Assert.AreSame(oldSystemVariables, systemSet.Variables);
            Assert.AreSame(oldUser, userSet.Variables.Single(x => x.Name == "KEEP"));
            Assert.AreSame(oldSystem, systemSet.Variables.Single());
            Assert.AreSame(oldProjection, vm.AppliedVariables);
            Assert.AreEqual(2, userSet.Variables.Count);
            Assert.AreEqual(1, systemSet.Variables.Count);
            Assert.AreEqual(3, vm.AppliedVariables.Count);
            Assert.AreEqual("user sentinel", userSet.Variables.Single(x => x.Name == "KEEP").Values);
            Assert.AreEqual("machine sentinel", systemSet.Variables.Single().Values);
            Assert.IsFalse(systemSet.Variables.Single().IsEditable);
            Assert.IsTrue(vm.DefaultVariables.Variables.Contains(loaded));
            Assert.AreEqual(("KEEP", "user sentinel"), (oldUser.Name, oldUser.Values));
            Assert.AreEqual(("MachineOnly", "machine sentinel"), (oldSystem.Name, oldSystem.Values));
            Assert.AreEqual(2, fixture.Environment.User.Count);
            Assert.AreEqual(1, fixture.Environment.Machine.Count);
            Assert.AreEqual(raw, fixture.Environment.User["ADDED"]);
            Assert.AreEqual("user sentinel", fixture.Environment.User["KEEP"]);
            Assert.AreEqual("machine sentinel", fixture.Environment.Machine["MachineOnly"]);
            Assert.IsFalse(fixture.Environment.Machine.ContainsKey("ADDED"));
            Assert.AreEqual(1, fixture.Environment.Operations.Count(x => x.Operation == "Write"));
            Assert.AreEqual(0, fixture.Environment.Operations.Count(x => x.Operation == "Delete"));
            Assert.AreEqual(8, fixture.Environment.Operations.Count(x => x.Operation == "Names"));
            Assert.AreEqual(10, fixture.Environment.Operations.Count(x => x.Operation == "Read"));
            Assert.AreEqual(9, fixture.Environment.Operations.Count(x => x.Operation == "Dispose"));
            Assert.AreEqual(28, fixture.Environment.Operations.Count);
            Assert.AreEqual(9, fixture.Environment.Opens.Count);
            Assert.AreEqual(9, fixture.Environment.Keys.Count);
            Assert.IsTrue(fixture.Environment.Keys.All(x => x.IsDisposed));
            Assert.AreEqual(1, fixture.Environment.Opens.Count(x => x.Writable));
            var writable = fixture.Environment.Opens.Single(x => x.Writable);
            Assert.AreEqual((RegistryHive.CurrentUser, "Environment"), (writable.Hive, writable.SubKey));
            Assert.IsTrue(fixture.Environment.Operations.Where(x => x.Operation == "Read").All(x => Equals(((object)string.Empty, RegistryValueOptions.DoNotExpandEnvironmentNames), x.Value)));
            Assert.AreSame(failNotify, fixture.Environment.BeforeNotify);
            Assert.AreEqual(1, notifyAttempts);
            Assert.AreEqual(0, fixture.Environment.Notifications.Count);
            Assert.AreEqual(0, fixture.Work.ActionCount);
            Assert.AreEqual(0, fixture.Work.SaveCount);
            Assert.AreEqual(0, fixture.Work.RefreshReceiptCount);
            Assert.AreEqual(0, fixture.Telemetry.Enabled.Count);
            Assert.AreEqual(0, fixture.Telemetry.Changed.Count);
            Assert.AreEqual(0, fixture.Logger.Entries.Count);
            Assert.AreEqual("Exists,ReadAllText,Exists,ReadAllText", string.Join(",", files.Calls.Select(x => x.Operation)));
            Assert.IsTrue(files.Calls.All(x => x.Path == service.ProfilesJsonFilePath));
            Assert.AreEqual(0, files.Writes.Count);
            Assert.AreEqual(1, files.Files.Count);
            Assert.AreEqual(json, files.Files[service.ProfilesJsonFilePath]);
            Assert.AreEqual(0, vm.Profiles.Count);
            Assert.IsNull(vm.AppliedProfile);
            Assert.AreEqual(EnvironmentState.Unchanged, vm.EnvironmentState);
            Assert.AreEqual(0, fixture.Service.Writes.Count);
            Assert.IsTrue(fixture.Work.IsQuiescent);
        }

        [TestMethod]
        public async Task NamedEmptyProfile_ManualNewTmpRejectsCaseDuplicateAndPersistsFreshDisabledDefinition()
        {
            using var fixture = new EnvironmentVariablesFixture();
            var files = new EnvironmentVariablesFixture.ScriptedProfileFileSystem();
            using var service = new EnvironmentVariablesService(files);
            files.Files[service.ProfilesJsonFilePath] = "[]";
            fixture.Environment.User["TMP"] = "original user TMP";
            fixture.Environment.User["KEEP"] = "untouched user";
            fixture.Environment.Machine["MachineOnly"] = "untouched machine";
            var vm = fixture.CreateViewModel(service: service);
            vm.LoadEnvironmentVariables();
            var profiles = vm.Profiles;
            var userTmp = vm.UserDefaultSet.Variables.Single(x => x.Name == "TMP");
            var projection = vm.AppliedVariables;
            var projectedRows = projection.ToArray();
            var profile = new ProfileVariablesSet(Guid.NewGuid(), "Test_profile_1");
            var emptyVariables = profile.Variables;

            vm.AddProfile(profile);

            Assert.AreSame(profiles, vm.Profiles);
            Assert.AreEqual(1, vm.Profiles.Count);
            Assert.AreSame(profile, vm.Profiles.Single());
            Assert.AreEqual("Test_profile_1", profile.Name);
            Assert.IsTrue(profile.Valid);
            Assert.IsFalse(profile.IsEnabled);
            Assert.AreEqual(0, profile.Variables.Count);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            Assert.AreEqual(0, files.Writes.Count);
            Assert.AreEqual("[]", files.Files[service.ProfilesJsonFilePath]);
            await fixture.Work.CompleteSaveAsync(0);
            Assert.AreEqual(1, files.Writes.Count);
            var emptyJson = files.Files[service.ProfilesJsonFilePath];
            Assert.AreEqual(emptyJson, files.Writes[0].Contents);
            using var emptyDocument = JsonDocument.Parse(emptyJson);
            Assert.AreEqual(1, emptyDocument.RootElement.GetArrayLength());
            var savedEmpty = emptyDocument.RootElement[0];
            Assert.AreEqual(profile.Id, savedEmpty.GetProperty("Id").GetGuid());
            Assert.AreEqual("Test_profile_1", savedEmpty.GetProperty("Name").GetString());
            Assert.IsTrue(savedEmpty.GetProperty("Valid").GetBoolean());
            Assert.IsFalse(savedEmpty.GetProperty("IsEnabled").GetBoolean());
            Assert.AreEqual(0, savedEmpty.GetProperty("Variables").GetArrayLength());

            var draft = profile.Clone();
            Assert.AreNotSame(profile, draft);
            Assert.AreNotSame(emptyVariables, draft.Variables);
            Assert.AreEqual(profile.Id, draft.Id);
            Assert.IsTrue(VariableEditorState.CanAddProfileVariable(draft, true, "TMP", "test_TMP", Array.Empty<object>()));

            VariableEditorState.AddProfileVariable(draft, true, "TMP", "test_TMP", Array.Empty<object>());

            Assert.IsTrue(draft.Variables.Any(x => x.Name == "TMP" && x.Values == "test_TMP"), "New-mode action must author TMP/test_TMP before profile update.");
            Assert.AreEqual(1, draft.Variables.Count);
            var authored = draft.Variables.Single();
            Assert.AreEqual(VariablesSetType.Profile, authored.ParentType);
            Assert.AreNotSame(userTmp, authored);
            Assert.IsTrue(authored.Valid);
            Assert.AreEqual(1, authored.ValuesList.Count);
            Assert.AreEqual("test_TMP", authored.ValuesList[0].Text);
            Assert.IsFalse(VariableEditorState.CanAddProfileVariable(draft, true, "tmp", "rejected case duplicate", Array.Empty<object>()));

            VariableEditorState.AddProfileVariable(draft, true, "tmp", "rejected case duplicate", Array.Empty<object>());

            Assert.AreEqual(1, draft.Variables.Count);
            Assert.AreSame(authored, draft.Variables.Single());
            Assert.AreEqual(("TMP", "test_TMP"), (authored.Name, authored.Values));
            Assert.AreSame(emptyVariables, profile.Variables);
            Assert.AreEqual(0, profile.Variables.Count);
            Assert.AreEqual("original user TMP", userTmp.Values);
            Assert.AreEqual("original user TMP", fixture.Environment.User["TMP"]);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            Assert.AreEqual(1, files.Writes.Count);
            Assert.AreEqual(emptyJson, files.Files[service.ProfilesJsonFilePath]);
            Assert.IsTrue(fixture.Work.IsQuiescent);

            vm.UpdateProfile(draft);

            Assert.AreSame(profiles, vm.Profiles);
            Assert.AreSame(profile, vm.Profiles.Single());
            Assert.AreEqual((draft.Id, "Test_profile_1", false), (profile.Id, profile.Name, profile.IsEnabled));
            Assert.IsTrue(profile.Valid);
            Assert.AreSame(draft.Variables, profile.Variables);
            Assert.AreSame(authored, profile.Variables.Single());
            Assert.AreEqual(0, emptyVariables.Count);
            Assert.AreEqual(3, fixture.Work.SaveCount);
            Assert.AreEqual(1, files.Writes.Count);
            Assert.AreEqual(emptyJson, files.Files[service.ProfilesJsonFilePath]);
            for (var saveIndex = 1; saveIndex < 3; saveIndex++)
            {
                await fixture.Work.CompleteSaveAsync(saveIndex);
                Assert.AreEqual(saveIndex + 1, files.Writes.Count);
                var payload = files.Writes[saveIndex];
                Assert.AreEqual(service.ProfilesJsonFilePath, payload.Path);
                Assert.AreEqual(payload.Contents, files.Files[service.ProfilesJsonFilePath]);
                Assert.IsNotNull(payload.Contents);
                using var document = JsonDocument.Parse(payload.Contents);
                Assert.AreEqual(1, document.RootElement.GetArrayLength());
                var saved = document.RootElement[0];
                Assert.AreEqual(profile.Id, saved.GetProperty("Id").GetGuid());
                Assert.AreEqual("Test_profile_1", saved.GetProperty("Name").GetString());
                Assert.IsTrue(saved.GetProperty("Valid").GetBoolean());
                Assert.IsFalse(saved.GetProperty("IsEnabled").GetBoolean());
                var variables = saved.GetProperty("Variables");
                Assert.AreEqual(1, variables.GetArrayLength());
                Assert.AreEqual("TMP", variables[0].GetProperty("Name").GetString());
                Assert.AreEqual("test_TMP", variables[0].GetProperty("Values").GetString());
            }

            var finalJson = files.Files[service.ProfilesJsonFilePath];
            Assert.AreEqual(files.Writes[1].Contents, files.Writes[2].Contents);
            Assert.AreEqual(emptyJson, files.Writes[0].Contents);
            Assert.AreEqual(0, savedEmpty.GetProperty("Variables").GetArrayLength());
            Assert.AreSame(userTmp, vm.UserDefaultSet.Variables.Single(x => x.Name == "TMP"));
            Assert.AreSame(projection, vm.AppliedVariables);
            CollectionAssert.AreEqual(projectedRows, vm.AppliedVariables.ToArray());
            Assert.IsNull(vm.AppliedProfile);
            var fresh = fixture.CreateViewModel(service: service);

            fresh.LoadEnvironmentVariables();

            Assert.AreEqual(1, fresh.Profiles.Count);
            var loaded = fresh.Profiles.Single();
            Assert.AreEqual((profile.Id, "Test_profile_1", false), (loaded.Id, loaded.Name, loaded.IsEnabled));
            Assert.IsTrue(loaded.Valid);
            Assert.AreNotSame(profile, loaded);
            Assert.AreNotSame(draft, loaded);
            Assert.AreNotSame(profile.Variables, loaded.Variables);
            Assert.AreEqual(1, loaded.Variables.Count);
            var loadedTmp = loaded.Variables.Single();
            Assert.AreEqual(("TMP", "test_TMP", VariablesSetType.Profile), (loadedTmp.Name, loadedTmp.Values, loadedTmp.ParentType));
            Assert.AreNotSame(authored, loadedTmp);
            Assert.AreNotSame(authored.ValuesList, loadedTmp.ValuesList);
            Assert.AreEqual(1, loadedTmp.ValuesList.Count);
            Assert.AreEqual("test_TMP", loadedTmp.ValuesList[0].Text);
            Assert.AreNotSame(authored.ValuesList[0], loadedTmp.ValuesList[0]);
            Assert.IsFalse(VariableEditorState.CanAddProfileVariable(loaded, true, "tmp", "another rejected value", Array.Empty<object>()));
            Assert.IsNull(fresh.AppliedProfile);
            Assert.AreEqual("original user TMP", fresh.UserDefaultSet.Variables.Single(x => x.Name == "TMP").Values);
            Assert.IsFalse(fresh.UserDefaultSet.Variables.Single(x => x.Name == "TMP").IsAppliedFromProfile);
            Assert.AreEqual("original user TMP", fresh.AppliedVariables.Single(x => x.Name == "TMP").Values);
            Assert.AreEqual(2, fixture.Environment.User.Count);
            Assert.AreEqual(1, fixture.Environment.Machine.Count);
            Assert.AreEqual("original user TMP", fixture.Environment.User["TMP"]);
            Assert.AreEqual("untouched user", fixture.Environment.User["KEEP"]);
            Assert.AreEqual("untouched machine", fixture.Environment.Machine["MachineOnly"]);
            Assert.AreEqual(0, fixture.Environment.Operations.Count(x => x.Operation == "Write" || x.Operation == "Delete"));
            Assert.AreEqual(28, fixture.Environment.Operations.Count);
            Assert.AreEqual(8, fixture.Environment.Keys.Count);
            Assert.AreEqual(8, fixture.Environment.Opens.Count);
            Assert.IsTrue(fixture.Environment.Keys.All(x => x.IsDisposed));
            Assert.IsTrue(fixture.Environment.Opens.All(x => !x.Writable));
            Assert.AreEqual(0, fixture.Environment.Notifications.Count);
            Assert.AreEqual(0, fixture.Work.ActionCount);
            Assert.AreEqual(0, fixture.Work.RefreshReceiptCount);
            Assert.AreEqual(3, fixture.Work.SaveCount);
            Assert.AreEqual(0, fixture.Telemetry.Enabled.Count);
            Assert.AreEqual(0, fixture.Telemetry.Changed.Count);
            Assert.AreEqual(0, fixture.Logger.Entries.Count);
            Assert.AreEqual(3, files.Writes.Count);
            Assert.AreEqual("Exists,ReadAllText,WriteAllTextAsync,WriteAllTextAsync,WriteAllTextAsync,Exists,ReadAllText", string.Join(",", files.Calls.Select(x => x.Operation)));
            Assert.IsTrue(files.Calls.All(x => x.Path == service.ProfilesJsonFilePath));
            Assert.AreEqual(1, files.Files.Count);
            Assert.AreEqual(finalJson, files.Files[service.ProfilesJsonFilePath]);
            Assert.AreEqual(emptyJson, files.Writes[0].Contents);
            Assert.AreEqual(finalJson, files.Writes[1].Contents);
            Assert.AreEqual(finalJson, files.Writes[2].Contents);
            Assert.AreEqual(0, fixture.Service.Writes.Count);
            Assert.IsTrue(fixture.Work.IsQuiescent);
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void EditUnchanged_DefaultAndInactiveProfileSubmitNoWorkTelemetryOrSave(bool inProfile)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var profile = Profile("Inactive", false, "TMP", "old");
            fixture.Environment.User["TMP"] = "old";
            fixture.Service.Read = () => new() { profile };
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            var original = inProfile ? profile.Variables[0] : vm.UserDefaultSet.Variables.Single();
            var originalList = original.ValuesList;
            var previousProjection = vm.AppliedVariables;
            fixture.Environment.Operations.Clear();

            vm.EditVariable(original, original.Clone(), inProfile ? profile : null!);

            Assert.AreSame(originalList, original.ValuesList);
            Assert.AreSame(previousProjection, vm.AppliedVariables);
            Assert.AreEqual(0, fixture.Work.ActionCount);
            Assert.AreEqual(0, fixture.Work.SaveCount);
            Assert.AreEqual(0, fixture.Telemetry.Changed.Count);
            Assert.AreEqual(0, fixture.Environment.Operations.Count);
            Assert.AreEqual(0, fixture.Environment.Notifications.Count);
        }

        [DataTestMethod]
        [DataRow(VariablesSetType.User, "NEW")]
        [DataRow(VariablesSetType.User, "tmp")]
        [DataRow(VariablesSetType.System, "NEW")]
        [DataRow(VariablesSetType.System, "tmp")]
        public async Task EditDefault_RenameMutatesModelBeforeWorkAndRefreshesExpandedReadback(VariablesSetType type, string newName)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var target = type == VariablesSetType.User ? fixture.Environment.User : fixture.Environment.Machine;
            var other = type == VariablesSetType.User ? fixture.Environment.Machine : fixture.Environment.User;
            target["TMP"] = "old";
            other["OTHER"] = "untouched";
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            fixture.Environment.Expand = value => value == "%ROOT%;tail" ? @"C:\Expanded;tail" : value;
            var set = type == VariablesSetType.User ? vm.UserDefaultSet : vm.SystemDefaultSet;
            var original = set.Variables.Single();
            var previousProjection = vm.AppliedVariables;
            var edited = new Variable(newName, "%ROOT%;tail", type);
            fixture.Environment.Operations.Clear();

            vm.EditVariable(original, edited, null!);

            Assert.AreEqual((newName, "%ROOT%;tail"), (original.Name, original.Values));
            CollectionAssert.AreEqual(EditedListEntries, original.ValuesList.Select(x => x.Text).ToArray());
            Assert.AreEqual("old", target["TMP"]);
            Assert.AreEqual(0, fixture.Environment.Operations.Count);
            Assert.AreSame(previousProjection, vm.AppliedVariables);
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            CollectionAssert.AreEqual(new[] { type }, fixture.Telemetry.Changed.ToArray());

            await fixture.Work.CompleteActionAsync(0);

            CollectionAssert.AreEqual(
                new[] { ("Delete", "TMP"), ("Write", newName) },
                fixture.Environment.Operations.Where(x => x.Operation is "Delete" or "Write").Select(x => (x.Operation, x.Name)).ToArray());
            Assert.IsTrue(fixture.Environment.Operations.Where(x => x.Operation is "Delete" or "Write").All(x => x.Hive == (type == VariablesSetType.User ? RegistryHive.CurrentUser : RegistryHive.LocalMachine)));
            Assert.AreEqual(newName, target.Keys.Single());
            Assert.AreEqual("%ROOT%;tail", target[newName]);
            Assert.AreEqual("untouched", other["OTHER"]);
            Assert.AreEqual(2, fixture.Environment.Notifications.Count);
            Assert.AreSame(previousProjection, vm.AppliedVariables);
            Assert.AreEqual(1, fixture.Work.RefreshReceiptCount);
            fixture.Work.DrainRefreshes();
            Assert.AreSame(previousProjection, vm.AppliedVariables);
            Assert.AreEqual(@"C:\Expanded;tail", vm.AppliedVariables.Single(x => x.Name == newName).Values);
            Assert.AreEqual("%ROOT%;tail", set.Variables.Single().Values);
            await fixture.Work.CompleteSaveAsync(0);
            Assert.AreEqual(0, fixture.Service.Writes.Single().Length);
        }

        [DataTestMethod]
        [DataRow(VariablesSetType.User)]
        [DataRow(VariablesSetType.System)]
        public async Task EditDefault_RenameWriteFailureLosesOldValueAndRefreshesWithoutRollback(VariablesSetType type)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var target = type == VariablesSetType.User ? fixture.Environment.User : fixture.Environment.Machine;
            var other = type == VariablesSetType.User ? fixture.Environment.Machine : fixture.Environment.User;
            var hive = type == VariablesSetType.User ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
            var otherType = type == VariablesSetType.User ? VariablesSetType.System : VariablesSetType.User;
            target["TMP"] = "%OLD%;;";
            target["KEEP"] = "%KEEP%;";
            other["TMP"] = "other old";
            other["NEW"] = "other new";
            other["OTHER"] = "untouched";
            var vm = fixture.CreateViewModel(elevated: type == VariablesSetType.System);
            vm.LoadEnvironmentVariables();
            var set = type == VariablesSetType.User ? vm.UserDefaultSet : vm.SystemDefaultSet;
            var original = set.Variables.Single(variable => variable.Name == "TMP");
            var previousProjection = vm.AppliedVariables;
            var failure = new InvalidOperationException("scripted renamed-value write failure");
            fixture.Environment.Operations.Clear();
            fixture.Environment.BeforeOperation = (operation, operationHive, name) =>
            {
                if (operation == "Write" && operationHive == hive && name == "NEW")
                {
                    throw failure;
                }
            };

            vm.EditVariable(original, new Variable("NEW", "%NEW%;;", type), null!);

            Assert.AreEqual(("NEW", "%NEW%;;"), (original.Name, original.Values));
            Assert.AreEqual("%OLD%;;", target["TMP"]);
            Assert.IsFalse(target.ContainsKey("NEW"));
            Assert.AreSame(previousProjection, vm.AppliedVariables);
            Assert.AreEqual(0, fixture.Environment.Operations.Count);
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            CollectionAssert.AreEqual(new[] { type }, fixture.Telemetry.Changed.ToArray());

            await fixture.Work.CompleteActionAsync(0);

            Assert.IsFalse(target.ContainsKey("TMP"));
            Assert.IsFalse(target.ContainsKey("NEW"));
            Assert.AreEqual("%KEEP%;", target["KEEP"]);
            Assert.AreEqual(1, target.Count);
            Assert.AreEqual(1, fixture.Environment.Notifications.Count);
            Assert.AreEqual(2, fixture.Logger.Entries.Count);
            Assert.AreEqual(("Error", "Failed to write environment variable 'NEW'."), (fixture.Logger.Entries[0].Level, fixture.Logger.Entries[0].Message));
            Assert.AreSame(failure, fixture.Logger.Entries[0].Exception);
            Assert.AreEqual(("Error", "Failed to set new variable.", (Exception?)null), fixture.Logger.Entries[1]);
            Assert.AreSame(previousProjection, vm.AppliedVariables);
            Assert.AreEqual(1, fixture.Work.RefreshReceiptCount);

            fixture.Work.DrainRefreshes();
            await fixture.Work.CompleteSaveAsync(0);

            Assert.AreSame(previousProjection, vm.AppliedVariables);
            Assert.AreEqual(("NEW", "%NEW%;;"), (original.Name, original.Values));
            Assert.AreEqual(1, set.Variables.Count);
            Assert.AreEqual(("KEEP", "%KEEP%;"), (set.Variables[0].Name, set.Variables[0].Values));
            Assert.IsFalse(set.Variables.Contains(original));
            CollectionAssert.AreEquivalent(
                new[]
                {
                    ("KEEP", "%KEEP%;", type),
                    ("TMP", "other old", otherType),
                    ("NEW", "other new", otherType),
                    ("OTHER", "untouched", otherType),
                },
                vm.AppliedVariables.Select(variable => (variable.Name, variable.Values, variable.ParentType)).ToArray());
            Assert.AreEqual(3, other.Count);
            Assert.AreEqual("other old", other["TMP"]);
            Assert.AreEqual("other new", other["NEW"]);
            Assert.AreEqual("untouched", other["OTHER"]);
            CollectionAssert.AreEqual(
                new[] { (hive, "Delete", "TMP"), (hive, "Write", "NEW") },
                fixture.Environment.Operations.Where(operation => operation.Operation is "Delete" or "Write")
                    .Select(operation => (operation.Hive, operation.Operation, operation.Name)).ToArray());
            Assert.AreEqual(((object)"%NEW%;;", RegistryValueKind.ExpandString), fixture.Environment.Operations.Single(operation => operation.Operation == "Write").Value);
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            Assert.AreEqual(1, fixture.Work.RefreshReceiptCount);
            Assert.AreEqual(1, fixture.Environment.Notifications.Count);
            Assert.AreEqual(2, fixture.Logger.Entries.Count);
            Assert.AreSame(failure, fixture.Logger.Entries[0].Exception);
            Assert.AreEqual(0, fixture.Service.Writes.Single().Length);
            Assert.IsTrue(fixture.Work.IsQuiescent);
        }

        [TestMethod]
        public async Task EditInactiveProfile_ChangesOwnedItemButDoesNotPropagateEnvironment()
        {
            using var fixture = new EnvironmentVariablesFixture();
            var profile = Profile("Inactive", false, "TMP", "old");
            fixture.Environment.User["TMP"] = "user";
            fixture.Service.Read = () => new() { profile };
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            var original = profile.Variables[0];
            fixture.Environment.Operations.Clear();

            vm.EditVariable(original, new Variable("NEW", "new;tail", VariablesSetType.Profile), profile);

            Assert.AreSame(original, profile.Variables.Single());
            Assert.AreEqual(("NEW", "new;tail"), (original.Name, original.Values));
            Assert.AreEqual("user", fixture.Environment.User["TMP"]);
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            CollectionAssert.AreEqual(new[] { VariablesSetType.Profile }, fixture.Telemetry.Changed.ToArray());
            await fixture.Work.CompleteActionAsync(0);
            Assert.AreEqual(0, fixture.Environment.Operations.Count);
            Assert.AreEqual(0, fixture.Environment.Notifications.Count);
            fixture.Work.DrainRefreshes();
            Assert.AreEqual(("TMP", "user"), (vm.AppliedVariables.Single().Name, vm.AppliedVariables.Single().Values));
            await fixture.Work.CompleteSaveAsync(0);
            Assert.AreSame(profile, fixture.Service.Writes.Single().Single());
        }

        [TestMethod]
        public async Task AddDisabledEmptyProfile_PersistsThenRealEnableCallbackAppliesSubscribedObject()
        {
            using var fixture = new EnvironmentVariablesFixture();
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            var profile = new ProfileVariablesSet(Guid.NewGuid(), "Empty");
            fixture.Environment.Operations.Clear();

            vm.AddProfile(profile);

            Assert.AreSame(profile, vm.Profiles.Single());
            Assert.IsTrue(profile.Valid);
            Assert.IsNull(vm.AppliedProfile);
            Assert.AreEqual(0, fixture.Environment.Operations.Count);
            Assert.AreEqual(0, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            await fixture.Work.CompleteSaveAsync(0);
            Assert.AreSame(profile, fixture.Service.Writes.Single().Single());

            profile.IsEnabled = true;

            Assert.AreSame(profile, vm.AppliedProfile);
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(2, fixture.Work.SaveCount);
            CollectionAssert.AreEqual(EnabledTelemetry, fixture.Telemetry.Enabled.ToArray());
            await fixture.Work.CompleteActionAsync(0);
            Assert.AreEqual(1, fixture.Environment.Notifications.Count);
            Assert.IsFalse(fixture.Environment.Operations.Any(x => x.Operation is "Write" or "Delete"));
            fixture.Work.DrainRefreshes();
        }

        [DataTestMethod]
        [DataRow("valid", EnvironmentState.EnvironmentMessageReceived)]
        [DataRow("name", EnvironmentState.ProfileNameInvalid)]
        [DataRow("variable", EnvironmentState.ProfileNotApplicable)]
        public async Task AddEnabledProfile_UnsetsPreviousBeforeValidatingAndKeepsRejectedMember(string validity, EnvironmentState expected)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var old = LoadActive(fixture, out var vm);
            fixture.Environment.User["TMP_PowerToys_Old"] = "original";
            vm.EnvironmentState = EnvironmentState.EnvironmentMessageReceived;
            var added = Profile(validity == "name" ? string.Empty : "Added", true, "NEW", validity == "variable" ? "bad\0" : "new");

            vm.AddProfile(added);

            CollectionAssert.AreEqual(new[] { old, added }, vm.Profiles.ToArray());
            Assert.IsFalse(old.IsEnabled);
            Assert.AreEqual(validity == "valid", added.IsEnabled);
            Assert.AreSame(validity == "valid" ? added : null, vm.AppliedProfile);
            Assert.AreEqual(expected, vm.EnvironmentState);
            Assert.AreEqual(validity == "valid" ? 2 : 1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            Assert.AreEqual(0, fixture.Telemetry.Enabled.Count);
            Assert.AreEqual("override", fixture.Environment.User["TMP"]);
            await fixture.Work.CompleteActionAsync(0);
            Assert.AreEqual("original", fixture.Environment.User["TMP"]);
            Assert.IsFalse(fixture.Environment.User.ContainsKey("TMP_PowerToys_Old"));
            if (validity == "valid")
            {
                await fixture.Work.CompleteActionAsync(1);
                Assert.AreEqual("new", fixture.Environment.User["NEW"]);
            }
            else
            {
                Assert.IsFalse(fixture.Environment.User.ContainsKey("NEW"));
            }

            fixture.Work.DrainRefreshes();
            await fixture.Work.CompleteSaveAsync(0);
            CollectionAssert.AreEqual(new[] { old, added }, fixture.Service.Writes.Single());
        }

        [DataTestMethod]
        [DataRow("active")]
        [DataRow("disabled")]
        [DataRow("enabled-noncurrent")]
        public async Task RemoveProfile_ChosenMembershipAndEnabledFlagDetermineCurrentUnapply(string selection)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var active = Profile("Active", true, "TMP", "override");
            active.Variables.Add(new Variable("PATH", "profile-path", VariablesSetType.Profile));
            var other = Profile("Other", selection == "enabled-noncurrent", "OTHER", "other-value");
            fixture.Environment.User["TMP"] = "override";
            fixture.Environment.User["TMP_PowerToys_Active"] = "original";
            fixture.Environment.User["PATH"] = "profile-path";
            fixture.Environment.User["PATH_PowerToys_Active"] = "user-path";
            fixture.Environment.User["OTHER"] = "other-value";
            fixture.Environment.Machine["Path"] = "system-path";
            fixture.Service.Read = () => new() { active, other };
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            Assert.AreSame(active, vm.AppliedProfile);
            var selected = selection == "active" ? active : other;
            var removesCurrentState = selection != "disabled";
            fixture.Environment.Operations.Clear();

            vm.RemoveProfile(selected);

            Assert.AreSame(selection == "active" ? other : active, vm.Profiles.Single());
            Assert.AreSame(removesCurrentState ? null : active, vm.AppliedProfile);
            Assert.AreEqual(!removesCurrentState, active.IsEnabled);
            Assert.AreEqual(selection == "enabled-noncurrent", other.IsEnabled);
            Assert.AreEqual(removesCurrentState ? 1 : 0, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            Assert.AreEqual(0, fixture.Telemetry.Enabled.Count);
            Assert.AreEqual("override", fixture.Environment.User["TMP"]);
            Assert.AreEqual("profile-path", fixture.Environment.User["PATH"]);
            if (removesCurrentState)
            {
                await fixture.Work.CompleteActionAsync(0);
                Assert.AreEqual("original", fixture.Environment.User["TMP"]);
                Assert.AreEqual("user-path", fixture.Environment.User["PATH"]);
                Assert.IsFalse(fixture.Environment.User.ContainsKey("TMP_PowerToys_Active"));
                Assert.IsFalse(fixture.Environment.User.ContainsKey("PATH_PowerToys_Active"));
                CollectionAssert.AreEqual(
                    ActiveProfileDeletes,
                    fixture.Environment.Operations.Where(x => x.Operation == "Delete").Select(x => x.Name).ToArray());
                fixture.Work.DrainRefreshes();
                Assert.AreEqual("system-path;user-path", vm.AppliedVariables.Single(x => x.ParentType == VariablesSetType.Path).Values);
                Assert.AreEqual("original", vm.AppliedVariables.Single(x => x.Name == "TMP").Values);
                Assert.IsFalse(vm.AppliedVariables.Any(x => x.ParentType == VariablesSetType.Profile || x.Name.EndsWith("_PowerToys_Active", StringComparison.Ordinal)));
            }
            else
            {
                Assert.AreEqual(0, fixture.Environment.Operations.Count);
                Assert.AreEqual("original", fixture.Environment.User["TMP_PowerToys_Active"]);
                Assert.AreEqual("system-path;profile-path", vm.AppliedVariables.Single(x => x.ParentType == VariablesSetType.Path).Values);
            }

            Assert.AreEqual("other-value", fixture.Environment.User["OTHER"]);
            await fixture.Work.CompleteSaveAsync(0);
            Assert.AreSame(selection == "active" ? other : active, fixture.Service.Writes.Single().Single());
        }

        [DataTestMethod]
        [DataRow(true, false)]
        [DataRow(false, true)]
        [DataRow(true, true)]
        public async Task EnabledUpdate_ValidatesOldCollectionButDeferredApplyReadsReplacement(bool oldValid, bool newValid)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var existing = Profile("Test", false, "OLD", oldValid ? "old" : "bad\0");
            fixture.Service.Read = () => new() { existing };
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            vm.EnvironmentState = EnvironmentState.EnvironmentMessageReceived;
            var edited = Profile("Test", true, "NEW", newValid ? "new" : "bad\0");
            edited.Id = existing.Id;

            vm.UpdateProfile(edited);

            Assert.AreSame(edited.Variables, existing.Variables);
            Assert.AreEqual(oldValid, existing.IsEnabled);
            Assert.AreEqual(oldValid ? 1 : 0, fixture.Work.ActionCount);
            Assert.AreSame(oldValid ? existing : null, vm.AppliedProfile);
            Assert.AreEqual(oldValid ? EnvironmentState.EnvironmentMessageReceived : EnvironmentState.ProfileNotApplicable, vm.EnvironmentState);
            CollectionAssert.AreEqual(EnabledTelemetry, fixture.Telemetry.Enabled.ToArray());
            Assert.AreEqual(0, fixture.Environment.Notifications.Count);

            if (oldValid)
            {
                await fixture.Work.CompleteActionAsync(0);
                Assert.IsFalse(fixture.Environment.User.ContainsKey("OLD"));
                Assert.AreEqual(newValid, fixture.Environment.User.ContainsKey("NEW"));
                if (newValid)
                {
                    Assert.AreEqual("new", fixture.Environment.User["NEW"]);
                }
                else
                {
                    Assert.IsTrue(fixture.Logger.Entries.Any(x => x.Message == "Failed to set profile variable."));
                }

                Assert.AreEqual(1, fixture.Environment.Notifications.Count);
                Assert.AreEqual(1, fixture.Work.RefreshReceiptCount);
                fixture.Work.DrainRefreshes();
            }
        }

        [DataTestMethod]
        [DataRow(false, false, "new", null)]
        [DataRow(true, false, null, null)]
        [DataRow(false, true, "new", "after-original")]
        [DataRow(true, true, "after-original", null)]
        public async Task ActiveUpdate_DeferredUnapplyUsesNewNameAndVariables(
            bool applyFirst,
            bool hasNewBackup,
            string? expectedNewValue,
            string? expectedNewBackup)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var old = Profile("Before", true, "OLD", "override");
            fixture.Environment.User["OLD"] = "override";
            fixture.Environment.User["OLD_PowerToys_Before"] = "original";
            fixture.Service.Read = () => new() { old };
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            var edited = Profile("After", true, "NEW", "new");
            edited.Id = old.Id;
            if (hasNewBackup)
            {
                fixture.Environment.User["NEW_PowerToys_After"] = "after-original";
            }

            vm.UpdateProfile(edited);

            Assert.AreEqual(2, fixture.Work.ActionCount);
            Assert.AreSame(old, vm.AppliedProfile);
            await fixture.Work.CompleteActionAsync(applyFirst ? 1 : 0);
            await fixture.Work.CompleteActionAsync(applyFirst ? 0 : 1);
            Assert.AreEqual("override", fixture.Environment.User["OLD"]);
            Assert.AreEqual("original", fixture.Environment.User["OLD_PowerToys_Before"]);
            Assert.AreEqual(expectedNewValue is not null, fixture.Environment.User.ContainsKey("NEW"));
            if (expectedNewValue is not null)
            {
                Assert.AreEqual(expectedNewValue, fixture.Environment.User["NEW"]);
            }

            Assert.AreEqual(expectedNewBackup is not null, fixture.Environment.User.ContainsKey("NEW_PowerToys_After"));
            if (expectedNewBackup is not null)
            {
                Assert.AreEqual(expectedNewBackup, fixture.Environment.User["NEW_PowerToys_After"]);
            }

            Assert.IsFalse(fixture.Environment.Operations.Any(x => x.Operation == "Delete" && x.Name == "OLD"));
            Assert.AreEqual(2, fixture.Work.RefreshReceiptCount);
            fixture.Work.DrainRefreshes();
        }

        [DataTestMethod]
        [DataRow("name", EnvironmentState.ProfileNameInvalid)]
        [DataRow("variable", EnvironmentState.ProfileNotApplicable)]
        [DataRow("mismatch", EnvironmentState.ChangedOnStartup)]
        public async Task ReloadRejectedEnabled_UnsetsPreviousThroughSubscribedFalseCallback(string rejection, EnvironmentState expected)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var old = LoadActive(fixture, out var vm);
            fixture.Environment.User["TMP_PowerToys_Old"] = "original";
            var rejected = Profile(rejection == "name" ? string.Empty : "New", true, "TMP", rejection == "variable" ? "bad\0" : "different");
            var later = Profile("Later", true, "LATER", "value");
            fixture.Service.Read = () => new() { rejected, later };

            vm.LoadEnvironmentVariables();

            Assert.IsNull(vm.AppliedProfile);
            Assert.IsFalse(old.IsEnabled);
            Assert.IsFalse(rejected.IsEnabled);
            Assert.IsTrue(later.IsEnabled);
            Assert.AreEqual(expected, vm.EnvironmentState);
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            CollectionAssert.AreEqual(DisabledTelemetry, fixture.Telemetry.Enabled.ToArray());
            Assert.AreEqual("override", fixture.Environment.User["TMP"]);
            Assert.IsTrue(fixture.Logger.Entries.All(x => x.Message != "Failed to load profiles.json file"));

            await fixture.Work.CompleteActionAsync(0);
            Assert.AreEqual("original", fixture.Environment.User["TMP"]);
            Assert.IsFalse(fixture.Environment.User.ContainsKey("TMP_PowerToys_Old"));
            fixture.Work.DrainRefreshes();
            Assert.AreEqual("original", vm.AppliedVariables.Single(x => x.Name == "TMP").Values);
            Assert.AreEqual(expected, vm.EnvironmentState);
            await fixture.Work.CompleteSaveAsync(0);
            CollectionAssert.AreEqual(new[] { rejected, later }, fixture.Service.Writes.Single());
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void ReloadNoEnabledOrReadFailure_RetainsOldReferenceAndWarning(bool fail)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var old = LoadActive(fixture, out var vm);
            var failure = new InvalidOperationException("read failed");
            vm.EnvironmentState = EnvironmentState.EnvironmentMessageReceived;
            fixture.Service.Read = () => fail ? throw failure : new();

            vm.LoadEnvironmentVariables();

            Assert.AreSame(old, vm.AppliedProfile);
            Assert.IsTrue(old.IsEnabled);
            Assert.AreEqual(EnvironmentState.EnvironmentMessageReceived, vm.EnvironmentState);
            Assert.AreEqual(0, vm.Profiles.Count);
            Assert.AreEqual(0, fixture.Work.ActionCount);
            Assert.AreEqual(0, fixture.Work.SaveCount);
            Assert.AreEqual(0, fixture.Telemetry.Enabled.Count);
            Assert.AreEqual(fail ? 1 : 0, fixture.Logger.Entries.Count);
            if (fail)
            {
                Assert.AreSame(failure, fixture.Logger.Entries.Single().Exception);
                Assert.AreEqual("Failed to load profiles.json file", fixture.Logger.Entries.Single().Message);
            }
        }

        [TestMethod]
        public async Task ReloadAcceptedReplacement_LeavesOldSubscriptionAbleToUnsetNewActive()
        {
            using var fixture = new EnvironmentVariablesFixture();
            var old = LoadActive(fixture, out var vm);
            var replacement = Profile("New", true, "TMP", "override");
            var later = Profile("Later", true, "OTHER", "not present");
            fixture.Service.Read = () => new() { replacement, later };

            vm.LoadEnvironmentVariables();

            Assert.AreSame(replacement, vm.AppliedProfile);
            Assert.AreEqual(EnvironmentState.Unchanged, vm.EnvironmentState);
            Assert.IsTrue(old.IsEnabled);
            Assert.IsTrue(later.IsEnabled);
            Assert.AreEqual(0, fixture.Work.ActionCount);
            Assert.AreEqual(0, fixture.Work.SaveCount);
            old.IsEnabled = false;
            Assert.IsNull(vm.AppliedProfile);
            Assert.IsFalse(replacement.IsEnabled);
            Assert.IsTrue(later.IsEnabled);
            Assert.AreEqual(1, fixture.Work.ActionCount);
            CollectionAssert.AreEqual(DisabledTelemetry, fixture.Telemetry.Enabled.ToArray());
            await fixture.Work.CompleteActionAsync(0);
            Assert.IsFalse(fixture.Environment.User.ContainsKey("TMP"));
            fixture.Work.DrainRefreshes();
        }

        [TestMethod]
        public async Task Save_ReadsLiveProfilesAtExecutionAndWriteFailureOnlyLogs()
        {
            using var fixture = new EnvironmentVariablesFixture();
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            var first = Profile("First", false, "A", "1");
            vm.AddProfile(first);
            var replacement = Profile("Replacement", false, "B", "2");
            vm.Profiles = new ObservableCollection<ProfileVariablesSet> { replacement };
            var failure = new InvalidOperationException("write failed");
            fixture.Service.WriteFailure = failure;

            await fixture.Work.CompleteSaveAsync(0);

            CollectionAssert.AreEqual(new[] { replacement }, fixture.Service.Writes.Single());
            Assert.AreSame(failure, fixture.Logger.Entries.Single().Exception);
            Assert.AreEqual("Failed to save to profiles.json file", fixture.Logger.Entries.Single().Message);
            Assert.AreEqual(EnvironmentState.Unchanged, vm.EnvironmentState);
            Assert.AreEqual(1, fixture.Work.SaveCount);
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task DeleteDefault_RemovesModelImmediatelyButFailedWriteCanReappearOnRefresh(bool failDelete)
        {
            using var fixture = new EnvironmentVariablesFixture();
            fixture.Environment.User["TMP"] = "user";
            fixture.Environment.Machine["TMP"] = "system";
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            var variable = vm.UserDefaultSet.Variables.Single();
            fixture.Environment.BeforeOperation = (operation, hive, name) =>
            {
                if (failDelete && operation == "Delete")
                {
                    throw new InvalidOperationException("delete failed");
                }
            };

            vm.DeleteVariable(variable, null!);

            Assert.AreEqual(0, vm.UserDefaultSet.Variables.Count);
            Assert.AreEqual("user", fixture.Environment.User["TMP"]);
            await fixture.Work.CompleteActionAsync(0);
            fixture.Work.DrainRefreshes();
            Assert.AreEqual(failDelete ? 1 : 0, vm.UserDefaultSet.Variables.Count);
            Assert.AreEqual("system", fixture.Environment.Machine["TMP"]);
            Assert.AreEqual(failDelete ? VariablesSetType.Duplicate : VariablesSetType.System, vm.AppliedVariables.Single().ParentType);
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task EditVariable_NotificationFaultPreservesCommittedStateAndAttemptsRefresh(bool acceptRefresh)
        {
            using var fixture = new EnvironmentVariablesFixture();
            fixture.Environment.User["TMP"] = "old";
            fixture.Environment.User["KEEP"] = "user-sentinel";
            fixture.Environment.Machine["MACHINE_ONLY"] = "machine-sentinel";
            var machineBefore = fixture.Environment.Machine.ToArray();
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            var original = vm.UserDefaultSet.Variables.Single(variable => variable.Name == "TMP");
            var previousProjection = vm.AppliedVariables;
            var previousProjectedVariable = previousProjection.Single(variable => variable.Name == "TMP");
            const string raw = "%ROOT%;tail";
            const string expanded = @"C:\Expanded;tail";
            fixture.Environment.Expand = value => value == raw ? expanded : value;
            fixture.Work.AcceptRefresh = acceptRefresh;
            var failure = new InvalidOperationException("Edit notification failed after committed write");
            var notifyAttempts = 0;
            fixture.Environment.BeforeNotify = () =>
            {
                notifyAttempts++;
                Assert.AreEqual(raw, fixture.Environment.User["TMP"]);
                Assert.IsTrue(fixture.Environment.Keys.All(key => key.IsDisposed));
                throw failure;
            };
            fixture.Environment.Operations.Clear();

            vm.EditVariable(original, new Variable("TMP", raw, VariablesSetType.User), null!);

            Assert.AreEqual(("TMP", raw), (original.Name, original.Values));
            CollectionAssert.AreEqual(EditedListEntries, original.ValuesList.Select(item => item.Text).ToArray());
            Assert.AreEqual("old", fixture.Environment.User["TMP"]);
            Assert.AreEqual(0, fixture.Environment.Operations.Count);
            Assert.AreSame(previousProjection, vm.AppliedVariables);
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            Assert.AreEqual(0, fixture.Work.RefreshReceiptCount);

            var observed = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => fixture.Work.CompleteActionAsync(0));

            Assert.AreSame(failure, observed);
            Assert.AreEqual(1, notifyAttempts);
            Assert.AreEqual(raw, fixture.Environment.User["TMP"]);
            var write = fixture.Environment.Operations.Single(operation => operation.Operation == "Write");
            Assert.AreEqual((RegistryHive.CurrentUser, "TMP"), (write.Hive, write.Name));
            Assert.AreEqual(((object)raw, RegistryValueKind.ExpandString), write.Value);
            Assert.IsFalse(fixture.Environment.Operations.Any(operation => operation.Operation == "Delete"));
            Assert.AreEqual(0, fixture.Environment.Notifications.Count);
            Assert.IsTrue(fixture.Environment.Keys.All(key => key.IsDisposed));
            Assert.AreEqual(0, fixture.Logger.Entries.Count);
            Assert.AreEqual(1, fixture.Work.RefreshReceiptCount, "Faulted Edit must still attempt the original unconditional refresh.");
            Assert.AreSame(previousProjection, vm.AppliedVariables);
            Assert.AreEqual("old", previousProjectedVariable.Values);

            fixture.Work.DrainRefreshes();
            await fixture.Work.CompleteSaveAsync(0);

            if (acceptRefresh)
            {
                Assert.AreSame(previousProjection, vm.AppliedVariables);
                Assert.AreEqual(expanded, vm.AppliedVariables.Single(variable => variable.Name == "TMP").Values);
            }
            else
            {
                Assert.AreSame(previousProjection, vm.AppliedVariables);
                Assert.AreSame(previousProjectedVariable, vm.AppliedVariables.Single(variable => variable.Name == "TMP"));
                Assert.AreEqual("old", previousProjectedVariable.Values);
            }

            Assert.AreEqual(raw, original.Values);
            Assert.AreEqual(raw, vm.UserDefaultSet.Variables.Single(variable => variable.Name == "TMP").Values);
            Assert.AreEqual(raw, fixture.Environment.User["TMP"]);
            Assert.AreEqual("user-sentinel", fixture.Environment.User["KEEP"]);
            CollectionAssert.AreEquivalent(machineBefore, fixture.Environment.Machine.ToArray());
            Assert.AreEqual(1, fixture.Environment.Operations.Count(operation => operation.Operation == "Write"));
            Assert.AreEqual(1, notifyAttempts);
            Assert.AreEqual(0, fixture.Environment.Notifications.Count);
            Assert.AreEqual(0, fixture.Service.Writes.Single().Length);
            Assert.AreEqual(VariablesSetType.User, fixture.Telemetry.Changed.Single());
            Assert.AreEqual(0, fixture.Telemetry.Enabled.Count);
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            Assert.AreEqual(1, fixture.Work.RefreshReceiptCount);
            Assert.IsTrue(fixture.Work.IsQuiescent);
        }

        [TestMethod]
        public async Task FaultedApply_StillAttemptsRejectedRefreshEnqueue()
        {
            using var fixture = new EnvironmentVariablesFixture();
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            fixture.Work.AcceptRefresh = false;
            var failure = new InvalidOperationException("notify failed");
            fixture.Environment.BeforeNotify = () => throw failure;
            vm.AddProfile(Profile("Test", true, "TMP", "new"));

            var observed = await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => fixture.Work.CompleteActionAsync(0));

            Assert.AreSame(failure, observed);
            Assert.AreEqual(1, fixture.Work.RefreshReceiptCount);
            Assert.AreEqual(0, vm.AppliedVariables.Count);
            Assert.AreEqual("new", fixture.Environment.User["TMP"]);
            fixture.Work.DrainRefreshes();
            Assert.AreEqual(0, vm.AppliedVariables.Count);
        }

        [TestMethod]
        public void Ownership_LoadMarksDirectAndExactBackupNamesButNotUnrelatedLookalikes()
        {
            using var fixture = new EnvironmentVariablesFixture();
            fixture.Environment.User["tmp"] = "OVERRIDE";
            fixture.Environment.User["TMP_PowerToys_Old"] = "original";
            fixture.Environment.User["TMP_PowerToys_Other"] = "unrelated";
            var old = Profile("Old", true, "TMP", "override");
            var vm = fixture.CreateViewModel();
            fixture.Service.Read = () => new();
            vm.AppliedProfile = old;

            vm.LoadEnvironmentVariables();

            Assert.IsFalse(vm.IsElevated);
            Assert.IsTrue(vm.UserDefaultSet.Variables.Single(x => x.Name == "tmp").IsAppliedFromProfile);
            var backup = vm.UserDefaultSet.Variables.Single(x => x.Name == "TMP_PowerToys_Old");
            Assert.IsTrue(backup.IsAppliedFromProfile);
            Assert.IsFalse(backup.IsEditable);
            Assert.IsFalse(vm.UserDefaultSet.Variables.Single(x => x.Name == "TMP_PowerToys_Other").IsAppliedFromProfile);
        }

        [DataTestMethod]
        [DataRow("S", "U", "S;U")]
        [DataRow("S", "", "S;")]
        [DataRow("", "U", ";U")]
        [DataRow("", "", ";")]
        [DataRow("S", null, "S")]
        public void Projection_PathUsesSystemFirstAndPreservesMissingAndEmptyUser(string system, string? user, string expected)
        {
            var systemVariable = new Variable("Path", system, VariablesSetType.System);
            var users = user == null ? Array.Empty<Variable>() : new[] { new Variable("PATH", user, VariablesSetType.User) };
            var result = MainViewModel.BuildAppliedVariables(null!, users, new[] { systemVariable }, value => value);

            Assert.AreEqual(1, result.Count);
            Assert.AreEqual(("Path", expected, VariablesSetType.Path), (result[0].Name, result[0].Values, result[0].ParentType));
            Assert.AreNotSame(systemVariable, result[0]);
            Assert.AreEqual(system, systemVariable.Values);
            Assert.AreEqual(VariablesSetType.System, systemVariable.ParentType);
            if (user != null)
            {
                Assert.AreEqual(user, users[0].Values);
            }
        }

        [TestMethod]
        public void Projection_MissingSystemLeavesProfileAndUserPathWhileSystemWithoutUserDropsProfilePath()
        {
            var profile = Profile("Test", true, "PATH", "P");
            var user = new Variable("path", "U", VariablesSetType.User);
            var withoutSystem = MainViewModel.BuildAppliedVariables(profile, new[] { user }, Array.Empty<Variable>(), value => value);
            CollectionAssert.AreEqual(new[] { ("PATH", "P", VariablesSetType.Profile), ("path", "U", VariablesSetType.User) }, withoutSystem.Select(x => (x.Name, x.Values, x.ParentType)).ToArray());

            var withoutUser = MainViewModel.BuildAppliedVariables(profile, Array.Empty<Variable>(), new[] { new Variable("Path", "S", VariablesSetType.System) }, value => value);
            Assert.AreEqual(("Path", "S", VariablesSetType.Path), (withoutUser.Single().Name, withoutUser.Single().Values, withoutUser.Single().ParentType));
            Assert.AreEqual("P", profile.Variables.Single().Values);
        }

        [TestMethod]
        public void Projection_ProfilePathUsesEffectiveUserSnapshotAndRetainsBackupWithoutDeduplication()
        {
            var profile = Profile("Test", true, "PATH", "draft");
            var effective = new Variable("path", "P;;P", VariablesSetType.User);
            var backup = new Variable("PATH_PowerToys_Test", "%ROOT%", VariablesSetType.User);
            var system = new Variable("Path", "S;", VariablesSetType.System);

            var result = MainViewModel.BuildAppliedVariables(profile, new[] { effective, backup }, new[] { system }, value => value == "%ROOT%" ? @"C:\Original" : value);

            CollectionAssert.AreEqual(
                new[] { ("Path", "S;;P;;P", VariablesSetType.Path), ("PATH_PowerToys_Test", @"C:\Original", VariablesSetType.User) },
                result.Select(x => (x.Name, x.Values, x.ParentType)).ToArray());
            Assert.AreEqual("draft", profile.Variables.Single().Values);
            Assert.AreEqual("P;;P", effective.Values);
            Assert.AreEqual("%ROOT%", backup.Values);
            Assert.AreEqual("S;", system.Values);
        }

        [TestMethod]
        public void Projection_FirstTwoDuplicatesUseExpandedProfileValueAndUserNameLeavingThirdSystemRow()
        {
            var profile = Profile("Test", true, "TMP", "%ROOT%");
            var user = new Variable("tmp", "user", VariablesSetType.User);
            var system = new Variable("Tmp", "system", VariablesSetType.System);
            var expansions = new System.Collections.Generic.List<string>();

            var result = MainViewModel.BuildAppliedVariables(profile, new[] { user }, new[] { system }, value =>
            {
                expansions.Add(value);
                return value == "%ROOT%" ? @"C:\Controlled" : value;
            });

            CollectionAssert.AreEqual(new[] { ("tmp", @"C:\Controlled", VariablesSetType.Duplicate), ("Tmp", "system", VariablesSetType.System) }, result.Select(x => (x.Name, x.Values, x.ParentType)).ToArray());
            CollectionAssert.AreEqual(ExpansionInputs, expansions);
            Assert.AreEqual("%ROOT%", profile.Variables.Single().Values);
            Assert.AreEqual("user", user.Values);
            Assert.AreEqual(VariablesSetType.User, user.ParentType);
            Assert.AreEqual(VariablesSetType.System, system.ParentType);
            Assert.IsTrue(result.All(x => !ReferenceEquals(x, user) && !ReferenceEquals(x, system) && !ReferenceEquals(x, profile.Variables[0])));
        }

        [TestMethod]
        public void Projection_ComposesExpandedSystemAndEffectiveUserPathWithoutDeduplicating()
        {
            var profile = Profile("Test", true, "PATH", "%DRAFT%");
            var user = new Variable("path", "%USER%", VariablesSetType.User);
            var backup = new Variable("PATH_PowerToys_Test", "%BACKUP%", VariablesSetType.User);
            var system = new Variable("Path", "%SYSTEM%", VariablesSetType.System);
            var inputs = new System.Collections.Generic.List<string>();
            var expansions = new System.Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["%DRAFT%"] = @"C:\Ignored",
                ["%USER%"] = @"C:\User;c:/shared;C:\User",
                ["%BACKUP%"] = @"C:\Original;;C:\Original",
                ["%SYSTEM%"] = @"C:\System;C:\Shared\",
            };

            var result = MainViewModel.BuildAppliedVariables(profile, new[] { user, backup }, new[] { system }, value =>
            {
                inputs.Add(value);
                return expansions[value];
            });

            Assert.AreEqual(2, result.Count);
            Assert.AreEqual(
                @"C:\System;C:\Shared\;C:\User;c:/shared;C:\User",
                result.Single(variable => variable.ParentType == VariablesSetType.Path).Values);
            Assert.AreEqual(
                @"C:\Original;;C:\Original",
                result.Single(variable => variable.Name == "PATH_PowerToys_Test").Values);
            CollectionAssert.AreEqual(ComposedPathExpansionInputs, inputs);
            Assert.AreEqual("%DRAFT%", profile.Variables.Single().Values);
            Assert.AreEqual("%USER%", user.Values);
            Assert.AreEqual("%SYSTEM%", system.Values);
        }

        [DataTestMethod]
        [DataRow(false, "new", "original")]
        [DataRow(true, "original", "old")]
        public async Task SwitchDistinctProfiles_SharedValueAndBackupFollowWholeActionReleaseOrder(
            bool applyFirst,
            string expectedShared,
            string expectedNewBackup)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var old = Profile("Old", true, "Shared", "old");
            old.Variables.Add(new Variable("OldOnly", "old-only", VariablesSetType.Profile));
            var next = Profile("Next", false, "Shared", "new");
            next.Variables.Add(new Variable("NewOnly", "new-only", VariablesSetType.Profile));
            fixture.Environment.User["Shared"] = "old";
            fixture.Environment.User["OldOnly"] = "old-only";
            fixture.Environment.User["Shared_PowerToys_Old"] = "original";
            fixture.Service.Read = () => new() { old, next };
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();

            next.IsEnabled = true;

            Assert.IsFalse(old.IsEnabled);
            Assert.IsTrue(next.IsEnabled);
            Assert.AreSame(next, vm.AppliedProfile);
            Assert.AreEqual(2, fixture.Work.ActionCount);
            Assert.AreEqual("old", fixture.Environment.User["Shared"]);

            await fixture.Work.CompleteActionAsync(applyFirst ? 1 : 0);
            await fixture.Work.CompleteActionAsync(applyFirst ? 0 : 1);

            Assert.AreEqual(expectedShared, fixture.Environment.User["Shared"]);
            Assert.AreEqual(expectedNewBackup, fixture.Environment.User["Shared_PowerToys_Next"]);
            Assert.IsFalse(fixture.Environment.User.ContainsKey("Shared_PowerToys_Old"));
            Assert.IsFalse(fixture.Environment.User.ContainsKey("OldOnly"));
            Assert.AreEqual("new-only", fixture.Environment.User["NewOnly"]);
            Assert.AreEqual(2, fixture.Environment.Notifications.Count);
            Assert.AreEqual(2, fixture.Work.RefreshReceiptCount);
            fixture.Work.DrainRefreshes();

            CollectionAssert.AreEqual(
                new[]
                {
                    ("NewOnly", "new-only", VariablesSetType.Duplicate, false),
                    ("Shared", "new", VariablesSetType.Duplicate, false),
                    ("Shared_PowerToys_Next", expectedNewBackup, VariablesSetType.User, false),
                },
                vm.AppliedVariables.Select(x => (x.Name, x.Values, x.ParentType, x.IsAppliedFromProfile)).ToArray());
            CollectionAssert.AreEqual(
                new[] { ("NewOnly", true), ("Shared", !applyFirst), ("Shared_PowerToys_Next", true) },
                vm.UserDefaultSet.Variables.Select(x => (x.Name, x.IsAppliedFromProfile)).ToArray());
            Assert.AreSame(next, vm.AppliedProfile);
            Assert.AreEqual(0, vm.SystemDefaultSet.Variables.Count);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            await fixture.Work.CompleteSaveAsync(0);
            CollectionAssert.AreEqual(new[] { old, next }, fixture.Service.Writes.Single());
        }

        [TestMethod]
        public async Task DisableCreatedProfile_UnappliesWithoutBackupAndRefreshesOnlyUnrelatedRows()
        {
            using var fixture = new EnvironmentVariablesFixture();
            var profile = Profile("CreatedProfile", true, "Created", "profile-value");
            fixture.Environment.User["Created"] = "profile-value";
            fixture.Environment.User["UserUnrelated"] = "user-value";
            fixture.Environment.Machine["SystemUnrelated"] = "system-value";
            fixture.Service.Read = () => new() { profile };
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            Assert.AreSame(profile, vm.AppliedProfile);
            Assert.IsTrue(vm.UserDefaultSet.Variables.Single(x => x.Name == "Created").IsAppliedFromProfile);
            var previousProjection = vm.AppliedVariables;
            fixture.Environment.Operations.Clear();

            profile.IsEnabled = false;

            Assert.IsNull(vm.AppliedProfile);
            Assert.IsFalse(profile.IsEnabled);
            Assert.AreSame(profile, vm.Profiles.Single());
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            CollectionAssert.AreEqual(DisabledTelemetry, fixture.Telemetry.Enabled.ToArray());
            Assert.AreEqual("profile-value", fixture.Environment.User["Created"]);
            Assert.AreSame(previousProjection, vm.AppliedVariables);
            profile.IsEnabled = false;
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);

            await fixture.Work.CompleteActionAsync(0);

            Assert.IsFalse(fixture.Environment.User.ContainsKey("Created"));
            Assert.IsFalse(fixture.Environment.User.ContainsKey("Created_PowerToys_CreatedProfile"));
            Assert.AreEqual(1, fixture.Environment.Notifications.Count);
            var mutation = fixture.Environment.Operations.Single(x => x.Operation is "Delete" or "Write");
            Assert.AreEqual((RegistryHive.CurrentUser, "Delete", "Created"), (mutation.Hive, mutation.Operation, mutation.Name));
            Assert.AreSame(previousProjection, vm.AppliedVariables);
            fixture.Work.DrainRefreshes();
            CollectionAssert.AreEqual(
                new[]
                {
                    ("UserUnrelated", "user-value", VariablesSetType.User, false),
                    ("SystemUnrelated", "system-value", VariablesSetType.System, false),
                },
                vm.AppliedVariables.Select(x => (x.Name, x.Values, x.ParentType, x.IsAppliedFromProfile)).ToArray());
            Assert.AreEqual(1, fixture.Environment.User.Count);
            Assert.AreEqual("user-value", fixture.Environment.User["UserUnrelated"]);
            Assert.AreEqual(1, fixture.Environment.Machine.Count);
            Assert.AreEqual("system-value", fixture.Environment.Machine["SystemUnrelated"]);
            await fixture.Work.CompleteSaveAsync(0);
            Assert.AreSame(profile, fixture.Service.Writes.Single().Single());
            Assert.IsFalse(fixture.Service.Writes.Single().Single().IsEnabled);
        }

        [TestMethod]
        public async Task AuthorEnabledProfile_RetainsBothSpecifiedVariablesThroughApplyAndScheduledSave()
        {
            using var fixture = new EnvironmentVariablesFixture();
            fixture.Environment.User["Unrelated"] = "kept";
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            var profile = new ProfileVariablesSet(Guid.NewGuid(), "Test_profile_2");
            VariableEditorState.AddProfileVariable(profile, true, "profile_2_variable_1", "profile_2_value_1", Array.Empty<object>());
            VariableEditorState.AddProfileVariable(profile, true, "profile_2_variable_2", "profile_2_value_2", Array.Empty<object>());
            profile.IsEnabled = true;
            var expected = new[]
            {
                ("profile_2_variable_1", "profile_2_value_1"),
                ("profile_2_variable_2", "profile_2_value_2"),
            };

            vm.AddProfile(profile);

            Assert.AreSame(profile, vm.Profiles.Single());
            Assert.AreSame(profile, vm.AppliedProfile);
            CollectionAssert.AreEqual(expected, profile.Variables.Select(x => (x.Name, x.Values)).ToArray());
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            Assert.AreEqual(1, fixture.Environment.User.Count);
            await fixture.Work.CompleteActionAsync(0);
            Assert.AreEqual("profile_2_value_1", fixture.Environment.User["profile_2_variable_1"]);
            Assert.AreEqual("profile_2_value_2", fixture.Environment.User["profile_2_variable_2"]);
            Assert.AreEqual("kept", fixture.Environment.User["Unrelated"]);
            fixture.Work.DrainRefreshes();
            CollectionAssert.AreEqual(
                new[]
                {
                    ("profile_2_variable_1", "profile_2_value_1", VariablesSetType.Duplicate),
                    ("profile_2_variable_2", "profile_2_value_2", VariablesSetType.Duplicate),
                    ("Unrelated", "kept", VariablesSetType.User),
                },
                vm.AppliedVariables.Select(x => (x.Name, x.Values, x.ParentType)).ToArray());
            await fixture.Work.CompleteSaveAsync(0);
            var saved = fixture.Service.Writes.Single().Single();
            Assert.AreSame(profile, saved);
            Assert.AreEqual("Test_profile_2", saved.Name);
            Assert.IsTrue(saved.IsEnabled);
            CollectionAssert.AreEqual(expected, saved.Variables.Select(x => (x.Name, x.Values)).ToArray());
        }

        [TestMethod]
        public async Task EditInactiveWholeProfile_PreservesIdentityAndExistingChildWhileSavingAddedVariableAndExactPath()
        {
            using var fixture = new EnvironmentVariablesFixture();
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            var original = Profile("Test_profile_1", false, "Existing", "keep");
            var existingChild = original.Variables.Single();
            existingChild.ApplyToSystem = true;
            var id = original.Id;
            var icon = original.IconPath;
            vm.AddProfile(original);
            await fixture.Work.CompleteSaveAsync(0);
            Assert.AreEqual(1, fixture.Service.Writes.Single().Single().Variables.Count);
            var draft = original.Clone();
            Assert.AreNotSame(original.Variables, draft.Variables);
            Assert.AreSame(existingChild, draft.Variables.Single());
            VariableEditorState.AddProfileVariable(draft, true, "profile_1_variable_1", "profile_1_value_1", Array.Empty<object>());
            VariableEditorState.AddProfileVariable(draft, true, "PATH", "path1;path2;path3", Array.Empty<object>());
            Assert.AreEqual(1, original.Variables.Count);
            fixture.Environment.Operations.Clear();

            vm.UpdateProfile(draft);

            Assert.AreSame(original, vm.Profiles.Single());
            Assert.AreNotSame(draft, vm.Profiles.Single());
            Assert.AreSame(draft.Variables, original.Variables);
            Assert.AreSame(existingChild, original.Variables[0]);
            Assert.AreEqual((id, "Test_profile_1", false, VariablesSetType.Profile, icon), (original.Id, original.Name, original.IsEnabled, original.Type, original.IconPath));
            Assert.IsTrue(existingChild.ApplyToSystem);
            Assert.AreEqual("keep", existingChild.Values);
            Assert.IsNull(vm.AppliedProfile);
            Assert.AreEqual(0, fixture.Work.ActionCount);
            Assert.AreEqual(0, fixture.Environment.Operations.Count);
            Assert.AreEqual(0, fixture.Environment.Notifications.Count);
            Assert.AreEqual(3, fixture.Work.SaveCount);
            var expected = new[]
            {
                ("Existing", "keep"),
                ("profile_1_variable_1", "profile_1_value_1"),
                ("PATH", "path1;path2;path3"),
            };
            CollectionAssert.AreEqual(expected, original.Variables.Select(x => (x.Name, x.Values)).ToArray());
            CollectionAssert.AreEqual(AuthoredPathEntries, original.Variables[2].ValuesList.Select(x => x.Text).ToArray());
            await fixture.Work.CompleteSaveAsync(1);
            await fixture.Work.CompleteSaveAsync(2);
            Assert.AreEqual(3, fixture.Service.Writes.Count);
            foreach (var write in fixture.Service.Writes.Skip(1))
            {
                var saved = write.Single();
                Assert.AreSame(original, saved);
                Assert.AreEqual((id, "Test_profile_1", false), (saved.Id, saved.Name, saved.IsEnabled));
                CollectionAssert.AreEqual(expected, saved.Variables.Select(x => (x.Name, x.Values)).ToArray());
                CollectionAssert.AreEqual(AuthoredPathEntries, saved.Variables[2].ValuesList.Select(x => x.Text).ToArray());
                Assert.AreSame(existingChild, saved.Variables[0]);
                Assert.IsTrue(saved.Variables[0].ApplyToSystem);
            }
        }

        [TestMethod]
        public async Task UpdateProfile_MissingIdDoesNotUpsertAndSchedulesUnchangedMembershipSave()
        {
            using var fixture = new EnvironmentVariablesFixture();
            var original = Profile("Existing", false, "KEEP", "keep-value");
            original.Id = new Guid("11111111-1111-1111-1111-111111111111");
            var child = original.Variables.Single();
            child.ApplyToSystem = true;
            fixture.Service.Read = () => new() { original };
            fixture.Environment.User["UNRELATED"] = "user-value";
            var vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            var profiles = vm.Profiles;
            var variables = original.Variables;
            var valuesList = child.ValuesList;
            var projection = vm.AppliedVariables;
            var draft = Profile("Missing", false, "REPLACE", "replacement");
            draft.Id = new Guid("22222222-2222-2222-2222-222222222222");
            fixture.Environment.Operations.Clear();

            vm.UpdateProfile(draft);

            Assert.AreSame(profiles, vm.Profiles);
            Assert.AreEqual(1, vm.Profiles.Count);
            Assert.AreSame(original, vm.Profiles.Single());
            Assert.IsFalse(vm.Profiles.Any(x => x.Id == draft.Id));
            Assert.AreEqual((new Guid("11111111-1111-1111-1111-111111111111"), "Existing", false), (original.Id, original.Name, original.IsEnabled));
            Assert.AreSame(variables, original.Variables);
            Assert.AreSame(child, original.Variables.Single());
            Assert.AreEqual(("KEEP", "keep-value", VariablesSetType.Profile, true), (child.Name, child.Values, child.ParentType, child.ApplyToSystem));
            Assert.AreSame(valuesList, child.ValuesList);
            Assert.IsNull(vm.AppliedProfile);
            Assert.AreSame(projection, vm.AppliedVariables);
            Assert.AreEqual(0, fixture.Work.ActionCount);
            Assert.AreEqual(0, fixture.Work.RefreshReceiptCount);
            Assert.AreEqual(0, fixture.Environment.Operations.Count);
            Assert.AreEqual(0, fixture.Environment.Notifications.Count);
            Assert.AreEqual("user-value", fixture.Environment.User["UNRELATED"]);
            Assert.AreEqual(0, fixture.Telemetry.Enabled.Count);
            Assert.AreEqual(0, fixture.Telemetry.Changed.Count);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            Assert.AreEqual(0, fixture.Service.Writes.Count);

            await fixture.Work.CompleteSaveAsync(0);

            var saved = fixture.Service.Writes.Single().Single();
            Assert.AreSame(original, saved);
            Assert.AreEqual((new Guid("11111111-1111-1111-1111-111111111111"), "Existing", false), (saved.Id, saved.Name, saved.IsEnabled));
            Assert.AreSame(variables, saved.Variables);
            Assert.AreSame(child, saved.Variables.Single());
            Assert.AreEqual(("KEEP", "keep-value", VariablesSetType.Profile, true), (saved.Variables[0].Name, saved.Variables[0].Values, saved.Variables[0].ParentType, saved.Variables[0].ApplyToSystem));
            Assert.AreEqual(0, fixture.Environment.Operations.Count);
            Assert.AreEqual(0, fixture.Environment.Notifications.Count);
            Assert.IsTrue(fixture.Work.IsQuiescent);
        }

        [TestMethod]
        public async Task AuthorEnabledProfile_ScheduledRealJsonReconstructsFreshManagedVmWithoutReapplying()
        {
            using var fixture = new EnvironmentVariablesFixture();
            var files = new EnvironmentVariablesFixture.ScriptedProfileFileSystem();
            using var service = new EnvironmentVariablesService(files);
            files.Files[service.ProfilesJsonFilePath] = "[]";
            fixture.Environment.User["Unrelated"] = "user-sentinel";
            fixture.Environment.Machine["MachineUnrelated"] = "machine-sentinel";
            var vm = fixture.CreateViewModel(service: service);
            vm.LoadEnvironmentVariables();
            var authored = new ProfileVariablesSet(Guid.NewGuid(), "Test_profile_2");
            VariableEditorState.AddProfileVariable(authored, true, "profile_2_variable_1", "profile_2_value_1", Array.Empty<object>());
            VariableEditorState.AddProfileVariable(authored, true, "profile_2_variable_2", "profile_2_value_2", Array.Empty<object>());
            authored.IsEnabled = true;

            vm.AddProfile(authored);

            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            Assert.AreEqual(0, files.Writes.Count);
            Assert.AreEqual(1, fixture.Environment.User.Count);
            await fixture.Work.CompleteActionAsync(0);
            fixture.Work.DrainRefreshes();
            Assert.AreEqual("profile_2_value_1", fixture.Environment.User["profile_2_variable_1"]);
            Assert.AreEqual("profile_2_value_2", fixture.Environment.User["profile_2_variable_2"]);
            Assert.AreEqual("user-sentinel", fixture.Environment.User["Unrelated"]);
            Assert.AreEqual("machine-sentinel", fixture.Environment.Machine["MachineUnrelated"]);
            var expected = new[]
            {
                ("profile_2_variable_1", "profile_2_value_1"),
                ("profile_2_variable_2", "profile_2_value_2"),
            };
            await fixture.Work.CompleteSaveAsync(0);
            var contents = files.Writes.Single().Contents!;
            using var json = JsonDocument.Parse(contents);
            Assert.AreEqual(1, json.RootElement.GetArrayLength());
            var saved = json.RootElement[0];
            Assert.AreEqual(authored.Id, saved.GetProperty("Id").GetGuid());
            Assert.AreEqual("Test_profile_2", saved.GetProperty("Name").GetString());
            Assert.IsTrue(saved.GetProperty("IsEnabled").GetBoolean());
            CollectionAssert.AreEqual(
                expected,
                saved.GetProperty("Variables").EnumerateArray().Select(x => (x.GetProperty("Name").GetString(), x.GetProperty("Values").GetString())).ToArray());

            var reconstructed = fixture.CreateViewModel(service: service);
            reconstructed.LoadEnvironmentVariables();

            var loaded = reconstructed.Profiles.Single();
            Assert.AreNotSame(authored, loaded);
            Assert.AreNotSame(authored.Variables, loaded.Variables);
            Assert.AreEqual((authored.Id, "Test_profile_2", true), (loaded.Id, loaded.Name, loaded.IsEnabled));
            Assert.AreSame(loaded, reconstructed.AppliedProfile);
            Assert.AreEqual(EnvironmentState.Unchanged, reconstructed.EnvironmentState);
            CollectionAssert.AreEqual(expected, loaded.Variables.Select(x => (x.Name, x.Values)).ToArray());
            Assert.IsTrue(loaded.Variables.All(x => x.ParentType == VariablesSetType.Profile));
            for (var index = 0; index < loaded.Variables.Count; index++)
            {
                Assert.AreNotSame(authored.Variables[index], loaded.Variables[index]);
                Assert.AreNotSame(authored.Variables[index].ValuesList[0], loaded.Variables[index].ValuesList.Single());
                Assert.AreEqual(expected[index].Item2, loaded.Variables[index].ValuesList[0].Text);
            }

            CollectionAssert.AreEqual(
                new[]
                {
                    ("profile_2_variable_1", "profile_2_value_1", VariablesSetType.Duplicate),
                    ("profile_2_variable_2", "profile_2_value_2", VariablesSetType.Duplicate),
                    ("Unrelated", "user-sentinel", VariablesSetType.User),
                    ("MachineUnrelated", "machine-sentinel", VariablesSetType.System),
                },
                reconstructed.AppliedVariables.Select(x => (x.Name, x.Values, x.ParentType)).ToArray());
            CollectionAssert.AreEqual(
                reconstructed.AppliedVariables.Select(x => (x.Name, x.Values, x.ParentType)).ToArray(),
                vm.AppliedVariables.Select(x => (x.Name, x.Values, x.ParentType)).ToArray());
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            Assert.AreEqual(1, files.Writes.Count);
            Assert.AreEqual(1, fixture.Environment.Notifications.Count);
            Assert.AreEqual(contents, files.Files[service.ProfilesJsonFilePath]);
            Assert.AreEqual(0, fixture.Service.Writes.Count);
            Assert.IsTrue(fixture.Work.IsQuiescent);
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task FreshRealServiceLoad_ReconstructsOwnershipAndEditabilityForElevation(bool elevated)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var files = new EnvironmentVariablesFixture.ScriptedProfileFileSystem();
            using var service = new EnvironmentVariablesService(files);
            var authored = Profile("Persisted", true, "TMP", "%OVERRIDE%;;");
            var expectedUser = new[]
            {
                ("TMP", "%OVERRIDE%;;"),
                ("TMP_PowerToys_Persisted", "%ORIGINAL%;;"),
                ("TMP_PowerToys_Other", "%LOOKALIKE%;"),
                ("UNRELATED", "%USER%;"),
            };
            foreach (var (name, value) in expectedUser)
            {
                fixture.Environment.User[name] = value;
            }

            fixture.Environment.Machine["MACHINE_ONLY"] = "%MACHINE%;";
            await service.WriteAsync(new[] { authored });
            var payload = files.Files[service.ProfilesJsonFilePath];
            var previous = fixture.CreateViewModel(elevated, service);
            previous.LoadEnvironmentVariables();
            var previousProfile = previous.Profiles.Single();
            var previousChild = previousProfile.Variables.Single();
            Assert.AreEqual(elevated, previous.SystemDefaultSet.Variables.Single().IsEditable);
            var callsBeforeFreshLoad = files.Calls.Count;
            Assert.AreEqual(3, callsBeforeFreshLoad);
            Assert.AreEqual(1, files.Writes.Count);
            var operationsBeforeFreshLoad = fixture.Environment.Operations.Count;
            var fresh = fixture.CreateViewModel(elevated, service);
            Assert.IsNull(fresh.AppliedProfile);

            fresh.LoadEnvironmentVariables();

            var owned = fresh.UserDefaultSet.Variables.Single(variable => variable.Name == "TMP");
            var backup = fresh.UserDefaultSet.Variables.Single(variable => variable.Name == "TMP_PowerToys_Persisted");
            Assert.IsTrue(owned.IsAppliedFromProfile);
            Assert.IsTrue(backup.IsAppliedFromProfile);
            Assert.IsFalse(owned.IsEditable);
            Assert.IsFalse(backup.IsEditable);
            var lookalike = fresh.UserDefaultSet.Variables.Single(variable => variable.Name == "TMP_PowerToys_Other");
            var unrelated = fresh.UserDefaultSet.Variables.Single(variable => variable.Name == "UNRELATED");
            Assert.IsFalse(lookalike.IsAppliedFromProfile);
            Assert.IsFalse(unrelated.IsAppliedFromProfile);
            Assert.IsTrue(lookalike.IsEditable);
            Assert.IsTrue(unrelated.IsEditable);
            var machine = fresh.SystemDefaultSet.Variables.Single();
            Assert.IsFalse(machine.IsAppliedFromProfile);
            Assert.AreEqual(elevated, machine.IsEditable);
            Assert.AreEqual(("MACHINE_ONLY", "%MACHINE%;", VariablesSetType.System), (machine.Name, machine.Values, machine.ParentType));
            Assert.IsTrue(fresh.UserDefaultSet.Variables.All(variable => variable.ParentType == VariablesSetType.User));
            CollectionAssert.AreEquivalent(expectedUser, fresh.UserDefaultSet.Variables.Select(variable => (variable.Name, variable.Values)).ToArray());
            Assert.AreEqual(elevated, fresh.IsElevated);
            var loaded = fresh.Profiles.Single();
            Assert.AreEqual((authored.Id, "Persisted", true), (loaded.Id, loaded.Name, loaded.IsEnabled));
            Assert.AreSame(loaded, fresh.AppliedProfile);
            Assert.AreNotSame(authored, loaded);
            Assert.AreNotSame(previousProfile, loaded);
            Assert.AreNotSame(previous.Profiles, fresh.Profiles);
            Assert.AreNotSame(previousProfile.Variables, loaded.Variables);
            var child = loaded.Variables.Single();
            Assert.AreNotSame(authored.Variables.Single(), child);
            Assert.AreNotSame(previousChild, child);
            Assert.AreNotSame(previousChild.ValuesList, child.ValuesList);
            Assert.AreEqual(3, previousChild.ValuesList.Count);
            Assert.AreEqual(3, child.ValuesList.Count);
            Assert.AreNotSame(previousChild.ValuesList[0], child.ValuesList[0]);
            Assert.AreEqual(("TMP", "%OVERRIDE%;;", VariablesSetType.Profile), (child.Name, child.Values, child.ParentType));
            Assert.IsFalse(child.IsAppliedFromProfile);
            Assert.IsTrue(child.IsEditable);
            Assert.AreEqual(EnvironmentState.Unchanged, fresh.EnvironmentState);
            CollectionAssert.AreEquivalent(expectedUser, fixture.Environment.User.Select(entry => (entry.Key, (string)entry.Value!)).ToArray());
            Assert.AreEqual(1, fixture.Environment.Machine.Count);
            Assert.AreEqual("%MACHINE%;", fixture.Environment.Machine["MACHINE_ONLY"]);
            CollectionAssert.AreEqual(
                new[] { ("Exists", service.ProfilesJsonFilePath), ("ReadAllText", service.ProfilesJsonFilePath) },
                files.Calls.Skip(callsBeforeFreshLoad).ToArray());
            Assert.AreEqual(1, files.Writes.Count);
            Assert.AreEqual(payload, files.Writes.Single().Contents);
            Assert.AreEqual(payload, files.Files[service.ProfilesJsonFilePath]);
            Assert.IsFalse(fixture.Environment.Operations.Skip(operationsBeforeFreshLoad).Any(operation => operation.Operation is "Write" or "Delete"));
            Assert.AreEqual(0, fixture.Environment.Notifications.Count);
            Assert.AreEqual(0, fixture.Work.ActionCount);
            Assert.AreEqual(0, fixture.Work.SaveCount);
            Assert.AreEqual(0, fixture.Work.RefreshReceiptCount);
            Assert.AreEqual(0, fixture.Service.Writes.Count);
            Assert.AreEqual(0, fixture.Telemetry.Enabled.Count);
            Assert.AreEqual(0, fixture.Telemetry.Changed.Count);
            Assert.AreEqual(0, fixture.Logger.Entries.Count);
            Assert.IsTrue(fixture.Work.IsQuiescent);
        }

        [TestMethod]
        public async Task ExistingTmp_InactiveCloneAndEditPersistImmutableRealJsonWithoutChangingUserSource()
        {
            using var fixture = new EnvironmentVariablesFixture();
            var files = new EnvironmentVariablesFixture.ScriptedProfileFileSystem();
            using var service = new EnvironmentVariablesService(files);
            files.Files[service.ProfilesJsonFilePath] = """
                [{"Id":"33333333-3333-3333-3333-333333333333","Name":"Test_profile_1","IsEnabled":false,
                  "Variables":[{"Name":"KEEP","Values":"keep","ApplyToSystem":true}]}]
                """;
            fixture.Environment.User["TMP"] = "original%ROOT%";
            var vm = fixture.CreateViewModel(service: service);
            vm.LoadEnvironmentVariables();
            var original = vm.Profiles.Single();
            var retainedChild = original.Variables.Single();
            var source = vm.UserDefaultSet.Variables.Single();
            var sourceRows = source.ValuesList;
            var draft = original.Clone();
            Assert.AreSame(retainedChild, draft.Variables.Single());
            VariableEditorState.AddProfileVariable(draft, false, string.Empty, string.Empty, new object[] { source });
            Assert.AreEqual(1, original.Variables.Count);
            Assert.AreNotSame(source, draft.Variables[1]);
            Assert.AreNotSame(source.ValuesList[0], draft.Variables[1].ValuesList[0]);

            vm.UpdateProfile(draft);

            Assert.AreSame(original, vm.Profiles.Single());
            Assert.AreSame(draft.Variables, original.Variables);
            Assert.AreSame(retainedChild, original.Variables[0]);
            Assert.AreEqual(2, fixture.Work.SaveCount);
            Assert.AreEqual(0, fixture.Work.ActionCount);
            Assert.AreEqual(0, files.Writes.Count);
            await fixture.Work.CompleteSaveAsync(0);
            await fixture.Work.CompleteSaveAsync(1);
            var oldContents = files.Writes[0].Contents!;
            Assert.AreEqual(oldContents, files.Writes[1].Contents);
            using var oldJson = JsonDocument.Parse(oldContents);
            using var secondOldJson = JsonDocument.Parse(files.Writes[1].Contents!);
            Assert.AreEqual(1, oldJson.RootElement.GetArrayLength());
            Assert.AreEqual(1, secondOldJson.RootElement.GetArrayLength());
            var expectedBeforeEdit = new[] { ("KEEP", "keep"), ("TMP", "original%ROOT%") };
            foreach (var previous in new[] { oldJson.RootElement[0], secondOldJson.RootElement[0] })
            {
                Assert.AreEqual(original.Id, previous.GetProperty("Id").GetGuid());
                Assert.AreEqual("Test_profile_1", previous.GetProperty("Name").GetString());
                Assert.IsFalse(previous.GetProperty("IsEnabled").GetBoolean());
                CollectionAssert.AreEqual(
                    expectedBeforeEdit,
                    previous.GetProperty("Variables").EnumerateArray().Select(x => (x.GetProperty("Name").GetString(), x.GetProperty("Values").GetString())).ToArray());
            }

            var profileTmp = original.Variables[1];
            fixture.Environment.Operations.Clear();

            vm.EditVariable(profileTmp, new Variable("TMP", "test_TMP", VariablesSetType.Profile), original);

            Assert.AreEqual("test_TMP", profileTmp.Values);
            Assert.AreEqual("original%ROOT%", source.Values);
            Assert.AreSame(sourceRows, source.ValuesList);
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(3, fixture.Work.SaveCount);
            Assert.AreEqual(2, files.Writes.Count);
            await fixture.Work.CompleteActionAsync(0);
            Assert.AreEqual(0, fixture.Environment.Operations.Count);
            fixture.Work.DrainRefreshes();
            await fixture.Work.CompleteSaveAsync(2);
            using var latestJson = JsonDocument.Parse(files.Writes[2].Contents!);
            Assert.AreEqual(1, latestJson.RootElement.GetArrayLength());
            var latest = latestJson.RootElement[0];
            Assert.AreEqual(original.Id, latest.GetProperty("Id").GetGuid());
            Assert.AreEqual("Test_profile_1", latest.GetProperty("Name").GetString());
            Assert.IsFalse(latest.GetProperty("IsEnabled").GetBoolean());
            CollectionAssert.AreEqual(
                new[] { ("KEEP", "keep"), ("TMP", "test_TMP") },
                latest.GetProperty("Variables").EnumerateArray().Select(x => (x.GetProperty("Name").GetString(), x.GetProperty("Values").GetString())).ToArray());
            Assert.IsTrue(latest.GetProperty("Variables")[0].GetProperty("ApplyToSystem").GetBoolean());
            Assert.AreEqual("original%ROOT%", oldJson.RootElement[0].GetProperty("Variables")[1].GetProperty("Values").GetString());
            Assert.AreEqual(oldContents, files.Writes[0].Contents);
            Assert.AreEqual(oldContents, files.Writes[1].Contents);
            var readback = service.ReadProfiles().Single();
            Assert.AreNotSame(original, readback);
            Assert.AreNotSame(profileTmp, readback.Variables[1]);
            Assert.AreEqual("test_TMP", readback.Variables[1].Values);
            Assert.AreEqual("test_TMP", readback.Variables[1].ValuesList.Single().Text);
            Assert.IsTrue(readback.Variables[0].ApplyToSystem);
            Assert.AreEqual(VariablesSetType.User, source.ParentType);
            Assert.AreEqual("original%ROOT%", fixture.Environment.User["TMP"]);
            Assert.AreSame(sourceRows, source.ValuesList);
            Assert.IsFalse(fixture.Environment.Operations.Any(x => x.Operation is "Write" or "Delete"));
            Assert.AreEqual(0, fixture.Environment.Notifications.Count);
            Assert.AreEqual(0, fixture.Service.Writes.Count);
            Assert.IsTrue(fixture.Work.IsQuiescent);
        }

        [TestMethod]
        public async Task InactivePath_ExplicitRawCommitPersistsImmutableJsonAndRebuildsOrderedReadbackRows()
        {
            using var fixture = new EnvironmentVariablesFixture();
            var files = new EnvironmentVariablesFixture.ScriptedProfileFileSystem();
            using var service = new EnvironmentVariablesService(files);
            files.Files[service.ProfilesJsonFilePath] = """
                [{"Id":"44444444-4444-4444-4444-444444444444","Name":"Test_profile_1","IsEnabled":false,
                  "Variables":[{"Name":"PATH","Values":"before;value","ApplyToSystem":false}]}]
                """;
            fixture.Environment.User["PATH"] = "user-path";
            fixture.Environment.Machine["Path"] = "system-path";
            var vm = fixture.CreateViewModel(service: service);
            vm.LoadEnvironmentVariables();
            var profile = vm.Profiles.Single();
            var path = profile.Variables.Single();
            var originalRows = path.ValuesList;
            vm.UpdateProfile(profile.Clone());
            Assert.AreEqual(2, fixture.Work.SaveCount);
            await fixture.Work.CompleteSaveAsync(0);
            await fixture.Work.CompleteSaveAsync(1);
            var beforeContents = files.Writes[0].Contents!;
            using var beforeJson = JsonDocument.Parse(beforeContents);
            using var secondBeforeJson = JsonDocument.Parse(files.Writes[1].Contents!);
            Assert.AreEqual(1, beforeJson.RootElement.GetArrayLength());
            Assert.AreEqual(1, secondBeforeJson.RootElement.GetArrayLength());
            Assert.AreEqual("before;value", beforeJson.RootElement[0].GetProperty("Variables")[0].GetProperty("Values").GetString());
            Assert.AreEqual("before;value", secondBeforeJson.RootElement[0].GetProperty("Variables")[0].GetProperty("Values").GetString());
            Assert.AreEqual(profile.Id, beforeJson.RootElement[0].GetProperty("Id").GetGuid());
            Assert.IsFalse(beforeJson.RootElement[0].GetProperty("IsEnabled").GetBoolean());
            var synchronizedDraft = new Variable("PATH", @"%ROOT%\bin;;C:\Tools;C:\Tools;", VariablesSetType.Profile);
            var expectedRows = new[] { @"%ROOT%\bin", string.Empty, @"C:\Tools", @"C:\Tools", string.Empty };
            fixture.Environment.Operations.Clear();

            vm.EditVariable(path, synchronizedDraft, profile);

            Assert.AreEqual(@"%ROOT%\bin;;C:\Tools;C:\Tools;", path.Values);
            Assert.AreNotSame(originalRows, path.ValuesList);
            CollectionAssert.AreEqual(expectedRows, path.ValuesList.Select(x => x.Text).ToArray());
            Assert.AreEqual(5, path.ValuesList.Distinct().Count());
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(3, fixture.Work.SaveCount);
            Assert.AreEqual(2, files.Writes.Count);
            await fixture.Work.CompleteActionAsync(0);
            Assert.AreEqual(0, fixture.Environment.Operations.Count);
            fixture.Work.DrainRefreshes();
            Assert.AreEqual("system-path;user-path", vm.AppliedVariables.Single().Values);
            await fixture.Work.CompleteSaveAsync(2);
            using var committedJson = JsonDocument.Parse(files.Writes[2].Contents!);
            Assert.AreEqual(1, committedJson.RootElement.GetArrayLength());
            var saved = committedJson.RootElement[0];
            Assert.AreEqual(profile.Id, saved.GetProperty("Id").GetGuid());
            Assert.AreEqual("Test_profile_1", saved.GetProperty("Name").GetString());
            Assert.IsFalse(saved.GetProperty("IsEnabled").GetBoolean());
            Assert.AreEqual(1, saved.GetProperty("Variables").GetArrayLength());
            Assert.AreEqual("PATH", saved.GetProperty("Variables")[0].GetProperty("Name").GetString());
            Assert.AreEqual(@"%ROOT%\bin;;C:\Tools;C:\Tools;", saved.GetProperty("Variables")[0].GetProperty("Values").GetString());
            Assert.AreEqual("before;value", beforeJson.RootElement[0].GetProperty("Variables")[0].GetProperty("Values").GetString());
            Assert.AreEqual(beforeContents, files.Writes[0].Contents);
            Assert.AreEqual(beforeContents, files.Writes[1].Contents);
            var readback = service.ReadProfiles().Single().Variables.Single();
            Assert.AreNotSame(path, readback);
            Assert.AreEqual(@"%ROOT%\bin;;C:\Tools;C:\Tools;", readback.Values);
            Assert.IsTrue(readback.ShowAsList);
            CollectionAssert.AreEqual(expectedRows, readback.ValuesList.Select(x => x.Text).ToArray());
            Assert.AreEqual(5, readback.ValuesList.Distinct().Count());
            for (var index = 0; index < readback.ValuesList.Count; index++)
            {
                Assert.AreNotSame(path.ValuesList[index], readback.ValuesList[index]);
            }

            Assert.AreEqual("user-path", fixture.Environment.User["PATH"]);
            Assert.AreEqual("system-path", fixture.Environment.Machine["Path"]);
            Assert.IsFalse(fixture.Environment.Operations.Any(x => x.Operation is "Write" or "Delete"));
            Assert.AreEqual(0, fixture.Environment.Notifications.Count);
            Assert.AreEqual(0, fixture.Service.Writes.Count);
            Assert.IsTrue(fixture.Work.IsQuiescent);
        }

        [DataTestMethod]
        [DataRow("missing", null)]
        [DataRow("[]", null)]
        [DataRow("null", typeof(NullReferenceException))]
        [DataRow("{", typeof(JsonException))]
        [DataRow("[null]", typeof(NullReferenceException))]
        [DataRow("""[{"Name":"Shape","IsEnabled":true,"Variables":null}]""", typeof(NullReferenceException))]
        public async Task RealServiceReload_EmptyAndReadShapeFailuresRetainOldActiveWithoutSaving(string input, Type? expectedException)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var files = new EnvironmentVariablesFixture.ScriptedProfileFileSystem();
            using var service = new EnvironmentVariablesService(files);
            var seed = Profile("Old", true, "TMP", "override");
            fixture.Environment.User["TMP"] = "override";
            fixture.Environment.User["TMP_PowerToys_Old"] = "original";
            await service.WriteAsync(new[] { seed });
            var vm = fixture.CreateViewModel(service: service);
            vm.LoadEnvironmentVariables();
            var old = vm.AppliedProfile;
            Assert.AreNotSame(seed, old);
            Assert.AreSame(vm.Profiles.Single(), old);
            vm.EnvironmentState = EnvironmentState.EnvironmentMessageReceived;
            if (input == "missing")
            {
                files.Files.Remove(service.ProfilesJsonFilePath);
            }
            else
            {
                files.Files[service.ProfilesJsonFilePath] = input;
            }

            vm.LoadEnvironmentVariables();

            Assert.AreSame(old, vm.AppliedProfile);
            Assert.IsTrue(old.IsEnabled);
            Assert.AreEqual(0, vm.Profiles.Count);
            Assert.AreEqual(EnvironmentState.EnvironmentMessageReceived, vm.EnvironmentState);
            Assert.AreEqual(0, fixture.Work.ActionCount);
            Assert.AreEqual(0, fixture.Work.SaveCount);
            Assert.AreEqual(0, fixture.Work.RefreshReceiptCount);
            Assert.AreEqual(0, fixture.Telemetry.Enabled.Count);
            Assert.AreEqual(0, fixture.Environment.Notifications.Count);
            Assert.AreEqual(1, files.Writes.Count);
            Assert.AreEqual("override", fixture.Environment.User["TMP"]);
            Assert.AreEqual("original", fixture.Environment.User["TMP_PowerToys_Old"]);
            CollectionAssert.AreEqual(
                RetainedOldProjection,
                vm.AppliedVariables.Select(x => (x.Name, x.Values, x.ParentType)).ToArray());
            if (expectedException == null)
            {
                Assert.AreEqual(0, fixture.Logger.Entries.Count);
            }
            else
            {
                var error = fixture.Logger.Entries.Single();
                Assert.AreEqual("Failed to load profiles.json file", error.Message);
                Assert.IsInstanceOfType(error.Exception, expectedException);
            }

            Assert.AreEqual(input != "missing", files.Files.ContainsKey(service.ProfilesJsonFilePath));
            if (input != "missing")
            {
                Assert.AreEqual(input, files.Files[service.ProfilesJsonFilePath]);
            }

            Assert.AreEqual(0, fixture.Service.Writes.Count);
            Assert.IsTrue(fixture.Work.IsQuiescent);
        }

        [DataTestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task RealServiceReload_RawMismatchRejectsSubscribedProfileAndSerializesDisabledState(bool hasOldActive)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var files = new EnvironmentVariablesFixture.ScriptedProfileFileSystem();
            using var service = new EnvironmentVariablesService(files);
            fixture.Environment.User["TMP"] = "override";
            fixture.Environment.User["Unrelated"] = "kept";
            if (hasOldActive)
            {
                fixture.Environment.User["TMP_PowerToys_Old"] = "original";
                await service.WriteAsync(new[] { Profile("Old", true, "TMP", "override") });
            }
            else
            {
                await service.WriteAsync(Array.Empty<ProfileVariablesSet>());
            }

            var vm = fixture.CreateViewModel(service: service);
            vm.LoadEnvironmentVariables();
            var old = vm.AppliedProfile;
            Assert.AreEqual(hasOldActive, old != null);
            vm.EnvironmentState = EnvironmentState.EnvironmentMessageReceived;
            var incoming = Profile("Incoming", true, "TMP", "requested");
            await service.WriteAsync(new[] { incoming });
            var enabledContents = files.Writes[1].Contents!;

            vm.LoadEnvironmentVariables();

            var rejected = vm.Profiles.Single();
            Assert.AreNotSame(incoming, rejected);
            Assert.AreEqual(incoming.Id, rejected.Id);
            Assert.IsFalse(rejected.IsEnabled);
            Assert.IsNull(vm.AppliedProfile);
            if (hasOldActive)
            {
                Assert.IsNotNull(old);
                Assert.IsFalse(old.IsEnabled);
            }

            Assert.AreEqual(EnvironmentState.ChangedOnStartup, vm.EnvironmentState);
            CollectionAssert.AreEqual(DisabledTelemetry, fixture.Telemetry.Enabled.ToArray());
            Assert.AreEqual(hasOldActive ? 1 : 0, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            Assert.AreEqual(2, files.Writes.Count);
            Assert.AreEqual("override", fixture.Environment.User["TMP"]);
            Assert.AreEqual(enabledContents, files.Files[service.ProfilesJsonFilePath]);
            if (hasOldActive)
            {
                await fixture.Work.CompleteActionAsync(0);
            }

            fixture.Work.DrainRefreshes();
            Assert.AreEqual(hasOldActive ? "original" : "override", fixture.Environment.User["TMP"]);
            Assert.IsFalse(fixture.Environment.User.ContainsKey("TMP_PowerToys_Old"));
            Assert.IsFalse(fixture.Environment.User.ContainsKey("TMP_PowerToys_Incoming"));
            Assert.AreEqual("kept", fixture.Environment.User["Unrelated"]);
            Assert.AreEqual(hasOldActive ? 1 : 0, fixture.Environment.Notifications.Count);
            Assert.AreEqual(hasOldActive ? 1 : 0, fixture.Work.RefreshReceiptCount);
            Assert.AreEqual(hasOldActive ? "original" : "override", vm.AppliedVariables.Single(x => x.Name == "TMP").Values);
            await fixture.Work.CompleteSaveAsync(0);
            Assert.AreEqual(3, files.Writes.Count);
            using var savedJson = JsonDocument.Parse(files.Writes[2].Contents!);
            Assert.AreEqual(1, savedJson.RootElement.GetArrayLength());
            var saved = savedJson.RootElement[0];
            Assert.AreEqual(incoming.Id, saved.GetProperty("Id").GetGuid());
            Assert.AreEqual("Incoming", saved.GetProperty("Name").GetString());
            Assert.IsFalse(saved.GetProperty("IsEnabled").GetBoolean());
            Assert.AreEqual(1, saved.GetProperty("Variables").GetArrayLength());
            Assert.AreEqual("TMP", saved.GetProperty("Variables")[0].GetProperty("Name").GetString());
            Assert.AreEqual("requested", saved.GetProperty("Variables")[0].GetProperty("Values").GetString());
            using var enabledJson = JsonDocument.Parse(enabledContents);
            Assert.AreEqual(1, enabledJson.RootElement.GetArrayLength());
            Assert.IsTrue(enabledJson.RootElement[0].GetProperty("IsEnabled").GetBoolean());
            Assert.AreEqual(EnvironmentState.ChangedOnStartup, vm.EnvironmentState);
            Assert.AreEqual(0, fixture.Logger.Entries.Count);
            Assert.AreEqual(0, fixture.Service.Writes.Count);
            Assert.IsTrue(fixture.Work.IsQuiescent);
        }

        [TestMethod]
        public async Task RealServiceReload_ProspectiveBackupBudgetRejectsBeforeApplyAndSavesDisabledIncoming()
        {
            using var fixture = new EnvironmentVariablesFixture();
            var files = new EnvironmentVariablesFixture.ScriptedProfileFileSystem();
            using var service = new EnvironmentVariablesService(files);
            fixture.Environment.User["TMP"] = "override";
            fixture.Environment.User["TMP_PowerToys_Old"] = "original";
            await service.WriteAsync(new[] { Profile("Old", true, "TMP", "override") });
            var vm = fixture.CreateViewModel(service: service);
            vm.LoadEnvironmentVariables();
            var old = vm.AppliedProfile;
            var rawOriginal = new string('x', 32750);
            fixture.Environment.User["BUDGET"] = rawOriginal;
            var incoming = Profile("IncomingBudget", true, "BUDGET", "requested");
            await service.WriteAsync(new[] { incoming });
            fixture.Environment.Operations.Clear();

            vm.LoadEnvironmentVariables();

            Assert.IsNull(vm.AppliedProfile);
            Assert.IsFalse(old.IsEnabled);
            Assert.AreEqual(incoming.Id, vm.Profiles.Single().Id);
            Assert.IsFalse(vm.Profiles.Single().IsEnabled);
            Assert.AreEqual(EnvironmentState.ProfileNotApplicable, vm.EnvironmentState);
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            Assert.AreEqual(2, files.Writes.Count);
            CollectionAssert.AreEqual(DisabledTelemetry, fixture.Telemetry.Enabled.ToArray());
            var error = fixture.Logger.Entries.Single();
            StringAssert.Contains(error.Message, "The variable 'BUDGET' cannot be applied");
            StringAssert.Contains(error.Message, "BUDGET_PowerToys_IncomingBudget");
            StringAssert.Contains(error.Message, "total length");
            Assert.IsNull(error.Exception);
            Assert.AreEqual(rawOriginal, fixture.Environment.User["BUDGET"]);
            Assert.AreEqual("override", fixture.Environment.User["TMP"]);

            await fixture.Work.CompleteActionAsync(0);
            fixture.Work.DrainRefreshes();
            await fixture.Work.CompleteSaveAsync(0);

            Assert.AreEqual("original", fixture.Environment.User["TMP"]);
            Assert.IsFalse(fixture.Environment.User.ContainsKey("TMP_PowerToys_Old"));
            Assert.AreEqual(rawOriginal, fixture.Environment.User["BUDGET"]);
            Assert.IsFalse(fixture.Environment.User.ContainsKey("BUDGET_PowerToys_IncomingBudget"));
            Assert.IsFalse(fixture.Environment.Operations.Any(x => x.Name == "BUDGET" && x.Operation is "Write" or "Delete"));
            Assert.AreEqual(1, fixture.Environment.Notifications.Count);
            Assert.AreEqual(1, fixture.Logger.Entries.Count);
            Assert.AreEqual(3, files.Writes.Count);
            using var savedJson = JsonDocument.Parse(files.Writes[2].Contents!);
            Assert.AreEqual(1, savedJson.RootElement.GetArrayLength());
            var saved = savedJson.RootElement[0];
            Assert.AreEqual(incoming.Id, saved.GetProperty("Id").GetGuid());
            Assert.AreEqual("IncomingBudget", saved.GetProperty("Name").GetString());
            Assert.IsFalse(saved.GetProperty("IsEnabled").GetBoolean());
            Assert.AreEqual(1, saved.GetProperty("Variables").GetArrayLength());
            Assert.AreEqual("BUDGET", saved.GetProperty("Variables")[0].GetProperty("Name").GetString());
            Assert.AreEqual("requested", saved.GetProperty("Variables")[0].GetProperty("Values").GetString());
            Assert.AreEqual(EnvironmentState.ProfileNotApplicable, vm.EnvironmentState);
            Assert.AreEqual(0, fixture.Service.Writes.Count);
            Assert.IsTrue(fixture.Work.IsQuiescent);
        }

        [DataTestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public async Task AddEnabledProfile_EffectFailurePersistsAndReconcilesWithoutRollback(bool failBackup)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var files = new EnvironmentVariablesFixture.ScriptedProfileFileSystem();
            using var service = new EnvironmentVariablesService(files);
            files.Files[service.ProfilesJsonFilePath] = "[]";
            fixture.Environment.User["TMP"] = "%ORIGINAL%;;";
            fixture.Environment.User["KEEP"] = "user-sentinel";
            fixture.Environment.Machine["MachineOnly"] = "machine-sentinel";
            var vm = fixture.CreateViewModel(service: service);
            vm.LoadEnvironmentVariables();
            var authored = Profile("FaultApply", true, "TMP", "%OVERRIDE%;;");
            authored.Variables.Add(new Variable("NEXT", "%NEXT%;", VariablesSetType.Profile));
            var definitions = new[] { ("TMP", "%OVERRIDE%;;"), ("NEXT", "%NEXT%;") };
            const string backupName = "TMP_PowerToys_FaultApply";
            var failingName = failBackup ? backupName : "TMP";
            var failure = new System.IO.IOException("scripted profile apply failure");
            fixture.Environment.BeforeOperation = (operation, hive, name) =>
            {
                if (operation == "Write" && hive == RegistryHive.CurrentUser && name == failingName)
                {
                    throw failure;
                }
            };

            vm.AddProfile(authored);

            Assert.AreSame(authored, vm.AppliedProfile);
            Assert.AreSame(authored, vm.Profiles.Single());
            Assert.IsTrue(authored.IsEnabled);
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            Assert.AreEqual(0, files.Writes.Count);
            Assert.AreEqual("%ORIGINAL%;;", fixture.Environment.User["TMP"]);
            Assert.IsFalse(fixture.Environment.User.ContainsKey("NEXT"));

            await fixture.Work.CompleteActionAsync(0);

            Assert.AreEqual(!failBackup, fixture.Environment.User.ContainsKey(backupName));
            Assert.AreEqual(failBackup ? "%OVERRIDE%;;" : "%ORIGINAL%;;", fixture.Environment.User["TMP"]);
            Assert.AreEqual("%NEXT%;", fixture.Environment.User["NEXT"]);
            Assert.AreEqual(failBackup ? 3 : 4, fixture.Environment.User.Count);
            if (!failBackup)
            {
                Assert.AreEqual("%ORIGINAL%;;", fixture.Environment.User[backupName]);
            }

            var writes = fixture.Environment.Operations.Where(operation => operation.Operation == "Write").ToArray();
            var expectedWrites = new[] { backupName, "TMP", "NEXT" };
            CollectionAssert.AreEqual(expectedWrites, writes.Select(operation => operation.Name).ToArray());
            Assert.AreEqual(((object)"%ORIGINAL%;;", RegistryValueKind.ExpandString), writes[0].Value);
            Assert.AreEqual(((object)"%OVERRIDE%;;", RegistryValueKind.ExpandString), writes[1].Value);
            Assert.AreEqual(((object)"%NEXT%;", RegistryValueKind.ExpandString), writes[2].Value);
            Assert.IsTrue(writes.All(operation => operation.Hive == RegistryHive.CurrentUser));
            Assert.AreEqual(1, writes.Count(operation => operation.Name == failingName));
            Assert.AreEqual(2, fixture.Logger.Entries.Count);
            var error = fixture.Logger.Entries[0];
            Assert.AreEqual(("Error", $"Failed to write environment variable '{failingName}'."), (error.Level, error.Message));
            Assert.AreSame(failure, error.Exception);
            Assert.AreEqual(
                ("Error", failBackup ? "Failed to set backup variable." : "Failed to set profile variable.", (Exception?)null),
                fixture.Logger.Entries[1]);
            Assert.AreEqual(1, fixture.Environment.Notifications.Count);
            Assert.AreEqual(1, fixture.Work.RefreshReceiptCount);
            fixture.Work.DrainRefreshes();
            Assert.AreEqual(("%OVERRIDE%;;", VariablesSetType.Duplicate), (vm.AppliedVariables.Single(variable => variable.Name == "TMP").Values, vm.AppliedVariables.Single(variable => variable.Name == "TMP").ParentType));
            await fixture.Work.CompleteSaveAsync(0);
            var enabledPayload = files.Writes.Single().Contents!;
            using (var json = JsonDocument.Parse(enabledPayload))
            {
                Assert.AreEqual(1, json.RootElement.GetArrayLength());
                var saved = json.RootElement[0];
                Assert.AreEqual(authored.Id, saved.GetProperty("Id").GetGuid());
                Assert.IsTrue(saved.GetProperty("IsEnabled").GetBoolean());
                CollectionAssert.AreEqual(definitions, saved.GetProperty("Variables").EnumerateArray().Select(variable => (variable.GetProperty("Name").GetString(), variable.GetProperty("Values").GetString())).ToArray());
            }

            fixture.Environment.BeforeOperation = null;
            var callsBeforeReload = files.Calls.Count;
            var mutationsBeforeReload = fixture.Environment.Operations.Count(operation => operation.Operation is "Write" or "Delete");
            var fresh = fixture.CreateViewModel(service: service);

            fresh.LoadEnvironmentVariables();

            Assert.AreEqual(failBackup ? EnvironmentState.Unchanged : EnvironmentState.ChangedOnStartup, fresh.EnvironmentState);
            var loaded = fresh.Profiles.Single();
            Assert.AreEqual((authored.Id, "FaultApply", failBackup), (loaded.Id, loaded.Name, loaded.IsEnabled));
            Assert.AreSame(failBackup ? loaded : null, fresh.AppliedProfile);
            Assert.AreNotSame(authored, loaded);
            Assert.AreNotSame(authored.Variables, loaded.Variables);
            Assert.AreEqual(2, authored.Variables.Count);
            Assert.AreEqual(2, loaded.Variables.Count);
            CollectionAssert.AreEqual(definitions, loaded.Variables.Select(variable => (variable.Name, variable.Values)).ToArray());
            for (var index = 0; index < loaded.Variables.Count; index++)
            {
                Assert.AreNotSame(authored.Variables[index], loaded.Variables[index]);
                Assert.AreEqual(VariablesSetType.Profile, loaded.Variables[index].ParentType);
            }

            Assert.AreEqual(failBackup, fresh.UserDefaultSet.Variables.Single(variable => variable.Name == "TMP").IsAppliedFromProfile);
            Assert.AreEqual(failBackup, fresh.UserDefaultSet.Variables.Single(variable => variable.Name == "NEXT").IsAppliedFromProfile);
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(failBackup ? 1 : 2, fixture.Work.SaveCount);
            Assert.AreEqual(mutationsBeforeReload, fixture.Environment.Operations.Count(operation => operation.Operation is "Write" or "Delete"));
            CollectionAssert.AreEqual(
                new[] { ("Exists", (string?)service.ProfilesJsonFilePath), ("ReadAllText", service.ProfilesJsonFilePath) },
                files.Calls.Skip(callsBeforeReload).ToArray());
            Assert.AreEqual(enabledPayload, files.Files[service.ProfilesJsonFilePath]);
            Assert.AreEqual(1, files.Writes.Count);

            loaded.IsEnabled = false;

            Assert.IsNull(fresh.AppliedProfile);
            Assert.AreEqual(failBackup ? 2 : 1, fixture.Work.ActionCount);
            Assert.AreEqual(2, fixture.Work.SaveCount);
            CollectionAssert.AreEqual(DisabledTelemetry, fixture.Telemetry.Enabled.ToArray());
            if (failBackup)
            {
                await fixture.Work.CompleteActionAsync(1);
                fixture.Work.DrainRefreshes();
                Assert.IsFalse(fixture.Environment.User.ContainsKey("TMP"));
                Assert.IsFalse(fixture.Environment.User.ContainsKey("NEXT"));
                Assert.IsFalse(fixture.Environment.User.ContainsKey(backupName));
                Assert.AreEqual(1, fixture.Environment.User.Count);
            }
            else
            {
                Assert.AreEqual("%ORIGINAL%;;", fixture.Environment.User["TMP"]);
                Assert.AreEqual("%ORIGINAL%;;", fixture.Environment.User[backupName]);
                Assert.AreEqual("%NEXT%;", fixture.Environment.User["NEXT"]);
                Assert.AreEqual(4, fixture.Environment.User.Count);
            }

            await fixture.Work.CompleteSaveAsync(1);

            Assert.AreEqual(2, files.Writes.Count);
            using var disabledJson = JsonDocument.Parse(files.Writes[1].Contents!);
            Assert.AreEqual(1, disabledJson.RootElement.GetArrayLength());
            Assert.AreEqual(authored.Id, disabledJson.RootElement[0].GetProperty("Id").GetGuid());
            Assert.IsFalse(disabledJson.RootElement[0].GetProperty("IsEnabled").GetBoolean());
            CollectionAssert.AreEqual(definitions, disabledJson.RootElement[0].GetProperty("Variables").EnumerateArray().Select(variable => (variable.GetProperty("Name").GetString(), variable.GetProperty("Values").GetString())).ToArray());
            Assert.AreEqual(enabledPayload, files.Writes[0].Contents);
            Assert.AreEqual(files.Writes[1].Contents, files.Files[service.ProfilesJsonFilePath]);
            Assert.AreEqual(2, files.Writes.Count);
            Assert.IsTrue(authored.IsEnabled);
            Assert.IsTrue(fresh.UserDefaultSet.Variables.All(variable => !variable.IsAppliedFromProfile && variable.IsEditable));
            CollectionAssert.AreEquivalent(
                fixture.Environment.User.Select(entry => (entry.Key, (string)entry.Value!, VariablesSetType.User))
                    .Concat(fixture.Environment.Machine.Select(entry => (entry.Key, (string)entry.Value!, VariablesSetType.System))).ToArray(),
                fresh.AppliedVariables.Select(variable => (variable.Name, variable.Values, variable.ParentType)).ToArray());
            Assert.AreEqual("user-sentinel", fixture.Environment.User["KEEP"]);
            Assert.AreEqual(1, fixture.Environment.Machine.Count);
            Assert.AreEqual("machine-sentinel", fixture.Environment.Machine["MachineOnly"]);
            Assert.AreEqual(failBackup ? 5 : 3, fixture.Environment.Operations.Count(operation => operation.Operation is "Write" or "Delete"));
            Assert.AreEqual(failBackup ? 2 : 1, fixture.Environment.Notifications.Count);
            Assert.AreEqual(failBackup ? 2 : 1, fixture.Work.RefreshReceiptCount);
            Assert.AreEqual(2, fixture.Logger.Entries.Count);
            Assert.AreEqual(error, fixture.Logger.Entries[0]);
            Assert.AreSame(failure, fixture.Logger.Entries[0].Exception);
            Assert.AreEqual(0, fixture.Telemetry.Changed.Count);
            Assert.AreEqual(0, fixture.Service.Writes.Count);
            Assert.IsTrue(fixture.Work.IsQuiescent);
        }

        [DataTestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public async Task DisableProfile_EffectFailureSurvivesDisabledJsonAndFreshLoad(bool failBackupDelete)
        {
            using var fixture = new EnvironmentVariablesFixture();
            var files = new EnvironmentVariablesFixture.ScriptedProfileFileSystem();
            using var service = new EnvironmentVariablesService(files);
            var authored = Profile("FaultUnapply", true, "TMP", "%OVERRIDE%;;");
            authored.Variables.Add(new Variable("NEXT", "%NEXT%;", VariablesSetType.Profile));
            var definitions = new[] { ("TMP", "%OVERRIDE%;;"), ("NEXT", "%NEXT%;") };
            const string backupName = "TMP_PowerToys_FaultUnapply";
            fixture.Environment.User["TMP"] = "%OVERRIDE%;;";
            fixture.Environment.User[backupName] = "%ORIGINAL%;;";
            fixture.Environment.User["NEXT"] = "%NEXT%;";
            fixture.Environment.User["KEEP"] = "user-sentinel";
            fixture.Environment.Machine["MachineOnly"] = "machine-sentinel";
            await service.WriteAsync(new[] { authored });
            var enabledPayload = files.Files[service.ProfilesJsonFilePath];
            var vm = fixture.CreateViewModel(service: service);
            vm.LoadEnvironmentVariables();
            var active = vm.Profiles.Single();
            Assert.AreSame(active, vm.AppliedProfile);
            Assert.AreEqual(0, fixture.Work.ActionCount);
            Assert.AreEqual(0, fixture.Work.SaveCount);
            var failingOperation = failBackupDelete ? "Delete" : "Write";
            var failingName = failBackupDelete ? backupName : "TMP";
            var failure = new System.IO.IOException("scripted profile unapply failure");
            fixture.Environment.BeforeOperation = (operation, hive, name) =>
            {
                if (operation == failingOperation && hive == RegistryHive.CurrentUser && name == failingName)
                {
                    throw failure;
                }
            };
            fixture.Environment.Operations.Clear();

            active.IsEnabled = false;

            Assert.IsNull(vm.AppliedProfile);
            Assert.IsFalse(active.IsEnabled);
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            Assert.AreEqual(1, files.Writes.Count);
            Assert.AreEqual("%OVERRIDE%;;", fixture.Environment.User["TMP"]);
            Assert.AreEqual("%NEXT%;", fixture.Environment.User["NEXT"]);

            await fixture.Work.CompleteActionAsync(0);

            Assert.AreEqual(failBackupDelete, fixture.Environment.User.ContainsKey(backupName));
            Assert.AreEqual(failBackupDelete, fixture.Environment.User.ContainsKey("TMP"));
            Assert.IsFalse(fixture.Environment.User.ContainsKey("NEXT"));
            Assert.AreEqual(failBackupDelete ? 3 : 1, fixture.Environment.User.Count);
            if (failBackupDelete)
            {
                Assert.AreEqual("%ORIGINAL%;;", fixture.Environment.User["TMP"]);
                Assert.AreEqual("%ORIGINAL%;;", fixture.Environment.User[backupName]);
            }

            var mutations = fixture.Environment.Operations.Where(operation => operation.Operation is "Write" or "Delete").ToArray();
            var expectedMutations = new[] { ("Delete", "TMP"), ("Delete", backupName), ("Write", "TMP"), ("Delete", "NEXT") };
            CollectionAssert.AreEqual(expectedMutations, mutations.Select(operation => (operation.Operation, operation.Name)).ToArray());
            Assert.AreEqual(((object)"%ORIGINAL%;;", RegistryValueKind.ExpandString), mutations[2].Value);
            Assert.IsTrue(mutations.All(operation => operation.Hive == RegistryHive.CurrentUser));
            Assert.AreEqual(1, mutations.Count(operation => operation.Operation == failingOperation && operation.Name == failingName));
            Assert.AreEqual(2, fixture.Logger.Entries.Count);
            var error = fixture.Logger.Entries[0];
            Assert.AreEqual(("Error", $"Failed to write environment variable '{failingName}'."), (error.Level, error.Message));
            Assert.AreSame(failure, error.Exception);
            Assert.AreEqual(
                ("Error", failBackupDelete ? "Failed to unset backup variable." : "Failed to restore backup variable.", (Exception?)null),
                fixture.Logger.Entries[1]);
            Assert.AreEqual(1, fixture.Environment.Notifications.Count);
            Assert.AreEqual(1, fixture.Work.RefreshReceiptCount);
            fixture.Work.DrainRefreshes();
            await fixture.Work.CompleteSaveAsync(0);
            Assert.AreEqual(2, files.Writes.Count);
            var disabledPayload = files.Writes[1].Contents!;
            using (var json = JsonDocument.Parse(disabledPayload))
            {
                Assert.AreEqual(1, json.RootElement.GetArrayLength());
                var saved = json.RootElement[0];
                Assert.AreEqual(authored.Id, saved.GetProperty("Id").GetGuid());
                Assert.IsFalse(saved.GetProperty("IsEnabled").GetBoolean());
                CollectionAssert.AreEqual(definitions, saved.GetProperty("Variables").EnumerateArray().Select(variable => (variable.GetProperty("Name").GetString(), variable.GetProperty("Values").GetString())).ToArray());
            }

            fixture.Environment.BeforeOperation = null;
            var callsBeforeReload = files.Calls.Count;
            var mutationsBeforeReload = fixture.Environment.Operations.Count(operation => operation.Operation is "Write" or "Delete");
            var fresh = fixture.CreateViewModel(service: service);

            fresh.LoadEnvironmentVariables();

            Assert.IsNull(fresh.AppliedProfile);
            Assert.AreEqual(EnvironmentState.Unchanged, fresh.EnvironmentState);
            var loaded = fresh.Profiles.Single();
            Assert.AreEqual((authored.Id, "FaultUnapply", false), (loaded.Id, loaded.Name, loaded.IsEnabled));
            Assert.AreNotSame(active, loaded);
            Assert.AreNotSame(active.Variables, loaded.Variables);
            Assert.AreNotSame(vm.Profiles, fresh.Profiles);
            Assert.AreEqual(2, active.Variables.Count);
            Assert.AreEqual(2, loaded.Variables.Count);
            CollectionAssert.AreEqual(definitions, loaded.Variables.Select(variable => (variable.Name, variable.Values)).ToArray());
            for (var index = 0; index < loaded.Variables.Count; index++)
            {
                Assert.AreNotSame(active.Variables[index], loaded.Variables[index]);
                Assert.AreEqual(VariablesSetType.Profile, loaded.Variables[index].ParentType);
            }

            Assert.AreEqual(failBackupDelete, fixture.Environment.User.ContainsKey(backupName));
            Assert.AreEqual(failBackupDelete, fixture.Environment.User.ContainsKey("TMP"));
            Assert.IsFalse(fixture.Environment.User.ContainsKey("NEXT"));
            Assert.AreEqual(failBackupDelete ? 3 : 1, fixture.Environment.User.Count);
            if (failBackupDelete)
            {
                Assert.AreEqual("%ORIGINAL%;;", fixture.Environment.User["TMP"]);
                var backup = fresh.UserDefaultSet.Variables.Single(variable => variable.Name == backupName);
                Assert.AreEqual("%ORIGINAL%;;", backup.Values);
                Assert.IsFalse(backup.IsAppliedFromProfile);
                Assert.IsTrue(backup.IsEditable);
            }

            Assert.IsTrue(fresh.UserDefaultSet.Variables.All(variable => !variable.IsAppliedFromProfile && variable.IsEditable));
            CollectionAssert.AreEquivalent(
                fixture.Environment.User.Select(entry => (entry.Key, (string)entry.Value!, VariablesSetType.User))
                    .Concat(fixture.Environment.Machine.Select(entry => (entry.Key, (string)entry.Value!, VariablesSetType.System))).ToArray(),
                fresh.AppliedVariables.Select(variable => (variable.Name, variable.Values, variable.ParentType)).ToArray());
            Assert.AreEqual("user-sentinel", fixture.Environment.User["KEEP"]);
            Assert.AreEqual(1, fixture.Environment.Machine.Count);
            Assert.AreEqual("machine-sentinel", fixture.Environment.Machine["MachineOnly"]);
            CollectionAssert.AreEqual(
                new[] { ("Exists", (string?)service.ProfilesJsonFilePath), ("ReadAllText", service.ProfilesJsonFilePath) },
                files.Calls.Skip(callsBeforeReload).ToArray());
            Assert.AreEqual(mutationsBeforeReload, fixture.Environment.Operations.Count(operation => operation.Operation is "Write" or "Delete"));
            Assert.AreEqual(enabledPayload, files.Writes[0].Contents);
            Assert.AreEqual(disabledPayload, files.Files[service.ProfilesJsonFilePath]);
            Assert.AreEqual(2, files.Writes.Count);
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            Assert.AreEqual(1, fixture.Work.RefreshReceiptCount);
            Assert.AreEqual(1, fixture.Environment.Notifications.Count);
            CollectionAssert.AreEqual(DisabledTelemetry, fixture.Telemetry.Enabled.ToArray());
            Assert.AreEqual(0, fixture.Telemetry.Changed.Count);
            Assert.AreEqual(2, fixture.Logger.Entries.Count);
            Assert.AreEqual(error, fixture.Logger.Entries[0]);
            Assert.AreSame(failure, fixture.Logger.Entries[0].Exception);
            Assert.AreEqual(0, fixture.Service.Writes.Count);
            Assert.IsTrue(fixture.Work.IsQuiescent);
        }

        [TestMethod]
        public async Task ActivePath_RepeatedEditsPersistOriginalBackupAndFreshUndoRestoresRawValue()
        {
            using var fixture = new EnvironmentVariablesFixture();
            var files = new EnvironmentVariablesFixture.ScriptedProfileFileSystem();
            using var service = new EnvironmentVariablesService(files);
            const string originalRaw = @"%ROOT%\user;;C:\Original;";
            const string initialRaw = @"%ROOT%\profile;start;";
            const string firstRaw = @"%ROOT%\first;;C:\One;";
            const string secondRaw = @"%ROOT%\second;C:\Two;;";
            const string machineRaw = @"%ROOT%\system;C:\Machine";
            const string backupName = "PATH_PowerToys_PathUndo";
            const string expandedBackup = @"R:\Expanded\user;;C:\Original;";
            files.Files[service.ProfilesJsonFilePath] = "[]";
            fixture.Environment.User["PATH"] = originalRaw;
            fixture.Environment.User["KEEP"] = "user-sentinel";
            fixture.Environment.Machine["Path"] = machineRaw;
            fixture.Environment.Machine["MachineOnly"] = "machine-sentinel";
            Func<string, string> expand = value => value.Replace("%ROOT%", @"R:\Expanded", StringComparison.Ordinal);
            var vm = fixture.CreateViewModel(service: service);
            fixture.Environment.Expand = expand;
            vm.LoadEnvironmentVariables();
            var authored = Profile("PathUndo", true, "PATH", initialRaw);
            var path = authored.Variables.Single();
            var initialRows = new[] { @"%ROOT%\profile", "start", string.Empty };

            vm.AddProfile(authored);

            Assert.AreSame(authored, vm.AppliedProfile);
            Assert.AreEqual(1, fixture.Work.ActionCount);
            Assert.AreEqual(1, fixture.Work.SaveCount);
            Assert.AreEqual(originalRaw, fixture.Environment.User["PATH"]);
            await fixture.Work.CompleteActionAsync(0);
            Assert.AreEqual(originalRaw, fixture.Environment.User[backupName]);
            Assert.AreEqual(initialRaw, fixture.Environment.User["PATH"]);
            CollectionAssert.AreEqual(initialRows, path.ValuesList.Select(item => item.Text).ToArray());
            fixture.Work.DrainRefreshes();
            Assert.AreEqual(@"R:\Expanded\system;C:\Machine;R:\Expanded\profile;start;", vm.AppliedVariables.Single(variable => variable.ParentType == VariablesSetType.Path).Values);
            Assert.AreEqual(expandedBackup, vm.AppliedVariables.Single(variable => variable.Name == backupName).Values);
            await fixture.Work.CompleteSaveAsync(0);
            var payloads = new[] { files.Writes.Single().Contents!, string.Empty, string.Empty };
            var firstRows = new[] { @"%ROOT%\first", string.Empty, @"C:\One", string.Empty };
            var secondRows = new[] { @"%ROOT%\second", @"C:\Two", string.Empty, string.Empty };
            var edits = new[]
            {
                (Raw: firstRaw, Rows: firstRows, Effective: @"R:\Expanded\system;C:\Machine;R:\Expanded\first;;C:\One;"),
                (Raw: secondRaw, Rows: secondRows, Effective: @"R:\Expanded\system;C:\Machine;R:\Expanded\second;C:\Two;;"),
            };
            var editMutation = new[] { (RegistryHive.CurrentUser, "Write", "PATH") };
            for (var index = 0; index < edits.Length; index++)
            {
                var edit = edits[index];
                var previousRows = path.ValuesList;
                var draft = path.Clone();
                draft.Values = edit.Raw;
                draft.ValuesList = Variable.ValuesStringToValuesListItemCollection(edit.Raw);
                var operationsBeforeEdit = fixture.Environment.Operations.Count;
                if (index == 1)
                {
                    Assert.AreEqual(originalRaw, fixture.Environment.User[backupName]);
                }

                vm.EditVariable(path, draft, authored);

                Assert.AreSame(path, authored.Variables.Single());
                Assert.AreEqual(edit.Raw, path.Values);
                Assert.AreNotSame(previousRows, path.ValuesList);
                Assert.AreNotSame(draft.ValuesList, path.ValuesList);
                CollectionAssert.AreEqual(edit.Rows, path.ValuesList.Select(item => item.Text).ToArray());
                Assert.AreEqual(edit.Rows.Length, path.ValuesList.Distinct().Count());
                Assert.AreEqual(index + 2, fixture.Work.ActionCount);
                Assert.AreEqual(index + 2, fixture.Work.SaveCount);
                Assert.AreEqual(index + 1, files.Writes.Count);
                Assert.AreEqual(index == 0 ? initialRaw : firstRaw, fixture.Environment.User["PATH"]);
                await fixture.Work.CompleteActionAsync(index + 1);
                Assert.AreEqual(originalRaw, fixture.Environment.User[backupName]);
                Assert.AreEqual(edit.Raw, fixture.Environment.User["PATH"]);
                var mutations = fixture.Environment.Operations.Skip(operationsBeforeEdit).Where(operation => operation.Operation is "Write" or "Delete").ToArray();
                CollectionAssert.AreEqual(editMutation, mutations.Select(operation => (operation.Hive, operation.Operation, operation.Name)).ToArray());
                Assert.AreEqual(((object)edit.Raw, RegistryValueKind.ExpandString), mutations.Single().Value);
                fixture.Work.DrainRefreshes();
                Assert.AreEqual(edit.Effective, vm.AppliedVariables.Single(variable => variable.ParentType == VariablesSetType.Path).Values);
                Assert.AreEqual((expandedBackup, VariablesSetType.User), (vm.AppliedVariables.Single(variable => variable.Name == backupName).Values, vm.AppliedVariables.Single(variable => variable.Name == backupName).ParentType));
                Assert.AreEqual(machineRaw, fixture.Environment.Machine["Path"]);
                await fixture.Work.CompleteSaveAsync(index + 1);
                Assert.AreEqual(index + 2, files.Writes.Count);
                payloads[index + 1] = files.Writes[index + 1].Contents!;
                Assert.AreEqual(0, fixture.Logger.Entries.Count);
                Assert.IsTrue(fixture.Work.IsQuiescent);
            }

            var callsBeforeReload = files.Calls.Count;
            var mutationsBeforeReload = fixture.Environment.Operations.Count(operation => operation.Operation is "Write" or "Delete");
            var fresh = fixture.CreateViewModel(service: service);
            fixture.Environment.Expand = expand;

            fresh.LoadEnvironmentVariables();

            Assert.AreEqual(EnvironmentState.Unchanged, fresh.EnvironmentState);
            var loaded = fresh.Profiles.Single();
            Assert.AreEqual((authored.Id, "PathUndo", true), (loaded.Id, loaded.Name, loaded.IsEnabled));
            Assert.AreSame(loaded, fresh.AppliedProfile);
            Assert.AreNotSame(authored, loaded);
            Assert.AreNotSame(authored.Variables, loaded.Variables);
            var loadedPath = loaded.Variables.Single();
            Assert.AreNotSame(path, loadedPath);
            Assert.AreNotSame(path.ValuesList, loadedPath.ValuesList);
            Assert.AreEqual(("PATH", secondRaw, VariablesSetType.Profile), (loadedPath.Name, loadedPath.Values, loadedPath.ParentType));
            CollectionAssert.AreEqual(secondRows, loadedPath.ValuesList.Select(item => item.Text).ToArray());
            for (var index = 0; index < secondRows.Length; index++)
            {
                Assert.AreNotSame(path.ValuesList[index], loadedPath.ValuesList[index]);
            }

            Assert.IsTrue(fresh.UserDefaultSet.Variables.Single(variable => variable.Name == "PATH").IsAppliedFromProfile);
            var backup = fresh.UserDefaultSet.Variables.Single(variable => variable.Name == backupName);
            Assert.AreEqual(originalRaw, backup.Values);
            Assert.IsTrue(backup.IsAppliedFromProfile);
            Assert.IsFalse(backup.IsEditable);
            Assert.AreEqual(edits[1].Effective, fresh.AppliedVariables.Single(variable => variable.ParentType == VariablesSetType.Path).Values);
            Assert.AreEqual(expandedBackup, fresh.AppliedVariables.Single(variable => variable.Name == backupName).Values);
            CollectionAssert.AreEqual(
                new[] { ("Exists", (string?)service.ProfilesJsonFilePath), ("ReadAllText", service.ProfilesJsonFilePath) },
                files.Calls.Skip(callsBeforeReload).ToArray());
            Assert.AreEqual(mutationsBeforeReload, fixture.Environment.Operations.Count(operation => operation.Operation is "Write" or "Delete"));
            Assert.AreEqual(3, fixture.Work.ActionCount);
            Assert.AreEqual(3, fixture.Work.SaveCount);
            Assert.AreEqual(3, fixture.Work.RefreshReceiptCount);
            Assert.AreEqual(3, fixture.Environment.Notifications.Count);
            Assert.AreEqual(3, files.Writes.Count);
            Assert.AreEqual(payloads[2], files.Files[service.ProfilesJsonFilePath]);

            loaded.IsEnabled = false;

            Assert.IsNull(fresh.AppliedProfile);
            Assert.AreEqual(4, fixture.Work.ActionCount);
            Assert.AreEqual(4, fixture.Work.SaveCount);
            await fixture.Work.CompleteActionAsync(3);
            Assert.AreEqual(originalRaw, fixture.Environment.User["PATH"]);
            Assert.IsFalse(fixture.Environment.User.ContainsKey(backupName));
            fixture.Work.DrainRefreshes();
            Assert.AreEqual(@"R:\Expanded\system;C:\Machine;R:\Expanded\user;;C:\Original;", fresh.AppliedVariables.Single(variable => variable.ParentType == VariablesSetType.Path).Values);
            Assert.IsFalse(fresh.AppliedVariables.Any(variable => variable.Name == backupName));
            Assert.IsFalse(fresh.UserDefaultSet.Variables.Single(variable => variable.Name == "PATH").IsAppliedFromProfile);
            Assert.IsTrue(fresh.UserDefaultSet.Variables.Single(variable => variable.Name == "PATH").IsEditable);
            await fixture.Work.CompleteSaveAsync(3);
            Assert.AreEqual(4, files.Writes.Count);
            var expectedRaws = new[] { initialRaw, firstRaw, secondRaw };
            for (var index = 0; index < payloads.Length; index++)
            {
                Assert.AreEqual(payloads[index], files.Writes[index].Contents);
                using var json = JsonDocument.Parse(payloads[index]);
                Assert.AreEqual(1, json.RootElement.GetArrayLength());
                var saved = json.RootElement[0];
                Assert.AreEqual((authored.Id, "PathUndo", true), (saved.GetProperty("Id").GetGuid(), saved.GetProperty("Name").GetString(), saved.GetProperty("IsEnabled").GetBoolean()));
                Assert.AreEqual(1, saved.GetProperty("Variables").GetArrayLength());
                Assert.AreEqual(("PATH", expectedRaws[index]), (saved.GetProperty("Variables")[0].GetProperty("Name").GetString(), saved.GetProperty("Variables")[0].GetProperty("Values").GetString()));
            }

            using var disabledJson = JsonDocument.Parse(files.Writes[3].Contents!);
            Assert.AreEqual(1, disabledJson.RootElement.GetArrayLength());
            var disabled = disabledJson.RootElement[0];
            Assert.AreEqual((authored.Id, "PathUndo", false), (disabled.GetProperty("Id").GetGuid(), disabled.GetProperty("Name").GetString(), disabled.GetProperty("IsEnabled").GetBoolean()));
            Assert.AreEqual(1, disabled.GetProperty("Variables").GetArrayLength());
            Assert.AreEqual(("PATH", secondRaw), (disabled.GetProperty("Variables")[0].GetProperty("Name").GetString(), disabled.GetProperty("Variables")[0].GetProperty("Values").GetString()));
            Assert.AreEqual(secondRaw, loadedPath.Values);
            CollectionAssert.AreEqual(secondRows, loadedPath.ValuesList.Select(item => item.Text).ToArray());
            Assert.AreEqual(files.Writes[3].Contents, files.Files[service.ProfilesJsonFilePath]);
            var allMutations = fixture.Environment.Operations.Where(operation => operation.Operation is "Write" or "Delete").ToArray();
            Assert.AreEqual(7, allMutations.Length);
            Assert.IsTrue(allMutations.All(operation => operation.Hive == RegistryHive.CurrentUser));
            Assert.AreEqual(1, allMutations.Count(operation => operation.Operation == "Write" && operation.Name == backupName));
            Assert.AreEqual(2, fixture.Environment.User.Count);
            Assert.AreEqual("user-sentinel", fixture.Environment.User["KEEP"]);
            Assert.AreEqual(2, fixture.Environment.Machine.Count);
            Assert.AreEqual(machineRaw, fixture.Environment.Machine["Path"]);
            Assert.AreEqual("machine-sentinel", fixture.Environment.Machine["MachineOnly"]);
            var expectedFileOperations = new[] { "Exists", "ReadAllText", "WriteAllTextAsync", "WriteAllTextAsync", "WriteAllTextAsync", "Exists", "ReadAllText", "WriteAllTextAsync" };
            CollectionAssert.AreEqual(expectedFileOperations, files.Calls.Select(call => call.Operation).ToArray());
            var expectedChanged = new[] { VariablesSetType.Profile, VariablesSetType.Profile };
            CollectionAssert.AreEqual(expectedChanged, fixture.Telemetry.Changed.ToArray());
            CollectionAssert.AreEqual(DisabledTelemetry, fixture.Telemetry.Enabled.ToArray());
            Assert.AreEqual(4, fixture.Work.RefreshReceiptCount);
            Assert.AreEqual(4, fixture.Environment.Notifications.Count);
            Assert.AreEqual(0, fixture.Logger.Entries.Count);
            Assert.AreEqual(0, fixture.Service.Writes.Count);
            Assert.IsTrue(fixture.Work.IsQuiescent);
        }

        private sealed class RequestingElevation(bool elevated, bool canRequest) : IElevationHelper
        {
            public bool IsElevated => elevated;

            public bool CanRequestElevation => canRequest;

            internal int RequestCount { get; private set; }

            public void RequestElevation()
            {
                RequestCount++;
            }
        }

        private static ProfileVariablesSet LoadActive(EnvironmentVariablesFixture fixture, out MainViewModel vm)
        {
            var old = Profile("Old", true, "TMP", "override");
            fixture.Environment.User["TMP"] = "override";
            fixture.Service.Read = () => new() { old };
            vm = fixture.CreateViewModel();
            vm.LoadEnvironmentVariables();
            Assert.AreSame(old, vm.AppliedProfile);
            Assert.AreEqual(0, fixture.Work.ActionCount);
            Assert.AreEqual(0, fixture.Work.SaveCount);
            return old;
        }

        private sealed class HostSystemWriter : IElevationHelper
        {
            public System.Collections.Generic.List<(string Name, string Value, RegistryValueKind Kind)> Writes { get; } = new();

            public bool IsElevated => false;

            public bool CanRequestElevation => true;

            public bool CanWriteSystemVariables => true;

            public bool WriteSystemVariable(string name, string value, RegistryValueKind kind)
            {
                Writes.Add((name, value, kind));
                return true;
            }
        }

        private static ProfileVariablesSet Profile(string name, bool enabled, string variableName, string value)
        {
            var profile = new ProfileVariablesSet(Guid.NewGuid(), name);
            profile.Variables.Add(new Variable(variableName, value, VariablesSetType.Profile));
            profile.IsEnabled = enabled;
            return profile;
        }
    }
}
