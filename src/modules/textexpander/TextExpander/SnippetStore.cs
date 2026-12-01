// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using System.Security.Cryptography;
using Microsoft.PowerToys.TextExpander.Storage;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Loads and watches the snippets file, reconciling toward the latest desired path and matching options.
/// </summary>
internal sealed class SnippetStore : IDisposable
{
    /// <summary>The snippets file's name in the default location.</summary>
    internal const string FileName = TextExpanderSnippetFileNames.Current;

    /// <summary>Immutable snapshot so the keyboard hook can read without locking.</summary>
    public sealed class Snapshot
    {
        public required Dictionary<string, string> Map { get; init; }

        /// <summary>Gets the suffix index over the triggers.</summary>
        public required TriggerIndex Triggers { get; init; }

        public required int MaxTriggerLength { get; init; }

        /// <summary>Gets the SHA-256 hash of the file the snapshot was read from, or null when there was no file.</summary>
        public byte[]? Hash { get; init; }

        public static readonly Snapshot Empty = new()
        {
            Map = new Dictionary<string, string>(StringComparer.Ordinal),
            Triggers = TriggerIndex.Empty,
            MaxTriggerLength = 0,
        };
    }

    internal enum TransitionStatus
    {
        Succeeded,
        Unchanged,
        Failed,
        Superseded,
    }

    internal readonly record struct TransitionResult(TransitionStatus Status, int Count, string AttemptedPath, Exception? Error, bool HasCurrentState = true)
    {
        public bool Succeeded => Status is TransitionStatus.Succeeded or TransitionStatus.Unchanged;
    }

    internal sealed class TestHooks
    {
        public Action<long>? BeforeWatcherReload { get; init; }

        public Action<long>? AfterWatcherReload { get; init; }

        public Action<long>? BeforeWatcherActivation { get; init; }

        public Action<long>? AfterWatcherHandoffRead { get; init; }

        public Action<long, Action<Exception>>? WatcherErrorHandlerRegistered { get; init; }

        public Action<long, Action>? WatcherFileEventHandlerRegistered { get; init; }
    }

    private sealed record TargetState(long Generation, string FilePath, bool IsDefault, bool CaseSensitive);

    private sealed class WatcherRegistration(long identity, string path, FileSystemWatcher watcher) : IDisposable
    {
        private int _pendingEvent;
        private int _disposed;

        public long Identity => identity;

        public string Path => path;

        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        public bool RecordPendingEvent()
        {
            if (IsDisposed)
            {
                return false;
            }

            Interlocked.Exchange(ref _pendingEvent, 1);
            return !IsDisposed;
        }

        public bool ConsumePendingEvent() => !IsDisposed && Interlocked.Exchange(ref _pendingEvent, 0) != 0;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                Interlocked.Exchange(ref _pendingEvent, 0);
                watcher.Dispose();
            }
        }
    }

    private static readonly TimeSpan DefaultDebounceDelay = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan DefaultRecoveryInterval = TimeSpan.FromSeconds(30);
    private const int DefaultMaxReloadAttempts = 4;

    private readonly object _sync = new();
    private readonly Func<string, byte[]> _readAllBytes;
    private readonly TimeSpan _debounceDelay;
    private readonly TimeSpan _retryDelay;
    private readonly TimeSpan _recoveryInterval;
    private readonly int _maxReloadAttempts;
    private readonly Action<string> _log;
    private readonly TestHooks? _testHooks;
    private readonly HashSet<string> _starterAttempted = new(StringComparer.OrdinalIgnoreCase);

    // Zero-lock reads for the WH_KEYBOARD_LL hook thread and atomic status queries.
    private volatile Snapshot _current = Snapshot.Empty;
    private volatile TargetState _published;
    private volatile bool _hasLoadedState;
    private volatile bool _isWatching;

    // Guarded by _sync; _sync is never held across file I/O, watcher creation/disposal, or Reloaded callbacks.
    private TargetState _desired;
    private bool _watching;
    private WatcherRegistration? _watcher;
    private bool _dirty;
    private bool _reconciling;
    private bool _timerTickActive;
    private int _failureCount;
    private bool _inSlowRecovery;
    private Timer? _timer;
    private bool _timerArmed;
    private long _nextGeneration;
    private long _nextWatcherId;
    private string? _missingFileLogged;
    private bool _disposed;

    public string FilePath => _published.FilePath;

    /// <summary>Gets a value indicating whether the snippets file is the default one, not one the user chose.</summary>
    public bool IsDefaultPath => _published.IsDefault;

    public Snapshot Current => _current;

    public bool HasLoadedState => _hasLoadedState;

    public bool IsWatching => _isWatching;

    /// <summary>Gets a value indicating whether recovery is ticking, which it does only while the store needs it.</summary>
    internal bool IsRecoveryArmed
    {
        get
        {
            lock (_sync)
            {
                return !_disposed
                    && _watching
                    && (_timerArmed || _reconciling || _timerTickActive)
                    && (!IsConvergedLocked() || _inSlowRecovery);
            }
        }
    }

    /// <summary>Raised after a successful background reload. Fires on a thread pool thread.</summary>
    public event Action<int>? Reloaded;

    public SnippetStore(string filePath, bool isDefault = false, bool caseSensitive = true)
        : this(filePath, isDefault, caseSensitive, ReadAllBytesShared, DefaultDebounceDelay, DefaultRetryDelay, DefaultMaxReloadAttempts, message => System.Diagnostics.Trace.TraceWarning(message))
    {
    }

    /// <param name="recoveryInterval">
    /// How often, once watching, to try again to load a snippets file that couldn't be loaded or watched, such as one in
    /// OneDrive before it starts at sign-in, or in a folder that isn't there yet. Thirty seconds when null. Nothing ticks
    /// while the file is loaded and watched.
    /// </param>
    internal SnippetStore(
        string filePath,
        bool isDefault,
        bool caseSensitive,
        Func<string, byte[]> readAllBytes,
        TimeSpan debounceDelay,
        TimeSpan retryDelay,
        int maxReloadAttempts,
        Action<string>? log = null,
        TestHooks? testHooks = null,
        TimeSpan? recoveryInterval = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(readAllBytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(debounceDelay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(retryDelay, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxReloadAttempts, 1);

        var initial = new TargetState(0, filePath, isDefault, caseSensitive);
        _desired = initial;
        _published = initial;
        _readAllBytes = readAllBytes;
        _debounceDelay = debounceDelay;
        _retryDelay = retryDelay;
        _recoveryInterval = recoveryInterval ?? DefaultRecoveryInterval;
        _maxReloadAttempts = maxReloadAttempts;
        _log = log ?? (_ => { });
        _testHooks = testHooks;
    }

    // ── Path resolution ──────────────────────────────────────

    /// <summary>
    /// Resolves the snippets file for a configured file with <see cref="SnippetPathResolution.FromConfiguredPath"/>,
    /// falling back silently to <paramref name="hostDataFolder"/> or <see cref="ResolveDefaultPath"/>.
    /// </summary>
    internal static SnippetPathResolution ResolveConfiguredPathInfo(string? configuredPath, string? hostDataFolder)
    {
        try
        {
            if (SnippetPathResolution.FromConfiguredPath(configuredPath, Environment.ExpandEnvironmentVariables) is { } configured)
            {
                return configured;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
        }

        return new SnippetPathResolution(string.IsNullOrWhiteSpace(hostDataFolder) ? ResolveDefaultPath() : ResolveHostPath(hostDataFolder!), IsDefault: true);
    }

    /// <summary>Resolves the PowerToys per-user snippets file used when no settings path is available.</summary>
    public static string ResolveDefaultPath()
    {
        string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys", "TextExpander");
        Directory.CreateDirectory(appData);
        return SnippetPathResolution.Default(appData).FilePath;
    }

    private static string ResolveHostPath(string hostDataFolder)
    {
        try
        {
            string full = Path.GetFullPath(hostDataFolder);
            Directory.CreateDirectory(full);
            return Path.Combine(full, FileName);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            return ResolveDefaultPath();
        }
    }

    // ── Public transitions ───────────────────────────────────
    public TransitionResult Load() => TransitionTo(filePath: null, isDefault: null, caseSensitive: null, forceReload: true);

    public TransitionResult SetCaseSensitive(bool caseSensitive) => TransitionTo(filePath: null, isDefault: null, caseSensitive: caseSensitive, forceReload: false);

    public TransitionResult Repoint(string newPath, bool isDefault = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newPath);
        return TransitionTo(newPath, isDefault, caseSensitive: null, forceReload: false);
    }

    public TransitionResult StartWatching()
    {
        TargetState target;
        lock (_sync)
        {
            if (_disposed)
            {
                return FailedLocked(_desired.FilePath, new ObjectDisposedException(nameof(SnippetStore)));
            }

            _watching = true;
            if (IsConvergedLocked() && !_dirty)
            {
                return new TransitionResult(TransitionStatus.Unchanged, _current.Map.Count, _published.FilePath, Error: null, _hasLoadedState);
            }

            _failureCount = 0;
            _inSlowRecovery = false;
            target = _desired;
        }

        return ReconcileSynchronous(target);
    }

    /// <summary>Starts watching the snippets file and performs the initial load in a single pass.</summary>
    public TransitionResult StartWatchingAndLoad() => StartWatching();

    internal void ScheduleReload()
    {
        lock (_sync)
        {
            if (!_disposed)
            {
                MarkDirtyLocked(_debounceDelay);
            }
        }
    }

    public void Dispose()
    {
        WatcherRegistration? watcher;
        Timer? timer;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _watching = false;
            _isWatching = false;
            _dirty = false;
            _inSlowRecovery = false;
            _timerArmed = false;
            watcher = _watcher;
            _watcher = null;
            timer = _timer;
            _timer = null;
            Monitor.PulseAll(_sync);
        }

        watcher?.Dispose();
        timer?.Dispose();
    }

    // ── Reconciler ───────────────────────────────────────────
    private TransitionResult TransitionTo(string? filePath, bool? isDefault, bool? caseSensitive, bool forceReload)
    {
        TargetState target;
        lock (_sync)
        {
            string requestedPath = filePath ?? _desired.FilePath;
            if (_disposed)
            {
                return FailedLocked(requestedPath, new ObjectDisposedException(nameof(SnippetStore)));
            }

            bool nextDefault = isDefault ?? _desired.IsDefault;
            bool nextCase = caseSensitive ?? _desired.CaseSensitive;
            if (!forceReload
                && _hasLoadedState
                && !_dirty
                && SameTarget(_published, _desired)
                && _desired.IsDefault == nextDefault
                && _desired.CaseSensitive == nextCase
                && SamePath(_desired.FilePath, requestedPath))
            {
                return new TransitionResult(TransitionStatus.Unchanged, _current.Map.Count, _published.FilePath, Error: null, _hasLoadedState);
            }

            target = new TargetState(++_nextGeneration, requestedPath, nextDefault, nextCase);
            _desired = target;
            _dirty = true;
            _failureCount = 0;
            _inSlowRecovery = false;
            DisarmTimerLocked();
        }

        return ReconcileSynchronous(target);
    }

    private TransitionResult ReconcileSynchronous(TargetState target)
    {
        lock (_sync)
        {
            while (_reconciling && !_disposed)
            {
                Monitor.Wait(_sync);
            }

            if (_disposed)
            {
                return FailedLocked(target.FilePath, new ObjectDisposedException(nameof(SnippetStore)));
            }

            if (_desired.Generation != target.Generation)
            {
                return SupersededLocked(target);
            }

            _reconciling = true;
        }

        return ReconcileOnce(target);
    }

    private void OnTimerTick()
    {
        long hookGeneration;
        lock (_sync)
        {
            if (_disposed || _timerTickActive || _reconciling || !NeedsReconcileLocked())
            {
                return;
            }

            _timerTickActive = true;
            _timerArmed = false;
            hookGeneration = _desired.Generation;
        }

        int? reloadedCount = null;
        try
        {
            _testHooks?.BeforeWatcherReload?.Invoke(hookGeneration);

            TargetState? target = null;
            lock (_sync)
            {
                while (_reconciling && !_disposed)
                {
                    Monitor.Wait(_sync);
                }

                if (!_disposed && NeedsReconcileLocked())
                {
                    target = _desired;
                    _reconciling = true;
                }
            }

            if (target is not null && ReconcileOnce(target) is { Succeeded: true } result)
            {
                reloadedCount = result.Count;
            }
        }
        catch (Exception ex)
        {
            _log($"Text Expander reload failed unexpectedly: {ex.Message}");
        }
        finally
        {
            lock (_sync)
            {
                _timerTickActive = false;
                if (!_disposed && NeedsReconcileLocked() && !_timerArmed && !_reconciling)
                {
                    ArmTimerLocked(_inSlowRecovery ? _recoveryInterval : _debounceDelay);
                }
            }

            try
            {
                if (reloadedCount is int count)
                {
                    Reloaded?.Invoke(count);
                }
            }
            finally
            {
                _testHooks?.AfterWatcherReload?.Invoke(hookGeneration);
            }
        }
    }

    /// <summary>
    /// Performs one off-lock reconcile pass: attaches the watcher for the desired path before reading bytes, skips
    /// JSON re-parsing on unchanged SHA-256 hashes, and commits state atomically under <c>_sync</c>.
    /// </summary>
    private TransitionResult ReconcileOnce(TargetState target)
    {
        bool wantWatch;
        WatcherRegistration? currentWatcher;
        TargetState prevPublished;
        bool prevHasLoaded;
        Snapshot prevSnapshot;
        bool shouldAttemptStarter;

        lock (_sync)
        {
            wantWatch = _watching;
            currentWatcher = _watcher;
            prevPublished = _published;
            prevHasLoaded = _hasLoadedState;
            prevSnapshot = _current;
            shouldAttemptStarter = target.IsDefault && !_starterAttempted.Contains(target.FilePath);
            _dirty = false;
        }

        bool needNewWatcher = wantWatch && (currentWatcher is null || !SamePath(currentWatcher.Path, target.FilePath));
        WatcherRegistration? candidateWatcher = null;
        WatcherRegistration? watcherToDispose = null;
        string? logMessage = null;

        try
        {
            if (target.IsDefault)
            {
                string? defaultDir = Path.GetDirectoryName(target.FilePath);
                if (!string.IsNullOrEmpty(defaultDir))
                {
                    Directory.CreateDirectory(defaultDir);
                }

                if (shouldAttemptStarter)
                {
                    TextExpanderStarter.TryCreateFile(target.FilePath);
                    lock (_sync)
                    {
                        _starterAttempted.Add(target.FilePath);
                    }
                }
            }

            if (needNewWatcher)
            {
                string? dir = Path.GetDirectoryName(target.FilePath);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                {
                    if (!target.IsDefault)
                    {
                        _ = ReadSnippets(target, prevPublished, prevHasLoaded, prevSnapshot);
                    }

                    throw new DirectoryNotFoundException($"The Text Expander snippet folder '{dir}' is not available.");
                }

                candidateWatcher = CreateWatcher(target, dir);
            }

            Snapshot snapshot = ReadSnippets(target, prevPublished, prevHasLoaded, prevSnapshot);

            if (candidateWatcher is not null)
            {
                try
                {
                    _testHooks?.AfterWatcherHandoffRead?.Invoke(target.Generation);
                }
                catch (Exception ex) when (IsLoadError(ex))
                {
                    candidateWatcher.Dispose();
                    candidateWatcher = null;
                    throw;
                }
            }

            lock (_sync)
            {
                if (!CanCommitLocked(target, ref candidateWatcher, out watcherToDispose, out TransitionResult abort))
                {
                    return abort;
                }

                if (AttachWatcherLocked(ref candidateWatcher, out watcherToDispose))
                {
                    _dirty = true;
                }

                _published = target;
                _current = snapshot;
                _hasLoadedState = true;
                _failureCount = 0;

                if (_dirty || !IsConvergedLocked())
                {
                    ArmTimerLocked(_debounceDelay);
                }
                else
                {
                    _inSlowRecovery = false;
                    DisarmTimerLocked();
                }

                EndReconcileLocked();
                return new TransitionResult(TransitionStatus.Succeeded, snapshot.Map.Count, target.FilePath, Error: null, HasCurrentState: true);
            }
        }
        catch (Exception ex) when (IsLoadError(ex) || ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    logMessage = $"Text Expander stopped retrying '{target.FilePath}' because the snippet store was disposed.";
                }

                if (!CanCommitLocked(target, ref candidateWatcher, out watcherToDispose, out TransitionResult abort, ex))
                {
                    return abort;
                }

                // Single-track: keep the prior snapshot live while watching the desired folder so repair activates quickly.
                if (candidateWatcher is not null)
                {
                    _ = AttachWatcherLocked(ref candidateWatcher, out watcherToDispose);
                }
                else if (needNewWatcher && _watcher is not null && !SamePath(_watcher.Path, target.FilePath))
                {
                    watcherToDispose = _watcher;
                    _watcher = null;
                    _isWatching = false;
                }

                logMessage = HandleFailureLocked(target, ex);
                EndReconcileLocked();
                return FailedLocked(target.FilePath, ex);
            }
        }
        catch
        {
            watcherToDispose = candidateWatcher;
            candidateWatcher = null;
            lock (_sync)
            {
                EndReconcileLocked();
            }

            throw;
        }
        finally
        {
            candidateWatcher?.Dispose();
            watcherToDispose?.Dispose();
            if (logMessage is not null)
            {
                _log(logMessage);
            }
        }
    }

    private Snapshot ReadSnippets(TargetState target, TargetState prevPublished, bool prevHasLoaded, Snapshot prevSnapshot)
    {
        string path = target.FilePath;
        byte[] bytes;
        try
        {
            bytes = _readAllBytes(path);
        }
        catch (Exception ex) when (!target.IsDefault && ex is FileNotFoundException or DirectoryNotFoundException)
        {
            bool shouldLog;
            lock (_sync)
            {
                shouldLog = !SamePath(_missingFileLogged, path);
                _missingFileLogged = path;
            }

            if (shouldLog)
            {
                _log($"Text Expander has no snippets until the snippets file '{path}' is there: {ex.Message}");
            }

            return BuildSnapshot(new Dictionary<string, string>(target.CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase), target.CaseSensitive, hash: null);
        }

        lock (_sync)
        {
            _missingFileLogged = null;
        }

        byte[] hash = SHA256.HashData(bytes);
        if (prevHasLoaded
            && prevSnapshot.Hash is { } loadedHash
            && loadedHash.AsSpan().SequenceEqual(hash)
            && prevPublished.CaseSensitive == target.CaseSensitive
            && SamePath(prevPublished.FilePath, path))
        {
            return prevSnapshot;
        }

        return BuildSnapshot(Parse(bytes, target.CaseSensitive), target.CaseSensitive, hash);
    }

    private WatcherRegistration CreateWatcher(TargetState target, string dir)
    {
        FileSystemWatcher? fileWatcher = null;
        WatcherRegistration? registration = null;
        try
        {
            string fileName = Path.GetFileName(target.FilePath);
            fileWatcher = new FileSystemWatcher(dir)
            {
                Filter = "*",
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                IncludeSubdirectories = false,
            };

            long watcherId;
            lock (_sync)
            {
                watcherId = ++_nextWatcherId;
            }

            registration = new WatcherRegistration(watcherId, target.FilePath, fileWatcher);
            WatcherRegistration captured = registration;

            // Callbacks capture only the file name and registration, never any Snapshot.
            void OnEvent() => OnWatcherEvent(captured);
            void OnPathEvent(object sender, FileSystemEventArgs e)
            {
                _ = sender;
                if (SamePath(fileName, e.Name) || (e is RenamedEventArgs renamed && SamePath(fileName, renamed.OldName)))
                {
                    OnEvent();
                }
            }

            Action<Exception> onError = error => OnWatcherError(captured, error);
            fileWatcher.Changed += OnPathEvent;
            fileWatcher.Created += OnPathEvent;
            fileWatcher.Deleted += OnPathEvent;
            fileWatcher.Renamed += OnPathEvent;
            fileWatcher.Error += (_, e) => onError(e.GetException());

            _testHooks?.WatcherErrorHandlerRegistered?.Invoke(target.Generation, onError);
            _testHooks?.WatcherFileEventHandlerRegistered?.Invoke(captured.Identity, OnEvent);
            _testHooks?.BeforeWatcherActivation?.Invoke(target.Generation);

            lock (_sync)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
            }

            fileWatcher.EnableRaisingEvents = true;
            return registration;
        }
        catch (Exception ex) when (IsLoadError(ex) || ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            registration?.Dispose();
            fileWatcher?.Dispose();
            _log($"Text Expander could not watch '{target.FilePath}': {ex.Message}");
            throw;
        }
    }

    private void OnWatcherEvent(WatcherRegistration registration)
    {
        if (registration.IsDisposed)
        {
            return;
        }

        lock (_sync)
        {
            if (_disposed || registration.IsDisposed)
            {
                return;
            }

            if (!ReferenceEquals(_watcher, registration))
            {
                _ = registration.RecordPendingEvent();
                return;
            }

            MarkDirtyLocked(_debounceDelay);
        }
    }

    private void OnWatcherError(WatcherRegistration registration, Exception error)
    {
        string? logMessage = null;
        lock (_sync)
        {
            if (_disposed || !ReferenceEquals(_watcher, registration))
            {
                return;
            }

            _watcher = null;
            _isWatching = false;
            if (_watching)
            {
                TimeSpan delay = _maxReloadAttempts > 1 ? _retryDelay : _recoveryInterval;
                MarkDirtyLocked(delay);
                _inSlowRecovery = _maxReloadAttempts <= 1;
                logMessage = FormatFailureLog(_desired.FilePath, attempt: 1, error, delay);
            }
        }

        registration.Dispose();
        _log($"Text Expander stopped watcher {registration.Identity}: {error.Message}");
        if (logMessage is not null)
        {
            _log(logMessage);
        }
    }

    // ── State & timer helpers (called under _sync) ───────────
    private bool CanCommitLocked(TargetState target, ref WatcherRegistration? candidateWatcher, out WatcherRegistration? watcherToDispose, out TransitionResult abort, Exception? failure = null)
    {
        watcherToDispose = null;
        if (_disposed)
        {
            watcherToDispose = candidateWatcher;
            candidateWatcher = null;
            EndReconcileLocked();
            abort = FailedLocked(target.FilePath, failure ?? new ObjectDisposedException(nameof(SnippetStore)));
            return false;
        }

        if (_desired.Generation != target.Generation)
        {
            watcherToDispose = candidateWatcher;
            candidateWatcher = null;
            EndReconcileLocked();
            abort = SupersededLocked(target);
            return false;
        }

        abort = default;
        return true;
    }

    private bool AttachWatcherLocked(ref WatcherRegistration? candidateWatcher, out WatcherRegistration? watcherToDispose)
    {
        watcherToDispose = null;
        if (candidateWatcher is null)
        {
            return false;
        }

        WatcherRegistration candidate = candidateWatcher;
        candidateWatcher = null;
        if (!_watching)
        {
            watcherToDispose = candidate;
            return false;
        }

        watcherToDispose = _watcher;
        _watcher = candidate;
        _isWatching = true;
        return candidate.ConsumePendingEvent();
    }

    private void EndReconcileLocked()
    {
        _reconciling = false;
        Monitor.PulseAll(_sync);
    }

    private void MarkDirtyLocked(TimeSpan delay)
    {
        _dirty = true;
        _failureCount = 0;
        _inSlowRecovery = false;
        if (!_reconciling && !_timerTickActive)
        {
            ArmTimerLocked(delay);
        }
    }

    private string? HandleFailureLocked(TargetState target, Exception error)
    {
        _failureCount++;
        if (_failureCount < _maxReloadAttempts)
        {
            _dirty = true;
            ArmTimerLocked(_retryDelay);
            return FormatFailureLog(target.FilePath, _failureCount, error, _retryDelay);
        }

        if (_watching)
        {
            bool enteringSlowRecovery = !_inSlowRecovery;
            _inSlowRecovery = true;
            _dirty = true;
            ArmTimerLocked(_recoveryInterval);
            return enteringSlowRecovery && error is not DirectoryNotFoundException
                ? FormatFailureLog(target.FilePath, _maxReloadAttempts, error, _recoveryInterval)
                : null;
        }

        _dirty = false;
        DisarmTimerLocked();
        return FormatFailureLog(target.FilePath, _failureCount, error, retryDelay: null);
    }

    private void ArmTimerLocked(TimeSpan delay)
    {
        if (_disposed)
        {
            return;
        }

        _timer ??= new Timer(_ => OnTimerTick(), null, Timeout.Infinite, Timeout.Infinite);
        _timer.Change(delay, Timeout.InfiniteTimeSpan);
        _timerArmed = true;
    }

    private void DisarmTimerLocked()
    {
        _timerArmed = false;
        _timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    private bool IsConvergedLocked()
        => _hasLoadedState
            && SameTarget(_published, _desired)
            && (!_watching || (_watcher is not null && SamePath(_watcher.Path, _desired.FilePath)));

    private bool NeedsReconcileLocked() => !_disposed && (_dirty || !IsConvergedLocked());

    private TransitionResult FailedLocked(string attemptedPath, Exception error)
        => new(TransitionStatus.Failed, _current.Map.Count, attemptedPath, error, _hasLoadedState);

    private TransitionResult SupersededLocked(TargetState target)
        => new(TransitionStatus.Superseded, _current.Map.Count, target.FilePath, new OperationCanceledException($"Text Expander snippet transition {target.Generation} was superseded."), _hasLoadedState);

    private string FormatFailureLog(string attemptedPath, int attempt, Exception error, TimeSpan? retryDelay)
    {
        string action = retryDelay.HasValue
            ? string.Create(CultureInfo.InvariantCulture, $"Retrying in {retryDelay.Value.TotalMilliseconds:0} ms.")
            : "Stopped retrying until the configuration changes.";
        return string.Create(CultureInfo.InvariantCulture, $"Text Expander could not update '{attemptedPath}' (attempt {attempt} of {_maxReloadAttempts}): {error.Message} {action}");
    }

    // ── Parsing & I/O helpers ────────────────────────────────
    private static bool SameTarget(TargetState first, TargetState second)
        => first.IsDefault == second.IsDefault && first.CaseSensitive == second.CaseSensitive && SamePath(first.FilePath, second.FilePath);

    private static bool SamePath(string? first, string? second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static bool IsLoadError(Exception ex)
        => ex is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or ArgumentException or NotSupportedException or PathTooLongException;

    private static Snapshot BuildSnapshot(Dictionary<string, string> map, bool caseSensitive, byte[]? hash)
    {
        var index = TriggerIndex.Build(map.Keys, caseSensitive);
        return new Snapshot { Map = map, Triggers = index, MaxTriggerLength = index.MaxTriggerLength, Hash = hash };
    }

    /// <summary>Reads with permissive sharing so an open editor does not block us.</summary>
    private static byte[] ReadAllBytesShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > Array.MaxLength)
        {
            throw new IOException($"The snippets file '{path}' is too large to read.");
        }

        // A file still being written can end before its length said, which throws EndOfStreamException, an IOException.
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>
    /// Reads a snippets file (<see cref="SnippetFile.Read"/>) into the runtime map, where the last of two snippets with
    /// the same trigger wins.
    /// </summary>
    internal static Dictionary<string, string> Parse(ReadOnlySpan<byte> utf8Json, bool caseSensitive = true)
    {
        var result = new Dictionary<string, string>(caseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        foreach (SnippetFile.Entry entry in SnippetFile.Read(utf8Json).Snippets)
        {
            result.Remove(entry.Trigger);
            result[entry.Trigger] = entry.Replacement;
        }

        return result;
    }
}
