// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.PowerToys.Settings.UI.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ViewModelTests
{
    [TestClass]
    public class CmdNotFoundViewModelTests
    {
        [TestMethod]
        public async Task InstallWinGetClientModule_RunsAsynchronouslyAndTracksBusyState()
        {
            var scriptStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var scriptCompletion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            Action<string> capturedOutputCallback = null;

            var viewModel = new CmdNotFoundViewModel(
                async (_, _, _, onOutputUpdated) =>
                {
                    capturedOutputCallback = onOutputUpdated;
                    scriptStarted.TrySetResult(true);
                    return await scriptCompletion.Task;
                },
                isModuleGpoEnabled: false,
                isModuleGpoDisabled: false,
                dispatcherQueue: null,
                autoCheckRequirements: false);

            var operationCompleted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            viewModel.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(CmdNotFoundViewModel.IsOperationInProgress) && !viewModel.IsOperationInProgress)
                {
                    operationCompleted.TrySetResult(true);
                }
            };

            // Execute must return immediately without blocking on script completion.
            viewModel.InstallWinGetClientModuleEventHandler.Execute(null);

            await scriptStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.IsTrue(viewModel.IsOperationInProgress);
            Assert.IsFalse(viewModel.CheckRequirementsEventHandler.CanExecute(null));
            Assert.IsFalse(viewModel.InstallPowerShell7EventHandler.CanExecute(null));
            Assert.IsFalse(viewModel.InstallWinGetClientModuleEventHandler.CanExecute(null));
            Assert.IsFalse(viewModel.InstallModuleEventHandler.CanExecute(null));
            Assert.IsFalse(viewModel.UninstallModuleEventHandler.CanExecute(null));

            capturedOutputCallback?.Invoke("Installing Microsoft.WinGet.Client...\r\n");
            Assert.AreEqual("Installing Microsoft.WinGet.Client...\r\n", viewModel.CommandOutputLog);

            scriptCompletion.SetResult("WinGet Client module updated.\r\n");

            await operationCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.IsFalse(viewModel.IsOperationInProgress);
            Assert.IsTrue(viewModel.IsWinGetClientModuleDetected);
            Assert.AreEqual("WinGet Client module updated.\r\n", viewModel.CommandOutputLog);
            Assert.IsTrue(viewModel.CheckRequirementsEventHandler.CanExecute(null));
            Assert.IsTrue(viewModel.InstallWinGetClientModuleEventHandler.CanExecute(null));
        }

        [TestMethod]
        public async Task Operations_WhileOneIsRunning_IgnoreConcurrentInvocations()
        {
            int invocationCount = 0;
            var scriptCompletion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

            var viewModel = new CmdNotFoundViewModel(
                async (_, _, _, _) =>
                {
                    Interlocked.Increment(ref invocationCount);
                    return await scriptCompletion.Task;
                },
                isModuleGpoEnabled: false,
                isModuleGpoDisabled: false,
                dispatcherQueue: null,
                autoCheckRequirements: false);

            var firstOperation = viewModel.InstallWinGetClientModuleAsync();
            Assert.IsTrue(viewModel.IsOperationInProgress);

            await viewModel.CheckCommandNotFoundRequirementsAsync();
            await viewModel.InstallPowerShell7Async();
            await viewModel.InstallModuleAsync();
            await viewModel.UninstallModuleAsync();

            Assert.AreEqual(1, invocationCount);

            scriptCompletion.SetResult("WinGet Client module detected.\r\n");
            await firstOperation;

            Assert.IsFalse(viewModel.IsOperationInProgress);
        }

        [TestMethod]
        public void Commands_RespectGpoConfiguration()
        {
            var disabledViewModel = new CmdNotFoundViewModel(
                (_, _, _, _) => Task.FromResult(string.Empty),
                isModuleGpoEnabled: false,
                isModuleGpoDisabled: true,
                dispatcherQueue: null,
                autoCheckRequirements: false);

            Assert.IsTrue(disabledViewModel.IsModuleGpoDisabled);
            Assert.IsFalse(disabledViewModel.InstallPowerShell7EventHandler.CanExecute(null));
            Assert.IsFalse(disabledViewModel.InstallWinGetClientModuleEventHandler.CanExecute(null));
            Assert.IsFalse(disabledViewModel.InstallModuleEventHandler.CanExecute(null));
            Assert.IsTrue(disabledViewModel.UninstallModuleEventHandler.CanExecute(null));
            Assert.IsTrue(disabledViewModel.CheckRequirementsEventHandler.CanExecute(null));

            var enabledViewModel = new CmdNotFoundViewModel(
                (_, _, _, _) => Task.FromResult(string.Empty),
                isModuleGpoEnabled: true,
                isModuleGpoDisabled: false,
                dispatcherQueue: null,
                autoCheckRequirements: false);

            Assert.IsTrue(enabledViewModel.IsModuleGpoEnabled);
            Assert.IsTrue(enabledViewModel.InstallPowerShell7EventHandler.CanExecute(null));
            Assert.IsTrue(enabledViewModel.InstallWinGetClientModuleEventHandler.CanExecute(null));
            Assert.IsTrue(enabledViewModel.InstallModuleEventHandler.CanExecute(null));
            Assert.IsFalse(enabledViewModel.UninstallModuleEventHandler.CanExecute(null));
            Assert.IsTrue(enabledViewModel.CheckRequirementsEventHandler.CanExecute(null));
        }

        [TestMethod]
        public async Task CheckCommandNotFoundRequirementsAsync_ParsesScriptOutput()
        {
            var scriptOutput =
                "PowerShell 7.4 or greater detected.\r\n" +
                "WinGet Client module detected.\r\n" +
                "WinGet Client module needs to be updated.\r\n" +
                "Command Not Found module is registered in the profile file.\r\n";

            var viewModel = new CmdNotFoundViewModel(
                (_, _, _, _) => Task.FromResult(scriptOutput),
                isModuleGpoEnabled: false,
                isModuleGpoDisabled: false,
                dispatcherQueue: null,
                autoCheckRequirements: false);

            await viewModel.CheckCommandNotFoundRequirementsAsync();

            Assert.IsTrue(viewModel.IsPowerShell7Detected);
            Assert.IsFalse(viewModel.IsWinGetClientModuleDetected);
            Assert.IsTrue(viewModel.IsCommandNotFoundModuleInstalled);
            Assert.AreEqual(scriptOutput, viewModel.CommandOutputLog);
            Assert.IsFalse(viewModel.IsOperationInProgress);
        }

        [TestMethod]
        public async Task Operation_WhenRunnerThrows_ResetsBusyState()
        {
            var viewModel = new CmdNotFoundViewModel(
                (_, _, _, _) => Task.FromException<string>(new InvalidOperationException("Script failed")),
                isModuleGpoEnabled: false,
                isModuleGpoDisabled: false,
                dispatcherQueue: null,
                autoCheckRequirements: false);

            await viewModel.InstallWinGetClientModuleAsync();

            Assert.IsFalse(viewModel.IsOperationInProgress);
            Assert.IsTrue(viewModel.InstallWinGetClientModuleEventHandler.CanExecute(null));
        }
    }
}
