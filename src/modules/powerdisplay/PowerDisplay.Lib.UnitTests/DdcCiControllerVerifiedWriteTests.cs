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
/// Covers per-handle serialization, latest-value coalescing, handle teardown, and readback
/// verification/retry behavior in <see cref="DdcCiController"/>.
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
        Assert.IsFalse(result.IsSuperseded);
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
    public async Task SetBrightness_MaxCompat_RefutedByLiveReadbackAfterAllRetries_FailsAndUpdatesCacheWithObserved()
    {
        // If all retry rounds exhaust and live readback returned a disagreeing value (e.g. monitor
        // stayed at 80 or clamped to 75), do not report Success and do not corrupt the known-good
        // cache with the unapplied target (60).
        var store = new RecordingKnownGoodStore(Cached(0x10, current: 80, maximum: 100));
        var reader = new RecordingVcpReader(
            VcpReadAttempt.Success(80, 100),
            VcpReadAttempt.Success(80, 100),
            VcpReadAttempt.Success(75, 100));
        var writer = new RecordingVcpWriter(
            VcpWriteAttempt.Success(),
            VcpWriteAttempt.Success(),
            VcpWriteAttempt.Success());

        using var controller = new DdcCiController(store, reader, NoDelay, writer)
        {
            MaxCompatibilityMode = true,
        };

        var result = await controller.SetBrightnessAsync(CreateMonitor(), 60);

        Assert.IsFalse(result.IsSuccess);
        Assert.IsFalse(result.IsSuperseded);
        Assert.AreEqual(3, writer.CallCount);
        Assert.AreEqual(75, store.GetKnownGoodFeatures(MonitorId)[0x10].Current);
    }

    [TestMethod]
    public async Task SetBrightness_MaxCompat_IndeterminateReadbackAfterAllRetries_FallsBackToSuccess()
    {
        // When readback cannot obtain any value across all retries (only transient bus errors),
        // fall back optimistically to Success since SetVCPFeature itself succeeded.
        var store = new RecordingKnownGoodStore(Cached(0x10, current: 80, maximum: 100));
        var transientErr = VcpReadAttempt.Failure(DdcErrorClassifier.ErrorGraphicsI2CErrorReceivingData);
        var reader = new RecordingVcpReader(
            transientErr,
            transientErr,
            transientErr,
            transientErr,
            transientErr,
            transientErr,
            transientErr,
            transientErr,
            transientErr,
            transientErr,
            transientErr,
            transientErr);
        var writer = new RecordingVcpWriter(
            VcpWriteAttempt.Success(),
            VcpWriteAttempt.Success(),
            VcpWriteAttempt.Success());

        using var controller = new DdcCiController(store, reader, NoDelay, writer)
        {
            MaxCompatibilityMode = true,
        };

        var result = await controller.SetBrightnessAsync(CreateMonitor(), 60);

        Assert.IsTrue(result.IsSuccess);
        Assert.AreEqual(3, writer.CallCount);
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
        Assert.IsFalse(result.IsSuperseded);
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

        Assert.IsFalse(firstResult.IsSuccess);
        Assert.IsTrue(firstResult.IsSuperseded);
        Assert.IsTrue(secondResult.IsSuccess);
        Assert.IsFalse(secondResult.IsSuperseded);
        Assert.AreEqual(2, writer.CallCount);
        Assert.AreEqual((byte)0x10, writer.Writes[0].Code);
        Assert.AreEqual(60u, writer.Writes[0].Value);
        Assert.AreEqual((byte)0x10, writer.Writes[1].Code);
        Assert.AreEqual(40u, writer.Writes[1].Value);
        Assert.AreEqual(1, reader.CallCount);
        Assert.AreEqual(40, store.GetKnownGoodFeatures(MonitorId)[0x10].Current);
    }

    [TestMethod]
    public async Task SetBrightness_ParallelProfileWritesOnSameHandle_SerializeNativeAccess()
    {
        // Mirrors ApplyProfileAsync / RestoreMonitorSettingsAsync invoking brightness, contrast,
        // and volume writes via Task.WhenAll on the same physical monitor handle.
        var store = new RecordingKnownGoodStore();
        var bus = new SerializedBusProbe();

        using var controller = new DdcCiController(store, bus, NoDelay, bus)
        {
            MaxCompatibilityMode = true,
        };

        var monitor = CreateMonitor();
        var results = await Task.WhenAll(
            controller.SetBrightnessAsync(monitor, 55),
            controller.SetContrastAsync(monitor, 65),
            controller.SetVolumeAsync(monitor, 35));

        foreach (var result in results)
        {
            Assert.IsTrue(result.IsSuccess);
        }

        Assert.AreEqual(1, bus.MaxConcurrentCalls, "Native DDC/CI calls must never overlap on the same handle.");
        Assert.AreEqual(3, bus.WriteCount);
        Assert.AreEqual(3, bus.ReadCount);
    }

    [TestMethod]
    public async Task Dispose_CancelsInFlightWriteWithFailureAndBlocksSubsequentWrites()
    {
        var store = new RecordingKnownGoodStore(Cached(0x10, current: 80, maximum: 100));
        var delayEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = new RecordingVcpReader();
        var writer = new RecordingVcpWriter(VcpWriteAttempt.Success());

        var controller = new DdcCiController(
            store,
            reader,
            async (_, ct) =>
            {
                delayEntered.TrySetResult(true);
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            },
            writer)
        {
            MaxCompatibilityMode = true,
        };

        var monitor = CreateMonitor();
        var inFlightTask = controller.SetBrightnessAsync(monitor, 50);
        await delayEntered.Task;

        controller.Dispose();

        var inFlightResult = await inFlightTask;
        Assert.IsFalse(inFlightResult.IsSuccess);
        Assert.IsFalse(inFlightResult.IsSuperseded);
        Assert.AreEqual(80, store.GetKnownGoodFeatures(MonitorId)[0x10].Current);

        var afterDispose = await controller.SetBrightnessAsync(monitor, 30);
        Assert.IsFalse(afterDispose.IsSuccess);
        Assert.IsFalse(afterDispose.IsSuperseded);
        Assert.AreEqual(1, writer.CallCount);
    }

    [TestMethod]
    public async Task CancelAndDrainHandles_WaitsForInFlightNativeCallAndFailsWrite()
    {
        var store = new RecordingKnownGoodStore(Cached(0x10, current: 80, maximum: 100));
        var nativeEntered = new ManualResetEventSlim(false);
        var releaseNative = new ManualResetEventSlim(false);
        var nativeFinished = 0;

        var writer = new BlockingWriter(() =>
        {
            nativeEntered.Set();
            releaseNative.Wait(TimeSpan.FromSeconds(5));
            Interlocked.Exchange(ref nativeFinished, 1);
            return VcpWriteAttempt.Success();
        });

        using var controller = new DdcCiController(store, new RecordingVcpReader(), NoDelay, writer)
        {
            MaxCompatibilityMode = true,
        };

        var writeTask = controller.SetBrightnessAsync(CreateMonitor(), 50);
        Assert.IsTrue(nativeEntered.Wait(TimeSpan.FromSeconds(5)));

        var drainTask = Task.Run(() => controller.CancelAndDrainHandles(new[] { ValidHandle }));

        // Drain must not complete while the native SetVCPFeature call is still executing.
        Assert.IsFalse(drainTask.Wait(TimeSpan.FromMilliseconds(50)));
        Assert.AreEqual(0, Volatile.Read(ref nativeFinished));

        releaseNative.Set();
        await drainTask;

        Assert.AreEqual(1, Volatile.Read(ref nativeFinished));
        var result = await writeTask;
        Assert.IsFalse(result.IsSuccess);
        Assert.IsFalse(result.IsSuperseded);
        Assert.AreEqual(80, store.GetKnownGoodFeatures(MonitorId)[0x10].Current);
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
        Capabilities = MonitorCapabilities.DdcCi | MonitorCapabilities.Brightness | MonitorCapabilities.Contrast | MonitorCapabilities.Volume,
        BrightnessVcpMax = 100,
        ContrastVcpMax = 100,
        VolumeVcpMax = 100,
    };

    private sealed class SerializedBusProbe : IVcpFeatureWriter, IVcpFeatureReader
    {
        private readonly Dictionary<byte, uint> _values = new();
        private int _activeCalls;
        private int _maxConcurrentCalls;
        private int _writeCount;
        private int _readCount;

        public int MaxConcurrentCalls => Volatile.Read(ref _maxConcurrentCalls);

        public int WriteCount => Volatile.Read(ref _writeCount);

        public int ReadCount => Volatile.Read(ref _readCount);

        public VcpWriteAttempt Write(IntPtr handle, byte code, uint value)
        {
            Enter();
            try
            {
                Thread.Sleep(15);
                _values[code] = value;
                Interlocked.Increment(ref _writeCount);
                return VcpWriteAttempt.Success();
            }
            finally
            {
                Exit();
            }
        }

        public VcpReadAttempt Read(IntPtr handle, byte code)
        {
            Enter();
            try
            {
                Thread.Sleep(15);
                Interlocked.Increment(ref _readCount);
                return VcpReadAttempt.Success(_values.GetValueOrDefault(code), 100);
            }
            finally
            {
                Exit();
            }
        }

        private void Enter()
        {
            var current = Interlocked.Increment(ref _activeCalls);
            int observedMax;
            while (current > (observedMax = Volatile.Read(ref _maxConcurrentCalls)))
            {
                Interlocked.CompareExchange(ref _maxConcurrentCalls, current, observedMax);
            }
        }

        private void Exit() => Interlocked.Decrement(ref _activeCalls);
    }

    private sealed class BlockingWriter(Func<VcpWriteAttempt> callback) : IVcpFeatureWriter
    {
        public VcpWriteAttempt Write(IntPtr handle, byte code, uint value) => callback();
    }
}
