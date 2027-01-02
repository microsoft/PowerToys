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
    public class SingleInstanceHelperTests
    {
        [TestMethod]
        public void TryAcquire_FirstInstance_ReturnsGuardAndAllowsReacquireAfterDispose()
        {
            (string mutexName, string eventName) = CreateUniqueNames();

            using (SingleInstanceHelper first = SingleInstanceHelper.TryAcquire(mutexName, eventName))
            {
                Assert.IsNotNull(first);
            }

            using SingleInstanceHelper reacquired = SingleInstanceHelper.TryAcquire(mutexName, eventName);
            Assert.IsNotNull(reacquired);
        }

        [TestMethod]
        public void TryAcquire_WhenAlreadyRunning_ReturnsNullAndSignalsExistingActivationCallback()
        {
            (string mutexName, string eventName) = CreateUniqueNames();

            using SingleInstanceHelper primary = SingleInstanceHelper.TryAcquire(mutexName, eventName);
            Assert.IsNotNull(primary);

            using var activated = new ManualResetEventSlim(false);
            primary.RegisterActivationCallback(activated.Set);

            using SingleInstanceHelper duplicate = SingleInstanceHelper.TryAcquire(mutexName, eventName);
            Assert.IsNull(duplicate);
            Assert.IsTrue(activated.Wait(TimeSpan.FromSeconds(5)), "Secondary launch should signal the primary instance activation callback.");
        }

        [TestMethod]
        public void StopListeningForActivation_PreventsFurtherSignalsAndAllowsFreshAcquireAfterDispose()
        {
            (string mutexName, string eventName) = CreateUniqueNames();
            int activationCount = 0;

            using (SingleInstanceHelper primary = SingleInstanceHelper.TryAcquire(mutexName, eventName))
            {
                Assert.IsNotNull(primary);
                primary.RegisterActivationCallback(() => Interlocked.Increment(ref activationCount));
                primary.StopListeningForActivation();

                Assert.IsFalse(SingleInstanceHelper.TrySignalExistingInstance(eventName));
                Assert.AreEqual(0, Volatile.Read(ref activationCount));
            }

            using SingleInstanceHelper reacquired = SingleInstanceHelper.TryAcquire(mutexName, eventName);
            Assert.IsNotNull(reacquired);
        }

        [TestMethod]
        public void TrySignalExistingInstance_WhenNotRunning_ReturnsFalse()
        {
            (_, string eventName) = CreateUniqueNames();

            Assert.IsFalse(SingleInstanceHelper.TrySignalExistingInstance(eventName));
        }

        private static (string MutexName, string ActivateEventName) CreateUniqueNames()
        {
            string suffix = Guid.NewGuid().ToString("N");
            return (
                $@"Local\PowerToys_KbmEditor_Test_Mutex_{suffix}",
                $@"Local\PowerToys_KbmEditor_Test_Activate_{suffix}");
        }
    }
}
