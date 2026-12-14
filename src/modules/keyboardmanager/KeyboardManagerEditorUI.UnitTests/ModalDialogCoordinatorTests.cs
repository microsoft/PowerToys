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
        private const int EElementNotFound = unchecked((int)0x80070490);

        private static readonly string[] ExpectedSequentialLifecycle = new[]
        {
            "prepare:RemappingDialog",
            "show:RemappingDialog",
            "close:RemappingDialog",
            "prepare:DeleteConfirmationDialog",
            "show:DeleteConfirmationDialog",
            "close:DeleteConfirmationDialog",
            "prepare:BulkDeleteConfirmationDialog",
            "show:BulkDeleteConfirmationDialog",
            "close:BulkDeleteConfirmationDialog",
        };

        [TestMethod]
        [DataRow(false, true, false)]
        [DataRow(true, false, false)]
        [DataRow(true, true, true)]
        [DataRow(false, false, false)]
        public async Task TryShowAsync_WhenPageNotReady_RejectsWithoutPreparingShowingOrLogging(
            bool isLoaded,
            bool hasXamlRoot,
            bool isDisposed)
        {
            var coordinator = new ModalDialogCoordinator();
            int prepareCount = 0;
            int showCount = 0;
            int closedCount = 0;
            var loggedErrors = new List<(string Message, Exception Exception)>();

            Task<ContentDialogResult> ShowDialogAsync()
            {
                showCount++;
                return Task.FromResult(ContentDialogResult.Primary);
            }

            ContentDialogResult? result = await coordinator.TryShowAsync(
                dialogName: "RemappingDialog",
                isLoaded: isLoaded,
                hasXamlRoot: hasXamlRoot,
                isDisposed: isDisposed,
                showDialogAsync: ShowDialogAsync,
                prepareDialog: () => prepareCount++,
                onClosed: () => closedCount++,
                logError: (message, ex) => loggedErrors.Add((message, ex)));

            Assert.IsNull(result);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.IsNull(coordinator.ActiveDialogName);
            Assert.AreEqual(0, prepareCount);
            Assert.AreEqual(0, showCount);
            Assert.AreEqual(0, closedCount);
            Assert.IsEmpty(loggedErrors);
        }

        [TestMethod]
        [Timeout(15000)]
        public async Task TryShowAsync_SameDialogReEntrancy_BlocksSecondInvocationWithoutRunningSetup()
        {
            var coordinator = new ModalDialogCoordinator();
            var firstDialogCompletion = new TaskCompletionSource<ContentDialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            int prepareCount = 0;
            int showCount = 0;
            int closedCount = 0;
            string dialogTitle = "Initial";

            void PrepareFirstDialog()
            {
                prepareCount++;
                dialogTitle = "Edit mapping 1";
            }

            void PrepareSecondDialog()
            {
                prepareCount++;
                dialogTitle = "Mutated by re-entrant call";
            }

            Task<ContentDialogResult> ShowFirstDialogAsync()
            {
                showCount++;
                return firstDialogCompletion.Task;
            }

            Task<ContentDialogResult> ShowSecondDialogAsync()
            {
                showCount++;
                return Task.FromResult(ContentDialogResult.Primary);
            }

            Task<ContentDialogResult?> firstOpenTask = coordinator.TryShowAsync(
                dialogName: "RemappingDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: ShowFirstDialogAsync,
                prepareDialog: PrepareFirstDialog,
                onClosed: () => closedCount++);

            Assert.IsTrue(coordinator.IsDialogOpen);
            Assert.AreEqual("RemappingDialog", coordinator.ActiveDialogName);
            Assert.AreEqual(1, prepareCount);
            Assert.AreEqual(1, showCount);
            Assert.AreEqual(0, closedCount);
            Assert.AreEqual("Edit mapping 1", dialogTitle);

            ContentDialogResult? secondResult = await coordinator.TryShowAsync(
                dialogName: "RemappingDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: ShowSecondDialogAsync,
                prepareDialog: PrepareSecondDialog,
                onClosed: () => closedCount++);

            Assert.IsNull(secondResult);
            Assert.IsTrue(coordinator.IsDialogOpen);
            Assert.AreEqual("RemappingDialog", coordinator.ActiveDialogName);
            Assert.AreEqual(1, prepareCount);
            Assert.AreEqual(1, showCount);
            Assert.AreEqual(0, closedCount);
            Assert.AreEqual("Edit mapping 1", dialogTitle);

            firstDialogCompletion.SetResult(ContentDialogResult.Primary);
            ContentDialogResult? firstResult = await firstOpenTask;

            Assert.AreEqual(ContentDialogResult.Primary, firstResult);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.IsNull(coordinator.ActiveDialogName);
            Assert.AreEqual(1, closedCount);
        }

        [TestMethod]
        [Timeout(15000)]
        public async Task TryShowAsync_CrossDialogReEntrancy_BlocksBulkDeleteAndRemappingWhileDeleteConfirmationIsOpen()
        {
            var coordinator = new ModalDialogCoordinator();
            var deleteDialogCompletion = new TaskCompletionSource<ContentDialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            int deleteClosedCount = 0;
            int bulkPrepareCount = 0;
            int bulkShowCount = 0;
            int bulkClosedCount = 0;
            int remappingPrepareCount = 0;
            int remappingShowCount = 0;
            int remappingClosedCount = 0;
            string bulkDeleteText = "Unchanged";
            bool isEditMode = false;

            void PrepareBulkDelete()
            {
                bulkPrepareCount++;
                bulkDeleteText = "Delete 3 mappings?";
            }

            Task<ContentDialogResult> ShowBulkDeleteAsync()
            {
                bulkShowCount++;
                return Task.FromResult(ContentDialogResult.Primary);
            }

            void PrepareRemapping()
            {
                remappingPrepareCount++;
                isEditMode = true;
            }

            Task<ContentDialogResult> ShowRemappingAsync()
            {
                remappingShowCount++;
                return Task.FromResult(ContentDialogResult.Primary);
            }

            Task<ContentDialogResult?> deleteOpenTask = coordinator.TryShowAsync(
                dialogName: "DeleteConfirmationDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: () => deleteDialogCompletion.Task,
                onClosed: () => deleteClosedCount++);

            Assert.IsTrue(coordinator.IsDialogOpen);
            Assert.AreEqual("DeleteConfirmationDialog", coordinator.ActiveDialogName);

            ContentDialogResult? blockedBulkResult = await coordinator.TryShowAsync(
                dialogName: "BulkDeleteConfirmationDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: ShowBulkDeleteAsync,
                prepareDialog: PrepareBulkDelete,
                onClosed: () => bulkClosedCount++);

            ContentDialogResult? blockedRemappingResult = await coordinator.TryShowAsync(
                dialogName: "RemappingDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: ShowRemappingAsync,
                prepareDialog: PrepareRemapping,
                onClosed: () => remappingClosedCount++);

            Assert.IsNull(blockedBulkResult);
            Assert.IsNull(blockedRemappingResult);
            Assert.AreEqual("Unchanged", bulkDeleteText);
            Assert.IsFalse(isEditMode);
            Assert.AreEqual(0, bulkPrepareCount);
            Assert.AreEqual(0, bulkShowCount);
            Assert.AreEqual(0, bulkClosedCount);
            Assert.AreEqual(0, remappingPrepareCount);
            Assert.AreEqual(0, remappingShowCount);
            Assert.AreEqual(0, remappingClosedCount);
            Assert.IsTrue(coordinator.IsDialogOpen);
            Assert.AreEqual("DeleteConfirmationDialog", coordinator.ActiveDialogName);

            deleteDialogCompletion.SetResult(ContentDialogResult.None);
            ContentDialogResult? deleteResult = await deleteOpenTask;

            Assert.AreEqual(ContentDialogResult.None, deleteResult);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.IsNull(coordinator.ActiveDialogName);
            Assert.AreEqual(1, deleteClosedCount);

            ContentDialogResult? subsequentBulkResult = await coordinator.TryShowAsync(
                dialogName: "BulkDeleteConfirmationDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: ShowBulkDeleteAsync,
                prepareDialog: PrepareBulkDelete,
                onClosed: () => bulkClosedCount++);

            Assert.AreEqual(ContentDialogResult.Primary, subsequentBulkResult);
            Assert.AreEqual("Delete 3 mappings?", bulkDeleteText);
            Assert.AreEqual(1, bulkPrepareCount);
            Assert.AreEqual(1, bulkShowCount);
            Assert.AreEqual(1, bulkClosedCount);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.IsNull(coordinator.ActiveDialogName);
        }

        [TestMethod]
        public async Task TryShowAsync_SequentialOpenAfterPreviousClose_SucceedsAcrossAllDialogs()
        {
            var coordinator = new ModalDialogCoordinator();
            var events = new List<string>();

            Task<ContentDialogResult> ShowNamedDialogAsync(string dialogName, ContentDialogResult result)
            {
                events.Add($"show:{dialogName}");
                return Task.FromResult(result);
            }

            ContentDialogResult? first = await coordinator.TryShowAsync(
                dialogName: "RemappingDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: () => ShowNamedDialogAsync("RemappingDialog", ContentDialogResult.Primary),
                prepareDialog: () => events.Add("prepare:RemappingDialog"),
                onClosed: () => events.Add("close:RemappingDialog"));

            ContentDialogResult? second = await coordinator.TryShowAsync(
                dialogName: "DeleteConfirmationDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: () => ShowNamedDialogAsync("DeleteConfirmationDialog", ContentDialogResult.None),
                prepareDialog: () => events.Add("prepare:DeleteConfirmationDialog"),
                onClosed: () => events.Add("close:DeleteConfirmationDialog"));

            ContentDialogResult? third = await coordinator.TryShowAsync(
                dialogName: "BulkDeleteConfirmationDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: () => ShowNamedDialogAsync("BulkDeleteConfirmationDialog", ContentDialogResult.Primary),
                prepareDialog: () => events.Add("prepare:BulkDeleteConfirmationDialog"),
                onClosed: () => events.Add("close:BulkDeleteConfirmationDialog"));

            Assert.AreEqual(ContentDialogResult.Primary, first);
            Assert.AreEqual(ContentDialogResult.None, second);
            Assert.AreEqual(ContentDialogResult.Primary, third);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.IsNull(coordinator.ActiveDialogName);
            CollectionAssert.AreEqual(ExpectedSequentialLifecycle, events);
        }

        [TestMethod]
        public async Task TryShowAsync_WhenShowAsyncFaultsWithComException0x80000019_CatchesLogsAndReleasesGate()
        {
            var coordinator = new ModalDialogCoordinator();
            int closedCount = 0;
            var loggedErrors = new List<(string Message, Exception Exception)>();

            Task<ContentDialogResult> FaultWithReEntrancyComExceptionAsync()
            {
                return Task.FromException<ContentDialogResult>(
                    CreateComException("Only a single ContentDialog can be open at any time.", ModalDialogCoordinator.EAsyncOperationNotStarted));
            }

            ContentDialogResult? failedResult = await coordinator.TryShowAsync(
                dialogName: "BulkDeleteConfirmationDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: FaultWithReEntrancyComExceptionAsync,
                prepareDialog: () => { },
                onClosed: () => closedCount++,
                logError: (message, ex) => loggedErrors.Add((message, ex)));

            Assert.IsNull(failedResult);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.IsNull(coordinator.ActiveDialogName);
            Assert.AreEqual(1, closedCount);
            Assert.HasCount(1, loggedErrors);
            StringAssert.Contains(loggedErrors[0].Message, "BulkDeleteConfirmationDialog");
            StringAssert.Contains(loggedErrors[0].Message, "0x80000019");
            Assert.IsInstanceOfType<COMException>(loggedErrors[0].Exception);
            Assert.AreEqual(ModalDialogCoordinator.EAsyncOperationNotStarted, loggedErrors[0].Exception.HResult);

            ContentDialogResult? recoveredResult = await coordinator.TryShowAsync(
                dialogName: "BulkDeleteConfirmationDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: () => Task.FromResult(ContentDialogResult.Primary),
                onClosed: () => closedCount++,
                logError: (message, ex) => loggedErrors.Add((message, ex)));

            Assert.AreEqual(ContentDialogResult.Primary, recoveredResult);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.IsNull(coordinator.ActiveDialogName);
            Assert.AreEqual(2, closedCount);
            Assert.HasCount(1, loggedErrors);
        }

        [TestMethod]
        public async Task TryShowAsync_WhenShowAsyncThrowsSynchronouslyWithComException0x80000019_CatchesLogsAndReleasesGate()
        {
            var coordinator = new ModalDialogCoordinator();
            int closedCount = 0;
            var loggedErrors = new List<(string Message, Exception Exception)>();

            Task<ContentDialogResult> ThrowSynchronouslyAsync()
            {
                throw CreateComException("Only a single ContentDialog can be open at any time.", ModalDialogCoordinator.EAsyncOperationNotStarted);
            }

            ContentDialogResult? failedResult = await coordinator.TryShowAsync(
                dialogName: "DeleteConfirmationDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: ThrowSynchronouslyAsync,
                onClosed: () => closedCount++,
                logError: (message, ex) => loggedErrors.Add((message, ex)));

            Assert.IsNull(failedResult);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.IsNull(coordinator.ActiveDialogName);
            Assert.AreEqual(1, closedCount);
            Assert.HasCount(1, loggedErrors);
            Assert.IsInstanceOfType<COMException>(loggedErrors[0].Exception);
            Assert.AreEqual(ModalDialogCoordinator.EAsyncOperationNotStarted, loggedErrors[0].Exception.HResult);

            ContentDialogResult? recoveredResult = await coordinator.TryShowAsync(
                dialogName: "DeleteConfirmationDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: () => Task.FromResult(ContentDialogResult.Primary),
                onClosed: () => closedCount++);

            Assert.AreEqual(ContentDialogResult.Primary, recoveredResult);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.AreEqual(2, closedCount);
        }

        [TestMethod]
        public async Task TryShowAsync_WhenOtherComExceptionOccurs_CatchesLogsHexHResultAndReleasesGate()
        {
            var coordinator = new ModalDialogCoordinator();
            int closedCount = 0;
            var loggedErrors = new List<(string Message, Exception Exception)>();

            Task<ContentDialogResult> ThrowOtherComExceptionAsync()
            {
                return Task.FromException<ContentDialogResult>(CreateComException("Element not found.", EElementNotFound));
            }

            ContentDialogResult? result = await coordinator.TryShowAsync(
                dialogName: "RemappingDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: ThrowOtherComExceptionAsync,
                onClosed: () => closedCount++,
                logError: (message, ex) => loggedErrors.Add((message, ex)));

            Assert.IsNull(result);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.IsNull(coordinator.ActiveDialogName);
            Assert.AreEqual(1, closedCount);
            Assert.HasCount(1, loggedErrors);
            StringAssert.Contains(loggedErrors[0].Message, "0x80070490");
            Assert.IsInstanceOfType<COMException>(loggedErrors[0].Exception);
            Assert.AreEqual(EElementNotFound, loggedErrors[0].Exception.HResult);
        }

        [TestMethod]
        public async Task TryShowAsync_WhenPrepareThrows_RunsOnClosedAndReleasesGate()
        {
            var coordinator = new ModalDialogCoordinator();
            int showCount = 0;
            int closedCount = 0;
            var loggedErrors = new List<(string Message, Exception Exception)>();

            Task<ContentDialogResult> ShowDialogAsync()
            {
                showCount++;
                return Task.FromResult(ContentDialogResult.Primary);
            }

            ContentDialogResult? result = await coordinator.TryShowAsync(
                dialogName: "RemappingDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: ShowDialogAsync,
                prepareDialog: () => throw new InvalidOperationException("Prepare failed."),
                onClosed: () => closedCount++,
                logError: (message, ex) => loggedErrors.Add((message, ex)));

            Assert.IsNull(result);
            Assert.AreEqual(0, showCount);
            Assert.AreEqual(1, closedCount);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.IsNull(coordinator.ActiveDialogName);
            Assert.HasCount(1, loggedErrors);
            Assert.IsInstanceOfType<InvalidOperationException>(loggedErrors[0].Exception);

            ContentDialogResult? recoveredResult = await coordinator.TryShowAsync(
                dialogName: "RemappingDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: ShowDialogAsync,
                onClosed: () => closedCount++);

            Assert.AreEqual(ContentDialogResult.Primary, recoveredResult);
            Assert.AreEqual(1, showCount);
            Assert.AreEqual(2, closedCount);
            Assert.IsFalse(coordinator.IsDialogOpen);
        }

        [TestMethod]
        public async Task TryShowAsync_WhenOnClosedThrows_StillReleasesGateForSubsequentOpen()
        {
            var coordinator = new ModalDialogCoordinator();

            await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => coordinator.TryShowAsync(
                dialogName: "RemappingDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: () => Task.FromResult(ContentDialogResult.Primary),
                onClosed: () => throw new InvalidOperationException("Cleanup failed.")));

            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.IsNull(coordinator.ActiveDialogName);

            ContentDialogResult? nextResult = await coordinator.TryShowAsync(
                dialogName: "DeleteConfirmationDialog",
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                showDialogAsync: () => Task.FromResult(ContentDialogResult.Primary));

            Assert.AreEqual(ContentDialogResult.Primary, nextResult);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.IsNull(coordinator.ActiveDialogName);
        }

        [SuppressMessage("Usage", "CA2201:Do not raise reserved exception types", Justification = "Tests simulate COM exceptions returned by WinUI ContentDialog.ShowAsync().")]
        private static COMException CreateComException(string message, int hresult)
        {
            return new COMException(message, hresult);
        }
    }
}
