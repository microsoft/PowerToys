// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.PowerToys.Settings.UI.Views;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.Settings.UI.UnitTests
{
    [TestClass]
    public sealed class PowerAccentCharacterSetsDialogTests
    {
        private const int EAsyncOperationNotStarted = unchecked((int)0x80000019);

        private static readonly string[] ExpectedDialogEvents = new[] { "prepare", "show" };

        [TestMethod]
        [DataRow(false, true)]
        [DataRow(true, false)]
        [DataRow(false, false)]
        public async Task TryOpenRejectsWhenPageIsNotReadyAsync(bool isLoaded, bool hasXamlRoot)
        {
            var controller = new PowerAccentPage.CharacterSetsDialogController();
            int prepareCount = 0;
            int showCount = 0;
            var loggedErrors = new List<(string Message, Exception Exception)>();

            Task ShowDialogAsync()
            {
                showCount++;
                return Task.CompletedTask;
            }

            bool opened = await controller.TryOpenAsync(
                isLoaded: isLoaded,
                hasXamlRoot: hasXamlRoot,
                prepareDialog: () => prepareCount++,
                showDialogAsync: ShowDialogAsync,
                logError: (message, ex) => loggedErrors.Add((message, ex)));

            Assert.IsFalse(opened);
            Assert.IsFalse(controller.IsDialogOpen);
            Assert.AreEqual(0, prepareCount);
            Assert.AreEqual(0, showCount);
            Assert.IsEmpty(loggedErrors);
        }

        [TestMethod]
        [Timeout(15000)]
        public async Task TryOpenPreparesBeforeShowingAndResetsStateOnNormalCloseAsync()
        {
            var controller = new PowerAccentPage.CharacterSetsDialogController();
            var dialogCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var events = new List<string>();
            var loggedErrors = new List<(string Message, Exception Exception)>();

            Task ShowDialogAsync()
            {
                events.Add("show");
                return dialogCompletion.Task;
            }

            var openTask = controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                prepareDialog: () => events.Add("prepare"),
                showDialogAsync: ShowDialogAsync,
                logError: (message, ex) => loggedErrors.Add((message, ex)));

            Assert.IsTrue(controller.IsDialogOpen);
            CollectionAssert.AreEqual(ExpectedDialogEvents, events);

            dialogCompletion.SetResult();
            bool opened = await openTask;

            Assert.IsTrue(opened);
            Assert.IsFalse(controller.IsDialogOpen);
            CollectionAssert.AreEqual(ExpectedDialogEvents, events);
            Assert.IsEmpty(loggedErrors);
        }

        [TestMethod]
        [Timeout(15000)]
        public async Task TryOpenRejectsConcurrentReEntrantInvocationWithoutMutatingOpenDialogAndAllowsSequentialReopenAsync()
        {
            var controller = new PowerAccentPage.CharacterSetsDialogController();
            var firstDialogCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int prepareCount = 0;
            int showCount = 0;
            string activeSearchQuery = string.Empty;

            void PrepareDialog()
            {
                prepareCount++;
                activeSearchQuery = string.Empty;
            }

            Task ShowFirstDialogAsync()
            {
                showCount++;
                return firstDialogCompletion.Task;
            }

            Task ShowSubsequentDialogAsync()
            {
                showCount++;
                return Task.CompletedTask;
            }

            var firstOpenTask = controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                prepareDialog: PrepareDialog,
                showDialogAsync: ShowFirstDialogAsync);

            Assert.IsTrue(controller.IsDialogOpen);
            Assert.AreEqual(1, prepareCount);
            Assert.AreEqual(1, showCount);

            // Simulate user interaction inside the open dialog that prepareDialog would wipe if re-entered.
            activeSearchQuery = "French";

            bool secondOpened = await controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                prepareDialog: PrepareDialog,
                showDialogAsync: ShowSubsequentDialogAsync);

            Assert.IsFalse(secondOpened);
            Assert.IsTrue(controller.IsDialogOpen);
            Assert.AreEqual(1, prepareCount);
            Assert.AreEqual(1, showCount);
            Assert.AreEqual("French", activeSearchQuery);

            firstDialogCompletion.SetResult();
            bool firstOpened = await firstOpenTask;

            Assert.IsTrue(firstOpened);
            Assert.IsFalse(controller.IsDialogOpen);

            bool thirdOpened = await controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                prepareDialog: PrepareDialog,
                showDialogAsync: ShowSubsequentDialogAsync);

            Assert.IsTrue(thirdOpened);
            Assert.IsFalse(controller.IsDialogOpen);
            Assert.AreEqual(2, prepareCount);
            Assert.AreEqual(2, showCount);
            Assert.AreEqual(string.Empty, activeSearchQuery);
        }

        [TestMethod]
        public async Task TryOpenCatchesComExceptionAndRecoversForSubsequentOpenAsync()
        {
            var controller = new PowerAccentPage.CharacterSetsDialogController();
            var loggedErrors = new List<(string Message, Exception Exception)>();

            Task ThrowComExceptionAsync()
            {
                return Task.FromException(CreateComException("A method was called at an unexpected time.", EAsyncOperationNotStarted));
            }

            bool firstOpened = await controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                prepareDialog: () => { },
                showDialogAsync: ThrowComExceptionAsync,
                logError: (message, ex) => loggedErrors.Add((message, ex)));

            Assert.IsFalse(firstOpened);
            Assert.IsFalse(controller.IsDialogOpen);
            Assert.HasCount(1, loggedErrors);
            Assert.IsInstanceOfType<COMException>(loggedErrors[0].Exception);
            Assert.AreEqual(EAsyncOperationNotStarted, loggedErrors[0].Exception.HResult);

            bool secondOpened = await controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                prepareDialog: () => { },
                showDialogAsync: () => Task.CompletedTask,
                logError: (message, ex) => loggedErrors.Add((message, ex)));

            Assert.IsTrue(secondOpened);
            Assert.IsFalse(controller.IsDialogOpen);
            Assert.HasCount(1, loggedErrors);
        }

        [TestMethod]
        public async Task TryOpenCatchesObjectDisposedAndInvalidOperationExceptionsAndRecoversAsync()
        {
            var exceptions = new Exception[]
            {
                new ObjectDisposedException("CharacterSetsDialog"),
                new InvalidOperationException("Dialog open failed."),
            };

            foreach (var exception in exceptions)
            {
                var controller = new PowerAccentPage.CharacterSetsDialogController();
                var loggedErrors = new List<Exception>();

                bool firstOpened = await controller.TryOpenAsync(
                    isLoaded: true,
                    hasXamlRoot: true,
                    prepareDialog: () => { },
                    showDialogAsync: () => Task.FromException(exception),
                    logError: (_, ex) => loggedErrors.Add(ex));

                Assert.IsFalse(firstOpened);
                Assert.IsFalse(controller.IsDialogOpen);
                Assert.HasCount(1, loggedErrors);
                Assert.AreSame(exception, loggedErrors[0]);

                bool secondOpened = await controller.TryOpenAsync(
                    isLoaded: true,
                    hasXamlRoot: true,
                    prepareDialog: () => { },
                    showDialogAsync: () => Task.CompletedTask,
                    logError: (_, ex) => loggedErrors.Add(ex));

                Assert.IsTrue(secondOpened);
                Assert.IsFalse(controller.IsDialogOpen);
                Assert.HasCount(1, loggedErrors);
            }
        }

        [TestMethod]
        public async Task TryOpenCatchesUnexpectedExceptionFromPrepareAndShowAndReleasesGateAsync()
        {
            var controller = new PowerAccentPage.CharacterSetsDialogController();
            int showCount = 0;
            var loggedErrors = new List<Exception>();
            var prepareFailure = new NotSupportedException("Unexpected prepare failure.");

            Task CountShowAsync()
            {
                showCount++;
                return Task.CompletedTask;
            }

            bool openedWhenPrepareThrows = await controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                prepareDialog: () => throw prepareFailure,
                showDialogAsync: CountShowAsync,
                logError: (_, ex) => loggedErrors.Add(ex));

            Assert.IsFalse(openedWhenPrepareThrows);
            Assert.IsFalse(controller.IsDialogOpen);
            Assert.AreEqual(0, showCount);
            Assert.HasCount(1, loggedErrors);
            Assert.AreSame(prepareFailure, loggedErrors[0]);

            var showFailure = new NotSupportedException("Unexpected show failure.");

            bool openedWhenShowThrows = await controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                prepareDialog: () => { },
                showDialogAsync: () => throw showFailure,
                logError: (_, ex) => loggedErrors.Add(ex));

            Assert.IsFalse(openedWhenShowThrows);
            Assert.IsFalse(controller.IsDialogOpen);
            Assert.HasCount(2, loggedErrors);
            Assert.AreSame(showFailure, loggedErrors[1]);

            bool recoveredOpen = await controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                prepareDialog: () => { },
                showDialogAsync: CountShowAsync,
                logError: (_, ex) => loggedErrors.Add(ex));

            Assert.IsTrue(recoveredOpen);
            Assert.IsFalse(controller.IsDialogOpen);
            Assert.AreEqual(1, showCount);
            Assert.HasCount(2, loggedErrors);
        }

        [TestMethod]
        [Timeout(15000)]
        public async Task TryHideOpenDialogSkipsWhenClosedAndHidesWhenOpenOnNavigatingFromAsync()
        {
            var controller = new PowerAccentPage.CharacterSetsDialogController();
            var dialogCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int hideCount = 0;
            var warnings = new List<string>();

            Assert.IsFalse(controller.IsDialogOpen);

            bool hiddenBeforeOpen = controller.TryHideOpenDialog(
                hasXamlRoot: true,
                hideDialog: () => hideCount++,
                logWarning: warnings.Add);

            Assert.IsFalse(hiddenBeforeOpen);
            Assert.AreEqual(0, hideCount);
            Assert.IsEmpty(warnings);

            var openTask = controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                prepareDialog: () => { },
                showDialogAsync: () => dialogCompletion.Task);

            Assert.IsTrue(controller.IsDialogOpen);

            bool hiddenWhileOpen = controller.TryHideOpenDialog(
                hasXamlRoot: true,
                hideDialog: () =>
                {
                    hideCount++;
                    dialogCompletion.TrySetResult();
                },
                logWarning: warnings.Add);

            Assert.IsTrue(hiddenWhileOpen);
            Assert.AreEqual(1, hideCount);
            Assert.IsEmpty(warnings);

            bool opened = await openTask;

            Assert.IsTrue(opened);
            Assert.IsFalse(controller.IsDialogOpen);

            bool hiddenAfterClose = controller.TryHideOpenDialog(
                hasXamlRoot: true,
                hideDialog: () => hideCount++,
                logWarning: warnings.Add);

            Assert.IsFalse(hiddenAfterClose);
            Assert.AreEqual(1, hideCount);
            Assert.IsEmpty(warnings);
        }

        [TestMethod]
        [Timeout(15000)]
        public async Task TryHideOpenDialogSkipsWhenXamlRootIsDetachedAsync()
        {
            var controller = new PowerAccentPage.CharacterSetsDialogController();
            var dialogCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int hideCount = 0;
            var warnings = new List<string>();

            var openTask = controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                prepareDialog: () => { },
                showDialogAsync: () => dialogCompletion.Task);

            Assert.IsTrue(controller.IsDialogOpen);

            bool hidden = controller.TryHideOpenDialog(
                hasXamlRoot: false,
                hideDialog: () => hideCount++,
                logWarning: warnings.Add);

            Assert.IsFalse(hidden);
            Assert.AreEqual(0, hideCount);
            Assert.IsTrue(controller.IsDialogOpen);
            Assert.IsEmpty(warnings);

            dialogCompletion.SetResult();
            bool opened = await openTask;

            Assert.IsTrue(opened);
            Assert.IsFalse(controller.IsDialogOpen);
        }

        [TestMethod]
        [Timeout(15000)]
        public async Task TryHideOpenDialogCatchesAndLogsWarningWhenHideThrowsOnNavigatingFromAsync()
        {
            var controller = new PowerAccentPage.CharacterSetsDialogController();
            var dialogCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int hideCount = 0;
            var warnings = new List<string>();

            var openTask = controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                prepareDialog: () => { },
                showDialogAsync: () => dialogCompletion.Task);

            Assert.IsTrue(controller.IsDialogOpen);

            bool hidden = controller.TryHideOpenDialog(
                hasXamlRoot: true,
                hideDialog: () =>
                {
                    hideCount++;
                    throw CreateComException("Hide failed.", EAsyncOperationNotStarted);
                },
                logWarning: warnings.Add);

            Assert.IsFalse(hidden);
            Assert.AreEqual(1, hideCount);
            Assert.IsTrue(controller.IsDialogOpen);
            Assert.HasCount(1, warnings);
            StringAssert.Contains(warnings[0], "Hide failed.");

            dialogCompletion.SetResult();
            bool opened = await openTask;

            Assert.IsTrue(opened);
            Assert.IsFalse(controller.IsDialogOpen);
        }

        [TestMethod]
        public async Task NullRequiredCallbacksThrowArgumentNullExceptionAsync()
        {
            var controller = new PowerAccentPage.CharacterSetsDialogController();

            var prepareException = await Assert.ThrowsExceptionAsync<ArgumentNullException>(() =>
                controller.TryOpenAsync(
                    isLoaded: true,
                    hasXamlRoot: true,
                    prepareDialog: null,
                    showDialogAsync: () => Task.CompletedTask));

            Assert.AreEqual("prepareDialog", prepareException.ParamName);
            Assert.IsFalse(controller.IsDialogOpen);

            var showException = await Assert.ThrowsExceptionAsync<ArgumentNullException>(() =>
                controller.TryOpenAsync(
                    isLoaded: true,
                    hasXamlRoot: true,
                    prepareDialog: () => { },
                    showDialogAsync: null));

            Assert.AreEqual("showDialogAsync", showException.ParamName);
            Assert.IsFalse(controller.IsDialogOpen);

            var hideException = Assert.ThrowsException<ArgumentNullException>(() =>
                controller.TryHideOpenDialog(hasXamlRoot: true, hideDialog: null));

            Assert.AreEqual("hideDialog", hideException.ParamName);
            Assert.IsFalse(controller.IsDialogOpen);

            var detachedHideException = Assert.ThrowsExactly<ArgumentNullException>(() =>
                controller.TryHideOpenDialog(hasXamlRoot: false, hideDialog: null));

            Assert.AreEqual("hideDialog", detachedHideException.ParamName);
            Assert.IsFalse(controller.IsDialogOpen);
        }

        [SuppressMessage("Usage", "CA2201:Do not raise reserved exception types", Justification = "Tests simulate COM exceptions returned by WinUI ContentDialog.")]
        private static COMException CreateComException(string message, int hresult)
        {
            return new COMException(message, hresult);
        }
    }
}
