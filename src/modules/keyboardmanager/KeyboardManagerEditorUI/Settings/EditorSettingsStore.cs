// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace KeyboardManagerEditorUI.Settings
{
    internal sealed class EditorSettingsStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        internal EditorSettingsStore(EditorSettingsPaths paths)
        {
            ArgumentNullException.ThrowIfNull(paths);
            Paths = paths;
        }

        internal EditorSettingsPaths Paths { get; }

        internal bool TryReload(out EditorSettings settings)
        {
            settings = new EditorSettings();
            try
            {
                string json = File.ReadAllText(Paths.SettingsFilePath);
                EditorSettings loaded = JsonSerializer.Deserialize<EditorSettings>(json, JsonOptions) ?? new EditorSettings();
                SettingsManager.NormalizeSettings(loaded);
                settings = loaded;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal bool WriteSettings(EditorSettings settings)
        {
            string? temporaryPath = null;
            try
            {
                Directory.CreateDirectory(Paths.DirectoryPath);
                string json = JsonSerializer.Serialize(settings, JsonOptions);
                temporaryPath = Path.Combine(Paths.DirectoryPath, $"editorSettings.{Guid.NewGuid():N}.tmp");
                File.WriteAllText(temporaryPath, json);
                File.Move(temporaryPath, Paths.SettingsFilePath, overwrite: true);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                try
                {
                    if (temporaryPath is not null)
                    {
                        File.Delete(temporaryPath);
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        internal FileStream? TryAcquireMappingTransactionLock(int timeoutMS = 10_000)
        {
            Directory.CreateDirectory(Paths.DirectoryPath);
            var elapsed = Stopwatch.StartNew();
            do
            {
                try
                {
                    return new FileStream(Paths.TransactionLockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                }
                catch (IOException exception) when ((exception.HResult & 0xFFFF) is 32 or 33)
                {
                    Thread.Sleep(50);
                }
            }
            while (elapsed.ElapsedMilliseconds < timeoutMS);

            return null;
        }

        internal bool HasSettingsChangedOnDisk(EditorSettings loadedSettings)
        {
            if (!File.Exists(Paths.SettingsFilePath))
            {
                return true;
            }

            string json = File.ReadAllText(Paths.SettingsFilePath);
            EditorSettings diskSettings = JsonSerializer.Deserialize<EditorSettings>(json, JsonOptions) ?? new EditorSettings();
            EditorSettings loadedCopy = JsonSerializer.Deserialize<EditorSettings>(
                JsonSerializer.Serialize(loadedSettings, JsonOptions), JsonOptions) ?? new EditorSettings();
            SettingsManager.NormalizeSettings(diskSettings);
            SettingsManager.NormalizeSettings(loadedCopy);
            return JsonSerializer.Serialize(diskSettings, JsonOptions) != JsonSerializer.Serialize(loadedCopy, JsonOptions);
        }
    }
}
