// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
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

        private static SettingsUtils _settingsUtils;

        private static SettingsRepository<T> settingsRepository;

        private T settingsConfig;
        private JsonObject _lastReadGeneralSettings;
        private JsonObject _lastSentEnabled;

        private FileSystemWatcher _watcher;

        private volatile Func<Action, bool> _reloadDispatcher;

        private volatile bool _disposed;

        public event Action<T> SettingsChanged;

        // Suppressing the warning as this is a singleton class and this method is
        // necessarily static
#pragma warning disable CA1000 // Do not declare static members on generic types
        public static SettingsRepository<T> GetInstance(SettingsUtils settingsUtils)
#pragma warning restore CA1000 // Do not declare static members on generic types
        {
            // To ensure that only one instance of Settings Repository is created in a multi-threaded environment.
            lock (_SettingsRepoLock)
            {
                if (settingsRepository == null)
                {
                    settingsRepository = new SettingsRepository<T>();
                    _settingsUtils = settingsUtils ?? throw new ArgumentNullException(nameof(settingsUtils));
                    settingsRepository.InitializeWatcher();
                }

                return settingsRepository;
            }
        }

        // The Singleton class must have a private constructor so that it cannot be instantiated by any other object other than itself.
        private SettingsRepository()
        {
        }

        public void SetReloadDispatcher(Func<Action, bool> reloadDispatcher)
        {
            _reloadDispatcher = reloadDispatcher;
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
                if (ReloadSettings())
                {
                    SettingsChanged?.Invoke(SettingsConfig);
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
                if (ReloadSettings())
                {
                    SettingsChanged?.Invoke(SettingsConfig);
                }
                else if (attempt < 4)
                {
                    ThreadPool.QueueUserWorkItem(_ => ReloadOnDispatcher(attempt + 1));
                }
            });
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
                    current.UpdateFrom(general, preserveRuntimeState: true, previous: _lastReadGeneralSettings);
                    _lastReadGeneralSettings = observed;
                    _lastSentEnabled = current.ToJsonObject()["enabled"]?.AsObject();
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
                        _lastSentEnabled = _lastReadGeneralSettings["enabled"]?.AsObject();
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
                        _lastSentEnabled = _lastReadGeneralSettings["enabled"]?.AsObject();
                    }
                }
            }
        }

        public string PrepareGeneralSettingsMessage(string message)
        {
            if (settingsConfig is not GeneralSettings current || _lastSentEnabled == null)
            {
                return message;
            }

            try
            {
                if (JsonNode.Parse(message) is not JsonObject root)
                {
                    return message;
                }

                if (root["module_status"] is JsonObject)
                {
                    _lastSentEnabled = current.ToJsonObject()["enabled"]?.AsObject();
                    return message;
                }

                if (root["general"] is not JsonObject general ||
                    general["enabled"] is not JsonObject enabled)
                {
                    return message;
                }

                var changes = new JsonObject();
                foreach (var module in enabled)
                {
                    if (!JsonNode.DeepEquals(module.Value, _lastSentEnabled[module.Key]))
                    {
                        changes[module.Key] = module.Value?.DeepClone();
                    }
                }

                _lastSentEnabled = enabled.DeepClone().AsObject();

                // General-page edits must not replay unrelated cached module states.
                general.Remove("enabled");
                if (changes.Count > 0)
                {
                    general["enabled"] = changes;
                }

                return root.ToJsonString();
            }
            catch (JsonException)
            {
                return message;
            }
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
