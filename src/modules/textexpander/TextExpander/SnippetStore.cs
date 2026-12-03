// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security;
using System.Security.Cryptography;

using Microsoft.PowerToys.InputEngine;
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

    private sealed record TargetState(long Generation, string FilePath, bool IsDefault, bool CaseSensitive);

    private sealed class WatcherEntry(string path, DebouncedFileWatcher watcher) : IDisposable
    {
        public string Path => path;

        public DebouncedFileWatcher Watcher => watcher;

        public void Dispose() => watcher.Dispose();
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
    private readonly HashSet<string> _starterAttempted = new(StringComparer.OrdinalIgnoreCase);

    // Zero-lock reads for the WH_KEYBOARD_LL hook thread and atomic status queries.
    private volatile Snapshot _current = Snapshot.Empty;
    private volatile TargetState _published;
    private volatile bool _hasLoadedState;
    private volatile WatcherEntry? _activeWatcher;

    // Guarded by _sync; _sync is never held across file I/O, watcher creation/disposal, or Reloaded callbacks.
    private TargetState _desired;
    private bool _watching;
    private WatcherEntry? _watcher;
    private DebouncedFileWatcher? _attachingWatcher;
    private bool _dirty;
    private bool _reconciling;
    private bool _backgroundTickActive;
    private int _failureCount;
    private bool _inSlowRecovery;
    private Timer? _timer;
    private bool _timerArmed;
    private long _nextGeneration;
    private string? _missingFileLogged;
    private bool _disposed;

    public string FilePath => _published.FilePath;

    /// <summary>Gets a value indicating whether the snippets file is the default one, not one the user chose.</summary>
    public bool IsDefaultPath => _published.IsDefault;

    public Snapshot Current => _current;

    public bool HasLoadedState => _hasLoadedState;

    public bool IsWatching => _activeWatcher?.Watcher.IsWatching ?? false;

    /// <summary>Gets a value indicating whether recovery is ticking, which it does only while the store needs it.</summary>
    internal bool IsRecoveryArmed
    {
        get
        {
            lock (_sync)
            {
                if (_disposed || !_watching)
                {
                    return false;
                }

                if (_watcher is { Watcher: { IsWatching: false, IsTimerArmed: true } })
                {
                    return true;
                }

                return (_timerArmed || _reconciling || _backgroundTickActive)
                    && (!IsConvergedLocked() || _inSlowRecovery);
            }
        }
    }

    /// <summary>Raised after a successful background reload. Fires on a thread pool thread.</summary>
    public event Action<int>? Reloaded;

    public SnippetStore(string filePath, bool isDefault = false, bool caseSensitive = true)
        : this(filePath, isDefault, caseSensitive, SharedFileIO.ReadAllBytesShared, DefaultDebounceDelay, DefaultRetryDelay, DefaultMaxReloadAttempts, message => Trace.TraceWarning(message))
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

    /// <summary>Atomically updates the desired snippet file path, default flag, and optional case-sensitivity in a single reconcile pass.</summary>
    public TransitionResult Configure(string filePath, bool isDefault, bool? caseSensitive = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return TransitionTo(filePath, isDefault, caseSensitive, forceReload: false);
    }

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
        WatcherEntry? watcher;
        Timer? timer;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _watching = false;
            _dirty = false;
            _inSlowRecovery = false;
            _timerArmed = false;
            _attachingWatcher = null;
            watcher = _watcher;
            _watcher = null;
            _activeWatcher = null;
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
                && SamePath(_desired.FilePath, requestedPath)
                && (!_watching || (_watcher is { Watcher.IsWatching: true } && SamePath(_watcher.Path, requestedPath))))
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

    private void OnTimerTick() => RunBackgroundReconcile();

    private void RunBackgroundReconcile()
    {
        lock (_sync)
        {
            if (_disposed || _backgroundTickActive || _reconciling || !NeedsReconcileLocked())
            {
                return;
            }

            _backgroundTickActive = true;
            _timerArmed = false;
        }

        int? reloadedCount = null;
        try
        {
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
                _backgroundTickActive = false;
                if (!_disposed && NeedsReconcileLocked() && !_timerArmed && !_reconciling)
                {
                    ArmTimerLocked(_inSlowRecovery ? _recoveryInterval : _debounceDelay);
                }
            }

            if (reloadedCount is int count)
            {
                Reloaded?.Invoke(count);
            }
        }
    }

    /// <summary>
    /// Performs one off-lock reconcile pass: attaches the <see cref="DebouncedFileWatcher"/> for the desired path before
    /// reading bytes, skips JSON re-parsing on unchanged SHA-256 hashes, commits <see cref="Snapshot.Empty"/> when a
    /// custom folder is missing while keeping slow recovery active, and commits state atomically under <c>_sync</c>.
    /// </summary>
    private TransitionResult ReconcileOnce(TargetState target)
    {
        bool wantWatch;
        WatcherEntry? currentWatcher;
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

        bool needNewWatcher = wantWatch && (currentWatcher is null || !currentWatcher.Watcher.IsWatching || !SamePath(currentWatcher.Path, target.FilePath));
        WatcherEntry? candidateWatcher = null;
        WatcherEntry? watcherToDispose = null;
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
                string fileName = Path.GetFileName(target.FilePath);
                if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(fileName))
                {
                    throw new DirectoryNotFoundException($"The Text Expander snippet folder '{dir}' is not available.");
                }

                candidateWatcher = CreateAndStartWatcher(target, dir, fileName);

                // If a custom snippet directory does not exist, commit Snapshot.Empty immediately so stale triggers
                // from a previous library never remain active, while keeping DebouncedFileWatcher's slow recovery running.
                if (!Directory.Exists(dir) && !target.IsDefault)
                {
                    var missingDirError = new DirectoryNotFoundException($"The Text Expander snippet folder '{dir}' is not available.");
                    LogMissingFileOnce(target.FilePath, missingDirError);

                    lock (_sync)
                    {
                        if (!CanCommitLocked(target, ref candidateWatcher, out watcherToDispose, out TransitionResult abort, missingDirError))
                        {
                            return abort;
                        }

                        AttachWatcherLocked(ref candidateWatcher, out watcherToDispose);
                        _published = target;
                        _current = Snapshot.Empty;
                        _hasLoadedState = true;
                        _failureCount = 0;
                        _inSlowRecovery = true;
                        DisarmTimerLocked();
                        EndReconcileLocked();
                        return FailedLocked(target.FilePath, missingDirError);
                    }
                }
            }

            Snapshot snapshot = ReadSnippets(target, prevPublished, prevHasLoaded, prevSnapshot);

            lock (_sync)
            {
                if (!CanCommitLocked(target, ref candidateWatcher, out watcherToDispose, out TransitionResult abort))
                {
                    return abort;
                }

                AttachWatcherLocked(ref candidateWatcher, out watcherToDispose);

                _published = target;
                _current = snapshot;
                _hasLoadedState = true;
                _failureCount = 0;

                if (_dirty)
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
        catch (Exception ex) when (IsLoadError(ex) || ex is Win32Exception or InvalidOperationException)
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
                    AttachWatcherLocked(ref candidateWatcher, out watcherToDispose);
                }
                else if (needNewWatcher && _watcher is not null && !SamePath(_watcher.Path, target.FilePath))
                {
                    watcherToDispose = _watcher;
                    _watcher = null;
                    _activeWatcher = null;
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
                _attachingWatcher = null;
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
            LogMissingFileOnce(path, ex);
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

    private void LogMissingFileOnce(string path, Exception ex)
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
    }

    private WatcherEntry CreateAndStartWatcher(TargetState target, string dir, string fileName)
    {
        int debounceMs = (int)Math.Clamp(_debounceDelay.TotalMilliseconds, 0, int.MaxValue);
        int recoveryMs = (int)Math.Clamp(_recoveryInterval.TotalMilliseconds, 1, int.MaxValue);

        DebouncedFileWatcher? watcher = null;
        try
        {
            DebouncedFileWatcher? captured = null;
            watcher = new DebouncedFileWatcher(
                dir,
                new[] { fileName },
                onChanged: () => OnWatcherChanged(captured!),
                debounceMs: debounceMs,
                slowRecoveryMs: recoveryMs,
                onError: error => _log($"Text Expander watcher error for '{target.FilePath}': {error.Message}"),
                startSlowRecoveryWhenMissing: true);
            captured = watcher;

            lock (_sync)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _attachingWatcher = watcher;
            }

            watcher.Start();
            var entry = new WatcherEntry(target.FilePath, watcher);
            watcher = null;
            return entry;
        }
        finally
        {
            if (watcher is not null)
            {
                lock (_sync)
                {
                    if (ReferenceEquals(_attachingWatcher, watcher))
                    {
                        _attachingWatcher = null;
                    }
                }

                watcher.Dispose();
            }
        }
    }

    private void OnWatcherChanged(DebouncedFileWatcher source)
    {
        bool runNow;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            if (!ReferenceEquals(_watcher?.Watcher, source) && !ReferenceEquals(_attachingWatcher, source))
            {
                return;
            }

            _dirty = true;
            _failureCount = 0;
            _inSlowRecovery = false;
            runNow = !_reconciling && !_backgroundTickActive && ReferenceEquals(_watcher?.Watcher, source);
        }

        if (runNow)
        {
            RunBackgroundReconcile();
        }
    }

    // ── State & timer helpers (called under _sync) ───────────
    private bool CanCommitLocked(TargetState target, ref WatcherEntry? candidateWatcher, out WatcherEntry? watcherToDispose, out TransitionResult abort, Exception? failure = null)
    {
        watcherToDispose = null;
        _attachingWatcher = null;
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

    private void AttachWatcherLocked(ref WatcherEntry? candidateWatcher, out WatcherEntry? watcherToDispose)
    {
        watcherToDispose = null;
        if (candidateWatcher is null)
        {
            return;
        }

        WatcherEntry candidate = candidateWatcher;
        candidateWatcher = null;
        if (!_watching)
        {
            watcherToDispose = candidate;
            return;
        }

        watcherToDispose = _watcher;
        _watcher = candidate;
        _activeWatcher = candidate;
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
        if (!_reconciling && !_backgroundTickActive)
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
        _ = _timer.Change(delay, Timeout.InfiniteTimeSpan);
        _timerArmed = true;
    }

    private void DisarmTimerLocked()
    {
        _timerArmed = false;
        _ = _timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    private bool IsConvergedLocked()
        => _hasLoadedState
            && SameTarget(_published, _desired)
            && (!_watching || (_watcher is { Watcher.IsWatching: true } && SamePath(_watcher.Path, _desired.FilePath)));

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
        => ex is IOException or UnauthorizedAccessException or SecurityException
            or ArgumentException or NotSupportedException or PathTooLongException;

    private static Snapshot BuildSnapshot(Dictionary<string, string> map, bool caseSensitive, byte[]? hash)
    {
        var index = TriggerIndex.Build(map.Keys, caseSensitive);
        return new Snapshot { Map = map, Triggers = index, MaxTriggerLength = index.MaxTriggerLength, Hash = hash };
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
