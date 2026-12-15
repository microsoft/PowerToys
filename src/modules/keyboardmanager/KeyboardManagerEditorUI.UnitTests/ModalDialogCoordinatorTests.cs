// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using KeyboardManagerEditorUI.Helpers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public sealed class ModalDialogCoordinatorTests
    {
        private const int EAsyncOperationNotStarted = unchecked((int)0x80000019);
        private const int EElementNotFound = unchecked((int)0x80070490);

        private static readonly string[] ExpectedLifecycle = new[]
        {
            "prepare:RemappingDialog",
            "show:RemappingDialog",
            "close:RemappingDialog",
            "prepare:DeleteConfirmationDialog",
            "show:DeleteConfirmationDialog",
            "close:DeleteConfirmationDialog",
        };

        [TestMethod]
        public async Task TryShowAsync_WhenCannotShow_RejectsWithoutPreparingShowingOrLogging()
        {
            var coordinator = new ModalDialogCoordinator();
            var events = new List<string>();
            var loggedErrors = new List<(string Message, Exception Exception)>();

            ContentDialogResult? result = await TryShowAsync(
                coordinator,
                canShow: false,
                prepareDialog: () => events.Add("prepare"),
                showDialogAsync: () => RecordShowAsync(events, "show", Task.FromResult(ContentDialogResult.Primary)),
                onClosed: () => events.Add("close"),
                loggedErrors: loggedErrors);

            Assert.IsNull(result);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.IsEmpty(events);
            Assert.IsEmpty(loggedErrors);
        }

        [TestMethod]
        [Timeout(15000)]
        public async Task TryShowAsync_WhileOpen_BlocksReEntrancyWithoutPreparingAndAllowsSubsequentOpen()
        {
            var coordinator = new ModalDialogCoordinator();
            var firstCompletion = new TaskCompletionSource<ContentDialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var events = new List<string>();

            Task<ContentDialogResult?> firstTask = TryShowAsync(
                coordinator,
                dialogName: "RemappingDialog",
                prepareDialog: () => events.Add("prepare:RemappingDialog"),
                showDialogAsync: () => RecordShowAsync(events, "show:RemappingDialog", firstCompletion.Task),
                onClosed: () => events.Add("close:RemappingDialog"));

            Assert.IsTrue(coordinator.IsDialogOpen);

            ContentDialogResult? blockedResult = await TryShowAsync(
                coordinator,
                dialogName: "BulkDeleteConfirmationDialog",
                prepareDialog: () => events.Add("prepare:blocked"),
                showDialogAsync: () => RecordShowAsync(events, "show:blocked", Task.FromResult(ContentDialogResult.Primary)),
                onClosed: () => events.Add("close:blocked"));

            Assert.IsNull(blockedResult);
            Assert.IsTrue(coordinator.IsDialogOpen);

            firstCompletion.SetResult(ContentDialogResult.Primary);
            Assert.AreEqual(ContentDialogResult.Primary, await firstTask);
            Assert.IsFalse(coordinator.IsDialogOpen);

            ContentDialogResult? secondResult = await TryShowAsync(
                coordinator,
                dialogName: "DeleteConfirmationDialog",
                prepareDialog: () => events.Add("prepare:DeleteConfirmationDialog"),
                showDialogAsync: () => RecordShowAsync(events, "show:DeleteConfirmationDialog", Task.FromResult(ContentDialogResult.None)),
                onClosed: () => events.Add("close:DeleteConfirmationDialog"));

            Assert.AreEqual(ContentDialogResult.None, secondResult);
            Assert.IsFalse(coordinator.IsDialogOpen);
            CollectionAssert.AreEqual(ExpectedLifecycle, events);
        }

        [TestMethod]
        [DataRow(false, EAsyncOperationNotStarted, "0x80000019")]
        [DataRow(true, EAsyncOperationNotStarted, "0x80000019")]
        [DataRow(false, EElementNotFound, "0x80070490")]
        public async Task TryShowAsync_WhenShowFailsWithComException_LogsHexHResultRunsOnClosedAndReleasesGate(
            bool throwSynchronously,
            int hresult,
            string expectedHexHResult)
        {
            var coordinator = new ModalDialogCoordinator();
            int closedCount = 0;
            var loggedErrors = new List<(string Message, Exception Exception)>();

            Task<ContentDialogResult> FailingShowAsync()
            {
                COMException exception = CreateComException("Dialog failed.", hresult);
                if (throwSynchronously)
                {
                    throw exception;
                }

                return Task.FromException<ContentDialogResult>(exception);
            }

            ContentDialogResult? failedResult = await TryShowAsync(
                coordinator,
                dialogName: "BulkDeleteConfirmationDialog",
                showDialogAsync: FailingShowAsync,
                onClosed: () => closedCount++,
                loggedErrors: loggedErrors);

            Assert.IsNull(failedResult);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.AreEqual(1, closedCount);
            Assert.HasCount(1, loggedErrors);
            StringAssert.Contains(loggedErrors[0].Message, "BulkDeleteConfirmationDialog");
            StringAssert.Contains(loggedErrors[0].Message, expectedHexHResult);
            Assert.IsInstanceOfType<COMException>(loggedErrors[0].Exception);
            Assert.AreEqual(hresult, loggedErrors[0].Exception.HResult);

            Assert.AreEqual(ContentDialogResult.Primary, await TryShowAsync(coordinator));
            Assert.IsFalse(coordinator.IsDialogOpen);
        }

        [TestMethod]
        public async Task TryShowAsync_WhenPrepareThrows_LogsRunsOnClosedAndReleasesGate()
        {
            var coordinator = new ModalDialogCoordinator();
            var events = new List<string>();
            var loggedErrors = new List<(string Message, Exception Exception)>();

            ContentDialogResult? result = await TryShowAsync(
                coordinator,
                prepareDialog: () => throw new InvalidOperationException("Prepare failed."),
                showDialogAsync: () => RecordShowAsync(events, "show", Task.FromResult(ContentDialogResult.Primary)),
                onClosed: () => events.Add("close"),
                loggedErrors: loggedErrors);

            Assert.IsNull(result);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.HasCount(1, events);
            Assert.AreEqual("close", events[0]);
            Assert.HasCount(1, loggedErrors);
            Assert.IsInstanceOfType<InvalidOperationException>(loggedErrors[0].Exception);

            Assert.AreEqual(ContentDialogResult.Primary, await TryShowAsync(coordinator));
            Assert.IsFalse(coordinator.IsDialogOpen);
        }

        [TestMethod]
        public async Task TryShowAsync_WhenOnClosedThrows_LogsAndReleasesGate()
        {
            var coordinator = new ModalDialogCoordinator();
            var loggedErrors = new List<(string Message, Exception Exception)>();

            ContentDialogResult? result = await TryShowAsync(
                coordinator,
                onClosed: () => throw new InvalidOperationException("Cleanup failed."),
                loggedErrors: loggedErrors);

            Assert.AreEqual(ContentDialogResult.Primary, result);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.HasCount(1, loggedErrors);
            StringAssert.Contains(loggedErrors[0].Message, "RemappingDialog");
            Assert.IsInstanceOfType<InvalidOperationException>(loggedErrors[0].Exception);

            Assert.AreEqual(ContentDialogResult.Primary, await TryShowAsync(coordinator, dialogName: "DeleteConfirmationDialog"));
            Assert.IsFalse(coordinator.IsDialogOpen);
        }

        private static Task<ContentDialogResult> RecordShowAsync(
            List<string> events,
            string label,
            Task<ContentDialogResult> task)
        {
            events.Add(label);
            return task;
        }

        private static Task<ContentDialogResult?> TryShowAsync(
            ModalDialogCoordinator coordinator,
            string dialogName = "RemappingDialog",
            bool canShow = true,
            Func<Task<ContentDialogResult>> showDialogAsync = null,
            Action prepareDialog = null,
            Action onClosed = null,
            List<(string Message, Exception Exception)> loggedErrors = null)
        {
            return coordinator.TryShowAsync(
                dialogName: dialogName,
                canShow: canShow,
                showDialogAsync: showDialogAsync ?? (() => Task.FromResult(ContentDialogResult.Primary)),
                prepareDialog: prepareDialog,
                onClosed: onClosed,
                logError: loggedErrors is null ? null : (message, ex) => loggedErrors.Add((message, ex)));
        }

        [SuppressMessage("Usage", "CA2201:Do not raise reserved exception types", Justification = "Tests simulate COM exceptions returned by WinUI ContentDialog.ShowAsync().")]
        private static COMException CreateComException(string message, int hresult)
        {
            return new COMException(message, hresult);
        }
    }
}
