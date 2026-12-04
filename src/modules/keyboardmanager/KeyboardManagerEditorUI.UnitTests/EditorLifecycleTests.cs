// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Threading;
using global::PowerToys.GPOWrapper;
using KeyboardManagerEditorUI.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public class EditorLifecycleTests
    {
        private static readonly string[] PidOnlyArgs = { "4242" };

        [TestMethod]
        [DataRow(GpoRuleConfigured.Disabled, true)]
        [DataRow(GpoRuleConfigured.Enabled, false)]
        [DataRow(GpoRuleConfigured.NotConfigured, false)]
        [DataRow(GpoRuleConfigured.Unavailable, false)]
        [DataRow(GpoRuleConfigured.WrongValue, false)]
        public void IsDisabledByGpo_ShouldReturnTrueOnlyForDisabled(GpoRuleConfigured rule, bool expected)
        {
            Assert.AreEqual(expected, EditorLifecycleHelper.IsDisabledByGpo(() => rule));
        }

        [TestMethod]
        public void SingleInstanceGuard_SecondAcquire_ShouldFailAndSignalActivationEvent()
        {
            string suffix = Guid.NewGuid().ToString("N");
            string mutexName = $"Local\\PowerToys_KBMEditorUI_TestMutex_{suffix}";
            string eventName = $"Local\\PowerToys_KBMEditorUI_TestActivate_{suffix}";

            Assert.IsTrue(SingleInstanceGuard.TryAcquire(mutexName, eventName, out SingleInstanceGuard? primary));
            Assert.IsNotNull(primary);

            using (primary)
            {
                Assert.IsNotNull(primary.ActivationEvent);
                Assert.IsFalse(primary.ActivationEvent.WaitOne(0));

                Assert.IsFalse(SingleInstanceGuard.TryAcquire(mutexName, eventName, out SingleInstanceGuard? secondary));
                Assert.IsNull(secondary);

                Assert.IsTrue(primary.ActivationEvent.WaitOne(TimeSpan.FromSeconds(5)));

                // AutoReset event must fire repeatedly on subsequent duplicate launches.
                Assert.IsFalse(SingleInstanceGuard.TryAcquire(mutexName, eventName, out SingleInstanceGuard? third));
                Assert.IsNull(third);

                Assert.IsTrue(primary.ActivationEvent.WaitOne(TimeSpan.FromSeconds(5)));
            }
        }

        [TestMethod]
        public void SingleInstanceGuard_CanReacquireAfterPrimaryDisposed()
        {
            string suffix = Guid.NewGuid().ToString("N");
            string mutexName = $"Local\\PowerToys_KBMEditorUI_TestMutex_{suffix}";
            string eventName = $"Local\\PowerToys_KBMEditorUI_TestActivate_{suffix}";

            Assert.IsTrue(SingleInstanceGuard.TryAcquire(mutexName, eventName, out SingleInstanceGuard? first));
            Assert.IsNotNull(first);
            first.Dispose();

            Assert.IsTrue(SingleInstanceGuard.TryAcquire(mutexName, eventName, out SingleInstanceGuard? second));
            Assert.IsNotNull(second);
            second.Dispose();
        }

        [TestMethod]
        public void TryParseLaunchArguments_DetachedOrInvalidArgs_ShouldReturnFalse()
        {
            Assert.IsFalse(EditorLifecycleHelper.TryParseLaunchArguments(null, out int pidNull, out string? eventNull));
            Assert.AreEqual(-1, pidNull);
            Assert.IsNull(eventNull);

            Assert.IsFalse(EditorLifecycleHelper.TryParseLaunchArguments(Array.Empty<string>(), out int pidEmpty, out string? eventEmpty));
            Assert.AreEqual(-1, pidEmpty);
            Assert.IsNull(eventEmpty);

            string[] invalidFirstArgs = { "abc", "0", "-42", "--flag", "99999999999999999999", " 1234" };
            foreach (string invalidArg in invalidFirstArgs)
            {
                Assert.IsFalse(
                    EditorLifecycleHelper.TryParseLaunchArguments(new[] { invalidArg }, out int pid, out string? shutdownEvent),
                    $"Expected '{invalidArg}' to be rejected.");
                Assert.AreEqual(-1, pid);
                Assert.IsNull(shutdownEvent);
            }
        }

        [TestMethod]
        public void TryParseLaunchArguments_ValidPidOnly_ShouldParsePidWithNullShutdownEvent()
        {
            Assert.IsTrue(EditorLifecycleHelper.TryParseLaunchArguments(PidOnlyArgs, out int parentPid, out string? shutdownEventName));
            Assert.AreEqual(4242, parentPid);
            Assert.IsNull(shutdownEventName);
        }

        [TestMethod]
        public void TryParseLaunchArguments_ValidPidAndGuidShutdownEvent_ShouldParseBoth()
        {
            string expectedEventName = EditorConstants.ShutdownEventPrefix + Guid.NewGuid().ToString("B");
            Assert.IsTrue(EditorLifecycleHelper.TryParseLaunchArguments(new[] { "1337", expectedEventName }, out int parentPid, out string? shutdownEventName));
            Assert.AreEqual(1337, parentPid);
            Assert.AreEqual(expectedEventName, shutdownEventName);
        }

        [TestMethod]
        public void TryParseLaunchArguments_MalformedShutdownEventName_ShouldIgnoreEventName()
        {
            string[] invalidEventNames =
            {
                string.Empty,
                "Global\\ArbitraryEvent",
                EditorConstants.ShutdownEventPrefix + "not-a-guid",
                EditorConstants.ShutdownEventPrefix + Guid.NewGuid().ToString("D"),
                EditorConstants.ShutdownEventPrefix + Guid.NewGuid().ToString("B") + "-extra",
            };

            foreach (string invalidEventName in invalidEventNames)
            {
                Assert.IsTrue(EditorLifecycleHelper.TryParseLaunchArguments(new[] { "2048", invalidEventName }, out int parentPid, out string? parsedEventName));
                Assert.AreEqual(2048, parentPid);
                Assert.IsNull(parsedEventName, $"Expected malformed shutdown event '{invalidEventName}' to be ignored.");
            }
        }

        [TestMethod]
        public void TryOpenShutdownEvent_ShouldDetectSignaledManualResetEventAndRejectInvalidNames()
        {
            string validEventName = EditorConstants.ShutdownEventPrefix + Guid.NewGuid().ToString("B");
            using var creatorEvent = new EventWaitHandle(initialState: false, EventResetMode.ManualReset, validEventName);

            using EventWaitHandle? openedEvent = EditorLifecycleHelper.TryOpenShutdownEvent(validEventName);
            Assert.IsNotNull(openedEvent);
            Assert.IsFalse(openedEvent.WaitOne(0));

            creatorEvent.Set();
            Assert.IsTrue(openedEvent.WaitOne(TimeSpan.FromSeconds(5)));

            // Manual-reset event stays signaled when checked before UI startup.
            using EventWaitHandle? openedAlreadySignaled = EditorLifecycleHelper.TryOpenShutdownEvent(validEventName);
            Assert.IsNotNull(openedAlreadySignaled);
            Assert.IsTrue(openedAlreadySignaled.WaitOne(0));

            // Arbitrary non-prefixed event names must never be opened.
            Assert.IsNull(EditorLifecycleHelper.TryOpenShutdownEvent("Local\\PowerToys_NotAShutdownEvent"));
        }
    }
}
