// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System.ComponentModel;
using System.Security;

namespace Microsoft.PowerToys.TextExpander.Storage
{
    /// <summary>
    /// Watches a single file for creates, writes, deletes and renames using a directory-level
    /// <see cref="FileSystemWatcher"/>, falling back to bounded polling only when the watcher is unavailable
    /// (missing folder or watcher error), the path is a UNC share, or the consumer requests a transient read retry.
    /// </summary>
    internal sealed partial class SingleFileWatcher : IDisposable
    {
        internal static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(2);
        internal static readonly TimeSpan DefaultDebounce = TimeSpan.FromMilliseconds(250);

        // Windows NTFS lazy-flushes directory-entry LastWriteTime ~0.7-1.4s after a write closes, emitting a duplicate
        // Changed event with identical length and LastWriteTimeUtc. Keep same-stamp Changed events within this window
        // so back-to-back equal-length writes inside the ~15.6 ms Windows clock tick are never suppressed.
        private static readonly TimeSpan StaleMetadataFlushThreshold = TimeSpan.FromMilliseconds(25);

        private readonly string _filePath;
        private readonly string? _folder;
        private readonly bool _isUncPath;
        private readonly Action _onChanged;
        private readonly Func<bool>? _needsRetry;
        private readonly TimeSpan _pollInterval;
        private readonly TimeSpan _debounceDelay;
        private readonly object _lock = new();
        private readonly Timer _pollTimer;
        private readonly Timer? _debounceTimer;

        private FileSystemWatcher? _watcher;
        private FileStamp _observed;
        private bool _pollingActive;
        private bool _debouncePending;
        private bool _disposed;
        private int _polling;

        public SingleFileWatcher(
            string filePath,
            Action onChanged,
            Func<bool>? needsRetry = null,
            TimeSpan? pollInterval = null,
            TimeSpan? debounceDelay = null)
        {
            ArgumentException.ThrowIfNullOrEmpty(filePath);
            ArgumentNullException.ThrowIfNull(onChanged);

            _filePath = filePath;
            _folder = Path.GetDirectoryName(filePath);
            _isUncPath = IsUncPath(filePath);
            _onChanged = onChanged;
            _needsRetry = needsRetry;
            _pollInterval = pollInterval ?? DefaultPollInterval;
            _debounceDelay = debounceDelay ?? (pollInterval.HasValue && pollInterval.Value < DefaultDebounce ? pollInterval.Value : DefaultDebounce);
            _pollTimer = new Timer(_ => Poll(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _debounceTimer = _debounceDelay > TimeSpan.Zero
                ? new Timer(_ => OnDebounceTick(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan)
                : null;

            if (string.IsNullOrEmpty(_folder))
            {
                return;
            }

            _observed = TryObserve(_filePath);
            bool mounted = TryMountWatcher();

            lock (_lock)
            {
                if (!mounted || _isUncPath || _needsRetry?.Invoke() == true)
                {
                    StartPollingLocked();
                }
            }
        }

        /// <summary>
        /// Creates a configured, not-yet-enabled directory-level <see cref="FileSystemWatcher"/> filtered to
        /// <paramref name="filePath"/> using <c>Filter = "*"</c> so atomic temp-file renames and deletes are always
        /// matched case-insensitively. Callers must publish the returned instance before setting
        /// <see cref="FileSystemWatcher.EnableRaisingEvents"/> to <see langword="true"/>.
        /// </summary>
        internal static FileSystemWatcher CreateNativeWatcher(
            string filePath,
            Action<FileSystemWatcher> onChanged,
            Action<FileSystemWatcher, Exception>? onError = null)
        {
            ArgumentException.ThrowIfNullOrEmpty(filePath);
            ArgumentNullException.ThrowIfNull(onChanged);

            string? dir = Path.GetDirectoryName(filePath);
            if (string.IsNullOrEmpty(dir))
            {
                throw new ArgumentException("The file path must include a directory.", nameof(filePath));
            }

            string fileName = Path.GetFileName(filePath);
            var stampLock = new object();
            FileStamp lastNotified = TryObserve(filePath);
            var watcher = new FileSystemWatcher(dir)
            {
                Filter = "*",
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                IncludeSubdirectories = false,
            };

            try
            {
                void OnPathEvent(object sender, FileSystemEventArgs e)
                {
                    _ = sender;
                    if (!string.Equals(e.Name, fileName, StringComparison.OrdinalIgnoreCase)
                        && !(e is RenamedEventArgs renamed && string.Equals(renamed.OldName, fileName, StringComparison.OrdinalIgnoreCase)))
                    {
                        return;
                    }

                    FileStamp observed = TryObserve(filePath);
                    lock (stampLock)
                    {
                        if (e.ChangeType == WatcherChangeTypes.Changed
                            && observed.Exists
                            && observed == lastNotified
                            && DateTime.UtcNow - observed.LastWriteTimeUtc > StaleMetadataFlushThreshold)
                        {
                            return;
                        }

                        lastNotified = observed;
                    }

                    onChanged(watcher);
                }

                watcher.Changed += OnPathEvent;
                watcher.Created += OnPathEvent;
                watcher.Deleted += OnPathEvent;
                watcher.Renamed += OnPathEvent;
                if (onError is not null)
                {
                    watcher.Error += (_, e) => onError(watcher, e.GetException());
                }

                return watcher;
            }
            catch
            {
                watcher.Dispose();
                throw;
            }
        }

        internal static bool IsUncPath(string path)
            => path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)
                || (path.StartsWith(@"\\", StringComparison.Ordinal)
                    && !path.StartsWith(@"\\.\", StringComparison.Ordinal)
                    && !path.StartsWith(@"\\?\", StringComparison.Ordinal));

        internal static FileStamp TryObserve(string? filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                return default;
            }

            try
            {
                var file = new FileInfo(filePath);
                return file.Exists ? new FileStamp(true, file.Length, file.LastWriteTimeUtc) : default;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                return default;
            }
        }

        /// <summary>Wakes the fallback poll timer so a transient read failure retries even when the file stamp does not change.</summary>
        public void RequestRetry()
        {
            lock (_lock)
            {
                if (!_disposed && !string.IsNullOrEmpty(_folder))
                {
                    StartPollingLocked();
                }
            }
        }

        public void Dispose()
        {
            FileSystemWatcher? watcher;
            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _pollingActive = false;
                watcher = _watcher;
                _watcher = null;
            }

            watcher?.Dispose();
            _pollTimer.Dispose();
            _debounceTimer?.Dispose();
        }

        private bool TryMountWatcher()
        {
            if (string.IsNullOrEmpty(_folder) || !Directory.Exists(_folder))
            {
                return false;
            }

            FileSystemWatcher? created = null;
            try
            {
                created = CreateNativeWatcher(_filePath, OnNativeEvent, OnNativeError);
                lock (_lock)
                {
                    if (_disposed || _watcher is not null)
                    {
                        created.Dispose();
                        return false;
                    }

                    _watcher = created;
                }

                created.EnableRaisingEvents = true;
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException
                                          or Win32Exception or SecurityException or ObjectDisposedException or InvalidOperationException)
            {
                if (created is not null)
                {
                    bool disposeHere = false;
                    lock (_lock)
                    {
                        if (ReferenceEquals(_watcher, created))
                        {
                            _watcher = null;
                            disposeHere = true;
                        }
                    }

                    if (disposeHere)
                    {
                        created.Dispose();
                    }
                }

                return false;
            }
        }

        private void OnNativeEvent(FileSystemWatcher watcher)
        {
            if (_debounceTimer is not null)
            {
                lock (_lock)
                {
                    if (_disposed || !ReferenceEquals(_watcher, watcher))
                    {
                        return;
                    }

                    _debouncePending = true;
                    _debounceTimer.Change(_debounceDelay, Timeout.InfiniteTimeSpan);
                }

                return;
            }

            FileStamp observed = TryObserve();
            lock (_lock)
            {
                if (_disposed || !ReferenceEquals(_watcher, watcher))
                {
                    return;
                }

                _observed = observed;
            }

            _onChanged();
        }

        private void OnDebounceTick()
        {
            FileStamp observed = TryObserve();
            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                _debouncePending = false;
                _observed = observed;
            }

            _onChanged();
        }

        private void OnNativeError(FileSystemWatcher watcher, Exception error)
        {
            _ = error;
            bool notifyImmediately = false;
            lock (_lock)
            {
                if (_disposed || !ReferenceEquals(_watcher, watcher))
                {
                    return;
                }

                _watcher = null;
                StartPollingLocked();
                if (_debounceTimer is not null)
                {
                    _debouncePending = true;
                    _debounceTimer.Change(_debounceDelay, Timeout.InfiniteTimeSpan);
                }
                else
                {
                    notifyImmediately = true;
                }
            }

            watcher.Dispose();
            if (notifyImmediately)
            {
                _onChanged();
            }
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
                bool needsMount;
                lock (_lock)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    needsMount = _watcher is null;
                }

                if (needsMount)
                {
                    _ = TryMountWatcher();
                }

                FileStamp observed = TryObserve();
                bool notify;
                lock (_lock)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    bool changed = observed != _observed;
                    if (changed)
                    {
                        _observed = observed;
                    }

                    bool retry = _needsRetry?.Invoke() == true;
                    notify = (changed || retry) && !_debouncePending;

                    if (_watcher is not null && !_isUncPath && !retry)
                    {
                        StopPollingLocked();
                    }
                }

                if (notify)
                {
                    _onChanged();
                }
            }
            finally
            {
                Volatile.Write(ref _polling, 0);
            }
        }

        private FileStamp TryObserve() => TryObserve(_filePath);

        private void StartPollingLocked()
        {
            if (!_pollingActive && !_disposed)
            {
                _pollingActive = true;
                _pollTimer.Change(_pollInterval, _pollInterval);
            }
        }

        private void StopPollingLocked()
        {
            if (_pollingActive)
            {
                _pollingActive = false;
                _pollTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }
        }

        internal readonly record struct FileStamp(bool Exists, long Length, DateTime LastWriteTimeUtc);
    }
}
