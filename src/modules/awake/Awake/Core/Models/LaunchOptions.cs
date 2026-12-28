// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Awake.Core.Models
{
    /// <summary>
    /// What the command line asks for.
    /// </summary>
    internal struct LaunchOptions
    {
        // What the options are called on the command line, in full and in short.
        public const string UsePtConfigName = "--use-pt-config";
        public const string UsePtConfigAlias = "-c";
        public const string DisplayOnName = "--display-on";
        public const string DisplayOnAlias = "-d";
        public const string TimeLimitName = "--time-limit";
        public const string TimeLimitAlias = "-t";
        public const string PidName = "--pid";
        public const string PidAlias = "-p";
        public const string ExpireAtName = "--expire-at";
        public const string ExpireAtAlias = "-e";
        public const string UseParentPidName = "--use-parent-pid";
        public const string UseParentPidAlias = "-u";

        /// <summary>Follow the PowerToys settings file.</summary>
        public bool UsePtConfig;

        /// <summary>Keep the display on as well.</summary>
        public bool DisplayOn;

        /// <summary>The number of seconds to keep the computer awake for.</summary>
        public uint TimeLimit;

        /// <summary>The process to keep the computer awake for.</summary>
        public int Pid;

        /// <summary>The date and time to keep the computer awake until, as given.</summary>
        public string ExpireAt;

        /// <summary>Keep the computer awake for the process that started Awake.</summary>
        public bool UseParentPid;
    }
}
