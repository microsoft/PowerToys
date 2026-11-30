// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using KeyboardManagerEditorUI.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public class EngineSuspendHelperTests
    {
        private static string CreateUniqueEventName(string suffix) =>
            $"PowerToys_KeyboardManager_UnitTest_{suffix}_{Guid.NewGuid():N}";

        [TestMethod]
        public void AcquireAndDispose_ShouldToggleSuspendedState()
        {
            string eventName = CreateUniqueEventName("Single");
            Assert.IsFalse(EngineSuspendHelper.IsSuspended(eventName));

            using (EngineSuspendHelper.Acquire(eventName))
            {
                Assert.IsTrue(EngineSuspendHelper.IsSuspended(eventName));
            }

            Assert.IsFalse(EngineSuspendHelper.IsSuspended(eventName));
        }

        [TestMethod]
        public void Acquire_OverlappingOwners_ShouldStaySuspendedUntilLastOwnerReleases()
        {
            string eventName = CreateUniqueEventName("Overlap");
            Assert.IsFalse(EngineSuspendHelper.IsSuspended(eventName));

            IDisposable firstOwner = EngineSuspendHelper.Acquire(eventName);
            IDisposable secondOwner = EngineSuspendHelper.Acquire(eventName);

            try
            {
                Assert.IsTrue(EngineSuspendHelper.IsSuspended(eventName));

                // Releasing the first owner (even multiple times) must not resume the engine
                // while another owner still holds a suspension handle.
                firstOwner.Dispose();
                firstOwner.Dispose();
                Assert.IsTrue(EngineSuspendHelper.IsSuspended(eventName));
            }
            finally
            {
                secondOwner.Dispose();
            }

            Assert.IsFalse(EngineSuspendHelper.IsSuspended(eventName));
        }

        [TestMethod]
        public void AcquireAndDispose_ShouldNotResetClassicEditorEvent()
        {
            string classicEventName = CreateUniqueEventName("Classic");
            string suspendEventName = CreateUniqueEventName("WinUI");

            using var classicEditorEvent = new EventWaitHandle(true, EventResetMode.ManualReset, classicEventName);
            Assert.IsTrue(classicEditorEvent.WaitOne(0));

            using (EngineSuspendHelper.Acquire(suspendEventName))
            {
                Assert.IsTrue(EngineSuspendHelper.IsSuspended(suspendEventName));
                Assert.IsTrue(classicEditorEvent.WaitOne(0));
            }

            // Releasing the WinUI suspend handle must not affect the classic editor event.
            Assert.IsFalse(EngineSuspendHelper.IsSuspended(suspendEventName));
            Assert.IsTrue(classicEditorEvent.WaitOne(0));
        }

        [TestMethod]
        public void ReleaseAll_ShouldReleaseProcessHandlesWithoutAffectingExternalOwner()
        {
            string eventName = CreateUniqueEventName("ExternalOwner");

            // Simulate another WinUI editor process holding its own handle to the named suspend event.
            using (var externalOwnerHandle = new EventWaitHandle(false, EventResetMode.ManualReset, eventName))
            {
                IDisposable localLease = EngineSuspendHelper.Acquire(eventName);
                Assert.IsTrue(EngineSuspendHelper.IsSuspended(eventName));

                // Releasing all handles owned by this process leaves the external owner's handle intact.
                EngineSuspendHelper.ReleaseAll();
                Assert.IsTrue(EngineSuspendHelper.IsSuspended(eventName));

                // Disposing the already-released lease is a safe no-op.
                localLease.Dispose();
                Assert.IsTrue(EngineSuspendHelper.IsSuspended(eventName));
            }

            // Once the external owner closes its handle, the named event disappears and the engine resumes.
            Assert.IsFalse(EngineSuspendHelper.IsSuspended(eventName));
        }
    }
}
