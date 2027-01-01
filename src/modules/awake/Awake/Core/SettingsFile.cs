// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Text.Json;
using System.Threading;

using Awake.Core.Models;
using Awake.Core.Native;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;

using static Awake.Core.Native.Constants;

namespace Awake.Core;

/// <summary>
/// The settings file, through which PowerToys Settings and other programs control Awake.
/// </summary>
internal static class SettingsFile
{
    private const int MaximumAttempts = 10;
    private const int RetryDelayMilliseconds = 20;

    private static readonly string FilePath = Path.Combine(Constants.DataFolder, "settings.json");

    private static string? _content;
    private static DateTime _writeTime;

    /// <summary>
    /// Calls back when the file may have changed. When there is no file, creates one with the default settings.
    /// </summary>
    internal static void Watch(Action onChanged)
    {
        Directory.CreateDirectory(Constants.DataFolder);

        if (!File.Exists(FilePath))
        {
            Logger.LogError("The settings file does not exist. Scaffolding default configuration...");
            Write(new AwakeProperties());
        }

        nint change = Bridge.FindFirstChangeNotificationW(Constants.DataFolder, false, FILE_NOTIFY_CHANGE_FILE_NAME | FILE_NOTIFY_CHANGE_LAST_WRITE);
        if (change == INVALID_HANDLE_VALUE)
        {
            Logger.LogError($"Changes to {FilePath} will go unnoticed.");
            return;
        }

        MessageLoop.WaitFor(change, () =>
        {
            Bridge.FindNextChangeNotification(change);
            onChanged();
        });
    }

    /// <summary>
    /// Returns the settings in the file, or null when nobody saved it since Awake last read or wrote it.
    /// </summary>
    internal static AwakeProperties? Read()
    {
        AwakeProperties? settings = null;

        Retry(() =>
        {
            DateTime writeTime = File.GetLastWriteTimeUtc(FilePath);
            using StreamReader reader = new(FilePath, new FileStreamOptions { Share = FileShare.ReadWrite | FileShare.Delete });
            string content = reader.ReadToEnd().TrimEnd('\0');

            // Windows reports a single save several times. When the same settings are saved again later, somebody
            // wants them applied again: another 30 minutes, for instance.
            if (content != _content || (writeTime - _writeTime).Duration() > TimeSpan.FromSeconds(2))
            {
                settings = JsonSerializer.Deserialize(content, AwakeJsonContext.Default.AwakeSettings)?.Properties;
                (_content, _writeTime) = (content, writeTime);
            }
        });

        return settings;
    }

    internal static void Write(AwakeProperties settings)
    {
        string content = JsonSerializer.Serialize(new AwakeSettings { Properties = settings }, AwakeJsonContext.Default.AwakeSettings);

        Retry(() =>
        {
            File.WriteAllText(FilePath, content);
            (_content, _writeTime) = (content, File.GetLastWriteTimeUtc(FilePath));
        });
    }

    // Other programs use the file as well. When it is in use or half written, it is fine again in a moment.
    private static void Retry(Action action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            {
                if (attempt == MaximumAttempts)
                {
                    Logger.LogError($"Could not use {FilePath}.", e);
                    return;
                }

                Thread.Sleep(RetryDelayMilliseconds);
            }
        }
    }
}
