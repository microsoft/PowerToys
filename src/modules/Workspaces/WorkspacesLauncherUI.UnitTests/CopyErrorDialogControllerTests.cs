// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WorkspacesLauncherUI.Helpers;

namespace WorkspacesLauncherUI.UnitTests
{
    [TestClass]
    public sealed class CopyErrorDialogControllerTests
    {
        [TestMethod]
        public async Task TryShowAsyncWhenCannotShowDoesNotCreateDialogOrOpenGate()
        {
            var controller = new CopyErrorDialogController();
            bool created = false;
            bool errored = false;

            bool shown = await controller.TryShowAsync(
                canShow: false,
                createDialog: () =>
                {
                    created = true;
                    return (() => Task.CompletedTask, () => { });
                },
                onError: _ => errored = true);

            Assert.IsFalse(shown);
            Assert.IsFalse(created);
            Assert.IsFalse(errored);
            Assert.IsFalse(controller.IsOpen);
        }

        [TestMethod]
        public async Task TryShowAsyncBlocksOverlappingCallsUntilFirstCompletesThenAllowsNext()
        {
            var controller = new CopyErrorDialogController();
            var pending = new TaskCompletionSource();
            int createCount = 0;

            Task<bool> first = controller.TryShowAsync(
                canShow: true,
                createDialog: () =>
                {
                    createCount++;
                    return (() => pending.Task, () => { });
                });

            Assert.IsTrue(controller.IsOpen);

            bool second = await controller.TryShowAsync(
                canShow: true,
                createDialog: () =>
                {
                    createCount++;
                    return (() => Task.CompletedTask, () => { });
                });

            Assert.IsFalse(second);
            Assert.AreEqual(1, createCount);

            pending.SetResult();
            Assert.IsTrue(await first);
            Assert.IsFalse(controller.IsOpen);

            bool third = await controller.TryShowAsync(
                canShow: true,
                createDialog: () =>
                {
                    createCount++;
                    return (() => Task.CompletedTask, () => { });
                });

            Assert.IsTrue(third);
            Assert.AreEqual(2, createCount);
            Assert.IsFalse(controller.IsOpen);
        }

        [TestMethod]
        public async Task TryShowAsyncWhenShowAsyncThrowsLogsCleansUpAndRecovers()
        {
            var controller = new CopyErrorDialogController();
            Exception captured = null;
            int hideCount = 0;

            bool shown = await controller.TryShowAsync(
                canShow: true,
                createDialog: () =>
                (
                    () => Task.FromException(Marshal.GetExceptionForHR(unchecked((int)0x80000019))),
                    () => hideCount++),
                onError: ex => captured = ex);

            Assert.IsFalse(shown);
            Assert.IsNotNull(captured);
            Assert.IsFalse(controller.IsOpen);

            controller.HideIfOpen();
            Assert.AreEqual(0, hideCount);

            bool recovered = await controller.TryShowAsync(
                canShow: true,
                createDialog: () => (() => Task.CompletedTask, () => { }));
            Assert.IsTrue(recovered);
        }

        [TestMethod]
        public async Task TryShowAsyncWhenCreateDialogThrowsLogsAndResetsGate()
        {
            var controller = new CopyErrorDialogController();
            Exception captured = null;

            bool shown = await controller.TryShowAsync(
                canShow: true,
                createDialog: () => throw new InvalidOperationException("XamlRoot unavailable"),
                onError: ex => captured = ex);

            Assert.IsFalse(shown);
            Assert.IsNotNull(captured);
            Assert.IsFalse(controller.IsOpen);
        }

        [TestMethod]
        public async Task HideIfOpenAcrossDismissAndClosedCallsHideOnceAndKeepsGateUntilShowCompletes()
        {
            var controller = new CopyErrorDialogController();
            var pending = new TaskCompletionSource();
            int hideCount = 0;

            Task<bool> showTask = controller.TryShowAsync(
                canShow: true,
                createDialog: () => (() => pending.Task, () => hideCount++));

            Assert.IsTrue(controller.IsOpen);
            controller.HideIfOpen();
            controller.HideIfOpen();

            Assert.AreEqual(1, hideCount);
            Assert.IsTrue(controller.IsOpen);

            pending.SetResult();
            Assert.IsTrue(await showTask);
            Assert.IsFalse(controller.IsOpen);
        }

        [TestMethod]
        public async Task HideIfOpenWhenHideThrowsLogsWithoutPropagating()
        {
            var controller = new CopyErrorDialogController();
            var pending = new TaskCompletionSource();
            Exception captured = null;
            int hideCalls = 0;

            Task<bool> showTask = controller.TryShowAsync(
                canShow: true,
                createDialog: () =>
                (
                    () => pending.Task,
                    () =>
                    {
                        hideCalls++;
                        throw Marshal.GetExceptionForHR(unchecked((int)0x80004005));
                    }));

            controller.HideIfOpen(ex => captured = ex);
            controller.HideIfOpen(ex => captured = ex);

            Assert.AreEqual(1, hideCalls);
            Assert.IsNotNull(captured);

            pending.SetResult();
            Assert.IsTrue(await showTask);
            Assert.IsFalse(controller.IsOpen);
        }

        [TestMethod]
        public void HideIfOpenWhenNoDialogIsOpenIsNoOp()
        {
            var controller = new CopyErrorDialogController();
            bool errored = false;

            controller.HideIfOpen(_ => errored = true);

            Assert.IsFalse(errored);
            Assert.IsFalse(controller.IsOpen);
        }
    }
}
