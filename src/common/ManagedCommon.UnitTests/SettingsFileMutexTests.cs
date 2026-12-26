// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ManagedCommon.UnitTests;

[TestClass]
public sealed class SettingsFileMutexTests
{
    [TestMethod]
    public void GetMutexNameForPathNormalizesCasingAndRelativeSegments()
    {
        var pathA = Path.Combine(Path.GetTempPath(), "Image Resizer", "settings.json");
        var pathB = Path.Combine(Path.GetTempPath(), "image resizer", "nested", "..", "SETTINGS.JSON");

        var mutexA = SettingsFileMutex.GetMutexNameForPath(pathA);
        var mutexB = SettingsFileMutex.GetMutexNameForPath(pathB);

        Assert.AreEqual(mutexA, mutexB);
        StringAssert.StartsWith(mutexA, @"Local\PowerToys_SettingsFileMutex_");
    }

    [TestMethod]
    public async Task ExecuteLockedSerializesConcurrentCallersForSamePath()
    {
        var testPath = Path.Combine(Path.GetTempPath(), $"pt-mutex-test-{Guid.NewGuid():N}", "settings.json");
        using var firstEntered = new ManualResetEventSlim(false);
        using var releaseFirst = new ManualResetEventSlim(false);
        int secondEntered = 0;

        var first = Task.Run(() =>
        {
            SettingsFileMutex.ExecuteLocked(testPath, () =>
            {
                firstEntered.Set();
                Assert.IsTrue(releaseFirst.Wait(TimeSpan.FromSeconds(5)));
            });
        });

        Assert.IsTrue(firstEntered.Wait(TimeSpan.FromSeconds(5)));

        var second = Task.Run(() =>
        {
            SettingsFileMutex.ExecuteLocked(testPath, () =>
            {
                Interlocked.Exchange(ref secondEntered, 1);
            });
        });

        await Task.Delay(100);
        Assert.AreEqual(0, Volatile.Read(ref secondEntered), "Second caller should block until the first releases the mutex.");

        releaseFirst.Set();
        await Task.WhenAll(first, second);
        Assert.AreEqual(1, Volatile.Read(ref secondEntered));
    }

    [TestMethod]
    public void ExecuteLockedAllowsSameThreadReentrancy()
    {
        var testPath = Path.Combine(Path.GetTempPath(), $"pt-mutex-reentrant-{Guid.NewGuid():N}", "settings.json");
        int result = 0;

        SettingsFileMutex.ExecuteLocked(testPath, () =>
        {
            result = SettingsFileMutex.ExecuteLocked(testPath, () => 42);
        });

        Assert.AreEqual(42, result);
    }

    [TestMethod]
    public async Task ExecuteLockedThrowsAndTryExecuteLockedReturnsFalseWithoutRunningActionOnTimeout()
    {
        var testPath = Path.Combine(Path.GetTempPath(), $"pt-mutex-timeout-{Guid.NewGuid():N}", "settings.json");
        using var lockAcquired = new ManualResetEventSlim(false);
        using var releaseLock = new ManualResetEventSlim(false);

        var holder = Task.Run(() =>
        {
            SettingsFileMutex.ExecuteLocked(testPath, () =>
            {
                lockAcquired.Set();
                Assert.IsTrue(releaseLock.Wait(TimeSpan.FromSeconds(5)));
            });
        });

        Assert.IsTrue(lockAcquired.Wait(TimeSpan.FromSeconds(5)));
        try
        {
            bool executedOnThrow = false;
            Assert.ThrowsExactly<TimeoutException>(() =>
                SettingsFileMutex.ExecuteLocked(
                    testPath,
                    () => executedOnThrow = true,
                    TimeSpan.FromMilliseconds(50)));
            Assert.IsFalse(executedOnThrow, "ExecuteLocked must not invoke the delegate when the mutex wait times out.");

            bool executedOnTry = false;
            bool acquired = SettingsFileMutex.TryExecuteLocked(
                testPath,
                () => executedOnTry = true,
                TimeSpan.FromMilliseconds(50));
            Assert.IsFalse(acquired);
            Assert.IsFalse(executedOnTry, "TryExecuteLocked must not invoke the delegate when the mutex wait times out.");
        }
        finally
        {
            releaseLock.Set();
            await holder;
        }
    }
}
