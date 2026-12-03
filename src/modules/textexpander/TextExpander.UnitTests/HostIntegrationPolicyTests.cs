// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

using Microsoft.PowerToys.InputEngine;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerToys.GPOWrapper;

namespace Microsoft.PowerToys.TextExpander.UnitTests;

[TestClass]
public sealed class HostIntegrationPolicyTests
{
    [TestMethod]
    public void EachSignedInSessionGetsItsOwnEngine()
    {
        // A Global\ name let the first session's engine keep every other session's from starting,
        // although the runner, its own instance mutex and the exit event are all per session.
        Assert.AreEqual(@"Local\PowerToys.TextExpander.SingleInstance.powertoys", Program.InstanceMutexName(HostLink.ParseInstanceSuffix(["1234", "--managed", "--instance:powertoys"])));
        Assert.AreEqual(@"Local\PowerToys.TextExpander.SingleInstance", Program.InstanceMutexName(HostLink.ParseInstanceSuffix([])));
    }

    [TestMethod]
    public void OnlyAPolicyThatTurnsTextExpanderOffKeepsTheEngineFromStarting()
    {
        // The runner checked the policy, but the engine could still be started on its own.
        Assert.IsFalse(Program.PolicyAllowsStart(GpoRuleConfigured.Disabled));
        Assert.IsTrue(Program.PolicyAllowsStart(GpoRuleConfigured.Enabled));
        Assert.IsTrue(Program.PolicyAllowsStart(GpoRuleConfigured.NotConfigured));
        Assert.IsTrue(Program.PolicyAllowsStart(GpoRuleConfigured.Unavailable));
        Assert.IsTrue(Program.PolicyAllowsStart(GpoRuleConfigured.WrongValue));
    }

    [TestMethod]
    public void ARegionSettingsChangeReadsTheUsersFormatsAgain()
    {
        // .NET keeps the user's culture from when it was first read: a new short date format set in Region
        // settings showed in the editor, but the engine typed the old one until PowerToys restarted.
        IntPtr region = Marshal.StringToHGlobalUni("intl");
        IntPtr theme = Marshal.StringToHGlobalUni("ImmersiveColorSet");
        try
        {
            CultureInfo before = CultureInfo.CurrentCulture;
            Assert.IsFalse(Program.RefreshCultureOnRegionChange(Native.WM_SETTINGCHANGE, theme));
            Assert.IsFalse(Program.RefreshCultureOnRegionChange(Native.WM_SETTINGCHANGE, IntPtr.Zero));
            Assert.IsFalse(Program.RefreshCultureOnRegionChange(Native.WM_DESTROY, region));
            Assert.AreSame(before, CultureInfo.CurrentCulture);

            Assert.IsTrue(Program.RefreshCultureOnRegionChange(Native.WM_SETTINGCHANGE, region));
            Assert.AreNotSame(before, CultureInfo.CurrentCulture, "Read again from Windows.");
            Assert.AreEqual(before.Name, CultureInfo.CurrentCulture.Name);
        }
        finally
        {
            Marshal.FreeHGlobal(region);
            Marshal.FreeHGlobal(theme);
        }
    }

    [TestMethod]
    public void HostInputTagsDistinguishOwnInjectedRemappedAndOrdinaryInput()
    {
        // Keyboard Manager's legacy tags (KeyboardManagerConstants.h) plus 64-bit PTIN v2 tags.
        IntPtr own = KeyboardHook.InjectionSignature;
        IntPtr otherInstance = InputTagProtocol.CreateSignature();
        (long Tag, HostInputKind RemapsCount, HostInputKind RemapsDoNotCount)[] cases =
        [
            (0x11, HostInputKind.Typing, HostInputKind.Unmatched), // a single-key remap
            (0x101, HostInputKind.Typing, HostInputKind.Unmatched), // a shortcut or text remap
            (HostInputTags.KeyboardManagerInjected, HostInputKind.Typing, HostInputKind.Unmatched),
            (0xFFC3D44F, HostInputKind.Typing, HostInputKind.Unmatched), // another app's tag with the same bit
            (0x111, HostInputKind.Ignored, HostInputKind.Ignored), // swallowed by Keyboard Manager itself
            (HostInputTags.CentralizedHookDontTrigger, HostInputKind.Typing, HostInputKind.Typing), // Quick Accent edits and Advanced Paste shortcuts
            (own.ToInt64(), HostInputKind.Ignored, HostInputKind.Ignored),
            (HostInputTags.ExpiryMarkerTag(own).ToInt64(), HostInputKind.Ignored, HostInputKind.Ignored),
            (HostInputTags.ReturnedTriggerTag(own).ToInt64(), HostInputKind.Unmatched, HostInputKind.Unmatched),
            (HostInputTags.CreateCleanupTag(own, 1).ToInt64(), HostInputKind.Unmatched, HostInputKind.Unmatched),
            (HostInputTags.ExpiryMarkerTag(otherInstance).ToInt64(), HostInputKind.Unmatched, HostInputKind.Unmatched),
            (0, HostInputKind.Typing, HostInputKind.Typing),
        ];

        bool original = HostInputTags.AcceptRemappedInput;
        try
        {
            foreach ((long tag, HostInputKind remapsCount, HostInputKind remapsDoNotCount) in cases)
            {
                HostInputTags.AcceptRemappedInput = true;
                Assert.AreEqual(remapsCount, HostInputTags.Classify(new IntPtr(tag), own), $"0x{tag:X}");
                HostInputTags.AcceptRemappedInput = false;
                Assert.AreEqual(remapsDoNotCount, HostInputTags.Classify(new IntPtr(tag), own), $"0x{tag:X}, remaps not counted");
            }
        }
        finally
        {
            HostInputTags.AcceptRemappedInput = original;
        }
    }

    [TestMethod]
    public void OwnInputCarriesPtinV2ProtocolFlagsAndIsIgnoredEitherWay()
    {
        IntPtr own = KeyboardHook.InjectionSignature;
        ulong raw = unchecked((ulong)own.ToInt64());

        // 64-bit PTIN v2 magic, all skip flags (including legacy bit 0 for Keyboard Manager single-key remapping).
        Assert.IsTrue(InputTagProtocol.IsPowerToysTag(own));
        Assert.AreEqual(InputTagProtocol.Magic, raw & InputTagProtocol.MagicMask);
        Assert.IsTrue(InputTagProtocol.HasFlag(own, InputTagProtocol.SkipKbmSingleKey | InputTagProtocol.SkipKbmShortcut | InputTagProtocol.SkipCentralizedHook));
        Assert.AreEqual(HostInputTags.KeyboardManagerInjected, own.ToInt64() & HostInputTags.KeyboardManagerInjected);

        IntPtr returned = HostInputTags.ReturnedTriggerTag(own);
        Assert.IsTrue(InputTagProtocol.IsPowerToysTag(returned));
        Assert.IsFalse(InputTagProtocol.HasFlag(returned, InputTagProtocol.NotUserTyping));
        Assert.AreEqual(InputTagProtocol.ReturnedTriggerSubtype, unchecked((ulong)returned.ToInt64()) & InputTagProtocol.SubtypeMask);

        IntPtr cleanup = HostInputTags.CreateCleanupTag(own, 1);
        Assert.IsTrue(HostInputTags.IsCleanupTag(cleanup));
        Assert.IsTrue(InputTagProtocol.HasFlag(cleanup, InputTagProtocol.NotUserTyping));

        IntPtr expiry = HostInputTags.ExpiryMarkerTag(own);
        Assert.IsTrue(HostInputTags.IsExpiryMarkerTag(expiry, own));
        Assert.IsTrue(InputTagProtocol.HasFlag(expiry, InputTagProtocol.NotUserTyping));

        // Matched exactly first, so it is never taken for a remap.
        bool original = HostInputTags.AcceptRemappedInput;
        try
        {
            HostInputTags.AcceptRemappedInput = true;
            Assert.AreEqual(HostInputKind.Ignored, HostInputTags.Classify(own, own));
            HostInputTags.AcceptRemappedInput = false;
            Assert.AreEqual(HostInputKind.Ignored, HostInputTags.Classify(own, own));
        }
        finally
        {
            HostInputTags.AcceptRemappedInput = original;
        }
    }

    [TestMethod]
    public void HostLinkParsesPowerToysContractArguments()
    {
        Assert.AreEqual(HostLink.DefaultExitEventName, HostLink.ParseExitEventName([]));
        Assert.IsTrue(HostLink.DefaultExitEventName.StartsWith(@"Local\", StringComparison.Ordinal));
        Assert.AreEqual("Local\\Custom", HostLink.ParseExitEventName(["--exit-event:Local\\Custom"]));
        Assert.AreEqual(4321, HostLink.ParseHostProcessId(["4321"]));
        Assert.AreEqual(99, HostLink.ParseHostProcessId(["7", "--host-pid:99"]));
        Assert.IsNull(HostLink.ParseHostProcessId(["--user:1234"]));
        Assert.AreEqual(".powertoys", HostLink.ParseInstanceSuffix(["--instance:powertoys"]));
        Assert.AreEqual(string.Empty, HostLink.ParseInstanceSuffix([@"--instance:Global\x"]));
    }

    [TestMethod]
    public void HostLinkRejectsEmptyInvalidAndNonPositiveValues()
    {
        Assert.AreEqual(HostLink.DefaultExitEventName, HostLink.ParseExitEventName(["--exit-event:   "]));
        Assert.IsNull(HostLink.ParseHostProcessId(["0"]));
        Assert.IsNull(HostLink.ParseHostProcessId(["-5"]));
        Assert.IsNull(HostLink.ParseHostProcessId(["--managed"]));
        Assert.AreEqual(string.Empty, HostLink.ParseInstanceSuffix(["--instance:  "]));
    }

    [TestMethod]
    public void HostInputTagsCanOptOutOfRemappedInputWithoutSuppressingOrdinaryInput()
    {
        IntPtr own = KeyboardHook.InjectionSignature;
        bool original = HostInputTags.AcceptRemappedInput;
        try
        {
            HostInputTags.AcceptRemappedInput = false;
            Assert.AreEqual(HostInputKind.Unmatched, HostInputTags.Classify(new IntPtr(0x11), own), "Not matched, but still input.");
            Assert.AreEqual(HostInputKind.Typing, HostInputTags.Classify(IntPtr.Zero, own));
        }
        finally
        {
            HostInputTags.AcceptRemappedInput = original;
        }
    }

    [TestMethod]
    public void AnEngineWhoseRunnerExitedBeforeItLookedIsAskedToStop()
    {
        // The runner closed while the engine was still starting, and no process has its id any more.
        const int goneRunner = 0x7FFF_FFFC;
        using HostLink? link = HostLink.Create([goneRunner.ToString(CultureInfo.InvariantCulture), UniqueExitEvent()]);

        Assert.IsNotNull(link);
        Assert.IsTrue(AskedToStop(link), "An engine whose runner has exited must stop, not go on expanding without it.");
    }

    [TestMethod]
    public void AProcessThatStartedAfterTheEngineIsNotTakenForItsRunner()
    {
        // Process ids are reused: by the time the engine looks, the runner's can belong to a process that started later.
        using Process newer = StartIdleProcess();
        try
        {
            using HostLink? link = HostLink.Create([newer.Id.ToString(CultureInfo.InvariantCulture), UniqueExitEvent()]);

            Assert.IsNotNull(link);
            Assert.IsTrue(AskedToStop(link), "A process that started after the engine can't be the runner that started it.");
        }
        finally
        {
            newer.Kill(entireProcessTree: true);
        }
    }

    [TestMethod]
    public void ARunnerThatStartedBeforeTheEngineIsFollowedUntilItExits()
    {
        using Process runner = StartIdleProcess();
        try
        {
            using HostLink? link = HostLink.Create([runner.Id.ToString(CultureInfo.InvariantCulture), UniqueExitEvent()], DateTime.UtcNow.ToFileTimeUtc());
            Assert.IsNotNull(link);
            Assert.IsFalse(link.HostExited);

            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            link.Start(() => asked.TrySetResult());
            Assert.IsFalse(asked.Task.Wait(500), "A runner that's still running doesn't ask the engine to stop.");

            runner.Kill(entireProcessTree: true);
            Assert.IsTrue(asked.Task.Wait(5_000), "The engine must stop once its runner exits.");
        }
        finally
        {
            runner.Kill(entireProcessTree: true);
        }
    }

    [TestMethod]
    public void AnEngineThatCantOpenTheExitEventStillFollowsItsRunner()
    {
        // Another kind of object holding the event's name keeps the event from being created.
        string name = @"Local\PowerToys.TextExpander.UnitTests." + Guid.NewGuid().ToString("N");
        using var squatter = new Mutex(false, name);

        using HostLink? link = HostLink.Create([Environment.ProcessId.ToString(CultureInfo.InvariantCulture), HostLink.ExitEventSwitch + name]);

        Assert.IsNotNull(link, "Without the exit event, the runner's process still says when to stop.");
        Assert.AreEqual(Environment.ProcessId, link.HostProcessId);
        Assert.IsFalse(link.HostExited);
    }

    [TestMethod]
    public void AnEngineAskedToStopIsEndedIfItHasntExitedByTheDeadline()
    {
        string exitEvent = UniqueExitEvent();
        using HostLink? link = HostLink.Create([exitEvent]);
        Assert.IsNotNull(link);

        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        link.Start(() => asked.TrySetResult(), exitTimeoutMs: 50, forceExit: () => ended.TrySetResult());
        Assert.IsFalse(ended.Task.Wait(300), "Nothing asked the engine to stop yet.");

        using (EventWaitHandle runnerSide = EventWaitHandle.OpenExisting(exitEvent[HostLink.ExitEventSwitch.Length..]))
        {
            runnerSide.Set();
        }

        Assert.IsTrue(asked.Task.Wait(5_000), "The exit event asks the engine to stop.");
        Assert.IsTrue(ended.Task.Wait(5_000), "An engine still running after the deadline is ended.");
    }

    // A name of its own, so a test never signals the event a running engine on this machine listens to.
    private static string UniqueExitEvent() => HostLink.ExitEventSwitch + @"Local\PowerToys.TextExpander.UnitTests." + Guid.NewGuid().ToString("N");

    private static bool AskedToStop(HostLink link)
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        link.Start(() => asked.TrySetResult());
        return asked.Task.Wait(5_000);
    }

    // A process that runs, doing nothing, for about a minute.
    private static Process StartIdleProcess()
        => Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c ping -n 60 127.0.0.1 > nul")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        })!;
}
