// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;

namespace Awake.Core
{
    internal static class Constants
    {
        internal const string AppName = "Awake";
        internal const string FullAppName = "PowerToys " + AppName;
        internal const string TrayWindowId = "Awake.MessageWindow";
        internal const string BuildRegistryLocation = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";

        // PowerToys Awake build code name. Used for exact logging
        // that does not map to PowerToys broad version schema to pinpoint
        // internal issues easier.
        // Format of the build ID is: CODENAME_MMDDYYYY, where MMDDYYYY
        // is representative of the date when the last change was made before
        // the pull request is issued.
        internal const string BuildId = "LIBRARIAN_12262026";

        // The event the PowerToys runner signals to ask Awake to exit. This is the value of
        // CommonSharedConstants::AWAKE_EXIT_EVENT (src/common/interop/shared_constants.h), kept
        // here so that Awake does not have to load the interop library to learn a constant. A unit
        // test verifies that the two stay identical.
        internal const string ExitEventName = @"Local\PowerToysAwakeExitEvent-c0d5e305-35fc-4fb5-83ec-f6070cfaf7fe";

        // The folder PowerToys keeps its data in, below the user's local application data folder.
        // This is the value of CommonSharedConstants::APPDATA_PATH.
        internal const string AppDataFolder = @"Microsoft\PowerToys";

        internal const string SettingsFileName = "settings.json";
        internal const string LanguageFileName = "language.json";

        private static string? _appDataDirectory;
        private static string? _version;

        /// <summary>
        /// Returns the PowerToys data folder of the current user.
        /// </summary>
        internal static string GetAppDataDirectory()
        {
            return _appDataDirectory ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppDataFolder);
        }

        /// <summary>
        /// Returns the version of this build of Awake: the name of its log folder, and the
        /// version it writes to the settings file.
        /// </summary>
        /// <remarks>
        /// This is the version of the assembly. Its file version, which ManagedCommon.Logger names
        /// the log folder after, is the same in every build of PowerToys, and a unit test makes
        /// sure it stays that way.
        /// </remarks>
        internal static string GetVersion()
        {
            return _version ??= typeof(Constants).Assembly.GetName().Version?.ToString() ?? "Unknown";
        }
    }
}
