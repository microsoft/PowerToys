// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.IO;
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
        private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(30);

        private readonly string _filePath;
        private readonly Func<bool> _canSave;
        private readonly TimeProvider _clock;
        private readonly ITimer _checkpointTimer;
        private readonly Dictionary<string, uint> _characterUsageCounters;
        private readonly Dictionary<string, long> _characterUsageTimestamp;

        // The file lock serializes persistence. Keyboard callbacks take only the data lock,
        // which is never held while touching the filesystem.
        private readonly Lock _fileLock = new();
        private readonly Lock _dataLock = new();
        private bool _hasUnsavedChanges;
        private bool _deletePending;
        private bool _checkpointScheduled;
        private bool _disposed;

        public CharactersUsageInfo(Func<bool> canSave)
            : this(SettingsUtils.Default.GetSettingsFilePath(PowerAccentSettings.ModuleName, "UsageInfo.json"), canSave, TimeProvider.System)
        {
        }

        internal CharactersUsageInfo(string filePath, Func<bool> canSave, TimeProvider clock)
        {
            _filePath = filePath;
            _canSave = canSave;
            _clock = clock;
            var data = GetUsageInfoData();
            _characterUsageCounters = data.CharacterUsageCounters;
            _characterUsageTimestamp = data.CharacterUsageTimestamp;
            _checkpointTimer = clock.CreateTimer(_ => Checkpoint(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        public bool Empty()
        {
            lock (_dataLock)
            {
                return _characterUsageCounters.Count == 0;
            }
        }

        public void Clear()
        {
            lock (_dataLock)
            {
                _characterUsageCounters.Clear();
                _characterUsageTimestamp.Clear();
                _hasUnsavedChanges = false;
                _deletePending = true;
                ScheduleCheckpoint(TimeSpan.Zero);
            }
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

                // Do not postpone the checkpoint on each selection. Continuous use still saves.
                if (!_checkpointScheduled)
                {
                    ScheduleCheckpoint(CheckpointInterval);
                }
            }
        }

        public void Save()
        {
            lock (_fileLock)
            {
                UsageInfoData snapshot = null;
                bool delete;
                lock (_dataLock)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    delete = _deletePending;
                    _deletePending = false;
                    if (_hasUnsavedChanges && _canSave())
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
                if (deleteFailed || saveFailed)
                {
                    lock (_dataLock)
                    {
                        // A newer clear supersedes any failed snapshot.
                        if (!_deletePending)
                        {
                            _hasUnsavedChanges |= saveFailed;
                        }

                        _deletePending |= deleteFailed;
                        if (!_checkpointScheduled && (_deletePending || (_hasUnsavedChanges && _canSave())))
                        {
                            ScheduleCheckpoint(RetryInterval);
                        }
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

        private void ScheduleCheckpoint(TimeSpan delay)
        {
            _checkpointScheduled = true;
            _checkpointTimer.Change(delay, Timeout.InfiniteTimeSpan);
        }

        private void Checkpoint()
        {
            lock (_dataLock)
            {
                _checkpointScheduled = false;
            }

            Save();
        }

        private bool TrySave(UsageInfoData data)
        {
            var temporaryPath = $"{_filePath}.{Guid.NewGuid():N}.tmp";
            try
            {
                // Replace only after the new snapshot is complete. An interrupted write
                // must not truncate the last valid history file.
                var json = JsonSerializer.Serialize(data, SourceGenerationContext.Default.UsageInfoData);
                File.WriteAllText(temporaryPath, json);
                lock (_dataLock)
                {
                    if (_deletePending)
                    {
                        return true;
                    }

                    if (!_canSave())
                    {
                        return false;
                    }
                }

                File.Move(temporaryPath, _filePath, overwrite: true);
                return true;
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to save usage file", ex);
                return false;
            }
            finally
            {
                TryDelete(temporaryPath);
            }
        }

        private static bool TryDelete(string path)
        {
            try
            {
                File.Delete(path);
                return true;
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to delete usage file", ex);
                return false;
            }
        }

        private UsageInfoData GetUsageInfoData()
        {
            if (!File.Exists(_filePath))
            {
                return new UsageInfoData();
            }

            try
            {
                var json = File.ReadAllText(_filePath);
                return JsonSerializer.Deserialize(json, SourceGenerationContext.Default.UsageInfoData) ?? new UsageInfoData();
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to read usage file", ex);
                return new UsageInfoData();
            }
        }
    }
}
