// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

// Regression tests for Patch A (Settings polling lifecycle).
// These tests intentionally use source-contract assertions (the same technique already used
// by MouseWithoutBordersPairingPresentationTests.cs in this repo) rather than instantiating
// the WinUI-bound ViewModel, because constructing it requires a live DispatcherQueue and IPC.
// They fail against the unpatched source and pass against the patched source.
//
// To run in a full dev environment: drop this file into
//   src/settings-ui/Settings.UI.UnitTests/ViewModelTests/
// and build via tools\build\build.cmd (VS 2022 + Windows SDK + .NET SDK required).
using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ViewModelTests
{
    [TestClass]
    public sealed class MouseWithoutBordersPollingLifecycleTests
    {
        private const string ViewModelRelPath =
            @"src\settings-ui\Settings.UI\ViewModels\MouseWithoutBordersViewModel.cs";

        private const string PageRelPath =
            @"src\settings-ui\Settings.UI\SettingsXAML\Views\MouseWithoutBordersPage.xaml.cs";

        private static string ReadSource(string repoRelativePath)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, repoRelativePath);
                if (File.Exists(candidate))
                {
                    return File.ReadAllText(candidate).Replace("\r\n", "\n");
                }

                dir = dir.Parent;
            }

            // Fallback for CI layouts that stage sources next to the test binary.
            var local = Path.Combine(AppContext.BaseDirectory, Path.GetFileName(repoRelativePath));
            Assert.IsTrue(File.Exists(local), "Could not locate source file: " + repoRelativePath);
            return File.ReadAllText(local).Replace("\r\n", "\n");
        }

        private static string ViewModel() => ReadSource(ViewModelRelPath);

        private static string Page() => ReadSource(PageRelPath);

        [TestMethod]
        public void ViewModelExposesIdempotentStartStopMethods()
        {
            var src = ViewModel();
            StringAssert.Contains(src, "internal void StartMachineStatusPolling()");
            StringAssert.Contains(src, "internal void StopMachineStatusPolling()");

            // Idempotent guards are the core of "no duplicate polling task".
            StringAssert.Contains(src, "if (_machineStatusPollingActive)\n            {\n                return;");
            StringAssert.Contains(src, "if (!_machineStatusPollingActive)\n            {\n                return;");
        }

        [TestMethod]
        public void ConstructorStartsPollingThroughIdempotentHelper()
        {
            var src = ViewModel();
            var ctor = src.Substring(src.IndexOf("public MouseWithoutBordersViewModel(", StringComparison.Ordinal));
            ctor = ctor.Substring(0, ctor.IndexOf("internal void StartMachineStatusPolling()", StringComparison.Ordinal));
            StringAssert.Contains(ctor, "StartMachineStatusPolling();");

            // The old non-idempotent direct CTS creation must be gone from the constructor.
            Assert.IsFalse(ctor.Contains("_cancellationTokenSource = new CancellationTokenSource();"));
        }

        [TestMethod]
        public void OnPageLoadedRestartsPollingForPageReentry()
        {
            var src = ViewModel();
            var loaded = src.Substring(src.IndexOf("public override void OnPageLoaded()", StringComparison.Ordinal));
            loaded = loaded.Substring(0, loaded.IndexOf("public void ResetPairingUiState()", StringComparison.Ordinal));
            StringAssert.Contains(loaded, "StartMachineStatusPolling();");
        }

        [TestMethod]
        public void DisposeStopsPollingBeforeReleasingResources()
        {
            var src = ViewModel();
            var dispose = src.Substring(src.IndexOf("protected override void Dispose(bool disposing)", StringComparison.Ordinal));
            StringAssert.Contains(dispose, "StopMachineStatusPolling();");

            // Stop must be called before the CTS is disposed/nulled.
            var stopAt = dispose.IndexOf("StopMachineStatusPolling();", StringComparison.Ordinal);
            var ctsDisposeAt = dispose.IndexOf("_cancellationTokenSource = null;", StringComparison.Ordinal);
            Assert.IsTrue(stopAt >= 0 && ctsDisposeAt > stopAt, "Stop must precede CTS teardown");
        }

        [TestMethod]
        public void PageUnloadedStopsPollingWithoutDisposingViewModel()
        {
            var page = Page();
            var unloaded = page.Substring(page.IndexOf("Unloaded +=", StringComparison.Ordinal));
            StringAssert.Contains(unloaded, "ViewModel.StopMachineStatusPolling();");

            // Disposing the ViewModel on Unloaded would break page reuse.
            Assert.IsFalse(unloaded.Contains("ViewModel.Dispose()"));
        }

        [TestMethod]
        public void PageLoadedStillDrivesViewModelOnPageLoaded()
        {
            var page = Page();
            var loaded = page.Substring(
                page.IndexOf("Loaded += async", StringComparison.Ordinal),
                page.IndexOf("Unloaded +=", StringComparison.Ordinal));
            StringAssert.Contains(loaded, "ViewModel.OnPageLoaded();");
        }

        [TestMethod]
        public void FaultedPreviousTaskDoesNotBlockNewLoop()
        {
            var src = ViewModel();
            int awaitAt = src.IndexOf("await previousThreadTask;", StringComparison.Ordinal);
            Assert.IsTrue(awaitAt >= 0, "chained previous task must be awaited");
            var tail = src.Substring(awaitAt, 200);

            // Review hypothesis 5: cancellation-only catch lets a faulted previous
            // task kill the new polling loop permanently.
            StringAssert.Contains(tail, "catch (Exception)");
        }
    }
}
