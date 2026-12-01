// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
        [DoNotParallelize]
        [DataRow("enabled")]
        [DataRow("policy")]
        [DataRow("access")]
        public void FailedSandboxSaveLeavesCommittedStateAndCanBeRetried(string change)
        {
            var directory = Directory.CreateTempSubdirectory("PowerScripts-settings-");
            var previous = SettingsStore.Current;
            try
            {
                SettingsStore.Current = new FileSettingsStore(directory.FullName);
                SettingsStore.Current.WriteBlob(PowerScriptsPaths.ConfigFileName, """{"mxc":{"enabled":true}}""");
                var vm = CreateViewModel();
                bool Apply() => change switch
                {
                    "enabled" => vm.TrySetMxcEnabled(false, true),
                    "policy" => vm.TrySetGlobalMxcPolicy("network", false, true),
                    _ => vm.TrySetAdvancedAccess(PowerScriptsViewModel.WithDesktopRestriction(vm.GetAdvancedAccess(), "dialogs", false), true),
                };
                using (File.Open(Path.Combine(directory.FullName, PowerScriptsPaths.ConfigFileName), FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    Assert.ThrowsException<IOException>(() => Apply());
                }

                Assert.IsTrue(vm.IsMxcEnabled && vm.IsMxcNetworkRestrictionEnabled && vm.IsDialogRestrictionEnabled);
                Assert.IsNull(PowerScriptsConfig.Read()["mxc"]["riskAccepted"]);
                Assert.IsTrue(Apply());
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
                Assert.ThrowsException<ArgumentException>(() => Process.GetProcessById(pid));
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

        [DataTestMethod]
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

        [DataTestMethod]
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

        [DataTestMethod]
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

        [DataTestMethod]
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

        [DataTestMethod]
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

        [DataTestMethod]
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

        [DataTestMethod]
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

        [DataTestMethod]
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
        public void MxcUnspecifiedPreferenceFollowsPlatformSupport()
        {
            Assert.IsTrue(PowerScriptsViewModel.ResolveMxcEnabled(null, true));
            Assert.IsFalse(PowerScriptsViewModel.ResolveMxcEnabled(null, false));
        }

        [TestMethod]
        public void MxcExplicitPreferenceOverridesPlatformDefault()
        {
            Assert.IsTrue(PowerScriptsViewModel.ResolveMxcEnabled(true, false));
            Assert.IsFalse(PowerScriptsViewModel.ResolveMxcEnabled(false, true));
        }
    }
}
