// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using Microsoft.PowerToys.InputEngine;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Utilities;

namespace Microsoft.PowerToys.TextExpander.Editor.Helpers
{
    public sealed class TextExpanderStorageEnvironment : ITextExpanderStorageEnvironment
    {
        private readonly TimeSpan _pollInterval;

        public TextExpanderStorageEnvironment()
            : this(TimeSpan.FromSeconds(2))
        {
        }

        internal TextExpanderStorageEnvironment(TimeSpan pollInterval)
        {
            _pollInterval = pollInterval;
        }

        public string DefaultSnippetsFolder => Path.Combine(
            Helper.LocalApplicationDataFolder(),
            "Microsoft",
            "PowerToys",
            TextExpanderSettings.ModuleName);

        public string ExpandEnvironmentVariables(string value) => Environment.ExpandEnvironmentVariables(value);

        public bool FileExists(string path) => File.Exists(path);

        public bool DirectoryExists(string path) => Directory.Exists(path);

        public long GetFileLength(string path) => new FileInfo(path).Length;

        public byte[] ReadAllBytes(string path) => SharedFileIO.ReadAllBytesShared(path);

        public void CreateDirectory(string path) => Directory.CreateDirectory(path);

        public void WriteNewFile(string path, byte[] bytes)
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush(flushToDisk: true);
        }

        public void MoveFile(string source, string destination) => File.Move(source, destination, overwrite: false);

        public void ReplaceFile(string source, string destination, string backup)
            => File.Replace(source, destination, backup, ignoreMetadataErrors: true);

        public void DeleteFile(string path) => File.Delete(path);

        public IDisposable WatchForFiles(string folder, IReadOnlyList<string> fileNames, Action changed, Func<bool> needsRetry = null)
            => new FileArrivalWatcher(folder, fileNames, changed, needsRetry, _pollInterval);

        /// <summary>
        /// Calls back when a watched file changes. Uses <see cref="DebouncedFileWatcher"/> for low-overhead
        /// change detection and automatic recovery when the directory is missing or the watcher errors.
        /// Healthy local fixed volumes stay idle with zero polling timers unless a transient read retry is active;
        /// network and non-fixed volumes retain periodic stamp polling as a fallback.
        /// </summary>
        private sealed class FileArrivalWatcher : IFileWatchRetryHandle
        {
            private readonly object _stateSync = new();
            private readonly object _timerSync = new();
            private readonly FileInfo[] _files;
            private readonly Action _changed;
            private readonly Func<bool> _needsRetry;
            private readonly TimeSpan _pollInterval;
            private readonly bool _isLocalFixed;
            private readonly DebouncedFileWatcher _watcher;

            private FileStamp[] _observed;
            private Timer _timer;
            private int _polling;
            private int _disposed;
            private bool _wasWatching;
            private bool _hadWatcherError;
            private long _lastRecoveryTicks;

            public FileArrivalWatcher(string folder, IReadOnlyList<string> fileNames, Action changed, Func<bool> needsRetry, TimeSpan pollInterval)
            {
                _files = fileNames.Select(name => new FileInfo(Path.Combine(folder, name))).ToArray();
                _changed = changed;
                _needsRetry = needsRetry;
                _pollInterval = pollInterval;
                _isLocalFixed = IsLocalFixedVolume(folder);
                _observed = ObserveSafe();

                int pollMs = Math.Max(1, (int)Math.Min(int.MaxValue, pollInterval.TotalMilliseconds));
                int debounceMs = Math.Min(50, pollMs);

                if (!string.IsNullOrWhiteSpace(folder) && fileNames.Any(name => !string.IsNullOrWhiteSpace(name)))
                {
                    _watcher = new DebouncedFileWatcher(
                        folder,
                        fileNames,
                        OnWatcherChanged,
                        debounceMs: debounceMs,
                        slowRecoveryMs: pollMs,
                        onError: OnWatcherError,
                        startSlowRecoveryWhenMissing: true);
                    _watcher.Start();
                    _wasWatching = _watcher.IsWatching;
                }

                if (!_isLocalFixed || SafeNeedsRetry())
                {
                    _timer = new Timer(_ => Poll(), null, _pollInterval, _pollInterval);
                }
            }

            public void RequestRetry()
            {
                lock (_timerSync)
                {
                    if (Volatile.Read(ref _disposed) != 0)
                    {
                        return;
                    }

                    if (_timer == null)
                    {
                        _timer = new Timer(_ => Poll(), null, _pollInterval, _pollInterval);
                    }
                    else
                    {
                        _timer.Change(_pollInterval, _pollInterval);
                    }
                }
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                {
                    return;
                }

                _watcher?.Dispose();

                Timer timerToDispose;
                lock (_timerSync)
                {
                    timerToDispose = _timer;
                    _timer = null;
                }

                timerToDispose?.Dispose();
            }

            private static bool IsLocalFixedVolume(string folder)
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(folder))
                    {
                        return false;
                    }

                    string fullPath = Path.GetFullPath(folder);
                    if (fullPath.StartsWith(@"\\", StringComparison.Ordinal))
                    {
                        return false;
                    }

                    string root = Path.GetPathRoot(fullPath);
                    if (string.IsNullOrEmpty(root))
                    {
                        return false;
                    }

                    return new DriveInfo(root).DriveType == DriveType.Fixed;
                }
                catch (Exception ex) when (IsObserveError(ex))
                {
                    return false;
                }
            }

            private static bool IsObserveError(Exception ex)
                => ex is IOException or UnauthorizedAccessException or SecurityException
                    or ArgumentException or NotSupportedException or PathTooLongException;

            private void OnWatcherError(Exception error)
            {
                lock (_stateSync)
                {
                    _wasWatching = false;
                    _hadWatcherError = true;
                }
            }

            private void OnWatcherChanged()
            {
                if (Volatile.Read(ref _disposed) != 0)
                {
                    return;
                }

                bool shouldNotify;
                try
                {
                    FileStamp[] observed = ObserveSafe();
                    bool retryNeeded = SafeNeedsRetry();
                    lock (_stateSync)
                    {
                        if (Volatile.Read(ref _disposed) != 0)
                        {
                            return;
                        }

                        bool isWatching = _watcher?.IsWatching == true;
                        bool stampChanged = !observed.AsSpan().SequenceEqual(_observed);
                        if (stampChanged)
                        {
                            _observed = observed;
                        }

                        if (!_wasWatching)
                        {
                            _wasWatching = isWatching;
                            if (isWatching)
                            {
                                _lastRecoveryTicks = Environment.TickCount64;
                            }

                            bool hadError = _hadWatcherError;
                            _hadWatcherError = false;
                            shouldNotify = stampChanged || retryNeeded || hadError;
                        }
                        else
                        {
                            long dedupeWindowMs = Math.Max(100L, (long)_pollInterval.TotalMilliseconds * 2L);
                            bool recentlyRecovered = _lastRecoveryTicks != 0
                                && Environment.TickCount64 - _lastRecoveryTicks < dedupeWindowMs;
                            shouldNotify = stampChanged || retryNeeded || !recentlyRecovered;
                        }
                    }
                }
                catch (Exception ex) when (IsObserveError(ex))
                {
                    return;
                }

                if (shouldNotify && Volatile.Read(ref _disposed) == 0)
                {
                    _changed();
                }
            }

            private void Poll()
            {
                // A tick that comes while a slow share is still answering the last one is skipped.
                if (Volatile.Read(ref _disposed) != 0 || Interlocked.Exchange(ref _polling, 1) != 0)
                {
                    return;
                }

                try
                {
                    if (Volatile.Read(ref _disposed) != 0)
                    {
                        return;
                    }

                    FileStamp[] observed = ObserveSafe();
                    bool retryNeeded = SafeNeedsRetry();
                    bool stampChanged;
                    lock (_stateSync)
                    {
                        stampChanged = !observed.AsSpan().SequenceEqual(_observed);
                        if (stampChanged)
                        {
                            _observed = observed;
                        }
                    }

                    if ((stampChanged || retryNeeded) && Volatile.Read(ref _disposed) == 0)
                    {
                        _changed();
                    }

                    if (_isLocalFixed && !retryNeeded && !stampChanged)
                    {
                        DisarmTimer();
                    }
                }
                catch (Exception ex) when (IsObserveError(ex))
                {
                }
                finally
                {
                    Volatile.Write(ref _polling, 0);
                }
            }

            private void DisarmTimer()
            {
                lock (_timerSync)
                {
                    if (Volatile.Read(ref _disposed) == 0 && !SafeNeedsRetry())
                    {
                        _timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                    }
                }
            }

            private bool SafeNeedsRetry()
            {
                try
                {
                    return _needsRetry?.Invoke() == true;
                }
                catch
                {
                    return false;
                }
            }

            private FileStamp[] ObserveSafe()
            {
                var observed = new FileStamp[_files.Length];
                for (int i = 0; i < _files.Length; i++)
                {
                    try
                    {
                        FileInfo file = _files[i];
                        file.Refresh();
                        observed[i] = file.Exists ? new FileStamp(true, file.Length, file.LastWriteTimeUtc) : default;
                    }
                    catch (Exception ex) when (IsObserveError(ex))
                    {
                        observed[i] = default;
                    }
                }

                return observed;
            }

            private readonly record struct FileStamp(bool Exists, long Length, DateTime LastWriteTimeUtc);
        }
    }
}
