// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using MouseWithoutBorders.Class;

namespace MouseWithoutBorders.UnitTests;

// The tests pass their own stand-ins for the input injector, SendInput and the clock, so they never send real input.
// They change InputHook.RealData, NativeMethods.InjectMouseInputAvailable and the injector's pause, which the whole
// test process shares, so they do not run in parallel.
[TestClass]
[DoNotParallelize]
public sealed class InputSimulationTests
{
    // The input injector refuses moves with these (#43292): HRESULT_FROM_WIN32(ERROR_INSUFFICIENT_BUFFER), which
    // arrives as a COMException, and E_ACCESSDENIED, which arrives as an UnauthorizedAccessException.
    private const int InsufficientBuffer = unchecked((int)0x8007007A);
    private const int AccessDenied = unchecked((int)0x80070005);

    private const long Now = 5000;
    private const long AfterThePause = Now + InputSimulation.InjectorPauseMs;

    private readonly RefusalException refusal = new();
    private bool injectorWasAvailable;
    private bool dataWasReal;
    private int injections;
    private int sendInputs;

    [TestInitialize]
    public void MakeTheInjectorReady()
    {
        injectorWasAvailable = NativeMethods.InjectMouseInputAvailable;
        dataWasReal = InputHook.RealData;
        NativeMethods.InjectMouseInputAvailable = true;

        // An injected move ends any pause that an earlier test left behind.
        InputSimulation.InjectOrSendInput(true, long.MaxValue, () => { }, () => 1);

        // The callers set this before they send input: the next event that the hook sees is not real input.
        InputHook.RealData = false;
    }

    [TestCleanup]
    public void RestoreTheSharedState()
    {
        NativeMethods.InjectMouseInputAvailable = injectorWasAvailable;
        InputHook.RealData = dataWasReal;
    }

    [TestMethod]
    public void InjectedMoveDoesNotGoThroughSendInput()
    {
        uint result = InputSimulation.InjectOrSendInput(true, Now, Inject, SendInput);

        Assert.AreEqual(1, injections);
        Assert.AreEqual(0, sendInputs);
        Assert.AreEqual(0u, result);
    }

    [TestMethod]
    public void OtherInputGoesThroughSendInput()
    {
        uint result = InputSimulation.InjectOrSendInput(false, Now, Inject, SendInput);

        Assert.AreEqual(0, injections);
        Assert.AreEqual(1, sendInputs);
        Assert.AreEqual(1u, result);
    }

    [TestMethod]
    [DataRow(InsufficientBuffer)]
    [DataRow(AccessDenied)]
    public void RefusedMoveGoesThroughSendInput(int error)
    {
        uint result = InputSimulation.InjectOrSendInput(true, Now, () => throw Marshal.GetExceptionForHR(error)!, SendInput);

        Assert.AreEqual(1, sendInputs);
        Assert.AreEqual(1u, result);
    }

    [TestMethod]
    public void OtherExceptionsReachTheCaller()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() => InputSimulation.InjectOrSendInput(true, Now, () => throw new InvalidOperationException(), SendInput));
        Assert.AreEqual(0, sendInputs);
    }

    [TestMethod]
    public void RefusalPausesTheInjector()
    {
        InputSimulation.InjectOrSendInput(true, Now, Refuse, SendInput);
        InputSimulation.InjectOrSendInput(true, AfterThePause - 1, Inject, SendInput);

        Assert.AreEqual(0, injections);
        Assert.AreEqual(2, sendInputs);
    }

    [TestMethod]
    public void InjectorIsTriedAgainAfterThePause()
    {
        InputSimulation.InjectOrSendInput(true, Now, Refuse, SendInput);
        InputSimulation.InjectOrSendInput(true, AfterThePause, Inject, SendInput);

        Assert.AreEqual(1, injections);
        Assert.AreEqual(1, sendInputs);
        Assert.IsTrue(NativeMethods.InjectMouseInputAvailable);
    }

    [TestMethod]
    public void AnotherRefusalStartsAnotherPause()
    {
        InputSimulation.InjectOrSendInput(true, Now, Refuse, SendInput);
        InputSimulation.InjectOrSendInput(true, AfterThePause, Refuse, SendInput);
        InputSimulation.InjectOrSendInput(true, AfterThePause + 1, Inject, SendInput);

        Assert.AreEqual(0, injections);
        Assert.AreEqual(3, sendInputs);
    }

    [TestMethod]
    public void OnlyTheFirstRefusalSinceAnInjectedMoveIsLogged()
    {
        InputSimulation.InjectOrSendInput(true, Now, Refuse, SendInput);
        InputSimulation.InjectOrSendInput(true, AfterThePause, Refuse, SendInput);
        Assert.AreEqual(1, refusal.TimesLogged);

        InputSimulation.InjectOrSendInput(true, AfterThePause + InputSimulation.InjectorPauseMs, Inject, SendInput);
        InputSimulation.InjectOrSendInput(true, AfterThePause + InputSimulation.InjectorPauseMs, Refuse, SendInput);
        Assert.AreEqual(2, refusal.TimesLogged);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void HookExpectsRealInputWhenNothingWasSent(bool useInjector)
    {
        uint result = InputSimulation.InjectOrSendInput(useInjector, Now, Refuse, () => 0);

        Assert.AreEqual(0u, result);
        Assert.IsTrue(InputHook.RealData);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void HookStillExpectsInputThatWasSent(bool useInjector)
    {
        InputSimulation.InjectOrSendInput(useInjector, Now, Inject, SendInput);

        Assert.IsFalse(InputHook.RealData);
    }

    private void Inject() => injections++;

    private void Refuse() => throw refusal;

    private uint SendInput()
    {
        sendInputs++;
        return 1;
    }

    private sealed class RefusalException : COMException
    {
        public int TimesLogged { get; private set; }

        // The logger writes an exception with this.
        public override string ToString()
        {
            TimesLogged++;
            return base.ToString();
        }
    }
}
