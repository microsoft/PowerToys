// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WorkspacesEditor.Helpers;

namespace WorkspacesEditor.UnitTests
{
    [TestClass]
    public sealed class ModalDialogCoordinatorTests
    {
        [TestMethod]
        [TestCategory("Editor.Dialog")]
        public async Task TryShowAsync_WhenCannotShow_RejectsWithoutPreparingShowingOrLogging()
        {
            var coordinator = new ModalDialogCoordinator();
            bool prepared = false;
            bool shown = false;
            bool closed = false;
            bool logged = false;

            ContentDialogResult? result = await coordinator.TryShowAsync(
                "DeleteWorkspaceConfirmationDialog",
                canShow: false,
                showDialogAsync: () =>
                {
                    shown = true;
                    return Task.FromResult(ContentDialogResult.Primary);
                },
                prepareDialog: () => prepared = true,
                onClosed: () => closed = true,
                logError: (_, _) => logged = true);

            Assert.IsNull(result);
            Assert.IsFalse(prepared);
            Assert.IsFalse(shown);
            Assert.IsFalse(closed);
            Assert.IsFalse(logged);
            Assert.IsFalse(coordinator.IsDialogOpen);
        }

        [TestMethod]
        [TestCategory("Editor.Dialog")]
        public async Task TryShowAsync_WhileOpen_BlocksReEntrancyWithoutPreparingAndAllowsSubsequentOpen()
        {
            var coordinator = new ModalDialogCoordinator();
            var pendingShow = new TaskCompletionSource<ContentDialogResult>();
            int prepareCount = 0;
            int showCount = 0;
            int closedCount = 0;

            Task<ContentDialogResult?> first = coordinator.TryShowAsync(
                "DeleteWorkspaceConfirmationDialog",
                canShow: true,
                showDialogAsync: () =>
                {
                    showCount++;
                    return pendingShow.Task;
                },
                prepareDialog: () => prepareCount++,
                onClosed: () => closedCount++);

            Assert.IsTrue(coordinator.IsDialogOpen);

            ContentDialogResult? reentrant = await coordinator.TryShowAsync(
                "DeleteWorkspaceConfirmationDialog",
                canShow: true,
                showDialogAsync: () =>
                {
                    showCount++;
                    return Task.FromResult(ContentDialogResult.Primary);
                },
                prepareDialog: () => prepareCount++,
                onClosed: () => closedCount++);

            Assert.IsNull(reentrant);
            Assert.AreEqual(1, prepareCount);
            Assert.AreEqual(1, showCount);
            Assert.AreEqual(0, closedCount);

            pendingShow.SetResult(ContentDialogResult.None);
            Assert.AreEqual(ContentDialogResult.None, await first);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.AreEqual(1, closedCount);

            ContentDialogResult? second = await coordinator.TryShowAsync(
                "DeleteWorkspaceConfirmationDialog",
                canShow: true,
                showDialogAsync: () =>
                {
                    showCount++;
                    return Task.FromResult(ContentDialogResult.Primary);
                },
                prepareDialog: () => prepareCount++,
                onClosed: () => closedCount++);

            Assert.AreEqual(ContentDialogResult.Primary, second);
            Assert.AreEqual(2, prepareCount);
            Assert.AreEqual(2, showCount);
            Assert.AreEqual(2, closedCount);
            Assert.IsFalse(coordinator.IsDialogOpen);
        }

        [DataTestMethod]
        [DataRow(unchecked((int)0x80000019), false, "0x80000019")]
        [DataRow(unchecked((int)0x80000019), true, "0x80000019")]
        [DataRow(unchecked((int)0x80070490), true, "0x80070490")]
        [TestCategory("Editor.Dialog")]
        public async Task TryShowAsync_WhenShowFailsWithComException_LogsHexHResultRunsOnClosedAndReleasesGate(
            int hr,
            bool throwAsync,
            string expectedHex)
        {
            var coordinator = new ModalDialogCoordinator();
            bool closed = false;
            string loggedMessage = null;
            Exception loggedException = null;

            ContentDialogResult? result = await coordinator.TryShowAsync(
                "DeleteWorkspaceConfirmationDialog",
                canShow: true,
                showDialogAsync: () =>
                {
                    Exception ex = Marshal.GetExceptionForHR(hr);
                    if (throwAsync)
                    {
                        return Task.FromException<ContentDialogResult>(ex);
                    }

                    throw ex;
                },
                onClosed: () => closed = true,
                logError: (msg, ex) =>
                {
                    loggedMessage = msg;
                    loggedException = ex;
                });

            Assert.IsNull(result);
            Assert.IsTrue(closed);
            Assert.IsFalse(coordinator.IsDialogOpen);
            Assert.IsNotNull(loggedException);
            StringAssert.Contains(loggedMessage, expectedHex);

            ContentDialogResult? next = await coordinator.TryShowAsync(
                "DeleteWorkspaceConfirmationDialog",
                canShow: true,
                showDialogAsync: () => Task.FromResult(ContentDialogResult.Primary));
            Assert.AreEqual(ContentDialogResult.Primary, next);
        }

        [TestMethod]
        [TestCategory("Editor.Dialog")]
        public async Task TryShowAsync_WhenPrepareThrows_LogsRunsOnClosedAndReleasesGate()
        {
            var coordinator = new ModalDialogCoordinator();
            bool shown = false;
            bool closed = false;
            var logged = new List<string>();

            ContentDialogResult? result = await coordinator.TryShowAsync(
                "DeleteWorkspaceConfirmationDialog",
                canShow: true,
                showDialogAsync: () =>
                {
                    shown = true;
                    return Task.FromResult(ContentDialogResult.Primary);
                },
                prepareDialog: () => throw new InvalidOperationException("Prepare failed"),
                onClosed: () => closed = true,
                logError: (msg, _) => logged.Add(msg));

            Assert.IsNull(result);
            Assert.IsFalse(shown);
            Assert.IsTrue(closed);
            Assert.AreEqual(1, logged.Count);
            Assert.IsFalse(coordinator.IsDialogOpen);
        }

        [TestMethod]
        [TestCategory("Editor.Dialog")]
        public async Task TryShowAsync_WhenOnClosedThrows_LogsAndReleasesGate()
        {
            var coordinator = new ModalDialogCoordinator();
            var logged = new List<string>();

            ContentDialogResult? result = await coordinator.TryShowAsync(
                "DeleteWorkspaceConfirmationDialog",
                canShow: true,
                showDialogAsync: () => Task.FromResult(ContentDialogResult.Primary),
                onClosed: () => throw new InvalidOperationException("Cleanup failed"),
                logError: (msg, _) => logged.Add(msg));

            Assert.AreEqual(ContentDialogResult.Primary, result);
            Assert.AreEqual(1, logged.Count);
            Assert.IsFalse(coordinator.IsDialogOpen);
        }

        [TestMethod]
        [TestCategory("Editor.Dialog")]
        public void WorkspaceDeleteDialog_CreateOptions_UsesCloseAsDefaultButtonAndDeleteWording()
        {
            var resources = new Dictionary<string, string>
            {
                ["Are_You_Sure"] = "Are you sure?",
                ["Are_You_Sure_Description"] = "Are you sure you want to delete this Workspace?",
                ["Delete"] = "Delete",
                ["Cancel"] = "Cancel",
            };

            WorkspaceDeleteDialogOptions options = WorkspaceDeleteDialog.CreateOptions(key => resources[key]);
            Assert.AreEqual("Are you sure?", options.Title);
            Assert.AreEqual("Are you sure you want to delete this Workspace?", options.Content);
            Assert.AreEqual("Delete", options.PrimaryButtonText);
            Assert.AreEqual("Cancel", options.CloseButtonText);
            Assert.AreEqual(ContentDialogButton.Close, options.DefaultButton);

            WorkspaceDeleteDialogOptions nullFallback = WorkspaceDeleteDialog.CreateOptions(_ => null);
            Assert.AreEqual("Delete", nullFallback.PrimaryButtonText);
            Assert.AreEqual("Cancel", nullFallback.CloseButtonText);
            Assert.AreEqual(ContentDialogButton.Close, nullFallback.DefaultButton);

            WorkspaceDeleteDialogOptions emptyFallback = WorkspaceDeleteDialog.CreateOptions(_ => "   ");
            Assert.AreEqual("Are you sure?", emptyFallback.Title);
            Assert.AreEqual("Are you sure you want to delete this Workspace?", emptyFallback.Content);
            Assert.AreEqual("Delete", emptyFallback.PrimaryButtonText);
            Assert.AreEqual("Cancel", emptyFallback.CloseButtonText);
            Assert.AreEqual(ContentDialogButton.Close, emptyFallback.DefaultButton);
        }
    }
}
