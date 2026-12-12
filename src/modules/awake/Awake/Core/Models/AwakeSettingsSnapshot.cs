// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using Microsoft.PowerToys.Settings.UI.Library;

namespace Awake.Core.Models
{
    /// <summary>
    /// The parts of the Awake settings that define which keep-awake session runs (not the screen
    /// options). Used to tell a settings write that changes the session apart from one that doesn't.
    /// </summary>
    internal readonly record struct AwakeSettingsSnapshot(AwakeMode Mode, uint IntervalHours, uint IntervalMinutes, DateTimeOffset ExpirationDateTime)
    {
        public static AwakeSettingsSnapshot From(AwakeProperties properties)
        {
            ArgumentNullException.ThrowIfNull(properties);
            return new(properties.Mode, properties.IntervalHours, properties.IntervalMinutes, properties.ExpirationDateTime);
        }
    }
}
