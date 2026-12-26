// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using KeyboardManagerEditorUI.Helpers;
using KeyboardManagerEditorUI.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    [TestClass]
    public class SingleInstanceProcessTests
    {
        private const string ChildArgument = "--kbm-single-instance-child";
        private const int WaitMilliseconds = 15_000;

        [TestMethod]
        public void SecondaryProcess_CannotAcquireAndSignalsPrimaryActivation()
        {
            string prefix = CreateUniquePrefix();
            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, prefix + "_ready");
            using var release = new EventWaitHandle(false, EventResetMode.ManualReset, prefix + "_release");
            using var activated = new EventWaitHandle(false, EventResetMode.ManualReset, prefix + "_activated");
            using var finish = new EventWaitHandle(false, EventResetMode.ManualReset, prefix + "_finish");
            using SingleInstanceHelper primary = SingleInstanceHelper.TryAcquire(prefix + "_mutex", prefix + "_event");
            Assert.IsNotNull(primary);
            primary.RegisterActivationCallback(() => activated.Set());

            using Process child = StartChild("secondary", prefix);
            try
            {
                Assert.IsTrue(activated.WaitOne(WaitMilliseconds), "The separate secondary process did not activate the primary.");
                AssertChildExitedSuccessfully(child);
            }
            finally
            {
                StopOwnedChildIfRunning(child);
            }
        }

        [TestMethod]
        public void PrimaryProcess_OwnsNamedObjectsUntilDisposeThenParentCanReacquire()
        {
            string prefix = CreateUniquePrefix();
            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, prefix + "_ready");
            using var release = new EventWaitHandle(false, EventResetMode.ManualReset, prefix + "_release");
            using var activated = new EventWaitHandle(false, EventResetMode.ManualReset, prefix + "_activated");
            using var finish = new EventWaitHandle(false, EventResetMode.ManualReset, prefix + "_finish");
            using Process child = StartChild("primary", prefix);
            try
            {
                Assert.IsTrue(ready.WaitOne(WaitMilliseconds), "The child did not acquire the named instance guard.");
                using (SingleInstanceHelper duplicate = SingleInstanceHelper.TryAcquire(prefix + "_mutex", prefix + "_event"))
                {
                    Assert.IsNull(duplicate);
                }

                Assert.IsTrue(activated.WaitOne(WaitMilliseconds), "The parent could not signal the child-owned activation event.");
                ready.Reset();
                release.Set();
                Assert.IsTrue(ready.WaitOne(WaitMilliseconds), "The child did not dispose its named instance guard.");
                Assert.IsFalse(child.HasExited, "Disposal must be verified before process exit can release kernel handles.");

                Assert.IsFalse(SingleInstanceHelper.TrySignalExistingInstance(prefix + "_event"));
                using (SingleInstanceHelper reacquired = SingleInstanceHelper.TryAcquire(prefix + "_mutex", prefix + "_event"))
                {
                    Assert.IsNotNull(reacquired);
                }

                Assert.IsFalse(SingleInstanceHelper.TrySignalExistingInstance(prefix + "_event"));
                finish.Set();
                AssertChildExitedSuccessfully(child);
            }
            finally
            {
                release.Set();
                finish.Set();
                StopOwnedChildIfRunning(child);
            }
        }

        // The MSTest executable doubles as a no-UI child, before the generated test runner parses arguments.
        [ModuleInitializer]
        internal static void RunChildIfRequested()
        {
            AppContext.SetSwitch(SettingsManager.DisableInitializationSwitch, true);
            string[] arguments = Environment.GetCommandLineArgs();
            if (arguments.Length != 4 || !string.Equals(arguments[1], ChildArgument, StringComparison.Ordinal))
            {
                return;
            }

            int exitCode;
            try
            {
                exitCode = RunChild(arguments[2], arguments[3]);
            }
            catch (Exception)
            {
                exitCode = 90;
            }

            Environment.Exit(exitCode);
        }

        private static int RunChild(string mode, string prefix)
        {
            using EventWaitHandle ready = EventWaitHandle.OpenExisting(prefix + "_ready");
            using EventWaitHandle release = EventWaitHandle.OpenExisting(prefix + "_release");
            using EventWaitHandle activated = EventWaitHandle.OpenExisting(prefix + "_activated");
            using EventWaitHandle finish = EventWaitHandle.OpenExisting(prefix + "_finish");
            using SingleInstanceHelper guard = SingleInstanceHelper.TryAcquire(prefix + "_mutex", prefix + "_event");
            if (string.Equals(mode, "secondary", StringComparison.Ordinal))
            {
                return guard is null ? 0 : 91;
            }

            if (!string.Equals(mode, "primary", StringComparison.Ordinal) || guard is null)
            {
                return 92;
            }

            // Stay synchronous while this module initializer is running: a callback into this module
            // could block behind the CLR initialization lock and deadlock the parent's handshake.
            using (EventWaitHandle activation = EventWaitHandle.OpenExisting(prefix + "_event"))
            {
                ready.Set();
                if (!activation.WaitOne(WaitMilliseconds))
                {
                    return 94;
                }

                activated.Set();
                if (!release.WaitOne(WaitMilliseconds))
                {
                    return 93;
                }
            }

            guard.Dispose();
            ready.Set();
            return finish.WaitOne(WaitMilliseconds) ? 0 : 95;
        }

        private static Process StartChild(string mode, string prefix)
        {
            string executable = Path.ChangeExtension(typeof(SingleInstanceProcessTests).Assembly.Location, ".exe");
            Assert.IsTrue(File.Exists(executable), $"The MSTest executable is required for the no-UI child harness: {executable}");
            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = AppContext.BaseDirectory,
            };
            startInfo.ArgumentList.Add(ChildArgument);
            startInfo.ArgumentList.Add(mode);
            startInfo.ArgumentList.Add(prefix);
            return Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start the owned single-instance test child.");
        }

        private static void AssertChildExitedSuccessfully(Process child)
        {
            Assert.IsTrue(child.WaitForExit(WaitMilliseconds), "The no-UI child did not exit within its bounded timeout.");
            Assert.AreEqual(0, child.ExitCode, "The no-UI child failed to acquire, signal, or dispose the expected named objects.");
        }

        private static void StopOwnedChildIfRunning(Process child)
        {
            if (!child.HasExited)
            {
                child.Kill();
                Assert.IsTrue(child.WaitForExit(WaitMilliseconds), "The owned test child could not be stopped.");
            }
        }

        private static string CreateUniquePrefix() => $@"Local\PowerToys_KbmEditor_ProcessTest_{Guid.NewGuid():N}";
    }
}
