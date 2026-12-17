// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using WordCount.Core;

namespace WordCount.Platform
{
    public sealed class WindowsSelectionPlatform : ISelectionPlatform
    {
        private IntPtr target;
        private uint targetProcess;

        public uint ClipboardVersion => NativeMethods.GetClipboardSequenceNumber();

        public bool ClipboardBelongsToSelection
        {
            get
            {
                _ = NativeMethods.GetWindowThreadProcessId(NativeMethods.GetClipboardOwner(), out var ownerProcess);
                return ownerProcess != 0 && ownerProcess == targetProcess;
            }
        }

        public async Task PrepareCopyAsync(CancellationToken cancellationToken)
        {
            target = NativeMethods.GetForegroundWindow();
            _ = NativeMethods.GetWindowThreadProcessId(target, out targetProcess);
            for (var attempt = 0; attempt < 100; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!KeyboardKeyPressed())
                {
                    return;
                }

                await Task.Delay(20, cancellationToken);
            }

            throw new SelectionException(SelectionFailure.ShortcutHeld);
        }

        public IDisposable CaptureClipboard()
        {
            var source = Clipboard.GetDataObject();
            var snapshot = new ClipboardSnapshot();
            if (source is null)
            {
                return snapshot;
            }

            try
            {
                foreach (var format in source.GetFormats(autoConvert: false))
                {
                    var value = source.GetData(format, autoConvert: false);
                    var copy = value switch
                    {
                        string text => text,
                        string[] paths => paths.Clone(),
                        byte[] bytes => bytes.Clone(),
                        MemoryStream stream => new MemoryStream(stream.ToArray()),
                        Bitmap bitmap => bitmap.Clone(),
                        _ => throw new SelectionException(SelectionFailure.UnsupportedClipboardFormat),
                    };
                    snapshot.Data.SetData(format, autoConvert: false, copy);
                    if (copy is IDisposable resource)
                    {
                        snapshot.Resources.Add(resource);
                    }
                }

                return snapshot;
            }
            catch
            {
                snapshot.Dispose();
                throw;
            }
        }

        public string? ReadText()
        {
            return Clipboard.ContainsText() ? Clipboard.GetText() : null;
        }

        public void CopySelection()
        {
            if (NativeMethods.GetForegroundWindow() != target)
            {
                throw new SelectionException(SelectionFailure.FocusChanged);
            }

            if (KeyboardKeyPressed())
            {
                throw new SelectionException(SelectionFailure.ShortcutHeld);
            }

            var inputs = new[]
            {
                NativeMethods.Key(0x11),
                NativeMethods.Key(0x43),
                NativeMethods.Key(0x43, keyUp: true),
                NativeMethods.Key(0x11, keyUp: true),
            };
            if (NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.Input>()) != inputs.Length)
            {
                var release = new[]
                {
                    NativeMethods.Key(0x43, keyUp: true),
                    NativeMethods.Key(0x11, keyUp: true),
                };
                _ = NativeMethods.SendInput((uint)release.Length, release, Marshal.SizeOf<NativeMethods.Input>());
                throw new SelectionException(SelectionFailure.CopyBlocked);
            }
        }

        public void RestoreClipboard(IDisposable snapshot)
        {
            var data = ((ClipboardSnapshot)snapshot).Data;
            if (data.GetFormats(autoConvert: false).Length == 0)
            {
                Clipboard.Clear();
            }
            else
            {
                Clipboard.SetDataObject(data, copy: true, retryTimes: 10, retryDelay: 50);
            }
        }

        public Task DelayAsync(CancellationToken cancellationToken)
        {
            return Task.Delay(25, cancellationToken);
        }

        private static bool KeyboardKeyPressed()
        {
            for (var key = 8; key <= 255; key++)
            {
                if ((NativeMethods.GetAsyncKeyState(key) & 0x8000) != 0)
                {
                    return true;
                }
            }

            return false;
        }

        private sealed class ClipboardSnapshot : IDisposable
        {
            public DataObject Data { get; } = new();

            public List<IDisposable> Resources { get; } = new();

            public void Dispose()
            {
                foreach (var resource in Resources)
                {
                    resource.Dispose();
                }
            }
        }
    }
}
