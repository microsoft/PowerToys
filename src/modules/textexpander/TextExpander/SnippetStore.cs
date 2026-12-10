// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using Microsoft.PowerToys.TextExpander.Storage;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Loads and watches the snippets file, reconciling toward the latest desired path and matching options.
/// </summary>
internal sealed class SnippetStore : IDisposable
{
    /// <summary>Immutable snapshot so the keyboard hook can read without locking.</summary>
    public sealed class Snapshot
    {
        public required Dictionary<string, string> Map { get; init; }

        /// <summary>Gets the suffix index over the triggers.</summary>
        public required TriggerIndex Triggers { get; init; }

        public required int MaxTriggerLength { get; init; }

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
    }

    internal readonly record struct TransitionResult(TransitionStatus Status, int Count, string AttemptedPath, Exception? Error)
    {
        public bool Succeeded => Status is TransitionStatus.Succeeded or TransitionStatus.Unchanged;
    }

    private sealed record TargetState(string FilePath, bool IsDefault, bool CaseSensitive);

    private const int DefaultMaxReloadAttempts = 4;
    private static readonly TimeSpan DefaultDebounceDelay = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan DefaultRecoveryInterval = TimeSpan.FromSeconds(30);

    // Lock order: _reloadLock may acquire _stateLock, never the reverse.
    // _stateLock is never held across file I/O, watcher creation/disposal, or Reloaded callbacks.
    private readonly object _stateLock = new();
    private readonly object _reloadLock = new();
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
    private volatile bool _isWatching;

    // Guarded by _stateLock.
    private TargetState _desired;
    private bool _watching;
    private FileSystemWatcher? _watcher;
    private string? _watcherPath;
    private SingleFileWatcher.FileStamp _uncObservedStamp;
    private bool _dirty;
    private bool _reloading;
    private int _failureCount;
    private bool _inSlowRecovery;
    private Timer? _timer;
    private bool _timerArmed;
    private string? _missingFileLogged;
    private bool _disposed;

    public string FilePath => _published.FilePath;

    /// <summary>Gets a value indicating whether the snippets file is the default one, not one the user chose.</summary>
    public bool IsDefaultPath => _published.IsDefault;

    /// <summary>Gets a value indicating whether trigger matching is currently case-sensitive.</summary>
    public bool CaseSensitive => _published.CaseSensitive;

    public Snapshot Current => _current;

    public bool HasLoadedState => _hasLoadedState;

    public bool IsWatching => _isWatching;

    /// <summary>Gets a value indicating whether recovery is ticking, which it does only while the store needs it.</summary>
    internal bool IsRecoveryArmed
    {
        get
        {
            lock (_stateLock)
            {
                return !_disposed && _watching && (_timerArmed || _reloading) && (!IsConvergedLocked() || _inSlowRecovery);
            }
        }
    }

    /// <summary>Raised after a successful background reload. Fires on a thread pool thread.</summary>
    public event Action<int>? Reloaded;

    public SnippetStore(string filePath, bool isDefault = false, bool caseSensitive = true)
        : this(filePath, isDefault, caseSensitive, SnippetFile.ReadAllBytesShared, DefaultDebounceDelay, DefaultRetryDelay, DefaultMaxReloadAttempts, static message => System.Diagnostics.Trace.TraceWarning(message))
    {
    }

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

        var initial = new TargetState(filePath, isDefault, caseSensitive);
        _desired = initial;
        _published = initial;
        _readAllBytes = readAllBytes;
        _debounceDelay = debounceDelay;
        _retryDelay = retryDelay;
        _recoveryInterval = recoveryInterval ?? DefaultRecoveryInterval;
        _maxReloadAttempts = maxReloadAttempts;
        _log = log ?? (_ => { });
    }

    /// <summary>
    /// Resolves the snippets file for a configured file with <see cref="SnippetPathResolution.FromConfiguredPath"/>,
    /// falling back silently to <paramref name="hostDataFolder"/> or <see cref="ResolveDefaultPath"/>.
    /// </summary>
    internal static SnippetPathResolution ResolveConfiguredPathInfo(string? configuredPath, string? hostDataFolder)
        => SnippetPathResolution.FromConfiguredPath(configuredPath)
            ?? new SnippetPathResolution(string.IsNullOrWhiteSpace(hostDataFolder) ? ResolveDefaultPath() : ResolveHostPath(hostDataFolder!), IsDefault: true);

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
            return SnippetPathResolution.Default(full).FilePath;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            return ResolveDefaultPath();
        }
    }

    public TransitionResult Load() => BeginSyncTransition(filePath: null, isDefault: false, caseSensitive: null, enableWatch: false, force: true);

    /// <summary>Updates the target file path, default-path flag, and optional case-sensitivity in a single load pass.</summary>
    public TransitionResult Configure(string filePath, bool isDefault = false, bool? caseSensitive = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return BeginSyncTransition(filePath, isDefault, caseSensitive, enableWatch: false, force: false);
    }

    /// <summary>Starts watching the snippets file and performs the initial load in a single pass.</summary>
    public TransitionResult StartWatching() => BeginSyncTransition(filePath: null, isDefault: false, caseSensitive: null, enableWatch: true, force: false);

    internal void ScheduleReload()
    {
        lock (_stateLock)
        {
            if (!_disposed)
            {
                MarkDirtyLocked(_debounceDelay);
            }
        }
    }

    public void Dispose()
    {
        FileSystemWatcher? watcher;
        Timer? timer;
        lock (_stateLock)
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
            _watcherPath = null;
            timer = _timer;
            _timer = null;
        }

        watcher?.Dispose();
        timer?.Dispose();
    }

    private TransitionResult BeginSyncTransition(string? filePath, bool isDefault, bool? caseSensitive, bool enableWatch, bool force)
    {
        lock (_stateLock)
        {
            if (_disposed)
            {
                return FailedLocked(filePath ?? _desired.FilePath, new ObjectDisposedException(nameof(SnippetStore)));
            }

            if (filePath is not null)
            {
                var next = new TargetState(filePath, isDefault, caseSensitive ?? _desired.CaseSensitive);
                if (!force && !_dirty && SameTarget(_desired, next) && IsConvergedLocked())
                {
                    return UnchangedLocked();
                }

                _desired = next;
                _dirty = true;
            }
            else if (enableWatch)
            {
                _watching = true;
                if (!force && !_dirty && IsConvergedLocked())
                {
                    return UnchangedLocked();
                }
            }
            else
            {
                _dirty = true;
            }

            _failureCount = 0;
            _inSlowRecovery = false;
            DisarmTimerLocked();
        }

        return Reconcile(fromTimer: false);
    }

    private void OnTimerTick()
    {
        string? uncCheckPath = null;
        SingleFileWatcher.FileStamp uncLastStamp = default;
        lock (_stateLock)
        {
            _timerArmed = false;
            if (_disposed || _reloading)
            {
                return;
            }

            if (!NeedsReconcileLocked())
            {
                if (!_watching || !SingleFileWatcher.IsUncPath(_desired.FilePath))
                {
                    return;
                }

                uncCheckPath = _desired.FilePath;
                uncLastStamp = _uncObservedStamp;
            }
        }

        if (uncCheckPath is not null)
        {
            SingleFileWatcher.FileStamp observed = SingleFileWatcher.TryObserve(uncCheckPath);
            lock (_stateLock)
            {
                if (_disposed || !_watching || !SamePath(_desired.FilePath, uncCheckPath))
                {
                    return;
                }

                if (observed == uncLastStamp)
                {
                    if (!_reloading && !_timerArmed)
                    {
                        ArmTimerLocked(_recoveryInterval);
                    }

                    return;
                }

                _uncObservedStamp = observed;
                _dirty = true;
            }
        }

        try
        {
            TransitionResult result = Reconcile(fromTimer: true);
            if (result.Status == TransitionStatus.Succeeded)
            {
                Reloaded?.Invoke(result.Count);
            }
        }
        catch (Exception ex)
        {
            _log($"Text Expander reload failed unexpectedly: {ex.Message}");
        }
    }

    private TransitionResult Reconcile(bool fromTimer)
    {
        lock (_reloadLock)
        {
            TargetState target;
            bool needNewWatcher;
            bool createStarter;
            lock (_stateLock)
            {
                if (_disposed)
                {
                    return FailedLocked(_desired.FilePath, new ObjectDisposedException(nameof(SnippetStore)));
                }

                if (fromTimer && !NeedsReconcileLocked())
                {
                    return UnchangedLocked();
                }

                target = _desired;
                needNewWatcher = _watching && (_watcher is null || !SamePath(_watcherPath, target.FilePath));
                createStarter = target.IsDefault && !_starterAttempted.Contains(target.FilePath);
                _dirty = false;
                _reloading = true;
            }

            string? logMessage = null;
            TimeSpan? retryDelay = null;
            try
            {
                if (target.IsDefault)
                {
                    EnsureDefaultFolderAndStarter(target.FilePath, createStarter);
                }

                if (needNewWatcher && !MountWatcher(target.FilePath))
                {
                    lock (_stateLock)
                    {
                        return _disposed
                            ? FailedLocked(target.FilePath, new ObjectDisposedException(nameof(SnippetStore)))
                            : UnchangedLocked();
                    }
                }

                Snapshot snapshot = ReadSnippets(target);
                SingleFileWatcher.FileStamp observedStamp = SingleFileWatcher.IsUncPath(target.FilePath)
                    ? SingleFileWatcher.TryObserve(target.FilePath)
                    : default;

                lock (_stateLock)
                {
                    if (_disposed)
                    {
                        return FailedLocked(target.FilePath, new ObjectDisposedException(nameof(SnippetStore)));
                    }

                    if (!SameTarget(_desired, target))
                    {
                        return UnchangedLocked();
                    }

                    _published = target;
                    _current = snapshot;
                    _uncObservedStamp = observedStamp;
                    _hasLoadedState = true;
                    _failureCount = 0;
                    if (!_dirty && IsConvergedLocked())
                    {
                        _inSlowRecovery = false;
                        if (_watching && SingleFileWatcher.IsUncPath(target.FilePath))
                        {
                            ArmTimerLocked(_recoveryInterval);
                        }
                        else
                        {
                            DisarmTimerLocked();
                        }
                    }

                    return new TransitionResult(TransitionStatus.Succeeded, snapshot.Map.Count, target.FilePath, Error: null);
                }
            }
            catch (Exception ex) when (IsLoadError(ex) || ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                lock (_stateLock)
                {
                    if (_disposed)
                    {
                        logMessage = $"Text Expander stopped retrying '{target.FilePath}' because the snippet store was disposed.";
                    }
                    else if (SameTarget(_desired, target) && !_dirty)
                    {
                        (logMessage, retryDelay) = HandleFailureLocked(target, ex);
                    }

                    return FailedLocked(target.FilePath, ex);
                }
            }
            finally
            {
                lock (_stateLock)
                {
                    _reloading = false;
                    if (!_disposed && !_timerArmed)
                    {
                        if (NeedsReconcileLocked())
                        {
                            TimeSpan delay = _failureCount > 0 && retryDelay.HasValue
                                ? retryDelay.Value
                                : _inSlowRecovery ? _recoveryInterval : _debounceDelay;
                            ArmTimerLocked(delay);
                        }
                        else if (_watching && SingleFileWatcher.IsUncPath(_desired.FilePath))
                        {
                            ArmTimerLocked(_recoveryInterval);
                        }
                    }
                }

                if (logMessage is not null)
                {
                    _log(logMessage);
                }
            }
        }
    }

    private void EnsureDefaultFolderAndStarter(string filePath, bool createStarter)
    {
        string? defaultDir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(defaultDir))
        {
            Directory.CreateDirectory(defaultDir);
        }

        if (createStarter)
        {
            TextExpanderStarter.TryCreateFile(filePath);
            lock (_stateLock)
            {
                _starterAttempted.Add(filePath);
            }
        }
    }

    private bool MountWatcher(string filePath)
    {
        string? dir = Path.GetDirectoryName(filePath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            FileSystemWatcher? stale = null;
            lock (_stateLock)
            {
                if (_watcher is not null && !SamePath(_watcherPath, filePath))
                {
                    stale = _watcher;
                    _watcher = null;
                    _watcherPath = null;
                    _isWatching = false;
                }
            }

            stale?.Dispose();
            throw new DirectoryNotFoundException($"The Text Expander snippet folder '{dir}' is not available.");
        }

        // Publish before enabling so events or watcher errors arriving immediately after EnableRaisingEvents
        // already match ReferenceEquals(_watcher, watcher), and mount before reading so concurrent writes set _dirty.
        FileSystemWatcher created = CreateWatcher(filePath);
        FileSystemWatcher? toDispose;
        bool mounted = false;
        lock (_stateLock)
        {
            if (_disposed || !_watching || !SamePath(_desired.FilePath, filePath))
            {
                toDispose = created;
            }
            else
            {
                toDispose = _watcher;
                _watcher = created;
                _watcherPath = filePath;
                _isWatching = true;
                mounted = true;
            }
        }

        toDispose?.Dispose();
        if (!mounted)
        {
            return false;
        }

        try
        {
            created.EnableRaisingEvents = true;
            return true;
        }
        catch (Exception ex) when (IsLoadError(ex) || ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            bool disposeHere = false;
            bool disposed;
            lock (_stateLock)
            {
                disposed = _disposed;
                if (ReferenceEquals(_watcher, created))
                {
                    _watcher = null;
                    _watcherPath = null;
                    _isWatching = false;
                    disposeHere = true;
                }
            }

            if (disposeHere)
            {
                created.Dispose();
            }

            if (disposed)
            {
                return false;
            }

            _log($"Text Expander could not watch '{filePath}': {ex.Message}");
            throw;
        }
    }

    private Snapshot ReadSnippets(TargetState target)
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
            lock (_stateLock)
            {
                shouldLog = !SamePath(_missingFileLogged, path);
                _missingFileLogged = path;
            }

            if (shouldLog)
            {
                _log($"Text Expander has no snippets until the snippets file '{path}' is there: {ex.Message}");
            }

            return BuildSnapshot(new Dictionary<string, string>(target.CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase), target.CaseSensitive);
        }

        lock (_stateLock)
        {
            _missingFileLogged = null;
        }

        return BuildSnapshot(Parse(bytes, target.CaseSensitive), target.CaseSensitive);
    }

    private FileSystemWatcher CreateWatcher(string filePath)
    {
        try
        {
            return SingleFileWatcher.CreateNativeWatcher(
                filePath,
                watcher =>
                {
                    lock (_stateLock)
                    {
                        if (!_disposed && ReferenceEquals(_watcher, watcher))
                        {
                            MarkDirtyLocked(_debounceDelay);
                        }
                    }
                },
                OnWatcherError);
        }
        catch (Exception ex) when (IsLoadError(ex) || ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _log($"Text Expander could not watch '{filePath}': {ex.Message}");
            throw;
        }
    }

    private void OnWatcherError(FileSystemWatcher watcher, Exception error)
    {
        string? logMessage = null;
        lock (_stateLock)
        {
            if (_disposed || !ReferenceEquals(_watcher, watcher))
            {
                return;
            }

            _watcher = null;
            _watcherPath = null;
            _isWatching = false;
            if (_watching)
            {
                TimeSpan delay = _maxReloadAttempts > 1 ? _retryDelay : _recoveryInterval;
                MarkDirtyLocked(delay);
                _inSlowRecovery = _maxReloadAttempts <= 1;
                logMessage = FormatFailureLog(_desired.FilePath, attempt: 1, error, delay);
            }
        }

        watcher.Dispose();
        _log($"Text Expander stopped snippet watcher: {error.Message}");
        if (logMessage is not null)
        {
            _log(logMessage);
        }
    }

    private void MarkDirtyLocked(TimeSpan delay)
    {
        _dirty = true;
        _failureCount = 0;
        _inSlowRecovery = false;
        if (!_reloading)
        {
            ArmTimerLocked(delay);
        }
    }

    private (string? Log, TimeSpan? RetryDelay) HandleFailureLocked(TargetState target, Exception error)
    {
        _failureCount++;
        if (_failureCount < _maxReloadAttempts)
        {
            _dirty = true;
            return (FormatFailureLog(target.FilePath, _failureCount, error, _retryDelay), _retryDelay);
        }

        if (_watching)
        {
            bool enteringSlowRecovery = !_inSlowRecovery;
            _inSlowRecovery = true;
            _dirty = true;
            string? log = enteringSlowRecovery && error is not DirectoryNotFoundException
                ? FormatFailureLog(target.FilePath, _maxReloadAttempts, error, _recoveryInterval)
                : null;
            return (log, _recoveryInterval);
        }

        _dirty = false;
        DisarmTimerLocked();
        return (FormatFailureLog(target.FilePath, _failureCount, error, retryDelay: null), null);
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
            && (!_watching || (_watcher is not null && SamePath(_watcherPath, _desired.FilePath)));

    private bool NeedsReconcileLocked() => !_disposed && (_dirty || (_watching && !IsConvergedLocked()));

    private TransitionResult UnchangedLocked() => new(TransitionStatus.Unchanged, _current.Map.Count, _published.FilePath, Error: null);

    private TransitionResult FailedLocked(string attemptedPath, Exception error) => new(TransitionStatus.Failed, _current.Map.Count, attemptedPath, error);

    private string FormatFailureLog(string attemptedPath, int attempt, Exception error, TimeSpan? retryDelay)
    {
        string action = retryDelay.HasValue
            ? string.Create(CultureInfo.InvariantCulture, $"Retrying in {retryDelay.Value.TotalMilliseconds:0} ms.")
            : "Stopped retrying until the configuration changes.";
        return string.Create(CultureInfo.InvariantCulture, $"Text Expander could not update '{attemptedPath}' (attempt {attempt} of {_maxReloadAttempts}): {error.Message} {action}");
    }

    private static bool SameTarget(TargetState first, TargetState second)
        => first.IsDefault == second.IsDefault && first.CaseSensitive == second.CaseSensitive && SamePath(first.FilePath, second.FilePath);

    private static bool SamePath(string? first, string? second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static bool IsLoadError(Exception ex)
        => ex is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or ArgumentException or NotSupportedException or PathTooLongException;

    private static Snapshot BuildSnapshot(Dictionary<string, string> map, bool caseSensitive)
    {
        var index = TriggerIndex.Build(map.Keys, caseSensitive);
        return new Snapshot { Map = map, Triggers = index, MaxTriggerLength = index.MaxTriggerLength };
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
