// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace WordCount.Core.UnitTests
{
    [TestClass]
    public sealed class SelectionCounterTests
    {
        [TestMethod]
        public async Task CountAsync_CopiesSelectionAndRestoresClipboard()
        {
            var platform = new FakePlatform { OnCopy = p => p.Copy("one two three") };
            Assert.AreEqual(3, await new SelectionCounter(platform).CountAsync(CancellationToken.None));
            Assert.AreEqual("original", platform.Text);
            Assert.AreEqual(1, platform.Restores);
            Assert.IsTrue(platform.SnapshotDisposed);
        }

        [TestMethod]
        public async Task CountAsync_WaitsForDelayedCopy()
        {
            var platform = new FakePlatform
            {
                OnDelay = p =>
                {
                    if (p.Delays == 3)
                    {
                        p.Copy("later text");
                    }
                },
            };
            Assert.AreEqual(2, await new SelectionCounter(platform).CountAsync(CancellationToken.None));
            Assert.AreEqual("original", platform.Text);
        }

        [TestMethod]
        public async Task CountAsync_NoCopy_DoesNotCountStaleClipboard()
        {
            var platform = new FakePlatform();
            await AssertFailure(platform, SelectionFailure.CopyTimedOut);
            Assert.AreEqual(0, platform.Restores);
            Assert.AreEqual("original", platform.Text);
            Assert.IsTrue(platform.SnapshotDisposed);
        }

        [TestMethod]
        public async Task CountAsync_NonTextCopy_RestoresOriginal()
        {
            var platform = new FakePlatform { OnCopy = p => p.Copy(null) };
            await AssertFailure(platform, SelectionFailure.NoText);
            Assert.AreEqual("original", platform.Text);
        }

        [TestMethod]
        public async Task CountAsync_ConcurrentCopy_DoesNotOverwriteNewData()
        {
            var platform = new FakePlatform
            {
                OnCopy = p => p.Copy("selection"),
                OnRead = p => p.Copy("new user clipboard"),
            };
            await AssertFailure(platform, SelectionFailure.ClipboardChanged);
            Assert.AreEqual("new user clipboard", platform.Text);
            Assert.AreEqual(0, platform.Restores);
        }

        [TestMethod]
        public async Task CountAsync_OtherAppCopiesWhileWaiting_DoesNotOverwriteItsData()
        {
            var platform = new FakePlatform
            {
                OnDelay = p =>
                {
                    p.Copy("another application's copy");
                    p.ClipboardBelongsToSelection = false;
                },
            };
            await AssertFailure(platform, SelectionFailure.ClipboardChanged);
            Assert.AreEqual("another application's copy", platform.Text);
            Assert.AreEqual(0, platform.Restores);
        }

        [TestMethod]
        public async Task CountAsync_ChangeDuringBackup_DoesNotSendCopy()
        {
            var platform = new FakePlatform { OnCapture = p => p.Copy("external change") };
            await AssertFailure(platform, SelectionFailure.ClipboardChanged);
            Assert.AreEqual(0, platform.Copies);
            Assert.AreEqual("external change", platform.Text);
        }

        [TestMethod]
        public async Task CountAsync_UnsupportedBackup_DoesNotSendCopy()
        {
            var platform = new FakePlatform { CaptureFails = true };
            await AssertFailure(platform, SelectionFailure.UnsupportedClipboardFormat);
            Assert.AreEqual(0, platform.Copies);
            Assert.AreEqual("original", platform.Text);
        }

        [TestMethod]
        public async Task CountAsync_WaitsForShortcutReleaseBeforeBackingUp()
        {
            var platform = new FakePlatform
            {
                OnPrepare = p => p.Copy("copied while releasing keys"),
                OnCopy = p => p.Copy("selected text"),
            };
            Assert.AreEqual(2, await new SelectionCounter(platform).CountAsync(CancellationToken.None));
            Assert.AreEqual("copied while releasing keys", platform.Text);
        }

        [TestMethod]
        public async Task CountAsync_ReadFailure_RestoresOriginal()
        {
            var platform = new FakePlatform
            {
                OnCopy = p => p.Copy("selection"),
                OnRead = _ => throw new SelectionException(SelectionFailure.ClipboardUnavailable),
            };
            await AssertFailure(platform, SelectionFailure.ClipboardUnavailable);
            Assert.AreEqual("original", platform.Text);
        }

        [TestMethod]
        public async Task CountAsync_RestoreFailure_IsReportedAndDisposesBackup()
        {
            var platform = new FakePlatform
            {
                OnCopy = p => p.Copy("selection"),
                RestoreFails = true,
            };
            await AssertFailure(platform, SelectionFailure.RestoreFailed);
            Assert.IsTrue(platform.SnapshotDisposed);
        }

        [TestMethod]
        public async Task CountAsync_CancelledBeforeCopy_DoesNotChangeClipboard()
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var platform = new FakePlatform();
            await Assert.ThrowsAsync<OperationCanceledException>(() => new SelectionCounter(platform).CountAsync(cancellation.Token));
            Assert.AreEqual(0, platform.Copies);
        }

        [TestMethod]
        public async Task CountAsync_CancelledAfterCopy_FinishesClipboardRestoration()
        {
            using var cancellation = new CancellationTokenSource();
            var platform = new FakePlatform
            {
                OnDelay = p =>
                {
                    cancellation.Cancel();
                    p.Copy("delayed selection");
                },
            };
            Assert.AreEqual(2, await new SelectionCounter(platform).CountAsync(cancellation.Token));
            Assert.AreEqual("original", platform.Text);
            Assert.IsTrue(platform.SnapshotDisposed);
        }

        private static async Task AssertFailure(FakePlatform platform, SelectionFailure expected)
        {
            var exception = await Assert.ThrowsExactlyAsync<SelectionException>(
                () => new SelectionCounter(platform).CountAsync(CancellationToken.None));
            Assert.AreEqual(expected, exception.Failure);
        }

        private sealed class FakePlatform : ISelectionPlatform
        {
            public uint ClipboardVersion { get; private set; } = 1;

            public bool ClipboardBelongsToSelection { get; set; } = true;

            public string? Text { get; private set; } = "original";

            public int Copies { get; private set; }

            public int Restores { get; private set; }

            public int Delays { get; private set; }

            public bool SnapshotDisposed { get; private set; }

            public bool CaptureFails { get; init; }

            public bool RestoreFails { get; init; }

            public Action<FakePlatform>? OnCapture { get; init; }

            public Action<FakePlatform>? OnPrepare { get; init; }

            public Action<FakePlatform>? OnCopy { get; init; }

            public Action<FakePlatform>? OnRead { get; init; }

            public Action<FakePlatform>? OnDelay { get; init; }

            public Task PrepareCopyAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                OnPrepare?.Invoke(this);
                return Task.CompletedTask;
            }

            public IDisposable CaptureClipboard()
            {
                if (CaptureFails)
                {
                    throw new SelectionException(SelectionFailure.UnsupportedClipboardFormat);
                }

                var snapshot = new Snapshot(Text, () => SnapshotDisposed = true);
                OnCapture?.Invoke(this);
                return snapshot;
            }

            public string? ReadText()
            {
                var text = Text;
                OnRead?.Invoke(this);
                return text;
            }

            public void CopySelection()
            {
                Copies++;
                OnCopy?.Invoke(this);
            }

            public void RestoreClipboard(IDisposable snapshot)
            {
                if (RestoreFails)
                {
                    throw new SelectionException(SelectionFailure.ClipboardUnavailable);
                }

                Restores++;
                Copy(((Snapshot)snapshot).Text);
            }

            public Task DelayAsync(CancellationToken cancellationToken)
            {
                Delays++;
                OnDelay?.Invoke(this);
                cancellationToken.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            }

            public void Copy(string? text)
            {
                Text = text;
                ClipboardVersion++;
            }
        }

        private sealed class Snapshot(string? text, Action onDispose) : IDisposable
        {
            public string? Text { get; } = text;

            public void Dispose()
            {
                onDispose();
            }
        }
    }
}
