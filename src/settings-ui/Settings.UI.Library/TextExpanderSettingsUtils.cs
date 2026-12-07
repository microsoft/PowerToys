// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.IO.Abstractions;
using System.Text;
using System.Text.Json;
using System.Threading;

using ManagedCommon;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public class TextExpanderSettingsUtils
    {
        private const int MaxPublishAttempts = 5;
        private const int MaxReadAttempts = 5;
        internal static readonly TimeSpan DefaultLockTimeout = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan LockRetryDelay = TimeSpan.FromMilliseconds(25);
        private static readonly TimeSpan PublishRetryDelay = TimeSpan.FromMilliseconds(25);
        private static readonly TimeSpan ReadRetryDelay = TimeSpan.FromMilliseconds(25);

        private readonly IFileSystem _fileSystem;
        private readonly SettingPath _settingsPath;
        private readonly string? _settingsFilePathOverride;
        private readonly TimeSpan _lockTimeout;

        public TextExpanderSettingsUtils()
            : this(new FileSystem())
        {
        }

        public TextExpanderSettingsUtils(IFileSystem fileSystem)
            : this(fileSystem, settingsFilePath: null, DefaultLockTimeout)
        {
        }

        internal TextExpanderSettingsUtils(IFileSystem fileSystem, string? settingsFilePath, TimeSpan lockTimeout)
        {
            _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
            _settingsPath = new SettingPath(fileSystem.Directory, fileSystem.Path);
            _settingsFilePathOverride = settingsFilePath;
            _lockTimeout = lockTimeout;
        }

        public string GetSettingsFilePath(string moduleName = TextExpanderSettings.ModuleName)
        {
            return _settingsFilePathOverride ?? _settingsPath.GetSettingsPath(moduleName, SettingsUtils.DefaultFileName);
        }

        public virtual TextExpanderSettings GetSettingsOrDefaultReadOnly()
        {
            return ReadSettings(GetSettingsFilePath(TextExpanderSettings.ModuleName));
        }

        public virtual TextExpanderSettings UpdateOptions(Action<TextExpanderProperties> update)
        {
            ArgumentNullException.ThrowIfNull(update);
            return UpdateSettings(update);
        }

        /// <summary>Sets the snippet file path on the latest settings, preserving options another process saved meanwhile.</summary>
        public virtual TextExpanderSettings UpdateSnippetsPath(string snippetsPath)
        {
            ArgumentNullException.ThrowIfNull(snippetsPath);
            return UpdateSettings(properties => properties.SnippetsPath = snippetsPath);
        }

        private void PublishStagedSettingsFile(string stagingPath, string settingsPath)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    _fileSystem.File.Move(stagingPath, settingsPath, overwrite: true);
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < MaxPublishAttempts - 1)
                {
                    Thread.Sleep(PublishRetryDelay);
                }
            }
        }

        private TextExpanderSettings ReadSettings(string settingsPath)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (!_fileSystem.File.Exists(settingsPath))
                    {
                        return new TextExpanderSettings();
                    }

                    string json;
                    using (FileSystemStream stream = _fileSystem.File.Open(settingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                    {
                        json = reader.ReadToEnd().Trim('\0');
                    }

                    using JsonDocument document = JsonDocument.Parse(json);
                    if (document.RootElement.ValueKind != JsonValueKind.Object
                        || !document.RootElement.TryGetProperty("properties", out JsonElement propertiesElement)
                        || propertiesElement.ValueKind != JsonValueKind.Object)
                    {
                        throw new JsonException("Text Expander settings must contain a 'properties' object.");
                    }

                    TextExpanderSettings? settings = document.Deserialize(SettingsSerializationContext.Default.TextExpanderSettings);
                    if (settings?.Properties is null)
                    {
                        throw new JsonException("Text Expander settings and their properties cannot be null.");
                    }

                    settings.Properties.SnippetsPath ??= string.Empty;
                    settings.Properties.InjectionBackend ??= "auto";
                    return settings;
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    return new TextExpanderSettings();
                }
                catch (IOException ex) when (ex is not PathTooLongException and not DriveNotFoundException && attempt < MaxReadAttempts - 1)
                {
                    Thread.Sleep(ReadRetryDelay);
                }
            }
        }

        private TextExpanderSettings UpdateSettings(Action<TextExpanderProperties> update)
        {
            string settingsPath = GetSettingsFilePath(TextExpanderSettings.ModuleName);
            string? directory = _fileSystem.Path.GetDirectoryName(settingsPath);
            if (string.IsNullOrEmpty(directory))
            {
                throw new IOException($"The settings folder for '{settingsPath}' could not be resolved.");
            }

            _fileSystem.Directory.CreateDirectory(directory);

            using (AcquireLockFile(settingsPath + ".lock"))
            {
                TextExpanderSettings settings = ReadSettings(settingsPath);
                update(settings.Properties);
                WriteAtomically(settings.ToJsonString(), directory, settingsPath);
                return settings;
            }
        }

        private FileSystemStream AcquireLockFile(string lockPath)
        {
            var timer = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    return _fileSystem.File.Open(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                }
                catch (IOException ex) when (ex is not DirectoryNotFoundException and not PathTooLongException and not DriveNotFoundException && timer.Elapsed < _lockTimeout)
                {
                    Thread.Sleep(LockRetryDelay);
                }
            }
        }

        private void WriteAtomically(string jsonSettings, string directory, string settingsPath)
        {
            byte[] payload = Encoding.UTF8.GetBytes(jsonSettings);
            string stagingPath = _fileSystem.Path.Combine(
                directory,
                $".{_fileSystem.Path.GetFileName(settingsPath)}.{Guid.NewGuid():N}.tmp");

            bool published = false;
            try
            {
                using (FileSystemStream stream = _fileSystem.File.Open(stagingPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(payload, 0, payload.Length);
                }

                PublishStagedSettingsFile(stagingPath, settingsPath);
                published = true;
            }
            finally
            {
                if (!published)
                {
                    TryDeleteStagingFile(stagingPath);
                }
            }
        }

        private void TryDeleteStagingFile(string stagingPath)
        {
            try
            {
                if (_fileSystem.File.Exists(stagingPath))
                {
                    _fileSystem.File.Delete(stagingPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.LogError($"Could not remove settings temporary file '{stagingPath}'.", ex);
            }
        }
    }
}
