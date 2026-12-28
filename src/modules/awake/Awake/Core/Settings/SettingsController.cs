// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Runtime.CompilerServices;

using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Telemetry;

namespace Awake.Core.Settings
{
    /// <summary>
    /// Connects Awake to the PowerToys settings file when it runs with --use-pt-config.
    /// </summary>
    /// <remarks>
    /// <para>The file is the contract between Awake, the Settings application and everything else
    /// that drives Awake (the Command Palette extension, for one): whoever wants Awake to do
    /// something writes the file, and Awake follows it. That contract is unchanged, down to the
    /// bytes Awake writes.</para>
    /// <para>What changed is how Awake keeps up. The kernel tells it when something in the settings
    /// folder changes; no thread of Awake's waits for that. A change is acted on as soon as the
    /// file can be read in full, instead of after a fixed delay. And a change Awake makes itself,
    /// from the tray menu or when a timer ends, takes effect right away and is then written to
    /// the file; Awake no longer waits to be told about its own write to act on it.</para>
    /// </remarks>
    internal static unsafe class SettingsController
    {
        private const uint WatchFilter =
            Native.Constants.FILE_NOTIFY_CHANGE_FILE_NAME |
            Native.Constants.FILE_NOTIFY_CHANGE_SIZE |
            Native.Constants.FILE_NOTIFY_CHANGE_LAST_WRITE |
            Native.Constants.FILE_NOTIFY_CHANGE_CREATION;

        // A program that writes the file causes several notifications. When the file is found to
        // hold the settings that were acted on a moment ago, written anew, that is one of those
        // (or Awake's own write) and there is nothing to do. Later than this, the same settings
        // written again are a request to apply them again: a timed keep-awake starts over.
        private const long RepeatWindowMilliseconds = 2000;

        // The file is read while its writer may still be at it. An empty or incomplete file, or
        // one that is locked, is read again after a moment, this many times at most.
        private const uint ReadRetryMilliseconds = 15;
        private const int MaximumReadAttempts = 20;

        private const uint SaveRetryMilliseconds = 20;
        private const int MaximumSaveAttempts = 25;

        // A file that could not be written is left alone for this long before the settings
        // being needed has Awake try again.
        private const long SaveAgainAfterMilliseconds = 1000;

        private const uint WatchRetryMilliseconds = 5000;

        private const string ProcessSettingsCallerName = nameof(ProcessSettings);

        private static string? _directory;
        private static string? _path;

        private static AwakeSettingsModel? _settings;

        // What the file held when Awake last read or wrote it, whether that could be understood,
        // when the file was written and when Awake acted on it.
        private static byte[]? _content;
        private static bool _contentValid;
        private static long _lastWriteTime;
        private static long _handledAt;

        private static nint _watch;
        private static nint _watchWait;
        private static bool _watching;

        private static int _readAttempts;
        private static bool _readRetryPending;
        private static string? _readError;

        // Whether the file changed and could not be read, however often Awake tried. It is read
        // again when the settings are next needed.
        private static bool _fileUnread;

        private static int _saveAttempts;
        private static bool _savePending;

        // Whether Awake changed its settings and the file does not have the change: not yet, or
        // because it could not be written. In the second case that is reported once, and the
        // file is written when the settings are next needed.
        private static bool _fileBehind;
        private static bool _saveFailureReported;
        private static long _saveFailedAt;

        /// <summary>
        /// Gets the settings as Awake knows them, or null when the file never could be read.
        /// </summary>
        internal static AwakeSettingsModel? Current => _settings;

        /// <summary>
        /// Reads the settings file for the first time, creating it with default settings when it
        /// does not exist.
        /// </summary>
        internal static void Initialize()
        {
            _directory = Path.Combine(Constants.GetAppDataDirectory(), Constants.AppName);
            _path = Path.Combine(_directory, Constants.SettingsFileName);

            Logger.LogInfo("Reading configuration file: " + _path);

            // The folder is watched from before the file is read, so that a change made while
            // Awake starts is not lost.
            OpenWatch();

            byte[]? content = NativeFile.ReadAllBytes(_path, out long lastWriteTime, out int error);

            if (content == null && error is Native.Constants.ERROR_FILE_NOT_FOUND or Native.Constants.ERROR_PATH_NOT_FOUND)
            {
                Logger.LogError("The settings file does not exist. Scaffolding default configuration...");

                _settings = new AwakeSettingsModel();
                Save();

                if (_watch == 0)
                {
                    OpenWatch();
                }

                return;
            }

            Adopt(content, lastWriteTime, error);
        }

        /// <summary>
        /// Starts acting on changes of the settings file. Called once the message window exists.
        /// </summary>
        internal static void StartWatching()
        {
            _watching = true;

            if (_watch != 0)
            {
                ArmWatch();
            }
            else
            {
                TrayHelper.SetTimer(TimerId.SettingsWatch, WatchRetryMilliseconds, WatchRetryMilliseconds / 2);
            }

            if (_readRetryPending)
            {
                TrayHelper.SetTimer(TimerId.SettingsRetry, ReadRetryMilliseconds, Native.Constants.TIMERV_DEFAULT_COALESCING);
            }

            if (_savePending)
            {
                TrayHelper.SetTimer(TimerId.SettingsSave, SaveRetryMilliseconds, Native.Constants.TIMERV_DEFAULT_COALESCING);
            }
        }

        /// <summary>
        /// Something changed in the settings folder.
        /// </summary>
        internal static void OnDirectoryChanged()
        {
            // Ask for the next change before looking at this one, so that nothing falls between.
            if (_watch != 0)
            {
                if (Bridge.FindNextChangeNotification(_watch) != 0)
                {
                    ArmWatch();
                }
                else
                {
                    // The folder is gone, or can no longer be watched.
                    CloseWatch();
                }
            }

            HandleFileChange();
        }

        internal static void OnTimer(TimerId timer)
        {
            TrayHelper.KillTimer(timer);

            switch (timer)
            {
                case TimerId.SettingsRetry:
                    _readRetryPending = false;
                    HandleFileChange();
                    break;

                case TimerId.SettingsSave:
                    if (_savePending)
                    {
                        Save();
                    }

                    break;

                case TimerId.SettingsWatch:
                    if (_watch == 0 && OpenWatch())
                    {
                        // Catch up with what happened while nothing was watching.
                        HandleFileChange();
                    }
                    else if (_watch == 0)
                    {
                        TrayHelper.SetTimer(TimerId.SettingsWatch, WatchRetryMilliseconds, WatchRetryMilliseconds / 2);
                    }

                    break;
            }
        }

        /// <summary>
        /// Applies the settings Awake read while it started.
        /// </summary>
        internal static void ApplyInitialSettings()
        {
            if (_settings != null)
            {
                ProcessSettings();
            }
        }

        /// <summary>
        /// Brings Awake up to date with the settings file, in case it changed and Awake has not
        /// been told yet.
        /// </summary>
        /// <returns>false when there are no settings to work with.</returns>
        internal static bool EnsureCurrent()
        {
            CatchUp();
            return _settings != null;
        }

        /// <summary>
        /// Keeps the computer awake indefinitely, as asked for from the tray.
        /// </summary>
        internal static void SetIndefinite([CallerMemberName] string callerName = "")
        {
            if (!EnsureCurrent())
            {
                return;
            }

            AwakeSettingsModel settings = _settings!;

            if (settings.Mode != (int)AwakeMode.INDEFINITE)
            {
                TelemetryWriter.Write(TelemetryEventKind.IndefiniteKeepAwake);

                settings.Mode = (int)AwakeMode.INDEFINITE;

                // Awake does what was asked for and then writes it down. Writing the file takes
                // its time, and whoever asked is not kept waiting for it. The same goes for the
                // other changes made from the tray.
                ProcessSettings();
                Save();
            }
            else
            {
                Manager.SetIndefiniteKeepAwake(settings.KeepDisplayOn, callerName: callerName);
            }
        }

        /// <summary>
        /// Goes back to the power plan of the computer, as asked for from the tray or because a
        /// timed or expirable keep-awake ended.
        /// </summary>
        internal static void SetPassive([CallerMemberName] string callerName = "")
        {
            // When a timer ends there is no reason to think that the file changed, and nothing
            // else to do if it cannot be read.
            CatchUp();

            AwakeSettingsModel? settings = _settings;

            if (settings != null && settings.Mode != (int)AwakeMode.PASSIVE)
            {
                Manager.LogPassiveKeepAwakeRequest(callerName);

                settings.Mode = (int)AwakeMode.PASSIVE;
                ProcessSettings();
                Save();
            }
            else
            {
                Manager.SetPassiveKeepAwake(callerName);
            }
        }

        /// <summary>
        /// Keeps the computer awake for an interval chosen in the tray menu.
        /// </summary>
        internal static void SetTimed(uint seconds, [CallerMemberName] string callerName = "")
        {
            if (EnsureCurrent())
            {
                StartTimed(seconds, _settings!.KeepDisplayOn, callerName, 0);
            }
        }

        /// <summary>
        /// Keeps the computer awake for one of the intervals of the tray menu, named by its
        /// place in the menu as the settings stand.
        /// </summary>
        internal static void SetTimedByIndex(int index, [CallerMemberName] string callerName = "")
        {
            if (!EnsureCurrent())
            {
                return;
            }

            AwakeSettingsModel settings = _settings!;
            int count = settings.TrayTimeCount == 0 ? TrayHelper.DefaultTrayTimeCount : settings.TrayTimeCount;

            if (index >= 0 && index < count)
            {
                uint targetTime = settings.TrayTimeCount == 0 ? TrayHelper.GetDefaultTrayTime(index) : settings.TrayTimeSeconds[index];
                StartTimed(targetTime, settings.KeepDisplayOn, callerName, 0);
            }
            else
            {
                Logger.LogError("Custom tray time index " + index + " is out of range. Available entries: " + count);
            }
        }

        /// <summary>
        /// Sets the display settings: turns keeping the display on off when it is on, and on
        /// when it is off.
        /// </summary>
        /// <param name="shown">What the setting was shown as to whoever asks for the change, when
        /// it was shown; the setting then becomes the opposite of that. Null to go by the
        /// setting as it is.</param>
        /// <param name="callerName">Who asks.</param>
        internal static void ToggleDisplay(bool? shown, [CallerMemberName] string callerName = "")
        {
            Logger.LogInfo("Setting display configuration from settings. Invoked by " + callerName + ".");

            if (!Manager.IsUsingPowerToysConfig || !EnsureCurrent())
            {
                return;
            }

            AwakeSettingsModel settings = _settings!;
            bool keepDisplayOn = !(shown ?? settings.KeepDisplayOn);

            if (settings.KeepDisplayOn != keepDisplayOn)
            {
                settings.KeepDisplayOn = keepDisplayOn;
                ApplyDisplayChange(settings);
            }
        }

        /// <summary>
        /// Turns letting the display go off while the session is locked on or off.
        /// </summary>
        /// <param name="shown">As for <see cref="ToggleDisplay"/>.</param>
        /// <param name="callerName">Who asks.</param>
        internal static void ToggleAllowDisplayOffWhileLocked(bool? shown, [CallerMemberName] string callerName = "")
        {
            Logger.LogInfo("Toggling lock display policy. Invoked by " + callerName + ".");

            if (!Manager.IsUsingPowerToysConfig || !EnsureCurrent())
            {
                return;
            }

            AwakeSettingsModel settings = _settings!;
            bool allowDisplayOff = !(shown ?? settings.AllowDisplayOffWhileLocked);

            if (settings.AllowDisplayOffWhileLocked != allowDisplayOff)
            {
                settings.AllowDisplayOffWhileLocked = allowDisplayOff;
                ApplyDisplayChange(settings);
            }
        }

        // A change of how the display is treated, made from the tray.
        private static void ApplyDisplayChange(AwakeSettingsModel settings)
        {
            if (settings.Mode == (int)AwakeMode.TIMED && Manager.IsTimedKeepAwakeRunning)
            {
                // The keep-awake goes on with the time it has left; only what it asks of the
                // display changes.
                TelemetryWriter.Write(TelemetryEventKind.TimedKeepAwake);
                Manager.UpdateDisplaySettings(settings.KeepDisplayOn, settings.AllowDisplayOffWhileLocked);
            }
            else
            {
                ProcessSettings();
            }

            Save();
        }

        // Looks at the settings file when it may have changed since Awake last read it.
        private static void CatchUp()
        {
            // Whatever happens in the folder signals the watch, and the watch stays signaled
            // until Awake asks for the next change, which it does before it reads the file. A
            // watch that is not signaled says that the file is as Awake read it, and asking the
            // watch takes a microsecond where reading the file takes hundreds. Without a watch,
            // while a read is to be repeated, or when the file could not be read after it last
            // changed, it is the file that is asked.
            if (_watch == 0 || _readRetryPending || _fileUnread || Bridge.WaitForSingleObject(_watch, 0) != Native.Constants.WAIT_TIMEOUT)
            {
                HandleFileChange();
            }

            // A change of Awake's own that could not be written when it was made is written now,
            // unless the file has said something else since.
            if (_fileBehind && !_savePending && Environment.TickCount64 - _saveFailedAt >= SaveAgainAfterMilliseconds)
            {
                Save();
            }
        }

        // Looks at the settings file and acts on it when it holds something new.
        private static void HandleFileChange()
        {
            if (_path == null)
            {
                return;
            }

            byte[]? content = NativeFile.ReadAllBytes(_path, out long lastWriteTime, out int error);

            if (Adopt(content, lastWriteTime, error))
            {
                Logger.LogInfo("Detected a settings file change. Updating configuration...");
                ProcessSettings();
            }
        }

        // Takes over what was read from the file. Returns whether there are settings to act on.
        private static bool Adopt(byte[]? content, long lastWriteTime, int error)
        {
            if (content == null)
            {
                if (error is Native.Constants.ERROR_FILE_NOT_FOUND or Native.Constants.ERROR_PATH_NOT_FOUND)
                {
                    // Deleted. Awake goes on with the settings it has.
                    CancelReadRetry();
                    return false;
                }

                RetryRead("The settings file cannot be read. Error code: " + error);
                return false;
            }

            if (content.Length == 0)
            {
                RetryRead("The settings file is empty.");
                return false;
            }

            long now = Environment.TickCount64;

            if (_content != null && content.AsSpan().SequenceEqual(_content))
            {
                CancelReadRetry();

                bool written = lastWriteTime != _lastWriteTime;
                _lastWriteTime = lastWriteTime;

                if (!written || !_contentValid)
                {
                    return false;
                }

                // Written anew, with what it held before.
                if (_savePending)
                {
                    // Awake has changed its settings since and is about to write them. Whoever
                    // wrote the file in the meantime had nothing new to say.
                    return false;
                }

                if (_fileBehind)
                {
                    // Awake changed its settings and could not write them, so it no longer goes
                    // by what the file says. Now another program has written the file: what it
                    // says is asked for, and Awake goes by it again.
                    if (SettingsSerializer.TryDeserialize(content, out AwakeSettingsModel? same))
                    {
                        _settings = same;
                    }

                    _fileBehind = false;
                    _handledAt = now;
                    return true;
                }

                // A moment after Awake acted on it, this is the same request heard twice.
                if (now - _handledAt < RepeatWindowMilliseconds)
                {
                    return false;
                }

                _handledAt = now;
                return true;
            }

            if (!SettingsSerializer.TryDeserialize(content, out AwakeSettingsModel? settings))
            {
                // Half written, most likely.
                if (!RetryRead("The settings file does not hold valid settings."))
                {
                    // It stays like this. Remember it, so that it is reported once.
                    _content = content;
                    _contentValid = false;
                    _lastWriteTime = lastWriteTime;
                }

                return false;
            }

            CancelReadRetry();

            // Somebody else wrote the file after Awake changed its settings but before it got to
            // write them: theirs is the last word.
            DropPendingSave();

            _settings = settings;
            _content = content;
            _contentValid = true;
            _lastWriteTime = lastWriteTime;
            _handledAt = now;
            return true;
        }

        // Asks for the file to be read again in a moment. Returns false, after reporting the
        // problem, when that has been tried often enough.
        private static bool RetryRead(string error)
        {
            _readError = error;

            if (_readRetryPending)
            {
                // The file was looked at between two tries, because the settings were needed or
                // because the folder changed again. That was not one of the tries: those are
                // counted, and spaced, by the timer, however often somebody looks in between.
                return true;
            }

            if (++_readAttempts < MaximumReadAttempts)
            {
                _readRetryPending = true;
                TrayHelper.SetTimer(TimerId.SettingsRetry, ReadRetryMilliseconds, Native.Constants.TIMERV_DEFAULT_COALESCING);
                return true;
            }

            // Reported once, not each time the settings are needed while it stays like this.
            bool reported = _fileUnread;
            CancelReadRetry();
            _fileUnread = true;

            if (!reported)
            {
                Logger.LogError("There was a problem reading the configuration file. Error: " + _readError);
            }

            return false;
        }

        private static void CancelReadRetry()
        {
            _readAttempts = 0;
            _fileUnread = false;

            if (_readRetryPending)
            {
                _readRetryPending = false;
                TrayHelper.KillTimer(TimerId.SettingsRetry);
            }
        }

        // Does what the settings say.
        private static void ProcessSettings()
        {
            AwakeSettingsModel settings = _settings!;

            Logger.LogInfo("Identified custom time shortcuts for the tray: " + settings.TrayTimeCount);

            Manager.SetAllowDisplayOffWhileLocked(settings.AllowDisplayOffWhileLocked);

            switch ((AwakeMode)settings.Mode)
            {
                case AwakeMode.PASSIVE:
                    Manager.SetPassiveKeepAwake();
                    break;

                case AwakeMode.INDEFINITE:
                    Manager.SetIndefiniteKeepAwake(settings.KeepDisplayOn);
                    break;

                case AwakeMode.TIMED:
                    uint computedTime = (settings.IntervalHours * 3600) + (settings.IntervalMinutes * 60);
                    StartTimed(computedTime, settings.KeepDisplayOn, ProcessSettingsCallerName, 0);
                    break;

                case AwakeMode.EXPIRABLE:
                    // When we are loading from the settings file, let's make sure that we never
                    // get users in a state where the expirable keep-awake is in the past.
                    bool expired = settings.ExpirationDateTime.UtcTicks <= DateTime.UtcNow.Ticks;
                    if (expired)
                    {
                        settings.ExpirationDateTime = DateTimeOffset.Now.AddMinutes(5);
                    }

                    Manager.SetExpirableKeepAwake(settings.ExpirationDateTime, settings.KeepDisplayOn);

                    if (expired)
                    {
                        Save();
                    }

                    break;

                default:
                    Logger.LogError("Unknown mode of operation. Check config file.");
                    break;
            }
        }

        // Starts a timed keep-awake. The settings file stores the interval as hours and minutes,
        // so an interval that is not written that way is first put that way, started as the file
        // is going to have it, and then written.
        private static void StartTimed(uint seconds, bool keepDisplayOn, string callerName, int depth)
        {
            AwakeSettingsModel settings = _settings!;

            TrayText.ToIntervalHoursAndMinutes(seconds, out uint hours, out uint minutes);

            bool settingsChanged = settings.Mode != (int)AwakeMode.TIMED ||
                                   settings.IntervalHours != hours ||
                                   settings.IntervalMinutes != minutes;

            if (settingsChanged && depth < 4)
            {
                Manager.LogTimedKeepAwakeRequest(seconds, keepDisplayOn, callerName);

                settings.Mode = (int)AwakeMode.TIMED;
                settings.IntervalHours = hours;
                settings.IntervalMinutes = minutes;

                Logger.LogInfo("Identified custom time shortcuts for the tray: " + settings.TrayTimeCount);
                Manager.SetAllowDisplayOffWhileLocked(settings.AllowDisplayOffWhileLocked);

                StartTimed((hours * 3600) + (minutes * 60), settings.KeepDisplayOn, ProcessSettingsCallerName, depth + 1);

                Save();
                return;
            }

            Manager.SetTimedKeepAwake(seconds, keepDisplayOn, callerName);
        }

        // Writes the settings to the file, in place, as the other PowerToys components do.
        private static void Save()
        {
            byte[] content = SettingsSerializer.Serialize(_settings!);

            int error = NativeFile.WriteAllBytes(_path!, content);

            if (error == Native.Constants.ERROR_PATH_NOT_FOUND)
            {
                try
                {
                    Directory.CreateDirectory(_directory!);
                    error = NativeFile.WriteAllBytes(_path!, content);
                }
                catch (Exception)
                {
                    // Reported below.
                }
            }

            if (error == Native.Constants.ERROR_SUCCESS)
            {
                _content = content;
                _contentValid = true;
                _lastWriteTime = NativeFile.GetLastWriteTime(_path!);
                _handledAt = Environment.TickCount64;

                DropPendingSave();
                return;
            }

            _fileBehind = true;

            // Another program has the file open, or is doing something with it that keeps it
            // from being written for the moment: a scanner that looks at what was just written
            // has it mapped, and a file that is being replaced cannot be opened. Awake already
            // acts on the new settings; the file follows as soon as it can be written.
            bool busy = error is Native.Constants.ERROR_SHARING_VIOLATION
                or Native.Constants.ERROR_LOCK_VIOLATION
                or Native.Constants.ERROR_ACCESS_DENIED
                or Native.Constants.ERROR_USER_MAPPED_FILE;

            if (busy && ++_saveAttempts < MaximumSaveAttempts)
            {
                _savePending = true;
                TrayHelper.SetTimer(TimerId.SettingsSave, SaveRetryMilliseconds, Native.Constants.TIMERV_DEFAULT_COALESCING);
                return;
            }

            if (!_saveFailureReported)
            {
                _saveFailureReported = true;
                Logger.LogError("Exception encountered while saving " + Constants.AppName + " settings. Error code: " + error);
            }

            // What Awake does and what the file says now differ, until the file is written by
            // somebody else or can be written by Awake: it tries when the settings are next
            // needed.
            _saveFailedAt = Environment.TickCount64;
            _saveAttempts = 0;
            if (_savePending)
            {
                _savePending = false;
                TrayHelper.KillTimer(TimerId.SettingsSave);
            }
        }

        // The file has what Awake has, or what Awake has is no longer wanted: there is nothing
        // left to write.
        private static void DropPendingSave()
        {
            _fileBehind = false;
            _saveFailureReported = false;
            _saveAttempts = 0;

            if (_savePending)
            {
                _savePending = false;
                TrayHelper.KillTimer(TimerId.SettingsSave);
            }
        }

        private static bool OpenWatch()
        {
            nint handle;
            fixed (char* directory = _directory)
            {
                handle = Bridge.FindFirstChangeNotificationW(directory, 0, WatchFilter);
            }

            if (handle == Native.Constants.INVALID_HANDLE_VALUE)
            {
                return false;
            }

            _watch = handle;

            if (_watching)
            {
                ArmWatch();
            }

            return _watch != 0;
        }

        // Has Awake told of the next change in the folder. Should that not be possible, the
        // folder is not watched for now.
        private static void ArmWatch()
        {
            if (_watchWait == 0)
            {
                _watchWait = NativeWait.Register(_watch, TrayHelper.SettingsChangedMessage);
            }
            else
            {
                NativeWait.Rearm(_watchWait, _watch);
            }

            if (_watchWait == 0)
            {
                CloseWatch();
            }
        }

        // Stops watching the folder, and has Awake try to watch it again in a while.
        private static void CloseWatch()
        {
            _ = Bridge.FindCloseChangeNotification(_watch);
            _watch = 0;
            TrayHelper.SetTimer(TimerId.SettingsWatch, WatchRetryMilliseconds, WatchRetryMilliseconds / 2);
        }
    }
}
