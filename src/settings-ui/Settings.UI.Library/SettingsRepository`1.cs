// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    // This Singleton class is a wrapper around the settings configurations that are accessed by viewmodels.
    // This class can have only one instance and therefore the settings configurations are common to all.
    public sealed class SettingsRepository<T> : ISettingsRepository<T>, IDisposable
        where T : class, ISettingsConfig, new()
    {
        private static readonly Lock _SettingsRepoLock = new Lock();

        private static SettingsRepository<T> settingsRepository;

        private readonly SettingsUtils _settingsUtils;
        private readonly Func<Action, bool> _reloadDispatcher;
        private readonly Dictionary<string, JsonObject> _pendingGeneralMessages = new();
        private readonly Dictionary<string, string> _lastSentGeneralRequests = new();

        private T settingsConfig;
        private JsonObject _lastReadGeneralSettings;
        private JsonObject _lastSentEnabled;
        private JsonObject _lastSentGeneralSettings;

        private FileSystemWatcher _watcher;
        private volatile bool _disposed;

        private SettingsRepository(SettingsUtils settingsUtils, Func<Action, bool> reloadDispatcher)
        {
            _settingsUtils = settingsUtils ?? throw new ArgumentNullException(nameof(settingsUtils));
            _reloadDispatcher = reloadDispatcher;
        }

        public event Action<T> SettingsChanged;

        // Instances are shared per settings type.
#pragma warning disable CA1000 // Do not declare static members on generic types
        public static SettingsRepository<T> GetInstance(SettingsUtils settingsUtils)
        {
            return GetOrInitialize(settingsUtils, reloadDispatcher: null);
        }

        /// <summary>
        /// Binds the reload dispatcher on first access, before the repository starts watching for changes.
        /// </summary>
        public static SettingsRepository<T> InitializeWithReloadDispatcher(SettingsUtils settingsUtils, Func<Action, bool> reloadDispatcher)
        {
            ArgumentNullException.ThrowIfNull(reloadDispatcher);
            return GetOrInitialize(settingsUtils, reloadDispatcher);
        }
#pragma warning restore CA1000 // Do not declare static members on generic types

        private static SettingsRepository<T> GetOrInitialize(SettingsUtils settingsUtils, Func<Action, bool> reloadDispatcher)
        {
            lock (_SettingsRepoLock)
            {
                if (settingsRepository == null)
                {
                    settingsRepository = new SettingsRepository<T>(settingsUtils, reloadDispatcher);
                    settingsRepository.InitializeWatcher();
                }
                else if (reloadDispatcher != null)
                {
                    throw new InvalidOperationException($"The settings repository for {typeof(T).Name} already exists. Bind the reload dispatcher before first use.");
                }

                return settingsRepository;
            }
        }

        private void InitializeWatcher()
        {
            try
            {
                var settingsItem = new T();
                var filePath = _settingsUtils.GetSettingsFilePath(settingsItem.GetModuleName());
                var directory = Path.GetDirectoryName(filePath);
                var fileName = Path.GetFileName(filePath);

                if (!Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                _watcher = new FileSystemWatcher(directory, fileName);
                _watcher.NotifyFilter = NotifyFilters.LastWrite;
                _watcher.Changed += Watcher_Changed;
                if (typeof(T).IsAssignableTo(typeof(GeneralSettings)))
                {
                    _watcher.NotifyFilter |= NotifyFilters.FileName;
                    _watcher.Created += Watcher_Changed;
                    _watcher.Renamed += Watcher_Changed;
                }

                _watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex)
            {
                Logger.LogError($"Failed to initialize settings watcher for {typeof(T).Name}", ex);
            }
        }

        private void Watcher_Changed(object sender, FileSystemEventArgs e)
        {
            if (_reloadDispatcher != null)
            {
                ReloadOnDispatcher();
                return;
            }

            // Wait a bit for the file write to complete and retry if needed
            for (int i = 0; i < 5; i++)
            {
                Thread.Sleep(100);
                if (ReloadSettingsAndNotify())
                {
                    return;
                }
            }
        }

        private void ReloadOnDispatcher(int attempt = 0)
        {
            Thread.Sleep(100);
            if (_disposed)
            {
                return;
            }

            _reloadDispatcher(() =>
            {
                if (_disposed)
                {
                    return;
                }

                // Read at dispatch time, not on the worker: queued snapshots can
                // otherwise overwrite a newer CLI toggle or a local UI edit.
                if (!ReloadSettingsAndNotify() && attempt < 4)
                {
                    ThreadPool.QueueUserWorkItem(_ => ReloadOnDispatcher(attempt + 1));
                }
            });
        }

        public bool ReloadSettingsAndNotify()
        {
            if (!ReloadSettings())
            {
                return false;
            }

            SettingsChanged?.Invoke(SettingsConfig);
            return true;
        }

        public bool ReloadSettings()
        {
            try
            {
                T settingsItem = new T();
                var updated = _settingsUtils.GetSettings<T>(settingsItem.GetModuleName());
                if (settingsConfig is GeneralSettings current && updated is GeneralSettings general)
                {
                    var observed = general.ToJsonObject();
                    var currentSettings = current.ToJsonObject();
                    var currentEnabled = currentSettings["enabled"]?.AsObject();
                    var outgoingEnabled = _lastSentEnabled?.DeepClone().AsObject();
                    var outgoingGeneral = _lastSentGeneralSettings?.DeepClone().AsObject();
                    if (outgoingGeneral != null)
                    {
                        foreach (var property in observed)
                        {
                            if (property.Key == "enabled")
                            {
                                continue;
                            }

                            var currentValue = currentSettings[property.Key];
                            var previousValue = _lastReadGeneralSettings?[property.Key];
                            var unedited = JsonNode.DeepEquals(currentValue, previousValue) &&
                                JsonNode.DeepEquals(currentValue, _lastSentGeneralSettings[property.Key]);
                            var persistedEdit = JsonNode.DeepEquals(currentValue, property.Value) &&
                                !JsonNode.DeepEquals(property.Value, previousValue);
                            if (unedited || persistedEdit)
                            {
                                outgoingGeneral[property.Key] = property.Value?.DeepClone();
                            }
                        }
                    }

                    if (outgoingEnabled != null && observed["enabled"] is JsonObject observedEnabled)
                    {
                        foreach (var module in observedEnabled)
                        {
                            var currentValue = currentEnabled?[module.Key];
                            var previousValue = _lastReadGeneralSettings?["enabled"]?[module.Key];
                            var unedited = JsonNode.DeepEquals(currentValue, previousValue) &&
                                JsonNode.DeepEquals(currentValue, _lastSentEnabled[module.Key]);
                            var persistedEdit = JsonNode.DeepEquals(currentValue, module.Value) &&
                                !JsonNode.DeepEquals(module.Value, previousValue);

                            // New persistence acknowledges an edit; unchanged disk data cannot acknowledge an unsent revert.
                            if (unedited || persistedEdit)
                            {
                                outgoingEnabled[module.Key] = module.Value?.DeepClone();
                            }
                        }
                    }

                    current.UpdateFrom(general, preserveRuntimeState: true, previous: _lastReadGeneralSettings, previousEnabled: _lastSentEnabled, previousSent: _lastSentGeneralSettings);
                    _lastReadGeneralSettings = observed;
                    _lastSentEnabled = outgoingEnabled ?? observed["enabled"]?.DeepClone().AsObject();
                    _lastSentGeneralSettings = outgoingGeneral ?? observed.DeepClone().AsObject();
                }
                else
                {
                    SettingsConfig = updated;
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        // Settings configurations shared across all viewmodels
        public T SettingsConfig
        {
            get
            {
                if (settingsConfig == null)
                {
                    T settingsItem = new T();
                    settingsConfig = _settingsUtils.GetSettingsOrDefault<T>(settingsItem.GetModuleName());
                    if (settingsConfig is GeneralSettings general)
                    {
                        _lastReadGeneralSettings = general.ToJsonObject();
                        _lastSentEnabled = _lastReadGeneralSettings["enabled"]?.DeepClone().AsObject();
                        _lastSentGeneralSettings = _lastReadGeneralSettings.DeepClone().AsObject();
                    }
                }

                return settingsConfig;
            }

            set
            {
                if (value != null)
                {
                    if (settingsConfig is GeneralSettings current && value is GeneralSettings updated)
                    {
                        // Module viewmodels retain this shared instance. Keep it alive across
                        // file/Runner refreshes so RefreshEnabledState sees the latest values.
                        current.UpdateFrom(updated);
                    }
                    else
                    {
                        settingsConfig = value;
                    }

                    if (value is GeneralSettings general)
                    {
                        _lastReadGeneralSettings = general.ToJsonObject();
                        _lastSentEnabled = _lastReadGeneralSettings["enabled"]?.DeepClone().AsObject();
                        _lastSentGeneralSettings = _lastReadGeneralSettings.DeepClone().AsObject();
                    }
                }
            }
        }

        public string PrepareGeneralSettingsMessage(string message)
        {
            if (settingsConfig is not GeneralSettings || _lastSentEnabled == null)
            {
                return message;
            }

            try
            {
                if (JsonNode.Parse(message) is not JsonObject root)
                {
                    return message;
                }

                if (root["quick_access_sort_order"] is JsonNode sortOrder)
                {
                    var update = new JsonObject { ["dashboard_sort_order"] = sortOrder.DeepClone() };
                    _lastSentGeneralSettings["dashboard_sort_order"] = sortOrder.DeepClone();
                    return TrackGeneralSettingsMessage(root, update);
                }

                if (root["module_status"] is JsonObject moduleStatus)
                {
                    var sentEnabled = _lastSentEnabled.DeepClone().AsObject();
                    foreach (var module in moduleStatus)
                    {
                        sentEnabled[module.Key] = module.Value?.DeepClone();
                    }

                    _lastSentEnabled = sentEnabled;
                    return TrackGeneralSettingsMessage(root, new JsonObject { ["enabled"] = moduleStatus.DeepClone() });
                }

                if (root["general"] is not JsonObject general)
                {
                    return message;
                }

                var changes = new JsonObject();
                var outgoingEnabled = _lastSentEnabled.DeepClone().AsObject();
                if (general["enabled"] is JsonObject enabled)
                {
                    foreach (var module in enabled)
                    {
                        if (!JsonNode.DeepEquals(module.Value, _lastSentEnabled[module.Key]))
                        {
                            changes[module.Key] = module.Value?.DeepClone();
                            outgoingEnabled[module.Key] = module.Value?.DeepClone();
                        }
                    }
                }

                _lastSentEnabled = outgoingEnabled;

                // General-page edits must not replay unrelated cached module states.
                general.Remove("enabled");
                if (changes.Count > 0)
                {
                    general["enabled"] = changes;
                }

                foreach (var property in general)
                {
                    if (property.Key != "enabled")
                    {
                        _lastSentGeneralSettings[property.Key] = property.Value?.DeepClone();
                    }
                }

                return TrackGeneralSettingsMessage(root, general);
            }
            catch (JsonException)
            {
                return message;
            }
        }

        private string TrackGeneralSettingsMessage(JsonObject root, JsonObject general)
        {
            var requestId = Guid.NewGuid().ToString();
            _pendingGeneralMessages.Add(requestId, general.DeepClone().AsObject());
            foreach (var property in general)
            {
                if (property.Key == "enabled" && property.Value is JsonObject enabled)
                {
                    foreach (var module in enabled)
                    {
                        _lastSentGeneralRequests["enabled/" + module.Key] = requestId;
                    }
                }
                else
                {
                    _lastSentGeneralRequests[property.Key] = requestId;
                }
            }

            root["settings_request_id"] = requestId;
            return root.ToJsonString();
        }

        public bool AcknowledgeGeneralSettingsMessage(string requestId)
        {
            if (!_pendingGeneralMessages.Remove(requestId, out var applied) || _lastReadGeneralSettings == null)
            {
                return false;
            }

            foreach (var property in applied)
            {
                // Only advance the baseline for this send, never a later send or
                // an external value already observed by the watcher.
                if (property.Key == "enabled" && property.Value is JsonObject enabled)
                {
                    foreach (var module in enabled)
                    {
                        if (_lastSentGeneralRequests.GetValueOrDefault("enabled/" + module.Key) == requestId &&
                            JsonNode.DeepEquals(_lastSentEnabled[module.Key], module.Value))
                        {
                            _lastReadGeneralSettings["enabled"][module.Key] = module.Value?.DeepClone();
                        }
                    }
                }
                else if (_lastSentGeneralRequests.GetValueOrDefault(property.Key) == requestId &&
                    JsonNode.DeepEquals(_lastSentGeneralSettings[property.Key], property.Value))
                {
                    _lastReadGeneralSettings[property.Key] = property.Value?.DeepClone();
                }
            }

            return true;
        }

        public void StopWatching()
        {
            if (_watcher != null)
            {
                _watcher.EnableRaisingEvents = false;
            }
        }

        public void StartWatching()
        {
            if (_watcher != null)
            {
                _watcher.EnableRaisingEvents = true;
            }
        }

        public void Dispose()
        {
            _disposed = true;
            _watcher?.Dispose();
        }
    }
}
