// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

extern alias SettingsApp;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using PowerScripts.Client;
using PowerScripts.Core;
using PowerScripts.Core.Storage;
using PowerScripts.UI.ViewModels;

namespace ViewModelTests
{
    [TestClass]
    public class PowerScripts
    {
        private static readonly string[] UnknownPolicy = { "futurePolicy" };
        private static readonly string[] ListThenClear = { "list", "clear" };

        [TestMethod]
        public void DashboardUsesPowerScriptsUtilityPolicy()
        {
            var expected = SettingsApp::PowerToys.GPOWrapper.GPOWrapper.GetConfiguredPowerScriptsEnabledValue();
            var actual = Microsoft.PowerToys.Settings.UI.Helpers.ModuleGpoHelper.GetModuleGpoConfiguration(ManagedCommon.ModuleType.PowerScripts);
            Assert.AreEqual(expected, actual);
        }

        [TestMethod]
        [DoNotParallelize]
        [DataRow("enabled")]
        [DataRow("policy")]
        [DataRow("access")]
        public async Task FailedSandboxSaveLeavesCommittedStateAndCanBeRetried(string change)
        {
            var directory = Directory.CreateTempSubdirectory("PowerScripts-settings-");
            var previous = SettingsStore.Current;
            try
            {
                SettingsStore.Current = new FileSettingsStore(directory.FullName);
                SettingsStore.Current.WriteBlob(PowerScriptsPaths.ConfigFileName, """{"mxc":{"enabled":true}}""");
                var vm = CreateViewModel();
                Task<bool> Apply() => change switch
                {
                    "enabled" => vm.TrySetMxcEnabledAsync(false, true),
                    "policy" => vm.TrySetGlobalMxcPolicyAsync("network", false, true),
                    _ => vm.TrySetAdvancedAccessAsync(PowerScriptsViewModel.WithDesktopRestriction(vm.GetAdvancedAccess(), "dialogs", false), true),
                };
                using (File.Open(Path.Combine(directory.FullName, PowerScriptsPaths.ConfigFileName), FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    await Assert.ThrowsExactlyAsync<IOException>(() => Apply());
                }

                Assert.IsTrue(vm.IsMxcEnabled && vm.IsMxcNetworkRestrictionEnabled && vm.IsDialogRestrictionEnabled);
                Assert.IsNull(PowerScriptsConfig.Read()["mxc"]["riskAccepted"]);
                Assert.IsFalse(vm.IsSettingsSaving);
                Assert.IsTrue(await Apply());
                var reloaded = CreateViewModel();
                Assert.AreEqual(change != "enabled", reloaded.IsMxcEnabled);
                Assert.AreEqual(change != "policy", reloaded.IsMxcNetworkRestrictionEnabled);
                Assert.AreEqual(change != "access", reloaded.IsDialogRestrictionEnabled);
                Assert.IsTrue(PowerScriptsConfig.Read()["mxc"]["riskAccepted"].GetValue<bool>());
            }
            finally
            {
                SettingsStore.Current = previous;
                directory.Delete(true);
            }
        }

        [TestMethod]
        [DoNotParallelize]
        public async Task TemplateCreationNeverUsesAnUnreadableOrChangedScriptsFolder()
        {
            var directory = Directory.CreateTempSubdirectory("PowerScripts-settings-");
            var previousStore = SettingsStore.Current;
            var previousRoot = Environment.GetEnvironmentVariable(PowerScriptsPaths.RootEnvironmentVariable);
            try
            {
                Environment.SetEnvironmentVariable(PowerScriptsPaths.RootEnvironmentVariable, null);
                SettingsStore.Current = new FileSettingsStore(directory.FullName);
                var original = Path.Combine(directory.FullName, "original");
                var changed = Path.Combine(directory.FullName, "changed");
                PowerScriptsPaths.SaveConfiguredScriptsRoot(original);
                var vm = CreateViewModel();
                Task Create() => vm.CreateTemplateAsync("test", string.Empty, "powershell", "text", "text", "*", 1, 1);

                using (File.Open(Path.Combine(directory.FullName, PowerScriptsPaths.ConfigFileName), FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    Assert.IsNull(CreateViewModel().ScriptsFolder);
                    Assert.ThrowsExactly<IOException>(vm.RefreshConfiguration);
                    Assert.AreEqual(original, vm.ScriptsFolder);
                    await Assert.ThrowsExactlyAsync<IOException>(Create);
                }

                PowerScriptsPaths.SaveConfiguredScriptsRoot(changed);
                await Assert.ThrowsExactlyAsync<InvalidOperationException>(Create);
                Assert.AreEqual(changed, vm.ScriptsFolder);
                Assert.IsFalse(Directory.Exists(original));
                Assert.IsFalse(Directory.Exists(changed));
            }
            finally
            {
                SettingsStore.Current = previousStore;
                Environment.SetEnvironmentVariable(PowerScriptsPaths.RootEnvironmentVariable, previousRoot);
                directory.Delete(recursive: true);
            }
        }

        [TestMethod]
        [DoNotParallelize]
        public async Task OrdinarySettingsEditsPreserveAnUnreadableConfig()
        {
            var directory = Directory.CreateTempSubdirectory("PowerScripts-settings-");
            var previous = SettingsStore.Current;
            try
            {
                SettingsStore.Current = new FileSettingsStore(directory.FullName);
                var vm = CreateViewModel();
                const string invalid = """[{"unrelated":"preserve me"}]""";
                SettingsStore.Current.WriteBlob(PowerScriptsPaths.ConfigFileName, invalid);

                await Assert.ThrowsExactlyAsync<InvalidDataException>(() => vm.SetPythonModeAsync(1));
                await Assert.ThrowsExactlyAsync<InvalidDataException>(() => vm.TrySetGlobalMxcPolicyAsync("network", false, true));

                Assert.AreEqual(invalid, SettingsStore.Current.ReadBlob(PowerScriptsPaths.ConfigFileName));
                Assert.AreEqual(0, vm.PythonModeIndex);
                Assert.IsTrue(vm.IsMxcNetworkRestrictionEnabled);
            }
            finally
            {
                SettingsStore.Current = previous;
                directory.Delete(true);
            }
        }

        [TestMethod]
        [DoNotParallelize]
        public async Task StaleSettingsPagePreservesOtherIsolationEditsAndRejectsStaleAccessRules()
        {
            var directory = Directory.CreateTempSubdirectory("PowerScripts-settings-");
            var previous = SettingsStore.Current;
            try
            {
                SettingsStore.Current = new FileSettingsStore(directory.FullName);
                var first = CreateViewModel();
                var second = CreateViewModel();
                var baseline = second.GetAdvancedAccess();
                var proposed = PowerScriptsViewModel.WithDesktopRestriction(baseline, "input", false);
                Assert.IsTrue(await first.TrySetGlobalMxcPolicyAsync("network", false, true));
                Assert.IsTrue(await first.TrySetAdvancedAccessAsync(PowerScriptsViewModel.WithDesktopRestriction(first.GetAdvancedAccess(), "dialogs", false), true));
                Assert.IsTrue(await second.TrySetGlobalMxcPolicyAsync("filesystem", false, true));
                Assert.IsFalse(second.IsMxcNetworkRestrictionEnabled);
                Assert.IsFalse(second.IsDialogRestrictionEnabled);
                var before = SettingsStore.Current.ReadBlob(PowerScriptsPaths.ConfigFileName);
                await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => second.TrySetAdvancedAccessAsync(proposed, true, baseline));
                Assert.AreEqual(before, SettingsStore.Current.ReadBlob(PowerScriptsPaths.ConfigFileName));
                var reloaded = CreateViewModel();
                Assert.IsFalse(reloaded.IsMxcFilesystemRestrictionEnabled);
                Assert.IsFalse(reloaded.IsMxcNetworkRestrictionEnabled);
                Assert.IsFalse(reloaded.IsDialogRestrictionEnabled);
                Assert.IsTrue(reloaded.IsInputSimulationRestrictionEnabled);
                Assert.IsNull(PowerScriptsConfig.Read()["mxc"]["enabled"]);
            }
            finally
            {
                SettingsStore.Current = previous;
                directory.Delete(true);
            }
        }

        [TestMethod]
        [DoNotParallelize]
        public async Task AcceptingOnePolicyDoesNotApprovePreviouslyUnconfirmedGrants()
        {
            var directory = Directory.CreateTempSubdirectory("PowerScripts-settings-");
            var previous = SettingsStore.Current;
            try
            {
                SettingsStore.Current = new FileSettingsStore(directory.FullName);
                var vm = CreateViewModel();
                const string unconfirmed = """
                    {"mxc":{"enabled":false,"riskAccepted":false,"disabledPolicies":["filesystem"],
                    "access":{"desktop":{"allowDialogs":true},"filesystem":{"blockedPaths":["C:\\private"]}}}}
                    """;
                SettingsStore.Current.WriteBlob(PowerScriptsPaths.ConfigFileName, unconfirmed);
                Assert.IsTrue(await vm.TrySetGlobalMxcPolicyAsync("network", false, true));
                var saved = CreateViewModel();
                Assert.IsTrue(saved.IsMxcEnabled);
                Assert.IsFalse(saved.IsMxcNetworkRestrictionEnabled);
                Assert.IsTrue(saved.IsMxcFilesystemRestrictionEnabled);
                Assert.IsTrue(saved.IsDialogRestrictionEnabled);
                Assert.AreEqual(@"C:\private", saved.GetAdvancedAccess().Filesystem.BlockedPaths.Single());
            }
            finally
            {
                SettingsStore.Current = previous;
                directory.Delete(true);
            }
        }

        [TestMethod]
        [DoNotParallelize]
        [DataRow("mode")]
        [DataRow("interpreter")]
        [DataRow("distribution")]
        [DataRow("image")]
        [DataRow("folder")]
        public async Task FailedRuntimeSaveKeepsCommittedValuesAndCanBeRetried(string change)
        {
            var directory = Directory.CreateTempSubdirectory("PowerScripts-settings-");
            var previous = SettingsStore.Current;
            try
            {
                SettingsStore.Current = new FileSettingsStore(directory.FullName);
                SettingsStore.Current.WriteBlob(PowerScriptsPaths.ConfigFileName, "{}");
                var vm = CreateViewModel();
                var folder = vm.ScriptsFolder;
                Task Apply() => change switch
                {
                    "mode" => vm.SetPythonModeAsync(1),
                    "interpreter" => vm.SetPythonInterpreterPathAsync(@"C:\python.exe"),
                    "distribution" => vm.SetWslDistributionAsync("Ubuntu"),
                    "image" => vm.SetLinuxContainerImageAsync("test-image"),
                    _ => vm.SetScriptsFolderAsync(@"C:\scripts"),
                };
                using (File.Open(Path.Combine(directory.FullName, PowerScriptsPaths.ConfigFileName), FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    await Assert.ThrowsExactlyAsync<IOException>(() => Apply());
                }

                Assert.AreEqual(0, vm.PythonModeIndex);
                Assert.AreEqual(string.Empty, vm.PythonInterpreterPath);
                Assert.AreEqual(string.Empty, vm.WslDistribution);
                Assert.AreEqual(string.Empty, vm.LinuxContainerImage);
                Assert.AreEqual(folder, vm.ScriptsFolder);
                Assert.IsFalse(vm.IsSettingsSaving);
                await Apply();
                var reloaded = CreateViewModel();
                Assert.AreEqual(change == "mode" ? 1 : 0, reloaded.PythonModeIndex);
                Assert.AreEqual(change == "interpreter" ? @"C:\python.exe" : string.Empty, reloaded.PythonInterpreterPath);
                Assert.AreEqual(change == "distribution" ? "Ubuntu" : string.Empty, reloaded.WslDistribution);
                Assert.AreEqual(change == "image" ? "test-image" : string.Empty, reloaded.LinuxContainerImage);
                if (change == "folder")
                {
                    Assert.AreEqual(@"C:\scripts", PowerScriptsConfig.Read()["scriptsRoot"].GetValue<string>());
                }
            }
            finally
            {
                SettingsStore.Current = previous;
                directory.Delete(true);
            }
        }

        [TestMethod]
        [DoNotParallelize]
        [DataRow(false)]
        [DataRow(true)]
        public async Task SettingsSavesStayResponsiveAndOrderedAndPreserveConcurrentEdits(bool failFirst)
        {
            var directory = Directory.CreateTempSubdirectory("PowerScripts-settings-");
            var previous = SettingsStore.Current;
            var inner = new FileSettingsStore(directory.FullName);
            using var store = new BlockingSettingsStore(inner, failFirst);
            var tasks = new List<Task>();
            try
            {
                inner.WriteBlob(PowerScriptsPaths.ConfigFileName, """{"python":{"timeoutSeconds":91,"wsl":{"containerImage":"existing-image"}}}""");
                SettingsStore.Current = store;
                var vm = CreateViewModel();
                var first = vm.SetPythonModeAsync(1);
                tasks.Add(first);
                await store.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                var closing = vm.WaitForPendingSettingsSavesAsync();
                Assert.IsFalse(closing.IsCompleted);
                var second = vm.SetPythonModeAsync(2);
                var third = vm.SetPythonInterpreterPathAsync(@"C:\python.exe");
                tasks.Add(second);
                tasks.Add(third);
                Assert.IsFalse(first.IsCompleted);
                Assert.IsFalse(second.IsCompleted);
                Assert.IsFalse(third.IsCompleted);
                Assert.IsTrue(vm.IsSettingsSaving);
                Assert.AreEqual(0, vm.PythonModeIndex);
                Assert.AreEqual(string.Empty, vm.PythonInterpreterPath);
                Assert.AreEqual(1, store.Writes);
                PowerScriptsConfig.Update(
                    config =>
                    {
                        config["scriptsRoot"] = @"C:\new-root";
                        ((JsonObject)config["python"])["futureOption"] = true;
                    },
                    inner);
                store.Release.Set();
                if (failFirst)
                {
                    await Assert.ThrowsExactlyAsync<IOException>(() => first);
                }
                else
                {
                    await first;
                }

                await Task.WhenAll(second, third).WaitAsync(TimeSpan.FromSeconds(5));
                Assert.AreEqual(!failFirst, await closing.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.IsTrue(await vm.WaitForPendingSettingsSavesAsync());
                Assert.AreEqual(2, vm.PythonModeIndex);
                Assert.AreEqual(@"C:\python.exe", vm.PythonInterpreterPath);
                Assert.IsFalse(vm.IsSettingsSaving);
                var config = PowerScriptsConfig.Read();
                Assert.AreEqual("wsl", config["python"]["mode"].GetValue<string>());
                Assert.AreEqual(@"C:\python.exe", config["python"]["windows"]["interpreterPath"].GetValue<string>());
                Assert.AreEqual("existing-image", config["python"]["wsl"]["containerImage"].GetValue<string>());
                Assert.AreEqual(91, config["python"]["timeoutSeconds"].GetValue<int>());
                Assert.IsTrue(config["python"]["futureOption"].GetValue<bool>());
                Assert.AreEqual(@"C:\new-root", config["scriptsRoot"].GetValue<string>());
            }
            finally
            {
                store.Release.Set();
                try
                {
                    await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5));
                }
                catch (IOException)
                {
                }

                SettingsStore.Current = previous;
                directory.Delete(true);
            }
        }

        [TestMethod]
        [DoNotParallelize]
        public void SettingsWriterRunsOffTheUiContextAndCommitsBackOnIt()
        {
            var directory = Directory.CreateTempSubdirectory("PowerScripts-settings-");
            var previous = SettingsStore.Current;
            var previousContext = SynchronizationContext.Current;
            var context = new PumpSynchronizationContext();
            using var store = new BlockingSettingsStore(new FileSettingsStore(directory.FullName), false);
            Task save = null;
            try
            {
                SettingsStore.Current = store;
                var vm = CreateViewModel();
                var uiThread = Environment.CurrentManagedThreadId;
                var notifications = new List<int>();
                vm.PropertyChanged += (_, _) => notifications.Add(Environment.CurrentManagedThreadId);
                SynchronizationContext.SetSynchronizationContext(context);
                save = vm.SetPythonModeAsync(1);
                Assert.IsTrue(store.Entered.Task.Wait(TimeSpan.FromSeconds(5)));
                Assert.AreNotEqual(uiThread, store.WriterThread);
                Assert.IsFalse(save.IsCompleted);
                var heartbeat = false;
                context.Post(_ => heartbeat = true, null);
                context.RunUntil(() => heartbeat);
                Assert.AreEqual(0, vm.PythonModeIndex);
                store.Release.Set();
                context.RunUntil(() => save.IsCompleted);
                save.GetAwaiter().GetResult();
                Assert.AreEqual(1, vm.PythonModeIndex);
                Assert.IsTrue(notifications.Count > 0);
                Assert.IsTrue(notifications.All(thread => thread == uiThread));
            }
            finally
            {
                store.Release.Set();
                if (save is not null)
                {
                    context.RunUntil(() => save.IsCompleted);
                }

                SynchronizationContext.SetSynchronizationContext(previousContext);
                SettingsStore.Current = previous;
                directory.Delete(true);
            }
        }

        private sealed class BlockingSettingsStore(ISettingsStore inner, bool failFirst) : ISettingsStore, IDisposable
        {
            private int _writes;

            public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public ManualResetEventSlim Release { get; } = new();

            public int Writes => Volatile.Read(ref _writes);

            public int WriterThread { get; private set; }

            public string ReadBlob(string key) => inner.ReadBlob(key);

            public string ReadBlobSnapshot(string key) => inner.ReadBlobSnapshot(key);

            public void WriteBlob(string key, string contents) => inner.WriteBlob(key, contents);

            public bool UpdateBlob(string key, Func<string, string> update)
            {
                if (Interlocked.Increment(ref _writes) == 1)
                {
                    WriterThread = Environment.CurrentManagedThreadId;
                    Entered.SetResult();
                    if (!Release.Wait(TimeSpan.FromSeconds(10)))
                    {
                        throw new TimeoutException("The test did not release the writer.");
                    }

                    if (failFirst)
                    {
                        throw new IOException("The first test write failed.");
                    }
                }

                return inner.UpdateBlob(key, update);
            }

            public void Dispose() => Release.Dispose();
        }

        private sealed class PumpSynchronizationContext : SynchronizationContext
        {
            private readonly ConcurrentQueue<(SendOrPostCallback Callback, object State)> _callbacks = new();

            public override void Post(SendOrPostCallback callback, object state) => _callbacks.Enqueue((callback, state));

            public void RunUntil(Func<bool> completed)
            {
                var timer = Stopwatch.StartNew();
                while (!completed())
                {
                    if (timer.Elapsed > TimeSpan.FromSeconds(5))
                    {
                        throw new TimeoutException("The UI context did not complete the save.");
                    }

                    if (_callbacks.TryDequeue(out var work))
                    {
                        work.Callback(work.State);
                    }
                    else
                    {
                        Thread.Sleep(1);
                    }
                }
            }
        }

        [TestMethod]
        public async Task ConfirmedClearWaitsForActivityRefreshButTicksDoNotQueue()
        {
            var vm = CreateViewModel();
            var list = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = new List<string>();
            Task<string> Invoke(string command)
            {
                calls.Add(command);
                return command == "list" ? list.Task : Task.FromResult("[]");
            }

            var first = vm.RefreshActivityAsync(false, Invoke);
            var clear = vm.RefreshActivityAsync(true, Invoke);
            await vm.RefreshActivityAsync(false, Invoke);
            Assert.IsFalse(clear.IsCompleted);
            list.SetResult("[]");
            await Task.WhenAll(first, clear).WaitAsync(TimeSpan.FromSeconds(5));
            CollectionAssert.AreEqual(ListThenClear, calls);
            Assert.IsFalse(vm.IsActivityBusy);
        }

        [TestMethod]
        public async Task DistributionDiscoveryStopsAProcessHoldingStdoutOpen()
        {
            var marker = Path.GetTempFileName();
            try
            {
                var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                };
                start.ArgumentList.Add("-NoProfile");
                start.ArgumentList.Add("-Command");
                start.ArgumentList.Add($"[IO.File]::WriteAllText('{marker.Replace("'", "''", StringComparison.Ordinal)}', [string]$PID); Start-Sleep 30");
                var output = await PowerScriptsViewModel.ReadDistributionListAsync(start, TimeSpan.FromSeconds(3)).WaitAsync(TimeSpan.FromSeconds(10));
                Assert.AreEqual(string.Empty, output);
                var pid = int.Parse(File.ReadAllText(marker), System.Globalization.CultureInfo.InvariantCulture);
                Assert.ThrowsExactly<ArgumentException>(() => Process.GetProcessById(pid));
            }
            finally
            {
                File.Delete(marker);
            }
        }

        private static PowerScriptsViewModel CreateViewModel() =>
            new(Mock.Of<ISettingsRepository<GeneralSettings>>(r => r.SettingsConfig == new GeneralSettings()), null);

        [TestMethod]
        public void AdvancedAccessRequiresConfirmationForNewGrantsButNotAdditionalBlocks()
        {
            var current = new SandboxAccessSettings();
            current.Desktop.AllowNotifications = true;
            var proposed = current.Clone();
            proposed.Filesystem.BlockedPaths.Add(@"C:\private");
            Assert.IsFalse(PowerScriptsViewModel.RequiresAdvancedAccessConfirmation(proposed, current));
            proposed.Desktop.AllowInputSimulation = true;
            Assert.IsTrue(PowerScriptsViewModel.RequiresAdvancedAccessConfirmation(proposed, current));
            proposed.Desktop.AllowInputSimulation = false;
            proposed.Filesystem.ReadWritePaths.Add(@"C:\documents");
            Assert.IsTrue(PowerScriptsViewModel.RequiresAdvancedAccessConfirmation(proposed, current));
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void RemovingAFileBlockRequiresConfirmationEvenWhenTheGrantIsUnchanged(bool writeOnly)
        {
            var current = new SandboxAccessSettings();
            current.Filesystem.ReadWritePaths.Add(@"C:\documents");
            var restricted = current.Clone();
            var blocks = writeOnly ? restricted.Filesystem.WriteBlockedPaths : restricted.Filesystem.BlockedPaths;
            blocks.Add(@"C:\documents\private");

            Assert.IsFalse(PowerScriptsViewModel.RequiresAdvancedAccessConfirmation(restricted, current));
            Assert.IsTrue(PowerScriptsViewModel.RequiresAdvancedAccessConfirmation(current, restricted));
        }

        [TestMethod]
        public void AdvancedAccessLoadsUnacceptedGrantsRestrictivelyAndKeepsBlocks()
        {
            var saved = new SandboxAccessSettings();
            saved.Filesystem.ReadWritePaths.Add(@"C:\documents");
            saved.Filesystem.WriteBlockedPaths.Add(@"C:\private");
            saved.Desktop.AllowDialogs = true;
            var rejected = PowerScriptsViewModel.ResolveAdvancedAccess(saved, riskAccepted: false);
            Assert.IsFalse(rejected.HasGrants);
            Assert.AreEqual(1, rejected.Filesystem.WriteBlockedPaths.Count);
            var accepted = PowerScriptsViewModel.ResolveAdvancedAccess(saved, riskAccepted: true);
            Assert.IsTrue(accepted.HasGrants);
            accepted.Filesystem.ReadWritePaths.Clear();
            Assert.AreEqual(1, saved.Filesystem.ReadWritePaths.Count);
        }

        [TestMethod]
        [DataRow("windows")]
        [DataRow("input")]
        [DataRow("notifications")]
        [DataRow("dialogs")]
        [DataRow("applications")]
        [DataRow("registry")]
        public void DesktopRestrictionChangesAreIndependentAndPreserveConfiguredScopes(string policy)
        {
            var current = new SandboxAccessSettings();
            current.Desktop.AllowedApplications.Add(@"C:\apps\example.exe");
            current.Desktop.RegistryReadKeys.Add(@"HKCU\Software\Example");
            var allowed = PowerScriptsViewModel.WithDesktopRestriction(current, policy, enabled: false);
            Assert.IsTrue(PowerScriptsViewModel.RequiresAdvancedAccessConfirmation(allowed, current));
            Assert.IsFalse(current.Desktop.AllowApplicationLaunch);
            Assert.AreEqual(1, allowed.Desktop.AllowedApplications.Count);
            Assert.AreEqual(1, allowed.Desktop.RegistryReadKeys.Count);
            var blocked = PowerScriptsViewModel.WithDesktopRestriction(allowed, policy, enabled: true);
            Assert.IsFalse(PowerScriptsViewModel.RequiresAdvancedAccessConfirmation(blocked, allowed));
            Assert.AreEqual(1, blocked.Desktop.AllowedApplications.Count);
            Assert.AreEqual(1, blocked.Desktop.RegistryReadKeys.Count);
        }

        [TestMethod]
        public void CatalogueFiltersImageAndAudioIndependentlyInBothDirections()
        {
            var image = new PowerScriptListItem { Id = "image", Io = new PowerScriptIo { Input = "image", Output = "audio" } };
            var audio = new PowerScriptListItem { Id = "audio", Io = new PowerScriptIo { Input = "audio", Output = "image" } };
            var scripts = new[] { image, audio };
            Assert.AreSame(image, PowerScriptsViewModel.FilterAndSortScripts(scripts, 0, 4, 5).Single());
            Assert.AreSame(audio, PowerScriptsViewModel.FilterAndSortScripts(scripts, 0, 5, 4).Single());
            Assert.AreEqual(0, PowerScriptsViewModel.FilterAndSortScripts(scripts, 0, 4, 4).Count);
        }

        [TestMethod]
        [DataRow("Python")]
        [DataRow("python")]
        public void PythonUsesADistinctFallbackWhilePowerShellKeepsItsIcon(string runtime)
        {
            var powershell = new PowerScriptListItem { Runtime = "PowerShell" };
            var python = new PowerScriptListItem { Runtime = runtime };

            Assert.AreEqual("\uE756", powershell.DefaultIconGlyph);
            Assert.AreNotEqual(powershell.DefaultIconGlyph, python.DefaultIconGlyph);
            Assert.AreEqual(new PowerScriptListItem { Runtime = "Python" }.DefaultIconGlyph, python.DefaultIconGlyph);
        }

        [TestMethod]
        public void AuthorIconTakesPrecedenceAndDecodeFailureRestoresPythonFallback()
        {
            var script = new PowerScriptListItem { Runtime = "Python", IconPath = @"C:\scripts\assets\script.ico" };
            Assert.IsTrue(script.HasIcon);
            Assert.IsNotNull(script.IconSourcePath);

            script.MarkIconUnavailable();

            Assert.IsFalse(script.HasIcon);
            Assert.IsNull(script.IconSourcePath);
            Assert.IsTrue(script.HasIconWarning);
            Assert.AreEqual(new PowerScriptListItem { Runtime = "Python" }.DefaultIconGlyph, script.DefaultIconGlyph);
            Assert.AreNotEqual(new PowerScriptListItem { Runtime = "PowerShell" }.DefaultIconGlyph, script.DefaultIconGlyph);
        }

        [TestMethod]
        [DataRow(".mp3", ".mp3")]
        [DataRow("mp3", ".mp3")]
        public void CatalogueSummaryShowsAcceptedFileType(string extension, string expected)
        {
            var script = new PowerScriptListItem
            {
                Runtime = "Python",
                Io = new PowerScriptIo { Input = "files", Output = "text" },
                Input = new PowerScriptInput { Extensions = new() { extension } },
            };

            StringAssert.StartsWith(script.CatalogueSummary, $"Python \u00b7 {expected} \u2192 ");
            Assert.AreEqual("files", script.Io.Input);
        }

        [TestMethod]
        public void CatalogueSummaryListsMultipleFileTypesWithoutDuplicates()
        {
            var script = new PowerScriptListItem
            {
                Io = new PowerScriptIo { Input = "files" },
                Input = new PowerScriptInput { Extensions = new() { ".mp3", "wav", ".MP3" } },
            };

            Assert.AreEqual(".mp3, .wav", script.InputDisplay);
            StringAssert.Contains(script.CatalogueSummary, "\u00b7 .mp3, .wav \u2192 ");
        }

        [TestMethod]
        public void WildcardInputShowsAllFilesEvenAlongsideSpecificExtensions()
        {
            var script = new PowerScriptListItem
            {
                Io = new PowerScriptIo { Input = "files" },
                Input = new PowerScriptInput { Extensions = new() { "*", ".mp3" } },
            };
            var allFiles = script.InputDisplay;

            Assert.AreNotEqual("*", allFiles);
            Assert.IsFalse(script.CatalogueSummary.Contains(".mp3", StringComparison.Ordinal));
            script.Input.Extensions.Remove(".mp3");
            Assert.AreEqual(allFiles, script.InputDisplay);
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void UnspecifiedExtensionsKeepTheGenericFileLabel(bool hasInputMetadata)
        {
            var script = new PowerScriptListItem
            {
                Runtime = "Python",
                Io = new PowerScriptIo { Input = "files", Output = "text" },
                Input = hasInputMetadata ? new PowerScriptInput() : null,
            };

            var generic = new PowerScriptListItem { Runtime = "Python", Io = script.Io };
            Assert.AreEqual(generic.CatalogueSummary, script.CatalogueSummary);
        }

        [TestMethod]
        [DataRow("none")]
        [DataRow("text")]
        public void NonFileInputKeepsItsTypeInsteadOfExtensionMetadata(string input)
        {
            var script = new PowerScriptListItem
            {
                Runtime = "Python",
                Io = new PowerScriptIo { Input = input, Output = "text" },
                Input = new PowerScriptInput { Extensions = new() { ".mp3" } },
            };

            var withoutExtensions = new PowerScriptListItem { Runtime = "Python", Io = script.Io };
            Assert.AreEqual(withoutExtensions.CatalogueSummary, script.CatalogueSummary);
        }

        [TestMethod]
        [DataRow("Python", false)]
        [DataRow("python", true)]
        public void DisabledPythonIsHiddenAndRestoredWithoutRemovingInstalledScripts(string runtime, bool explicitExecution)
        {
            var scripts = CreateCatalogue();
            scripts[1].Runtime = runtime;
            scripts[1].HasExplicitExecution = explicitExecution;
            var visible = PowerScriptsViewModel.FilterAndSortScripts(scripts, 0, 0, pythonEnabled: false);
            Assert.AreEqual("action,text", string.Join(",", visible.Select(script => script.Id)));
            Assert.AreEqual(3, scripts.Length);
            Assert.AreSame(scripts[0], visible[0]);
            Assert.AreSame(scripts[1], PowerScriptsViewModel.FilterAndSortScripts(scripts, 0, 0, pythonEnabled: true)[^1]);
        }

        [TestMethod]
        public void RuntimeVisibilityCombinesWithSearchAndIoFilters()
        {
            var scripts = CreateCatalogue();
            Assert.AreEqual(0, PowerScriptsViewModel.FilterAndSortScripts(scripts, 1, 2, 1, "zeb", pythonEnabled: false).Count);
            Assert.AreSame(scripts[1], PowerScriptsViewModel.FilterAndSortScripts(scripts, 1, 2, 1, "zeb", pythonEnabled: true).Single());
            Assert.AreSame(scripts[2], PowerScriptsViewModel.FilterAndSortScripts(scripts, 1, 3, 2, "br", pythonEnabled: false).Single());
        }

        [TestMethod]
        public void CatalogueFiltersByPrimaryInputWithoutChangingScriptInstances()
        {
            var scripts = CreateCatalogue();
            var noInput = PowerScriptsViewModel.FilterAndSortScripts(scripts, 0, 1);
            Assert.AreEqual(1, noInput.Count);
            Assert.AreSame(scripts[0], noInput[0], "Filtering must preserve each script's policy state.");
            Assert.AreEqual("action", noInput[0].Id);
            Assert.AreEqual(3, scripts.Length);

            var files = PowerScriptsViewModel.FilterAndSortScripts(scripts, 0, 2);
            Assert.AreEqual("files", files.Single().Id);
        }

        [TestMethod]
        [DataRow(0, "action", "text", "files")]
        [DataRow(1, "files", "text", "action")]
        [DataRow(2, "files", "action", "text")]
        [DataRow(3, "text", "files", "action")]
        [DataRow(4, "action", "text", "files")]
        public void CatalogueSortsBySelectedMetadata(int sortIndex, string first, string second, string third)
        {
            var sorted = PowerScriptsViewModel.FilterAndSortScripts(CreateCatalogue(), sortIndex, 0);
            CollectionAssert.AreEqual(new[] { first, second, third }, sorted.Select(script => script.Id).ToArray());
        }

        [TestMethod]
        public void CatalogueCanRecoverFromAnEmptyFilter()
        {
            var scripts = CreateCatalogue().Take(2).ToArray();
            Assert.AreEqual(0, PowerScriptsViewModel.FilterAndSortScripts(scripts, 0, 3).Count);
            Assert.AreEqual(2, PowerScriptsViewModel.FilterAndSortScripts(scripts, 0, 0).Count);
        }

        [TestMethod]
        [DataRow(0, "action,text,files")]
        [DataRow(1, "files")]
        [DataRow(2, "text")]
        [DataRow(3, "action")]
        public void CatalogueFiltersByOutput(int outputFilter, string expectedIds)
        {
            var visible = PowerScriptsViewModel.FilterAndSortScripts(CreateCatalogue(), 0, 0, outputFilter);
            Assert.AreEqual(expectedIds, string.Join(",", visible.Select(script => script.Id)));
        }

        [TestMethod]
        public void CatalogueCombinesNameInputAndOutputWithoutReplacingScriptInstances()
        {
            var scripts = CreateCatalogue();
            var visible = PowerScriptsViewModel.FilterAndSortScripts(scripts, 0, 2, 1, "  eBR  ");
            Assert.AreSame(scripts[1], visible.Single());
            Assert.AreEqual(0, PowerScriptsViewModel.FilterAndSortScripts(scripts, 0, 3, 1, "ebr").Count);
            Assert.AreEqual(0, PowerScriptsViewModel.FilterAndSortScripts(scripts, 0, 2, 3, "ebr").Count);
            Assert.AreEqual(0, PowerScriptsViewModel.FilterAndSortScripts(scripts, 0, 2, 1, "files").Count, "Search matches the display name, not the action ID.");
        }

        [TestMethod]
        public void CatalogueSortsNameSearchResultsAndRecoversWhenSearchIsCleared()
        {
            var scripts = CreateCatalogue();
            var visible = PowerScriptsViewModel.FilterAndSortScripts(scripts, 1, 0, 0, "a");
            Assert.AreEqual("files,text,action", string.Join(",", visible.Select(script => script.Id)));
            Assert.AreEqual(0, PowerScriptsViewModel.FilterAndSortScripts(scripts, 0, 0, 3, "no matching name").Count);
            Assert.AreSame(scripts[0], PowerScriptsViewModel.FilterAndSortScripts(scripts, 0, 0, 3, "   ").Single(), "Clearing search must preserve the active output filter.");
            Assert.AreEqual(3, PowerScriptsViewModel.FilterAndSortScripts(scripts, 0, 0, 0, null).Count);
        }

        private static PowerScriptListItem[] CreateCatalogue() => new[]
        {
            new PowerScriptListItem { Id = "action", Name = "alpha", Runtime = "PowerShell", Io = new PowerScriptIo { Input = "none", Output = "text" } },
            new PowerScriptListItem { Id = "files", Name = "Zebra", Runtime = "Python", Io = new PowerScriptIo { Input = "files", Output = "none" } },
            new PowerScriptListItem { Id = "text", Name = "Bravo", Runtime = "PowerShell", Io = new PowerScriptIo { Input = "text", Output = "files" } },
        };

        [TestMethod]
        public void MxcSafeSettingsDoNotRequireRiskAcceptance()
        {
            Assert.IsFalse(PowerScriptsViewModel.RequiresMxcRiskAcceptance(true, Array.Empty<string>()));
            Assert.IsFalse(PowerScriptsViewModel.RequiresMxcRiskAcceptance(null, Array.Empty<string>()));
        }

        [TestMethod]
        public void MxcDisabledExecutionRequiresRiskAcceptance()
        {
            Assert.IsTrue(PowerScriptsViewModel.RequiresMxcRiskAcceptance(false, Array.Empty<string>()));
        }

        [TestMethod]
        [DataRow(PowerScriptListItem.NetworkPolicy)]
        [DataRow(PowerScriptListItem.SystemSettingsPolicy)]
        public void MxcDisabledKnownPolicyRequiresRiskAcceptance(string policy)
        {
            Assert.IsTrue(PowerScriptsViewModel.RequiresMxcRiskAcceptance(
                true,
                new[] { policy }));
        }

        [TestMethod]
        public void MxcSystemSettingsChangesDoNotDisableOtherProtections()
        {
            var script = new PowerScriptListItem();
            script.ApplyGlobalMxcSettings(true, new[] { PowerScriptListItem.SystemSettingsPolicy });
            Assert.IsFalse(script.IsSystemSettingsRestrictionEffective);
            Assert.IsTrue(script.IsMxcEffectivelyEnabled);
            Assert.IsTrue(script.IsFilesystemRestrictionEffective);
            Assert.IsTrue(script.IsNetworkRestrictionEffective);
            Assert.IsTrue(script.IsUiRestrictionEffective);
            Assert.IsTrue(script.IsLeastPrivilegeRestrictionEffective);
            script.ApplyGlobalMxcSettings(true, Array.Empty<string>());
            Assert.IsTrue(script.IsSystemSettingsRestrictionEffective);
        }

        [TestMethod]
        public void MxcUnknownPolicyDoesNotWeakenIsolation()
        {
            Assert.IsFalse(PowerScriptsViewModel.RequiresMxcRiskAcceptance(
                true,
                UnknownPolicy));
        }

        [TestMethod]
        [DoNotParallelize]
        public async Task TurningOffSandboxRequiresConfirmationAndCanBeReversed()
        {
            var directory = Directory.CreateTempSubdirectory("PowerScripts-settings-");
            var previous = SettingsStore.Current;
            try
            {
                SettingsStore.Current = new FileSettingsStore(directory.FullName);
                var vm = CreateViewModel();
                Assert.IsTrue(vm.IsMxcEnabled);
                Assert.IsFalse(await vm.TrySetMxcEnabledAsync(false, false));
                Assert.IsNull(PowerScriptsConfig.Read()["mxc"]);

                Assert.IsTrue(await vm.TrySetMxcEnabledAsync(false, true));
                var reloaded = CreateViewModel();
                Assert.IsFalse(reloaded.IsMxcEnabled);
                Assert.IsTrue(await reloaded.TrySetMxcEnabledAsync(true, false));
                Assert.IsTrue(CreateViewModel().IsMxcEnabled);
                Assert.IsFalse(PowerScriptsConfig.Read()["mxc"]["riskAccepted"].GetValue<bool>());
            }
            finally
            {
                SettingsStore.Current = previous;
                directory.Delete(true);
            }
        }
    }
}
