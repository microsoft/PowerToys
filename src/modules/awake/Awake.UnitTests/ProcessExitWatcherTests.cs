// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics;
using System.Threading;
using Awake.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

[TestClass]
public class ProcessExitWatcherTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [TestMethod]
    public void TryCreate_WhenIdentityMatchesTheRunningProcess_ReturnsWatcher()
    {
        using Process current = Process.GetCurrentProcess();

        using ProcessExitWatcher watcher = ProcessExitWatcher.TryCreate(current.Id, current.ProcessName, current.StartTime);

        Assert.IsNotNull(watcher);
    }

    [TestMethod]
    public void TryCreate_WhenPidNowBelongsToAnotherProcess_ReturnsNull()
    {
        using Process current = Process.GetCurrentProcess();

        Assert.IsNull(ProcessExitWatcher.TryCreate(current.Id, "SomeOtherApp", current.StartTime));
        Assert.IsNull(ProcessExitWatcher.TryCreate(current.Id, current.ProcessName, current.StartTime.AddSeconds(-5)));
    }

    [TestMethod]
    public void TryCreate_WhenProcessAlreadyExited_ReturnsNull()
    {
        // Keeping the Process object open keeps the exited process (and its PID) from being reused.
        using Process child = StartChild(holdSeconds: 0);
        child.WaitForExit();

        Assert.IsNull(ProcessExitWatcher.TryCreate(child.Id, "cmd", null));
    }

    [TestMethod]
    public void Start_WhenProcessExits_InvokesCallbackOnce()
    {
        using Process child = StartChild(holdSeconds: 1);
        using ProcessExitWatcher watcher = ProcessExitWatcher.TryCreate(child.Id, child.ProcessName, child.StartTime);
        Assert.IsNotNull(watcher);

        int calls = 0;
        using var exited = new ManualResetEventSlim();
        watcher.Start(() =>
        {
            Interlocked.Increment(ref calls);
            exited.Set();
        });

        Assert.IsTrue(exited.Wait(Timeout), "The exit callback did not run.");
        Thread.Sleep(200);
        Assert.AreEqual(1, Volatile.Read(ref calls));
    }

    [TestMethod]
    public void Dispose_WhileCallbackWaitsForALockTheDisposerHolds_DoesNotDeadlock()
    {
        using Process child = StartChild(holdSeconds: 1);
        ProcessExitWatcher watcher = ProcessExitWatcher.TryCreate(child.Id, child.ProcessName, child.StartTime);
        Assert.IsNotNull(watcher);

        // Mirrors Awake's state lock: the exit callback waits for it while another thread holds it
        // and ends the binding.
        var stateLock = new Lock();
        using var callbackStarted = new ManualResetEventSlim();
        lock (stateLock)
        {
            watcher.Start(() =>
            {
                callbackStarted.Set();
                lock (stateLock)
                {
                }
            });

            Assert.IsTrue(callbackStarted.Wait(Timeout), "The exit callback did not run.");

            var dispose = new Thread(watcher.Dispose);
            dispose.Start();
            Assert.IsTrue(dispose.Join(Timeout), "Dispose blocked on the running exit callback.");
        }
    }

    private static Process StartChild(int holdSeconds)
    {
        var startInfo = new ProcessStartInfo("cmd.exe", $"/c ping -n {holdSeconds + 1} 127.0.0.1 >nul")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        };

        return Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start the test process.");
    }
}
