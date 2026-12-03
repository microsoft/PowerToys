// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Security;
using System.Text.Json;

using Microsoft.PowerToys.InputEngine;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Reads the flat PowerToys settings file (<c>--settings:&lt;path&gt;</c>) and keeps watching it via
/// <see cref="DebouncedFileWatcher"/>. Parsed with <see cref="JsonDocument"/>, which needs no reflection.
/// </summary>
internal sealed class HostSettings : IDisposable
{
    /// <summary>Points the engine at a host-written settings file.</summary>
    public const string SettingsSwitch = "--settings:";

    /// <summary>Coalesces the burst of events a single save produces, as the snippet store does.</summary>
    internal const int DebounceMs = 250;

    /// <summary>
    /// How many more times a change is read, <see cref="DebounceMs"/> apart, when the file exists but can't be read yet.
    /// A save in progress has usually finished by then.
    /// </summary>
    internal const int MaxRetries = 4;

    private const int SlowRecoveryMs = 30_000;

    private readonly string _path;

    // Guards watcher/timer/retry state only; never held across _onChanged() so Dispose never blocks on SnippetStore I/O.
    private readonly object _stateLock = new();

    // Serializes _onChanged() invocations so overlapping reloads never apply settings out of order.
    private readonly object _reloadLock = new();

    private DebouncedFileWatcher? _watcher;
    private Timer? _retryTimer;
    private Func<bool>? _onChanged;
    private int _retries;
    private volatile bool _disposed;

    public string FilePath => _path;

    private HostSettings(string path) => _path = path;

    /// <summary>
    /// The values a host can set. Null means "not specified", so an absent key leaves whatever
    /// the engine already had rather than resetting it to a default the user never chose.
    /// </summary>
    internal readonly record struct Values(string? SnippetsPath, string? InjectionBackend, int? ClipboardThresholdChars, bool? TreatRemapsAsTyping, bool? RequireWordBoundary, bool? WordBoundaryKeepsSpace, bool? CaseSensitive);

    public static HostSettings? Create(string[] args)
    {
        string? path = ParseSettingsPath(args);
        return path is null ? null : new HostSettings(path);
    }

    internal static string? ParseSettingsPath(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        foreach (string arg in args)
        {
            if (!arg.StartsWith(SettingsSwitch, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string raw = arg[SettingsSwitch.Length..].Trim().Trim('"');
            if (raw.Length == 0)
            {
                continue;
            }

            try
            {
                return Path.GetFullPath(Environment.ExpandEnvironmentVariables(raw));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or SecurityException)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// Reads the file. Null when it can't be read or isn't settings: missing, locked, caught mid-save or
    /// hand-corrupted. That's not a request for the defaults, so callers keep the settings they have.
    /// </summary>
    public Values? Read()
    {
        byte[] bytes;
        try
        {
            bytes = SharedFileIO.ReadAllBytesShared(_path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }

        return Parse(bytes);
    }

    /// <summary>
    /// Parses the flat PowerToys Text Expander settings shape, or returns null when <paramref name="json"/> is invalid
    /// or lacks a <c>properties</c> object.
    /// </summary>
    internal static Values? Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            return ParseDocument(doc);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // JsonElement.GetString can fail when decoding an incomplete UTF-16 escape.
            return null;
        }
    }

    private static Values? Parse(byte[] utf8Json)
    {
        if (utf8Json.Length == 0)
        {
            return null;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(utf8Json);
            return ParseDocument(doc);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static Values? ParseDocument(JsonDocument doc)
    {
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!doc.RootElement.TryGetProperty("properties", out JsonElement props) || props.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new Values(
            ReadString(props, "snippets_path"),
            ReadString(props, "injection_backend"),
            ReadInt(props, "clipboard_threshold_chars"),
            ReadBool(props, "treat_remaps_as_typing"),
            ReadBool(props, "require_word_boundary"),
            ReadBool(props, "word_boundary_keeps_space"),
            ReadBool(props, "case_sensitive"));
    }

    private static string? ReadString(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string? text = value.GetString();
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static int? ReadInt(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out JsonElement value)
            || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt32(out int number))
        {
            return null;
        }

        return number;
    }

    private static bool? ReadBool(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out JsonElement value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }

    /// <summary>
    /// Watches the file so a change in the Settings app takes effect without restarting the module, with automatic
    /// watcher error recovery via <see cref="DebouncedFileWatcher"/>. <paramref name="onChanged"/> returns false when
    /// an existing file couldn't be read yet: it's then retried up to <see cref="MaxRetries"/> more times. With
    /// <paramref name="readAgain"/>, schedules one initial reload to catch changes between startup read and watching.
    /// </summary>
    public void StartWatching(Func<bool> onChanged, bool readAgain = false)
    {
        ArgumentNullException.ThrowIfNull(onChanged);

        DebouncedFileWatcher? watcherToStart = null;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _onChanged = onChanged;

            string? dir = Path.GetDirectoryName(_path);
            string fileName = Path.GetFileName(_path);
            if (_watcher is null && !string.IsNullOrEmpty(dir) && !string.IsNullOrEmpty(fileName))
            {
                try
                {
                    _watcher = new DebouncedFileWatcher(
                        dir,
                        new[] { fileName },
                        onChanged: OnWatcherChanged,
                        debounceMs: DebounceMs,
                        slowRecoveryMs: SlowRecoveryMs,
                        onError: ex => Trace.TraceWarning($"Text Expander settings watcher error for '{_path}': {ex.Message}"),
                        startSlowRecoveryWhenMissing: true);
                    watcherToStart = _watcher;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    _watcher = null;
                }
            }

            if (readAgain)
            {
                _retries = 0;
                ArmRetryTimerLocked();
            }
        }

        watcherToStart?.Start();
    }

    private void OnWatcherChanged()
    {
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            // Each file change gets a fresh retry budget.
            _retries = 0;
            _ = _retryTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        }

        Reload();
    }

    /// <returns>False when retries are exhausted or the instance is disposed.</returns>
    private bool ScheduleRetry()
    {
        lock (_stateLock)
        {
            if (_disposed || _retries >= MaxRetries)
            {
                return false;
            }

            _retries++;
            ArmRetryTimerLocked();
            return true;
        }
    }

    private void ArmRetryTimerLocked()
    {
        _retryTimer ??= new Timer(_ => Reload(), null, Timeout.Infinite, Timeout.Infinite);
        _ = _retryTimer.Change(DebounceMs, Timeout.Infinite);
    }

    internal void Reload()
    {
        // Keep the read and its whole application together: a later callback must not finish before an older one
        // configures the snippets store using the settings it already read.
        lock (_reloadLock)
        {
            Func<bool>? onChanged;
            lock (_stateLock)
            {
                if (_disposed)
                {
                    return;
                }

                onChanged = _onChanged;
            }

            bool read;
            try
            {
                read = onChanged?.Invoke() ?? true;
            }
            catch
            {
                // A bad settings file must never take the engine down.
                return;
            }

            // A missing file (such as on a fresh install before Settings writes settings.json) is not an error;
            // DebouncedFileWatcher will trigger Reload once the file is created.
            if (!read && !_disposed && File.Exists(_path))
            {
                Trace.TraceWarning($"Text Expander couldn't read its settings file '{_path}', so it kept the settings it had. "
                    + (ScheduleRetry() ? $"Trying again in {DebounceMs} ms." : "It reads the file again when it changes."));
            }
        }
    }

    public void Dispose()
    {
        DebouncedFileWatcher? watcher;
        Timer? retryTimer;
        lock (_stateLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            watcher = _watcher;
            _watcher = null;
            retryTimer = _retryTimer;
            _retryTimer = null;
        }

        watcher?.Dispose();
        retryTimer?.Dispose();
    }

    /// <summary>
    /// The folder a host owns for this module's data (the settings file's folder), or null when no host
    /// settings path is provided.
    /// </summary>
    public static string? DataFolder(string? settingsFilePath)
    {
        if (string.IsNullOrWhiteSpace(settingsFilePath))
        {
            return null;
        }

        try
        {
            // HostSettings normalizes --settings before this call. Reject partial paths here
            // rather than making this directory depend on whichever process asks for it.
            return Path.IsPathFullyQualified(settingsFilePath)
                ? Path.GetDirectoryName(Path.GetFullPath(settingsFilePath))
                : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or SecurityException)
        {
            return null;
        }
    }
}
