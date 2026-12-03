// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.ComponentModel;

namespace Microsoft.PowerToys.InputEngine;

/// <summary>
/// Watches one or more file names inside a directory with debounced change notifications,
/// automatic slow recovery when the folder is missing or the watcher errors,
/// and zero idle timer wakeups while the watcher is healthy.
/// </summary>
public sealed partial class DebouncedFileWatcher : IDisposable
{
    private readonly string _directoryPath;
    private readonly HashSet<string> _fileNames;
    private readonly Action _onChanged;
    private readonly TimeSpan _debounceDelay;
    private readonly TimeSpan _slowRecoveryDelay;
    private readonly Action<Exception>? _onError;
    private readonly bool _startSlowRecoveryWhenMissing;
    private readonly TimeProvider _timeProvider;
    private readonly Func<string, bool> _directoryExists;
    private readonly Func<string, IWatcherBackend> _watcherFactory;
    private readonly object _sync = new();

    private bool _started;
    private bool _disposed;
    private bool _pendingChange;
    private bool _needsRecovery;
    private bool _callbackRunning;
    private bool _timerArmed;
    private bool _attachingFailed;
    private object? _attachingToken;
    private IWatcherBackend? _watcher;
    private ITimer? _timer;
    private volatile bool _isWatching;

    /// <summary>
    /// Initializes a new instance of the <see cref="DebouncedFileWatcher"/> class.
    /// </summary>
    /// <param name="directoryPath">The directory containing the files to watch.</param>
    /// <param name="fileNames">The file names (without directory path) to match case-insensitively.</param>
    /// <param name="onChanged">Callback invoked after debouncing changes or after recovering a missing/errored watcher.</param>
    /// <param name="debounceMs">Debounce window in milliseconds for coalescing bursts of file events.</param>
    /// <param name="slowRecoveryMs">Recovery interval in milliseconds when the directory is missing or the watcher errors.</param>
    /// <param name="onError">Optional callback invoked when the watcher or change handler reports an error.</param>
    /// <param name="startSlowRecoveryWhenMissing">Whether to poll at <paramref name="slowRecoveryMs"/> when the directory does not exist at <see cref="Start"/>.</param>
    public DebouncedFileWatcher(
        string directoryPath,
        IReadOnlyCollection<string> fileNames,
        Action onChanged,
        int debounceMs = 250,
        int slowRecoveryMs = 30_000,
        Action<Exception>? onError = null,
        bool startSlowRecoveryWhenMissing = true)
        : this(
            directoryPath,
            fileNames,
            onChanged,
            debounceMs,
            slowRecoveryMs,
            onError,
            startSlowRecoveryWhenMissing,
            timeProvider: null,
            directoryExists: null,
            watcherFactory: null)
    {
    }

    internal DebouncedFileWatcher(
        string directoryPath,
        IReadOnlyCollection<string> fileNames,
        Action onChanged,
        int debounceMs,
        int slowRecoveryMs,
        Action<Exception>? onError,
        bool startSlowRecoveryWhenMissing,
        TimeProvider? timeProvider,
        Func<string, bool>? directoryExists,
        Func<string, IWatcherBackend>? watcherFactory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentNullException.ThrowIfNull(fileNames);
        ArgumentNullException.ThrowIfNull(onChanged);
        ArgumentOutOfRangeException.ThrowIfNegative(debounceMs);
        ArgumentOutOfRangeException.ThrowIfLessThan(slowRecoveryMs, 1);

        var watchedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string fileName in fileNames)
        {
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                watchedNames.Add(fileName.Trim());
            }
        }

        if (watchedNames.Count == 0)
        {
            throw new ArgumentException("At least one non-empty file name must be provided.", nameof(fileNames));
        }

        _directoryPath = directoryPath;
        _fileNames = watchedNames;
        _onChanged = onChanged;
        _debounceDelay = TimeSpan.FromMilliseconds(debounceMs);
        _slowRecoveryDelay = TimeSpan.FromMilliseconds(slowRecoveryMs);
        _onError = onError;
        _startSlowRecoveryWhenMissing = startSlowRecoveryWhenMissing;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _directoryExists = directoryExists ?? Directory.Exists;
        _watcherFactory = watcherFactory ?? SystemWatcherBackend.Create;
    }

    internal interface IWatcherBackend : IDisposable
    {
        event Action<string?, string?>? FileChanged;

        event Action<Exception>? ErrorOccurred;

        void Start();
    }

    /// <summary>
    /// Gets a value indicating whether an active directory watcher is currently attached.
    /// </summary>
    public bool IsWatching => _isWatching;

    internal bool IsTimerArmed
    {
        get
        {
            lock (_sync)
            {
                return !_disposed && _timerArmed;
            }
        }
    }

    /// <summary>
    /// Begins watching the configured directory, or enters slow recovery if the directory does not yet exist
    /// and slow recovery is enabled. Calling this method more than once is a no-op.
    /// </summary>
    public void Start()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started)
            {
                return;
            }

            _started = true;
        }

        _ = TryAttachWatcher(fromRecovery: false);
    }

    /// <summary>
    /// Schedules another debounced invocation of the change callback (for example, after a transient file read failure).
    /// Safe to call from inside the change callback or from any thread; ignored after <see cref="Dispose"/>.
    /// </summary>
    public void RequestRetry()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _pendingChange = true;
            if (!_callbackRunning)
            {
                ArmTimerLocked(_debounceDelay);
            }
        }
    }

    /// <summary>
    /// Stops watching, cancels any pending timer, and releases all underlying resources.
    /// </summary>
    public void Dispose()
    {
        IWatcherBackend? watcherToDispose;
        ITimer? timerToDispose;

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _isWatching = false;
            _pendingChange = false;
            _needsRecovery = false;
            _timerArmed = false;
            _attachingToken = null;
            watcherToDispose = _watcher;
            _watcher = null;
            timerToDispose = _timer;
            _timer = null;
        }

        if (watcherToDispose is not null)
        {
            try
            {
                watcherToDispose.Dispose();
            }
            catch
            {
            }
        }

        if (timerToDispose is not null)
        {
            try
            {
                timerToDispose.Dispose();
            }
            catch
            {
            }
        }
    }

    private bool TryAttachWatcher(bool fromRecovery)
    {
        bool exists;
        try
        {
            exists = _directoryExists(_directoryPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            exists = false;
            SafeReportError(ex);
        }

        if (!exists)
        {
            lock (_sync)
            {
                if (!_disposed && (fromRecovery || _startSlowRecoveryWhenMissing))
                {
                    _needsRecovery = true;
                    if (!_callbackRunning && !_pendingChange)
                    {
                        ArmTimerLocked(_slowRecoveryDelay);
                    }
                }
            }

            return false;
        }

        IWatcherBackend? candidate = null;
        IWatcherBackend? previousWatcher = null;
        try
        {
            candidate = _watcherFactory(_directoryPath);
            IWatcherBackend captured = candidate;
            captured.FileChanged += (name, oldName) => OnBackendFileChanged(captured, name, oldName);
            captured.ErrorOccurred += error => OnBackendError(captured, error);

            lock (_sync)
            {
                if (_disposed)
                {
                    return false;
                }

                _attachingToken = captured;
                _attachingFailed = false;
            }

            captured.Start();

            lock (_sync)
            {
                if (ReferenceEquals(_attachingToken, captured))
                {
                    _attachingToken = null;
                }

                if (_disposed)
                {
                    return false;
                }

                if (_attachingFailed)
                {
                    _needsRecovery = true;
                    if (!_callbackRunning && !_pendingChange)
                    {
                        ArmTimerLocked(_slowRecoveryDelay);
                    }

                    return false;
                }

                previousWatcher = _watcher;
                _watcher = captured;
                candidate = null;
                _isWatching = true;
                _needsRecovery = false;

                if (!fromRecovery && !_callbackRunning)
                {
                    if (_pendingChange)
                    {
                        ArmTimerLocked(_debounceDelay);
                    }
                    else
                    {
                        DisarmTimerLocked();
                    }
                }
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or Win32Exception or InvalidOperationException or NotSupportedException or PathTooLongException)
        {
            lock (_sync)
            {
                if (candidate is not null && ReferenceEquals(_attachingToken, candidate))
                {
                    _attachingToken = null;
                }

                if (!_disposed)
                {
                    _needsRecovery = true;
                    if (!_callbackRunning && !_pendingChange)
                    {
                        ArmTimerLocked(_slowRecoveryDelay);
                    }
                }
            }

            SafeReportError(ex);
            return false;
        }
        finally
        {
            if (candidate is not null)
            {
                try
                {
                    candidate.Dispose();
                }
                catch
                {
                }
            }

            if (previousWatcher is not null)
            {
                try
                {
                    previousWatcher.Dispose();
                }
                catch
                {
                }
            }
        }
    }

    private void OnBackendFileChanged(IWatcherBackend source, string? name, string? oldName)
    {
        if (!IsWatchedFile(name) && !IsWatchedFile(oldName))
        {
            return;
        }

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            if (ReferenceEquals(_watcher, source))
            {
                _pendingChange = true;
                if (!_callbackRunning)
                {
                    ArmTimerLocked(_debounceDelay);
                }
            }
            else if (ReferenceEquals(_attachingToken, source))
            {
                _pendingChange = true;
            }
        }
    }

    private void OnBackendError(IWatcherBackend source, Exception error)
    {
        IWatcherBackend? watcherToDispose = null;

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            if (ReferenceEquals(_watcher, source))
            {
                watcherToDispose = _watcher;
                _watcher = null;
                _isWatching = false;
                _needsRecovery = true;
                if (!_callbackRunning && !_pendingChange)
                {
                    ArmTimerLocked(_slowRecoveryDelay);
                }
            }
            else if (ReferenceEquals(_attachingToken, source))
            {
                _attachingFailed = true;
                _needsRecovery = true;
            }
            else
            {
                return;
            }
        }

        if (watcherToDispose is not null)
        {
            try
            {
                watcherToDispose.Dispose();
            }
            catch
            {
            }
        }

        SafeReportError(error);
    }

    private void OnTimerTick(object? state)
    {
        _ = state;

        bool doRecovery;
        bool doCallback;
        lock (_sync)
        {
            if (_disposed || _callbackRunning)
            {
                return;
            }

            _callbackRunning = true;
            _timerArmed = false;
            doRecovery = _needsRecovery && _watcher is null;
            doCallback = _pendingChange;
            _pendingChange = false;
        }

        try
        {
            if (doRecovery && TryAttachWatcher(fromRecovery: true))
            {
                doCallback = true;
            }

            if (doCallback && !IsDisposed())
            {
                _onChanged();
            }
        }
        catch (Exception ex)
        {
            SafeReportError(ex);
        }
        finally
        {
            lock (_sync)
            {
                _callbackRunning = false;
                if (_disposed)
                {
                    DisarmTimerLocked();
                }
                else if (_pendingChange)
                {
                    ArmTimerLocked(_debounceDelay);
                }
                else if (_needsRecovery)
                {
                    ArmTimerLocked(_slowRecoveryDelay);
                }
                else
                {
                    DisarmTimerLocked();
                }
            }
        }
    }

    private bool IsDisposed()
    {
        lock (_sync)
        {
            return _disposed;
        }
    }

    private bool IsWatchedFile(string? name)
    {
        return !string.IsNullOrEmpty(name) && _fileNames.Contains(name);
    }

    private void ArmTimerLocked(TimeSpan delay)
    {
        if (_disposed)
        {
            return;
        }

        _timer ??= _timeProvider.CreateTimer(OnTimerTick, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _ = _timer.Change(delay, Timeout.InfiniteTimeSpan);
        _timerArmed = true;
    }

    private void DisarmTimerLocked()
    {
        _timerArmed = false;
        _ = _timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    private void SafeReportError(Exception error)
    {
        Action<Exception>? handler = _onError;
        if (handler is null)
        {
            return;
        }

        try
        {
            handler(error);
        }
        catch
        {
        }
    }

    private sealed partial class SystemWatcherBackend : IWatcherBackend
    {
        private readonly FileSystemWatcher _watcher;

        private SystemWatcherBackend(FileSystemWatcher watcher)
        {
            _watcher = watcher;
            _watcher.Changed += OnPathEvent;
            _watcher.Created += OnPathEvent;
            _watcher.Deleted += OnPathEvent;
            _watcher.Renamed += OnRenamedEvent;
            _watcher.Error += OnErrorEvent;
        }

        public event Action<string?, string?>? FileChanged;

        public event Action<Exception>? ErrorOccurred;

        public static IWatcherBackend Create(string directoryPath)
        {
            FileSystemWatcher? watcher = null;
            try
            {
                watcher = new FileSystemWatcher(directoryPath)
                {
                    Filter = "*",
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                    IncludeSubdirectories = false,
                };

                var backend = new SystemWatcherBackend(watcher);
                watcher = null;
                return backend;
            }
            finally
            {
                watcher?.Dispose();
            }
        }

        public void Start()
        {
            _watcher.EnableRaisingEvents = true;
        }

        public void Dispose()
        {
            _watcher.Dispose();
        }

        private void OnPathEvent(object sender, FileSystemEventArgs e)
        {
            _ = sender;
            FileChanged?.Invoke(e.Name, null);
        }

        private void OnRenamedEvent(object sender, RenamedEventArgs e)
        {
            _ = sender;
            FileChanged?.Invoke(e.Name, e.OldName);
        }

        private void OnErrorEvent(object sender, ErrorEventArgs e)
        {
            _ = sender;
            ErrorOccurred?.Invoke(e.GetException());
        }
    }
}
