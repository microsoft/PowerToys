// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;

using Awake.Core.Models;

namespace Awake.Core.Settings
{
    /// <summary>
    /// The content of the Awake settings file.
    /// </summary>
    /// <remarks>
    /// This mirrors Microsoft.PowerToys.Settings.UI.Library.AwakeSettings, the type the Settings
    /// application and the other PowerToys components use for the same file: the same members, the
    /// same defaults for members a file does not contain, and the same JSON when written (see
    /// <see cref="SettingsSerializer"/>). Awake keeps its own copy of these few fields so that it
    /// does not have to load the settings library, and the serialization machinery behind it,
    /// every time it starts. Unit tests compare the two.
    /// </remarks>
    internal sealed class AwakeSettingsModel
    {
        // From this many custom tray intervals on, their names are looked up in an index. A
        // settings file has a handful, which are found quicker by looking at each.
        private const int IndexedTrayTimeCount = 16;

        private Dictionary<string, int>? _trayTimeIndex;

        private string? _version;
        private bool _hasVersion;
        private DateTimeOffset _expirationDateTime;
        private bool _hasExpirationDateTime;

        internal string? Name { get; set; } = Constants.AppName;

        /// <summary>
        /// Gets or sets the version recorded in the file. A file without one gets the version of
        /// this build, as AwakeSettings does.
        /// </summary>
        internal string? Version
        {
            get
            {
                if (!_hasVersion)
                {
                    _version = Constants.GetVersion();
                    _hasVersion = true;
                }

                return _version;
            }

            set
            {
                _version = value;
                _hasVersion = true;
            }
        }

        internal bool KeepDisplayOn { get; set; }

        internal bool AllowDisplayOffWhileLocked { get; set; } = true;

        /// <summary>
        /// Gets or sets the mode as the number stored in the file. Any number can be stored;
        /// only the <see cref="AwakeMode"/> values mean something.
        /// </summary>
        internal int Mode { get; set; }

        internal uint IntervalHours { get; set; }

        internal uint IntervalMinutes { get; set; } = 1;

        /// <summary>
        /// Gets or sets the expiration date and time. A file without one gets the current date and
        /// time, as AwakeSettings does. That default is only worked out when somebody asks for
        /// it, because finding the local time zone is too expensive to do for a value that is
        /// normally read from the file.
        /// </summary>
        internal DateTimeOffset ExpirationDateTime
        {
            get
            {
                if (!_hasExpirationDateTime)
                {
                    _expirationDateTime = DateTimeOffset.Now;
                    _hasExpirationDateTime = true;
                }

                return _expirationDateTime;
            }

            set
            {
                _expirationDateTime = value;
                _hasExpirationDateTime = true;
            }
        }

        /// <summary>
        /// Gets the names of the custom intervals offered in the tray menu, in the order they
        /// appear in the file. <see cref="TrayTimeSeconds"/> holds the matching durations. Both
        /// are filled in while the file is read and stay as they are from then on, which the
        /// tray menu goes by: it is kept for as long as it shows the settings it was made from.
        /// </summary>
        internal string[] TrayTimeNames { get; private set; } = [];

        internal uint[] TrayTimeSeconds { get; private set; } = [];

        internal int TrayTimeCount { get; private set; }

        /// <summary>
        /// Adds a custom tray interval, or replaces the duration of the one with the same name:
        /// the behavior of the dictionary AwakeSettings keeps these in.
        /// </summary>
        internal void SetTrayTime(string name, uint seconds)
        {
            Dictionary<string, int>? index = _trayTimeIndex;

            if (index != null)
            {
                if (index.TryGetValue(name, out int position))
                {
                    TrayTimeSeconds[position] = seconds;
                    return;
                }
            }
            else
            {
                for (int i = 0; i < TrayTimeCount; i++)
                {
                    if (string.Equals(TrayTimeNames[i], name, StringComparison.Ordinal))
                    {
                        TrayTimeSeconds[i] = seconds;
                        return;
                    }
                }
            }

            if (TrayTimeCount == TrayTimeNames.Length)
            {
                int capacity = TrayTimeCount == 0 ? 4 : TrayTimeCount * 2;
                string[] names = new string[capacity];
                uint[] durations = new uint[capacity];
                Array.Copy(TrayTimeNames, names, TrayTimeCount);
                Array.Copy(TrayTimeSeconds, durations, TrayTimeCount);
                TrayTimeNames = names;
                TrayTimeSeconds = durations;
            }

            TrayTimeNames[TrayTimeCount] = name;
            TrayTimeSeconds[TrayTimeCount] = seconds;
            TrayTimeCount++;

            if (index != null)
            {
                index.Add(name, TrayTimeCount - 1);
            }
            else if (TrayTimeCount == IndexedTrayTimeCount)
            {
                // A file with this many intervals may have any number of them, and looking at
                // each for every new one would take ever longer.
                index = new Dictionary<string, int>(TrayTimeCount * 2, StringComparer.Ordinal);
                for (int i = 0; i < TrayTimeCount; i++)
                {
                    index.Add(TrayTimeNames[i], i);
                }

                _trayTimeIndex = index;
            }
        }

        internal void ClearTrayTimes()
        {
            TrayTimeNames = [];
            TrayTimeSeconds = [];
            TrayTimeCount = 0;
            _trayTimeIndex = null;
        }

        /// <summary>
        /// Puts every member stored under "properties" back to its default.
        /// </summary>
        internal void ResetProperties()
        {
            KeepDisplayOn = false;
            AllowDisplayOffWhileLocked = true;
            Mode = (int)AwakeMode.PASSIVE;
            IntervalHours = 0;
            IntervalMinutes = 1;
            _expirationDateTime = default;
            _hasExpirationDateTime = false;
            ClearTrayTimes();
        }
    }
}
