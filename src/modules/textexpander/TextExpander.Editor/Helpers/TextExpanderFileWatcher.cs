// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Threading;

namespace Microsoft.PowerToys.TextExpander.Editor.Helpers
{
    /// <summary>
    /// Calls back when a watched file changes. A <see cref="FileSystemWatcher"/> misses files in a folder that didn't
    /// exist yet, on shares that don't report changes, and after it overflows or fails, so a timer also compares the
    /// file's size and write time. It does that off the UI thread and calls back when they differ or the consumer still
    /// needs to read a changed file. Queuing that callback doesn't mean the UI has read it yet.
    /// </summary>
    internal sealed class TextExpanderFileWatcher : IDisposable
    {
        internal static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(2);

        private readonly FileInfo _file;
        private readonly Action _changed;
        private readonly Func<bool> _needsRetry;
        private readonly Timer _timer;
        private FileStamp _observed;
        private int _polling;
        private FileSystemWatcher _watcher;

        public TextExpanderFileWatcher(string folder, string fileName, Action changed, Func<bool> needsRetry = null, TimeSpan? pollInterval = null)
        {
            TimeSpan interval = pollInterval ?? DefaultPollInterval;
            _file = new FileInfo(Path.Combine(folder, fileName));
            _changed = changed;
            _needsRetry = needsRetry;
            _observed = Observe();
            _timer = new Timer(_ => Poll(), null, interval, interval);

            try
            {
                if (Directory.Exists(folder))
                {
                    _watcher = new FileSystemWatcher(folder)
                    {
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                        Filter = "*",
                    };

                    void OnFileEvent(object sender, FileSystemEventArgs e)
                    {
                        if (string.Equals(e.Name, fileName, StringComparison.OrdinalIgnoreCase))
                        {
                            changed();
                        }
                    }

                    void OnRenamed(object sender, RenamedEventArgs e)
                    {
                        if (string.Equals(e.Name, fileName, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(e.OldName, fileName, StringComparison.OrdinalIgnoreCase))
                        {
                            changed();
                        }
                    }

                    _watcher.Created += OnFileEvent;
                    _watcher.Deleted += OnFileEvent;
                    _watcher.Changed += OnFileEvent;
                    _watcher.Renamed += OnRenamed;
                    _watcher.Error += (_, _) => changed();
                    _watcher.EnableRaisingEvents = true;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException
                                          or System.ComponentModel.Win32Exception or System.Security.SecurityException)
            {
                _watcher?.Dispose();
                _watcher = null;
            }
        }

        public void Dispose()
        {
            _watcher?.Dispose();
            _timer.Dispose();
        }

        private void Poll()
        {
            // A tick that comes while a slow share is still answering the last one is skipped.
            if (Interlocked.Exchange(ref _polling, 1) != 0)
            {
                return;
            }

            try
            {
                FileStamp observed = Observe();
                if (observed != _observed || _needsRetry?.Invoke() == true)
                {
                    _observed = observed;
                    _changed();
                }
            }
            finally
            {
                Volatile.Write(ref _polling, 0);
            }
        }

        private FileStamp Observe()
        {
            _file.Refresh();
            return _file.Exists ? new FileStamp(true, _file.Length, _file.LastWriteTimeUtc) : default;
        }

        private readonly record struct FileStamp(bool Exists, long Length, DateTime LastWriteTimeUtc);
    }
}
