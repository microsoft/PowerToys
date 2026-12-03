// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Text;
using System.Threading;
using Microsoft.PowerToys.TextExpander.Editor.Helpers;
using Microsoft.PowerToys.TextExpander.Storage;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.PowerToys.TextExpander.Editor.UnitTests;

[TestClass]
public sealed class StorageEnvironmentTests
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);
    private static readonly string[] SnippetFileNames = { TextExpanderSnippetFileNames.Current };

    [TestMethod]
    public void PollingCallsBackOnlyWhenAWatchedFileArrivesOrChanges()
    {
        // The folder doesn't exist yet, so slow recovery waits for it and attaches the watcher once it appears.
        using var root = new TempFolder();
        string folder = Path.Combine(root.Path, "snippets");
        string file = Path.Combine(folder, TextExpanderSnippetFileNames.Current);
        int calls = 0;
        using IDisposable watch = new TextExpanderStorageEnvironment(PollInterval).WatchForFiles(folder, SnippetFileNames, () => Interlocked.Increment(ref calls));

        Thread.Sleep(PollInterval * 10);
        Assert.AreEqual(0, Volatile.Read(ref calls), "Nothing changed, so there is nothing to read.");

        Directory.CreateDirectory(folder);
        File.WriteAllText(file + ".tmp", SnippetJson.Of("!a=A"));
        File.Move(file + ".tmp", file);
        Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref calls) > 0, WaitLimit), "A file arriving is seen.");

        Thread.Sleep(PollInterval * 10);
        Assert.AreEqual(1, Volatile.Read(ref calls), "An unchanged file isn't reported again.");

        File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(file).AddMinutes(-1));
        Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref calls) > 1, WaitLimit), "A changed write time is seen.");
    }

    [TestMethod]
    public void ExistingLocalDirectoryWatchesFileChangesWithoutIdleCallbacks()
    {
        using var root = new TempFolder();
        string file = Path.Combine(root.Path, TextExpanderSnippetFileNames.Current);
        File.WriteAllText(file, SnippetJson.Of("!a=A"));
        int calls = 0;
        using IDisposable watch = new TextExpanderStorageEnvironment(PollInterval).WatchForFiles(root.Path, SnippetFileNames, () => Interlocked.Increment(ref calls));

        Thread.Sleep(PollInterval * 10);
        Assert.AreEqual(0, Volatile.Read(ref calls), "A healthy local watcher must remain idle when nothing changes.");

        File.WriteAllText(file, SnippetJson.Of("!a=A", "!b=B"));
        Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref calls) > 0, WaitLimit), "A modification on disk raises a debounced callback.");

        Thread.Sleep(PollInterval * 5);
        int settled = Volatile.Read(ref calls);
        Thread.Sleep(PollInterval * 10);
        Assert.AreEqual(settled, Volatile.Read(ref calls), "No extra callbacks occur once the file stops changing.");
    }

    [TestMethod]
    public void RequestRetrySchedulesCallbacksUntilTransientReadPendingClears()
    {
        using var root = new TempFolder();
        string file = Path.Combine(root.Path, TextExpanderSnippetFileNames.Current);
        File.WriteAllText(file, SnippetJson.Of("!a=A"));
        bool pending = false;
        int calls = 0;
        using IDisposable watch = new TextExpanderStorageEnvironment(PollInterval).WatchForFiles(
            root.Path,
            SnippetFileNames,
            () =>
            {
                Volatile.Write(ref pending, false);
                Interlocked.Increment(ref calls);
            },
            needsRetry: () => Volatile.Read(ref pending));

        Assert.IsInstanceOfType<IFileWatchRetryHandle>(watch);
        var retryHandle = (IFileWatchRetryHandle)watch;

        Thread.Sleep(PollInterval * 5);
        Assert.AreEqual(0, Volatile.Read(ref calls));

        Volatile.Write(ref pending, true);
        retryHandle.RequestRetry();
        Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref calls) > 0, WaitLimit), "RequestRetry must trigger a retry callback even when the file stamp did not change.");

        Thread.Sleep(PollInterval * 5);
        int afterRetry = Volatile.Read(ref calls);
        Thread.Sleep(PollInterval * 10);
        Assert.AreEqual(afterRetry, Volatile.Read(ref calls), "Once needsRetry clears, the local retry timer must disarm.");
    }

    [TestMethod]
    public void StorageEnvironmentReadsSharedFilesLengthAndDirectories()
    {
        using var root = new TempFolder();
        var environment = new TextExpanderStorageEnvironment();
        string folder = Path.Combine(root.Path, "sub");
        string file = Path.Combine(folder, TextExpanderSnippetFileNames.Current);

        Assert.IsFalse(environment.DirectoryExists(folder));
        Assert.IsFalse(environment.FileExists(file));

        environment.CreateDirectory(folder);
        byte[] expected = Encoding.UTF8.GetBytes(SnippetJson.Of("!shared=Value"));
        environment.WriteNewFile(file, expected);

        Assert.IsTrue(environment.DirectoryExists(folder));
        Assert.IsTrue(environment.FileExists(file));
        Assert.AreEqual(expected.Length, environment.GetFileLength(file));

        using var concurrentWriter = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        CollectionAssert.AreEqual(expected, environment.ReadAllBytes(file), "ReadAllBytes must tolerate concurrent writers through shared file access.");
    }
}
