// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace Awake.PerformanceTests
{
    /// <summary>
    /// The Awake settings file of the current user. Awake reads it from a fixed location, so the
    /// harness saves the user's file before the first scenario and puts it back at the end.
    /// </summary>
    /// <remarks>
    /// What is saved is also kept in a file beside the settings file for as long as a measuring
    /// process is at work. A run that ends without a chance to put the settings back, as when
    /// the machine goes down, leaves that file behind, and the next run puts them back from it.
    /// </remarks>
    internal sealed class AwakeSettingsFile
    {
        internal const int ModePassive = 0;
        internal const int ModeIndefinite = 1;
        internal const int ModeTimed = 2;
        internal const int ModeExpirable = 3;

        // The date in the file when a scenario does not give one. It is always the same, so that
        // the file holds the same bytes whenever the same settings are written: an antivirus
        // program takes longer over content it has not seen before, and whoever opens the file
        // next waits for it.
        private static readonly DateTimeOffset _fixedExpiration = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        private byte[]? _original;
        private bool _saved;

        internal AwakeSettingsFile()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            FilePath = Path.Combine(localAppData, "Microsoft", "PowerToys", "Awake", "settings.json");
        }

        internal string FilePath { get; }

        private string BackupPath => FilePath + ".before-performance-tests";

        /// <summary>
        /// Remembers the current content of the file (or its absence), unless a run before this
        /// one left what it had remembered: then that is what is put back.
        /// </summary>
        /// <returns>true when the file holds what a run that was cut short left in it.</returns>
        internal bool Save()
        {
            byte[]? current = File.Exists(FilePath) ? File.ReadAllBytes(FilePath) : null;
            bool leftBehind = false;
            if (TryReadBackup(out byte[]? kept))
            {
                _original = kept;
                leftBehind = !Same(current, kept);
            }
            else
            {
                _original = current;
                WriteBackup(current);
            }

            _saved = true;
            return leftBehind;
        }

        /// <summary>
        /// Puts back what <see cref="Save"/> remembered. A file that is as it was is not touched:
        /// an Awake that runs takes every write for a change of its settings.
        /// </summary>
        /// <returns>What kept the file from being put back, or null.</returns>
        internal string? Restore()
        {
            if (!_saved)
            {
                return null;
            }

            // An Awake that is just going away may still have the file open.
            const int Attempts = 10;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    byte[]? current = File.Exists(FilePath) ? File.ReadAllBytes(FilePath) : null;
                    if (_original is null)
                    {
                        if (current is not null)
                        {
                            File.Delete(FilePath);
                        }
                    }
                    else if (!Same(current, _original))
                    {
                        File.WriteAllBytes(FilePath, _original);
                    }

                    File.Delete(BackupPath);
                    return null;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (attempt == Attempts)
                    {
                        return ex.Message;
                    }

                    Thread.Sleep(100);
                }
            }
        }

        private static bool Same(byte[]? one, byte[]? other)
        {
            return one is null ? other is null : other is not null && one.AsSpan().SequenceEqual(other);
        }

        /// <summary>
        /// Reads what a run remembered: one byte that says whether there was a settings file,
        /// and then its content.
        /// </summary>
        private bool TryReadBackup(out byte[]? original)
        {
            original = null;
            if (!File.Exists(BackupPath))
            {
                return false;
            }

            byte[] kept = File.ReadAllBytes(BackupPath);
            if (kept.Length == 0)
            {
                return false;
            }

            original = kept[0] == 0 ? null : kept.AsSpan(1).ToArray();
            return true;
        }

        private void WriteBackup(byte[]? original)
        {
            byte[] kept = new byte[1 + (original?.Length ?? 0)];
            kept[0] = (byte)(original is null ? 0 : 1);
            original?.CopyTo(kept, 1);

            // Whole or not at all: it is what the user gets back after a power cut.
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string unfinished = BackupPath + ".new";
            File.WriteAllBytes(unfinished, kept);
            File.Move(unfinished, BackupPath, overwrite: true);
        }

        /// <summary>
        /// Writes a settings file the way the PowerToys runner does when the Settings app changes a
        /// value: the file is truncated and rewritten in place, readers are not locked out.
        /// </summary>
        internal void Write(int mode, bool keepDisplayOn, uint intervalHours = 0, uint intervalMinutes = 1, DateTimeOffset? expiration = null)
        {
            using MemoryStream buffer = new MemoryStream(256);
            using (Utf8JsonWriter writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteStartObject("properties");
                writer.WriteBoolean("keepDisplayOn", keepDisplayOn);
                writer.WriteBoolean("allowDisplayOffWhileLocked", true);
                writer.WriteNumber("mode", mode);
                writer.WriteNumber("intervalHours", intervalHours);
                writer.WriteNumber("intervalMinutes", intervalMinutes);
                writer.WriteString("expirationDateTime", expiration ?? _fixedExpiration);
                writer.WriteStartObject("customTrayTimes");
                writer.WriteEndObject();
                writer.WriteEndObject();
                writer.WriteString("name", "Awake");
                writer.WriteString("version", "0.0.1");
                writer.WriteEndObject();
            }

            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            using FileStream file = new FileStream(FilePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite, bufferSize: 0);
            file.Write(buffer.GetBuffer(), 0, (int)buffer.Length);
        }

        /// <summary>Reads the mode currently stored in the file, or -1 when it cannot be read.</summary>
        internal int ReadMode()
        {
            try
            {
                using FileStream file = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using JsonDocument document = JsonDocument.Parse(file);
                return document.RootElement.GetProperty("properties").GetProperty("mode").GetInt32();
            }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or System.Collections.Generic.KeyNotFoundException)
            {
                return -1;
            }
        }
    }
}
