// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerDisplay.Common.Drivers.DDC;
using PowerDisplay.Common.Models;
using static PowerDisplay.UnitTests.DdcFakes;
using Monitor = PowerDisplay.Common.Models.Monitor;

namespace PowerDisplay.UnitTests;

/// <summary>
/// Covers the readback verification and retry behavior added to <see cref="DdcCiController"/>
/// under <see cref="DdcCiController.MaxCompatibilityMode"/> for monitors whose scalers silently
/// drop <c>SetVCPFeature</c> packets or fail transiently on I²C/DP-AUX.
/// </summary>
[TestClass]
public sealed class DdcCiControllerVerifiedWriteTests
{
    private static readonly IntPtr ValidHandle = new(0x1234);

    [TestMethod]
    public async Task SetBrightness_StandardMode_WritesOnceWithoutReadback()
    {
        var store = new RecordingKnownGoodStore(Cached(0x10, current: 80, maximum: 100));
        var reader = new RecordingVcpReader();
        var writer = new RecordingVcpWriter(VcpWriteAttempt.Success());
        var delays = new List<TimeSpan>();

        using var controller = new DdcCiController(
            store,
            reader,
            (d, ct) =>
            {
                delays.Add(d);
                return Task.CompletedTask;
            },
            writer)
        {
            MaxCompatibilityMode = false,
        };

        var result = await controller.SetBrightnessAsync(CreateMonitor(), 60);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual(1, writer.CallCount);
        Assert.AreEqual(0, reader.CallCount);
        Assert.AreEqual(0, delays.Count);
        Assert.AreEqual(60, store.GetKnownGoodFeatures(MonitorId)[0x10].Current);
    }

    [TestMethod]
    public async Task SetBrightness_MaxCompat_VerifiedOnFirstAttempt()
    {
        var store = new RecordingKnownGoodStore(Cached(0x10, current: 80, maximum: 100));
        var reader = new RecordingVcpReader(VcpReadAttempt.Success(60, 100));
        var writer = new RecordingVcpWriter(VcpWriteAttempt.Success());

        using var controller = new DdcCiController(store, reader, NoDelay, writer)
        {
            MaxCompatibilityMode = true,
        };

        var result = await controller.SetBrightnessAsync(CreateMonitor(), 60);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual(1, writer.CallCount);
        Assert.AreEqual(1, reader.CallCount);
        Assert.AreEqual(60, store.GetKnownGoodFeatures(MonitorId)[0x10].Current);
    }

    [TestMethod]
    public async Task SetBrightness_MaxCompat_SilentlyDroppedFirstWrite_RetriesUntilVerified()
    {
        // Simulates a scaler (e.g. MSI G244F) where SetVCPFeature returns true but the first
        // packet is dropped so readback still reports the previous value (80), then the retry
        // applies 60 and readback confirms it.
        var store = new RecordingKnownGoodStore(Cached(0x10, current: 80, maximum: 100));
        var reader = new RecordingVcpReader(
            VcpReadAttempt.Success(80, 100),
            VcpReadAttempt.Success(60, 100));
        var writer = new RecordingVcpWriter(
            VcpWriteAttempt.Success(),
            VcpWriteAttempt.Success());

        using var controller = new DdcCiController(store, reader, NoDelay, writer)
        {
            MaxCompatibilityMode = true,
        };

        var result = await controller.SetBrightnessAsync(CreateMonitor(), 60);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual(2, writer.CallCount);
        Assert.AreEqual(2, reader.CallCount);
        Assert.AreEqual(60, store.GetKnownGoodFeatures(MonitorId)[0x10].Current);
    }

    [TestMethod]
    public async Task SetBrightness_MaxCompat_TransientReadbackErrors_RetriesReadBeforeRewriting()
    {
        var store = new RecordingKnownGoodStore(Cached(0x10, current: 80, maximum: 100));
        var reader = new RecordingVcpReader(
            VcpReadAttempt.Failure(DdcErrorClassifier.ErrorGraphicsDdcCiInvalidMessageCommand),
            VcpReadAttempt.Failure(DdcErrorClassifier.ErrorGraphicsI2CErrorReceivingData),
            VcpReadAttempt.Success(60, 100));
        var writer = new RecordingVcpWriter(VcpWriteAttempt.Success());

        using var controller = new DdcCiController(store, reader, NoDelay, writer)
        {
            MaxCompatibilityMode = true,
        };

        var result = await controller.SetBrightnessAsync(CreateMonitor(), 60);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual(1, writer.CallCount);
        Assert.AreEqual(3, reader.CallCount);
    }

    [TestMethod]
    public async Task SetBrightness_MaxCompat_WriteOnlyVcpNotSupportedOnReadback_AcceptsWriteWithoutRetry()
    {
        var store = new RecordingKnownGoodStore(Cached(0x10, current: 80, maximum: 100));
        var reader = new RecordingVcpReader(
            VcpReadAttempt.Failure(DdcErrorClassifier.ErrorGraphicsDdcCiVcpNotSupported));
        var writer = new RecordingVcpWriter(VcpWriteAttempt.Success());

        using var controller = new DdcCiController(store, reader, NoDelay, writer)
        {
            MaxCompatibilityMode = true,
        };

        var result = await controller.SetBrightnessAsync(CreateMonitor(), 60);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual(1, writer.CallCount);
        Assert.AreEqual(1, reader.CallCount);
    }

    [TestMethod]
    public async Task SetBrightness_MaxCompat_HandleUnavailableDuringReadback_FailsImmediately()
    {
        var store = new RecordingKnownGoodStore(Cached(0x10, current: 80, maximum: 100));
        var reader = new RecordingVcpReader(
            VcpReadAttempt.Failure(DdcErrorClassifier.ErrorGraphicsInvalidPhysicalMonitorHandle));
        var writer = new RecordingVcpWriter(VcpWriteAttempt.Success());

        using var controller = new DdcCiController(store, reader, NoDelay, writer)
        {
            MaxCompatibilityMode = true,
        };

        var result = await controller.SetBrightnessAsync(CreateMonitor(), 60);

        Assert.IsFalse(result.IsSuccess);
        Assert.AreEqual(DdcErrorClassifier.ErrorGraphicsInvalidPhysicalMonitorHandle, result.ErrorCode);
        Assert.AreEqual(1, writer.CallCount);
        Assert.AreEqual(1, reader.CallCount);
    }

    [TestMethod]
    public async Task SetBrightness_MaxCompat_TransientWriteFailure_RetriesAndVerifies()
    {
        var store = new RecordingKnownGoodStore(Cached(0x10, current: 80, maximum: 100));
        var reader = new RecordingVcpReader(VcpReadAttempt.Success(60, 100));
        var writer = new RecordingVcpWriter(
            VcpWriteAttempt.Failure(DdcErrorClassifier.ErrorGraphicsI2CErrorTransmittingData),
            VcpWriteAttempt.Success());

        using var controller = new DdcCiController(store, reader, NoDelay, writer)
        {
            MaxCompatibilityMode = true,
        };

        var result = await controller.SetBrightnessAsync(CreateMonitor(), 60);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual(2, writer.CallCount);
        Assert.AreEqual(1, reader.CallCount);
    }

    [TestMethod]
    public async Task SetPowerState_MaxCompat_DiscreteCodeSkipsReadback()
    {
        // Discrete codes like 0xD6 (Power Mode) or 0x60 (Input Source) can turn off the display
        // or switch away from the active input, so they must not perform post-write readback.
        var store = new RecordingKnownGoodStore();
        var reader = new RecordingVcpReader();
        var writer = new RecordingVcpWriter(VcpWriteAttempt.Success());

        using var controller = new DdcCiController(store, reader, NoDelay, writer)
        {
            MaxCompatibilityMode = true,
        };

        var result = await controller.SetPowerStateAsync(CreateMonitor(), 0x04);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual(1, writer.CallCount);
        Assert.AreEqual(0, reader.CallCount);
    }

    [TestMethod]
    public async Task SetBrightness_MaxCompat_NewerWriteSupersedesInFlightVerification()
    {
        var store = new RecordingKnownGoodStore(Cached(0x10, current: 80, maximum: 100));
        var firstDelayEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayCalls = 0;

        var reader = new RecordingVcpReader(VcpReadAttempt.Success(40, 100));
        var writer = new RecordingVcpWriter(
            VcpWriteAttempt.Success(),
            VcpWriteAttempt.Success());

        using var controller = new DdcCiController(
            store,
            reader,
            async (_, ct) =>
            {
                if (Interlocked.Increment(ref delayCalls) == 1)
                {
                    firstDelayEntered.TrySetResult(true);
                    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                }
            },
            writer)
        {
            MaxCompatibilityMode = true,
        };

        var monitor = CreateMonitor();
        var firstTask = controller.SetBrightnessAsync(monitor, 60);
        await firstDelayEntered.Task;

        var secondResult = await controller.SetBrightnessAsync(monitor, 40);
        var firstResult = await firstTask;

        Assert.IsTrue(firstResult.IsSuccess);
        Assert.IsTrue(secondResult.IsSuccess);
        Assert.AreEqual(2, writer.CallCount);
        Assert.AreEqual((byte)0x10, writer.Writes[0].Code);
        Assert.AreEqual(60u, writer.Writes[0].Value);
        Assert.AreEqual((byte)0x10, writer.Writes[1].Code);
        Assert.AreEqual(40u, writer.Writes[1].Value);
        Assert.AreEqual(1, reader.CallCount);
    }

    private static Task NoDelay(TimeSpan delay, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    private static Monitor CreateMonitor() => new()
    {
        Id = MonitorId,
        Handle = ValidHandle,
        Capabilities = MonitorCapabilities.DdcCi | MonitorCapabilities.Brightness,
        BrightnessVcpMax = 100,
    };
}
