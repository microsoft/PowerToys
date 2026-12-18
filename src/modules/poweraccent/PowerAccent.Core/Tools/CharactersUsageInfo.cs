// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using PowerAccent.Core.Models;
using PowerAccent.Core.SerializationContext;

namespace PowerAccent.Core.Tools
{
    internal sealed partial class CharactersUsageInfo : IDisposable
    {
        private static readonly TimeSpan CheckpointInterval = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan InitialRetryInterval = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan MaxRetryInterval = TimeSpan.FromMinutes(30);

        private readonly string _filePath;
        private readonly Func<bool> _canSave;
        private readonly Action<string, Exception> _logError;
        private readonly TimeProvider _clock;
        private readonly ITimer _checkpointTimer;
        private readonly Dictionary<string, uint> _characterUsageCounters;
        private readonly Dictionary<string, long> _characterUsageTimestamp;

        // The file lock serializes persistence. Keyboard callbacks take only the data lock,
        // which is never held while touching the filesystem.
        private readonly Lock _fileLock = new();
        private readonly Lock _dataLock = new();
        private TimeSpan _retryInterval = InitialRetryInterval;
        private bool _hasUnsavedChanges;
        private bool _historyReadPending;
        private bool _deletePending;
        private bool _checkpointScheduled;
        private bool _retryScheduled;
        private bool _disposed;

        public CharactersUsageInfo(Func<bool> canSave)
            : this(SettingsUtils.Default.GetSettingsFilePath(PowerAccentSettings.ModuleName, "UsageInfo.json"), canSave, TimeProvider.System)
        {
        }

        public CharactersUsageInfo(string filePath, Func<bool> canSave, TimeProvider clock, Action<string, Exception> logError = null)
        {
            _filePath = filePath;
            _canSave = canSave;
            _logError = logError;
            _clock = clock;
            _historyReadPending = !TryReadHistory(out var data);
            _characterUsageCounters = data?.CharacterUsageCounters ?? [];
            _characterUsageTimestamp = data?.CharacterUsageTimestamp ?? [];
            _checkpointTimer = clock.CreateTimer(_ => Save(checkpoint: true), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        public void Clear()
        {
            lock (_dataLock)
            {
                if (_disposed || (!_historyReadPending && _characterUsageCounters.Count == 0))
                {
                    return;
                }

                _characterUsageCounters.Clear();
                _characterUsageTimestamp.Clear();
                _historyReadPending = false;
                _hasUnsavedChanges = false;
                _deletePending = true;
                _retryInterval = InitialRetryInterval;
                ScheduleCheckpoint(TimeSpan.Zero);
            }
        }

        public string[] SortByUsage(string[] characters)
        {
            lock (_dataLock)
            {
                return SortByUsage(
                    characters,
                    character => _characterUsageCounters.GetValueOrDefault(character),
                    character => _characterUsageTimestamp.GetValueOrDefault(character));
            }
        }

        public static string[] SortByUsage(string[] characters, Func<string, uint> getFrequency, Func<string, long> getLastUsed)
        {
            return characters.OrderByDescending(getFrequency)
                .ThenByDescending(getLastUsed)
                .ToArray();
        }

        public uint GetUsageFrequency(string character)
        {
            lock (_dataLock)
            {
                _characterUsageCounters.TryGetValue(character, out uint frequency);
                return frequency;
            }
        }

        public long GetLastUsageTimestamp(string character)
        {
            lock (_dataLock)
            {
                _characterUsageTimestamp.TryGetValue(character, out long timestamp);
                return timestamp;
            }
        }

        public void IncrementUsageFrequency(string character)
        {
            lock (_dataLock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _characterUsageCounters.TryGetValue(character, out uint currentCount);
                _characterUsageCounters[character] = currentCount + 1;
                _characterUsageTimestamp[character] = _clock.GetUtcNow().ToUnixTimeSeconds();
                _hasUnsavedChanges = true;
                _retryInterval = InitialRetryInterval;

                // Do not postpone an active checkpoint on each selection, but pull a backed-off retry forward.
                SchedulePendingCheckpoint();
            }
        }

        public void ResumeCheckpoint()
        {
            lock (_dataLock)
            {
                _retryInterval = InitialRetryInterval;
                SchedulePendingCheckpoint();
            }
        }

        public void Save() => Save(checkpoint: false);

        private void Save(bool checkpoint)
        {
            lock (_fileLock)
            {
                bool reload;
                lock (_dataLock)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    if (checkpoint)
                    {
                        // Keep the checkpoint marked as scheduled until this callback owns the file lock.
                        _checkpointScheduled = false;
                        _retryScheduled = false;
                    }

                    reload = _historyReadPending && _canSave();
                }

                UsageInfoData history = null;
                bool historyRead = reload && TryReadHistory(out history);
                UsageInfoData snapshot = null;
                bool delete;
                lock (_dataLock)
                {
                    // A clear while reading invalidates the recovered history.
                    if (_historyReadPending && historyRead)
                    {
                        MergeHistory(history);
                        _historyReadPending = false;
                    }

                    delete = _deletePending;
                    _deletePending = false;
                    if (!_historyReadPending && _hasUnsavedChanges && _canSave())
                    {
                        snapshot = new UsageInfoData
                        {
                            CharacterUsageCounters = new(_characterUsageCounters),
                            CharacterUsageTimestamp = new(_characterUsageTimestamp),
                        };
                        _hasUnsavedChanges = false;
                    }
                }

                bool deleteFailed = delete && !TryDelete(_filePath);
                bool saveFailed = snapshot is not null && (deleteFailed || !TrySave(snapshot));
                bool reloadFailed = reload && !historyRead;
                bool failed = reloadFailed || deleteFailed || saveFailed;
                bool madeProgress = historyRead || (delete && !deleteFailed) || (snapshot is not null && !saveFailed);
                lock (_dataLock)
                {
                    // A newer clear supersedes any failed snapshot.
                    if (!_deletePending)
                    {
                        _hasUnsavedChanges |= saveFailed;
                    }

                    _deletePending |= deleteFailed;
                    if (madeProgress)
                    {
                        _retryInterval = InitialRetryInterval;
                    }

                    if (HasPendingCheckpoint() && !_checkpointScheduled)
                    {
                        ScheduleCheckpoint(failed ? ConsumeRetryInterval() : CheckpointInterval, isRetry: failed);
                    }
                }
            }
        }

        public void Dispose()
        {
            lock (_fileLock)
            {
                lock (_dataLock)
                {
                    if (!_disposed)
                    {
                        _disposed = true;
                        _checkpointTimer.Dispose();
                    }
                }
            }
        }

        private void ScheduleCheckpoint(TimeSpan delay, bool isRetry = false)
        {
            _checkpointScheduled = true;
            _retryScheduled = isRetry;
            _checkpointTimer.Change(delay, Timeout.InfiniteTimeSpan);
        }

        private void SchedulePendingCheckpoint()
        {
            if (HasPendingCheckpoint() && (!_checkpointScheduled || _retryScheduled))
            {
                ScheduleCheckpoint(CheckpointInterval);
            }
        }

        private bool HasPendingCheckpoint()
        {
            return !_disposed && (_deletePending || ((_hasUnsavedChanges || _historyReadPending) && _canSave()));
        }

        private TimeSpan ConsumeRetryInterval()
        {
            var delay = _retryInterval;
            var nextDelay = delay + delay;
            _retryInterval = nextDelay < MaxRetryInterval ? nextDelay : MaxRetryInterval;
            return delay;
        }

        private void MergeHistory(UsageInfoData history)
        {
            foreach (var (character, count) in history.CharacterUsageCounters)
            {
                _characterUsageCounters[character] = _characterUsageCounters.GetValueOrDefault(character) + count;
            }

            foreach (var (character, timestamp) in history.CharacterUsageTimestamp)
            {
                _characterUsageTimestamp[character] = Math.Max(_characterUsageTimestamp.GetValueOrDefault(character, timestamp), timestamp);
            }
        }

        private bool TrySave(UsageInfoData data)
        {
            string temporaryPath = null;
            try
            {
                // Replace only after the new snapshot is complete. An interrupted write
                // must not truncate the last valid history file.
                var json = JsonSerializer.Serialize(data, SourceGenerationContext.Default.UsageInfoData);
                temporaryPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
                File.WriteAllText(temporaryPath, json);
                File.Move(temporaryPath, _filePath, overwrite: true);
                temporaryPath = null;
                return true;
            }
            catch (Exception ex)
            {
                LogPersistenceError("Failed to save usage file", ex);
                return false;
            }
            finally
            {
                if (temporaryPath is not null)
                {
                    TryDelete(temporaryPath);
                }
            }
        }

        private bool TryDelete(string path)
        {
            try
            {
                File.Delete(path);
                return true;
            }
            catch (DirectoryNotFoundException)
            {
                return true;
            }
            catch (Exception ex)
            {
                LogPersistenceError("Failed to delete usage file", ex);
                return false;
            }
        }

        private bool TryReadHistory(out UsageInfoData history)
        {
            try
            {
                var json = File.ReadAllText(_filePath);
                history = JsonSerializer.Deserialize(json, SourceGenerationContext.Default.UsageInfoData) ?? new UsageInfoData();
                history.CharacterUsageCounters ??= [];
                history.CharacterUsageTimestamp ??= [];
                return true;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                history = new UsageInfoData();
                return true;
            }
            catch (JsonException ex)
            {
                LogPersistenceError("Invalid usage history", ex);
                history = new UsageInfoData();
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogPersistenceError("Failed to read usage file", ex);
                history = null;
                return false;
            }
        }

        private void LogPersistenceError(
            string message,
            Exception exception,
            [CallerMemberName] string memberName = "",
            [CallerFilePath] string sourceFilePath = "",
            [CallerLineNumber] int sourceLineNumber = 0)
        {
            try
            {
                if (_logError is not null)
                {
                    _logError(message, exception);
                }
                else
                {
                    Logger.LogError(message, exception, memberName, sourceFilePath, sourceLineNumber);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A failed log write must not interrupt persistence bookkeeping or retries.
            }
        }
    }
}
