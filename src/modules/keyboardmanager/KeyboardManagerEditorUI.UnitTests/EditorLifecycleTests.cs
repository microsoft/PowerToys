// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public class EditorLifecycleTests
    {
        [TestMethod]
        public void TryAcquireSingleInstance_SecondAcquire_ShouldFailAndSignalActivationEvent()
        {
            string eventName = $"Local\\PowerToys_KBMEditorUI_TestActivate_{Guid.NewGuid():N}";

            Assert.IsTrue(Program.TryAcquireSingleInstance(eventName, out EventWaitHandle? primary));
            Assert.IsNotNull(primary);

            using (primary)
            {
                Assert.IsFalse(primary.WaitOne(0));

                Assert.IsFalse(Program.TryAcquireSingleInstance(eventName, out EventWaitHandle? secondary));
                Assert.IsNull(secondary);

                Assert.IsTrue(primary.WaitOne(TimeSpan.FromSeconds(5)));

                // AutoReset event must fire repeatedly on subsequent duplicate launches.
                Assert.IsFalse(Program.TryAcquireSingleInstance(eventName, out EventWaitHandle? third));
                Assert.IsNull(third);

                Assert.IsTrue(primary.WaitOne(TimeSpan.FromSeconds(5)));
            }
        }

        [TestMethod]
        public void TryAcquireSingleInstance_CanReacquireAfterPrimaryDisposed()
        {
            string eventName = $"Local\\PowerToys_KBMEditorUI_TestActivate_{Guid.NewGuid():N}";

            Assert.IsTrue(Program.TryAcquireSingleInstance(eventName, out EventWaitHandle? first));
            Assert.IsNotNull(first);
            first.Dispose();

            Assert.IsTrue(Program.TryAcquireSingleInstance(eventName, out EventWaitHandle? second));
            Assert.IsNotNull(second);
            second.Dispose();
        }
    }
}
