// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CmdPal.UI.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.CmdPal.UI.UnitTests;

[TestClass]
public sealed class GlobalErrorHandlerTests
{
    private static readonly string[] ExpectedPreEnqueueEvents = ["log", "persist", "enqueue"];
    private static readonly string[] ExpectedPostEnqueueEvents = ["log", "persist", "enqueue", "messagebox", "exit"];
    private static readonly int[] ExpectedExitCodes = [1];

    [TestMethod]
    public void Constructor_ThrowsOnNullDependencies()
    {
        static void LogError(string message, Exception exception)
        {
        }

        static void PersistReport(Exception exception)
        {
        }

        static string? GetLocalized(string key) => key;
        static bool TryEnqueue(Action action) => true;
        static void ShowMessageBox(string message, string caption)
        {
        }

        static void ExitProcess(int exitCode)
        {
        }

        Assert.ThrowsExactly<ArgumentNullException>(() =>
            new MainThreadExceptionCoordinator(null!, PersistReport, GetLocalized, TryEnqueue, ShowMessageBox, ExitProcess));
        Assert.ThrowsExactly<ArgumentNullException>(() =>
            new MainThreadExceptionCoordinator(LogError, null!, GetLocalized, TryEnqueue, ShowMessageBox, ExitProcess));
        Assert.ThrowsExactly<ArgumentNullException>(() =>
            new MainThreadExceptionCoordinator(LogError, PersistReport, null!, TryEnqueue, ShowMessageBox, ExitProcess));
        Assert.ThrowsExactly<ArgumentNullException>(() =>
            new MainThreadExceptionCoordinator(LogError, PersistReport, GetLocalized, TryEnqueue, null!, ExitProcess));
        Assert.ThrowsExactly<ArgumentNullException>(() =>
            new MainThreadExceptionCoordinator(LogError, PersistReport, GetLocalized, TryEnqueue, ShowMessageBox, null!));
    }

    [TestMethod]
    public void Handle_ThrowsOnNullException()
    {
        var coordinator = new MainThreadExceptionCoordinator(
            (_, _) => { },
            _ => { },
            key => key,
            _ => true,
            (_, _) => { },
            _ => { });

        Assert.ThrowsExactly<ArgumentNullException>(() => coordinator.Handle(null!));
    }

    [TestMethod]
    public void Handle_WhenTryEnqueueSucceeds_DefersMessageBoxAndExitOutsideCallback()
    {
        var events = new List<string>();
        var logged = new List<Exception>();
        var persisted = new List<Exception>();
        Action? enqueuedAction = null;
        string? shownMessage = null;
        string? shownCaption = null;
        int? exitCode = null;

        var coordinator = new MainThreadExceptionCoordinator(
            (_, ex) =>
            {
                events.Add("log");
                logged.Add(ex);
            },
            ex =>
            {
                events.Add("persist");
                persisted.Add(ex);
            },
            key => key switch
            {
                MainThreadExceptionCoordinator.CrashMessageResourceKey => "Localized crash message",
                MainThreadExceptionCoordinator.CrashCaptionResourceKey => "Localized crash caption",
                _ => null,
            },
            action =>
            {
                events.Add("enqueue");
                enqueuedAction = action;
                return true;
            },
            (message, caption) =>
            {
                events.Add("messagebox");
                shownMessage = message;
                shownCaption = caption;
            },
            code =>
            {
                events.Add("exit");
                exitCode = code;
            });

        var exception = new InvalidOperationException("Layout boom");

        var handled = coordinator.Handle(exception);

        Assert.IsTrue(handled);
        CollectionAssert.AreEqual(new[] { exception }, logged);
        CollectionAssert.AreEqual(new[] { exception }, persisted);
        CollectionAssert.AreEqual(ExpectedPreEnqueueEvents, events);
        Assert.IsNull(shownMessage);
        Assert.IsNull(shownCaption);
        Assert.IsNull(exitCode);
        Assert.IsNotNull(enqueuedAction);

        enqueuedAction();

        Assert.AreEqual("Localized crash message", shownMessage);
        Assert.AreEqual("Localized crash caption", shownCaption);
        Assert.AreEqual(1, exitCode);
        CollectionAssert.AreEqual(ExpectedPostEnqueueEvents, events);
    }

    [TestMethod]
    public void Handle_WhenDeferredMessageBoxThrows_StillCallsExitProcess()
    {
        Action? enqueuedAction = null;
        var exitCodes = new List<int>();

        var coordinator = new MainThreadExceptionCoordinator(
            (_, _) => { },
            _ => { },
            key => key,
            action =>
            {
                enqueuedAction = action;
                return true;
            },
            (_, _) => throw new InvalidOperationException("MessageBox failed"),
            exitCodes.Add);

        Assert.IsTrue(coordinator.Handle(new InvalidOperationException("boom")));
        Assert.IsNotNull(enqueuedAction);

        Assert.ThrowsExactly<InvalidOperationException>(() => enqueuedAction());
        CollectionAssert.AreEqual(ExpectedExitCodes, exitCodes);
    }

    [TestMethod]
    public async Task Handle_DeduplicatesCrashStormWhileLoggingAllExceptions()
    {
        var logged = new List<Exception>();
        var persistCount = 0;
        var localizedCount = 0;
        var enqueueCount = 0;
        var messageBoxCount = 0;
        var exitCount = 0;
        var lockObj = new object();

        var coordinator = new MainThreadExceptionCoordinator(
            (_, ex) =>
            {
                lock (lockObj)
                {
                    logged.Add(ex);
                }
            },
            _ => Interlocked.Increment(ref persistCount),
            key =>
            {
                Interlocked.Increment(ref localizedCount);
                return key;
            },
            _ =>
            {
                Interlocked.Increment(ref enqueueCount);
                return true;
            },
            (_, _) => Interlocked.Increment(ref messageBoxCount),
            _ => Interlocked.Increment(ref exitCount));

        var ex1 = new InvalidOperationException("First crash");
        var ex2 = new InvalidOperationException("Second crash");
        var ex3 = new InvalidOperationException("Third crash");

        Assert.IsTrue(coordinator.Handle(ex1));
        Assert.IsTrue(coordinator.Handle(ex2));
        Assert.IsTrue(await Task.Run(() => coordinator.Handle(ex3)));

        Assert.AreEqual(3, logged.Count);
        CollectionAssert.AreEquivalent(new[] { ex1, ex2, ex3 }, logged);
        Assert.AreEqual(1, persistCount);
        Assert.AreEqual(2, localizedCount);
        Assert.AreEqual(1, enqueueCount);
        Assert.AreEqual(0, messageBoxCount);
        Assert.AreEqual(0, exitCount);
    }

    [TestMethod]
    [DataRow("null")]
    [DataRow("false")]
    [DataRow("throws")]
    public void Handle_WhenDispatcherUnavailableOrEnqueueFails_ReturnsFalseAfterPersistingReport(string mode)
    {
        var logged = new List<Exception>();
        var persisted = new List<Exception>();
        var messageBoxCalled = false;
        var exitCalled = false;

        Func<Action, bool>? tryEnqueue = mode switch
        {
            "null" => null,
            "false" => _ => false,
            "throws" => _ => throw new InvalidOperationException("Queue closed"),
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };

        var coordinator = new MainThreadExceptionCoordinator(
            (_, ex) => logged.Add(ex),
            persisted.Add,
            key => key,
            tryEnqueue,
            (_, _) => messageBoxCalled = true,
            _ => exitCalled = true);

        var primaryEx = new InvalidOperationException("Primary crash");

        var handled = coordinator.Handle(primaryEx);

        Assert.IsFalse(handled);
        CollectionAssert.AreEqual(new[] { primaryEx }, persisted);
        Assert.IsFalse(messageBoxCalled);
        Assert.IsFalse(exitCalled);
        Assert.AreEqual(mode == "throws" ? 2 : 1, logged.Count);
        Assert.AreSame(primaryEx, logged[0]);
    }

    [TestMethod]
    [DataRow(null, "Valid caption")]
    [DataRow("", "Valid caption")]
    [DataRow("   ", "Valid caption")]
    [DataRow("!!GlobalErrorHandler_CrashMessageBox_Message!!", "Valid caption")]
    [DataRow("Valid message", null)]
    [DataRow("Valid message", "")]
    [DataRow("Valid message", "\t\r\n")]
    [DataRow("Valid message", "!!GlobalErrorHandler_CrashMessageBox_Caption!!")]
    public void Handle_FallsBackToDefaultStringsWhenLocalizationIsMissingOrInvalid(string? messageValue, string? captionValue)
    {
        Action? enqueuedAction = null;
        string? shownMessage = null;
        string? shownCaption = null;

        var coordinator = new MainThreadExceptionCoordinator(
            (_, _) => { },
            _ => { },
            key => key switch
            {
                MainThreadExceptionCoordinator.CrashMessageResourceKey => messageValue,
                MainThreadExceptionCoordinator.CrashCaptionResourceKey => captionValue,
                _ => null,
            },
            action =>
            {
                enqueuedAction = action;
                return true;
            },
            (message, caption) =>
            {
                shownMessage = message;
                shownCaption = caption;
            },
            _ => { });

        Assert.IsTrue(coordinator.Handle(new InvalidOperationException("boom")));
        Assert.IsNotNull(enqueuedAction);

        enqueuedAction();

        Assert.AreEqual(MainThreadExceptionCoordinator.DefaultCrashMessage, shownMessage);
        Assert.AreEqual(MainThreadExceptionCoordinator.DefaultCrashCaption, shownCaption);
    }

    [TestMethod]
    public void Handle_FallsBackToDefaultStringsWhenLocalizationThrows()
    {
        Action? enqueuedAction = null;
        string? shownMessage = null;
        string? shownCaption = null;

        var coordinator = new MainThreadExceptionCoordinator(
            (_, _) => { },
            _ => { },
            _ => throw new InvalidOperationException("Resource loader unavailable"),
            action =>
            {
                enqueuedAction = action;
                return true;
            },
            (message, caption) =>
            {
                shownMessage = message;
                shownCaption = caption;
            },
            _ => { });

        Assert.IsTrue(coordinator.Handle(new InvalidOperationException("boom")));
        Assert.IsNotNull(enqueuedAction);

        enqueuedAction();

        Assert.AreEqual(MainThreadExceptionCoordinator.DefaultCrashMessage, shownMessage);
        Assert.AreEqual(MainThreadExceptionCoordinator.DefaultCrashCaption, shownCaption);
    }

    [TestMethod]
    public void Handle_WhenPersistReportThrows_LogsReportFailureAndStillEnqueuesDeferredExit()
    {
        var logged = new List<Exception>();
        Action? enqueuedAction = null;
        string? shownMessage = null;
        string? shownCaption = null;
        int? exitCode = null;
        var primaryEx = new InvalidOperationException("Primary crash");
        var reportEx = new IOException("Disk full");

        var coordinator = new MainThreadExceptionCoordinator(
            (_, ex) => logged.Add(ex),
            _ => throw reportEx,
            key => key switch
            {
                MainThreadExceptionCoordinator.CrashMessageResourceKey => "Msg",
                MainThreadExceptionCoordinator.CrashCaptionResourceKey => "Cap",
                _ => null,
            },
            action =>
            {
                enqueuedAction = action;
                return true;
            },
            (message, caption) =>
            {
                shownMessage = message;
                shownCaption = caption;
            },
            code => exitCode = code);

        var handled = coordinator.Handle(primaryEx);

        Assert.IsTrue(handled);
        CollectionAssert.AreEqual(new Exception[] { primaryEx, reportEx }, logged);
        Assert.IsNotNull(enqueuedAction);

        enqueuedAction();

        Assert.AreEqual("Msg", shownMessage);
        Assert.AreEqual("Cap", shownCaption);
        Assert.AreEqual(1, exitCode);
    }

    [TestMethod]
    public void Handle_ConcurrentCrashStorm_PersistsAndEnqueuesExactlyOnce()
    {
        const int threadCount = 8;
        using var barrier = new Barrier(threadCount);
        var logged = new List<Exception>();
        var persistCount = 0;
        var enqueueCount = 0;
        var lockObj = new object();

        var coordinator = new MainThreadExceptionCoordinator(
            (_, ex) =>
            {
                lock (lockObj)
                {
                    logged.Add(ex);
                }
            },
            _ => Interlocked.Increment(ref persistCount),
            key => key,
            _ =>
            {
                Interlocked.Increment(ref enqueueCount);
                return true;
            },
            (_, _) => { },
            _ => { });

        var exceptions = new Exception[threadCount];
        var results = new bool[threadCount];
        var tasks = new Task[threadCount];
        for (var i = 0; i < threadCount; i++)
        {
            var index = i;
            exceptions[index] = new InvalidOperationException($"Concurrent crash {index}");
            tasks[index] = Task.Run(() =>
            {
                barrier.SignalAndWait();
                results[index] = coordinator.Handle(exceptions[index]);
            });
        }

        Task.WaitAll(tasks);

        foreach (var handled in results)
        {
            Assert.IsTrue(handled);
        }

        Assert.AreEqual(1, persistCount);
        Assert.AreEqual(1, enqueueCount);
        CollectionAssert.AreEquivalent(exceptions, logged);
    }
}
