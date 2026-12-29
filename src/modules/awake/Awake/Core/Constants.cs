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
        internal const string BuildId = "DIDACT_01182026";

        // CommonSharedConstants::AWAKE_EXIT_EVENT in src/common/interop/shared_constants.h.
        internal const string ExitEventName = @"Local\PowerToysAwakeExitEvent-c0d5e305-35fc-4fb5-83ec-f6070cfaf7fe";

        internal static readonly string Version = typeof(Constants).Assembly.GetName().Version!.ToString();

        // The way PowerToys writes its version.
        internal static readonly string Title = $"{FullAppName} v{typeof(Constants).Assembly.GetName().Version!.ToString(3)}";

        internal static readonly string PowerToysFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys");

        internal static readonly string DataFolder = Path.Combine(PowerToysFolder, AppName);
    }
}
