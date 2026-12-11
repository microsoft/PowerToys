// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.Settings.UI.UnitTests
{
    [TestClass]
    public sealed class DeferredWindowIconTests
    {
        private static readonly string[] ExpectedActivationOrder = ["unsubscribe", "apply"];

        [TestMethod]
        public void OnWindowActivated_Deactivated_DoesNotApplyIconOrUnsubscribe()
        {
            int applyCount = 0;
            int unsubscribeCount = 0;
            var icon = new DeferredWindowIcon(
                () => applyCount++,
                () => unsubscribeCount++);

            Assert.IsFalse(icon.OnWindowActivated(WindowActivationState.Deactivated));
            Assert.AreEqual(0, applyCount);
            Assert.AreEqual(0, unsubscribeCount);

            Assert.IsTrue(icon.OnWindowActivated(WindowActivationState.CodeActivated));
            Assert.AreEqual(1, applyCount);
            Assert.AreEqual(1, unsubscribeCount);
        }

        [TestMethod]
        [DataRow(WindowActivationState.CodeActivated)]
        [DataRow(WindowActivationState.PointerActivated)]
        public void OnWindowActivated_FirstActiveState_UnsubscribesBeforeApplyingAndRunsOnce(WindowActivationState activationState)
        {
            var callOrder = new List<string>();
            int applyCount = 0;
            int unsubscribeCount = 0;
            var icon = new DeferredWindowIcon(
                () =>
                {
                    applyCount++;
                    callOrder.Add("apply");
                },
                () =>
                {
                    unsubscribeCount++;
                    callOrder.Add("unsubscribe");
                });

            Assert.IsTrue(icon.OnWindowActivated(activationState));
            CollectionAssert.AreEqual(ExpectedActivationOrder, callOrder);
            Assert.AreEqual(1, applyCount);
            Assert.AreEqual(1, unsubscribeCount);

            Assert.IsFalse(icon.OnWindowActivated(WindowActivationState.CodeActivated));
            Assert.IsFalse(icon.OnWindowActivated(WindowActivationState.PointerActivated));
            Assert.IsFalse(icon.OnWindowActivated(WindowActivationState.Deactivated));
            CollectionAssert.AreEqual(ExpectedActivationOrder, callOrder);
            Assert.AreEqual(1, applyCount);
            Assert.AreEqual(1, unsubscribeCount);
        }

        [TestMethod]
        public void OnWindowClosing_BeforeActivation_UnsubscribesAndBlocksLateActivation()
        {
            int applyCount = 0;
            int unsubscribeCount = 0;
            var icon = new DeferredWindowIcon(
                () => applyCount++,
                () => unsubscribeCount++);

            icon.OnWindowClosing();
            Assert.AreEqual(0, applyCount);
            Assert.AreEqual(1, unsubscribeCount);

            icon.OnWindowClosing();
            Assert.IsFalse(icon.OnWindowActivated(WindowActivationState.CodeActivated));
            Assert.IsFalse(icon.OnWindowActivated(WindowActivationState.PointerActivated));
            Assert.IsFalse(icon.OnWindowActivated(WindowActivationState.Deactivated));
            Assert.AreEqual(0, applyCount);
            Assert.AreEqual(1, unsubscribeCount);
        }

        [TestMethod]
        public void OnWindowClosing_AfterActivation_DoesNotUnsubscribeTwice()
        {
            int applyCount = 0;
            int unsubscribeCount = 0;
            var icon = new DeferredWindowIcon(
                () => applyCount++,
                () => unsubscribeCount++);

            Assert.IsTrue(icon.OnWindowActivated(WindowActivationState.CodeActivated));
            Assert.AreEqual(1, applyCount);
            Assert.AreEqual(1, unsubscribeCount);

            icon.OnWindowClosing();
            icon.OnWindowClosing();
            Assert.AreEqual(1, applyCount);
            Assert.AreEqual(1, unsubscribeCount);
        }

        [TestMethod]
        public void Constructor_NullCallbacks_ThrowsArgumentNullException()
        {
            var applyIconException = Assert.ThrowsException<ArgumentNullException>(() => new DeferredWindowIcon(null, () => { }));
            Assert.AreEqual("applyIcon", applyIconException.ParamName);

            var unsubscribeException = Assert.ThrowsException<ArgumentNullException>(() => new DeferredWindowIcon(() => { }, null));
            Assert.AreEqual("unsubscribe", unsubscribeException.ParamName);
        }
    }
}
