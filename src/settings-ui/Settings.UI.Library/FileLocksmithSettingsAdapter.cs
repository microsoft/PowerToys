// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    /// <summary>
    /// Reads and writes the File Locksmith settings as <see cref="FileLocksmithSettings"/> through the
    /// module settings file, which the module, the File Locksmith window and the Settings page use.
    /// File Locksmith never reads File Locksmith\settings.json.
    /// </summary>
    public static class FileLocksmithSettingsAdapter
    {
        public const string FileName = "file-locksmith-settings.json";

        /// <summary>
        /// Reads the module settings file and never writes it. A missing file gives the defaults, as when File Locksmith
        /// starts. A file that exists but can't be read throws, so no caller reports or saves defaults in its place.
        /// </summary>
        /// <exception cref="InvalidOperationException">The file isn't valid settings JSON, stays locked, or holds no settings.</exception>
        public static FileLocksmithSettings Load(SettingsUtils settingsUtils)
        {
            ArgumentNullException.ThrowIfNull(settingsUtils);
            var local = settingsUtils.GetSettingsOrDefaultReadOnly<FileLocksmithLocalProperties>(FileLocksmithSettings.ModuleName, FileName)
                ?? throw new InvalidOperationException($"Settings file {FileName} for {FileLocksmithSettings.ModuleName} holds no settings; no changes were made.");
            return new FileLocksmithSettings(local);
        }

        public static void Save(SettingsUtils settingsUtils, FileLocksmithSettings settings, bool throwOnFailure = false)
        {
            ArgumentNullException.ThrowIfNull(settingsUtils);
            var json = ToLocal(settings).ToJsonString();
            if (throwOnFailure)
            {
                settingsUtils.SaveSettingsOrThrow(json, FileLocksmithSettings.ModuleName, FileName);
            }
            else
            {
                settingsUtils.SaveSettings(json, FileLocksmithSettings.ModuleName, FileName);
            }
        }

        // A missing value maps to false: always ask before ending a task.
        public static FileLocksmithLocalProperties ToLocal(FileLocksmithSettings settings) => new()
        {
            ExtendedContextMenuOnly = settings?.Properties?.ExtendedContextMenuOnly?.Value ?? false,
            ConfirmOnlyForOthers = settings?.Properties?.ConfirmOnlyForOthers?.Value ?? false,
        };
    }
}
