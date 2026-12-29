// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;

namespace PowerToysExtension.Helpers;

/// <summary>
/// Watches the global PowerToys settings.json, and the one of Awake for its intervals, and notifies listeners when they change.
/// </summary>
internal static class SettingsChangeNotifier
{
    private static readonly object Sync = new();
    private static readonly List<FileSystemWatcher> Watchers = [];
    private static Timer? _debounceTimer;

    internal static event Action? SettingsChanged;

    static SettingsChangeNotifier()
    {
        TryStartWatcher(ModuleEnablementService.SettingsFilePath);
        TryStartWatcher(SettingsUtils.Default.GetSettingsFilePath(AwakeSettings.ModuleName));
    }

    private static void TryStartWatcher(string filePath)
    {
        try
        {
            var directory = Path.GetDirectoryName(filePath);
            var fileName = Path.GetFileName(filePath);

            if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName))
            {
                return;
            }

            var watcher = new FileSystemWatcher(directory)
            {
                Filter = fileName,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
                IncludeSubdirectories = false,
                EnableRaisingEvents = true,
            };

            watcher.Changed += (_, _) => ScheduleRaise();
            watcher.Created += (_, _) => ScheduleRaise();
            watcher.Deleted += (_, _) => ScheduleRaise();
            watcher.Renamed += (_, _) => ScheduleRaise();
            Watchers.Add(watcher);
        }
        catch (Exception ex)
        {
            Logger.LogError($"SettingsChangeNotifier failed to start: {ex.Message}");
        }
    }

    private static void ScheduleRaise()
    {
        lock (Sync)
        {
            _debounceTimer?.Dispose();
            _debounceTimer = new Timer(
                _ => SettingsChanged?.Invoke(),
                null,
                200,
                Timeout.Infinite);
        }
    }
}
