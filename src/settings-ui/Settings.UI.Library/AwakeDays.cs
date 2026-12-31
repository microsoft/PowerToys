// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    /// <summary>
    /// The days of the week, in the order of <see cref="DayOfWeek"/>.
    /// </summary>
    [Flags]
    public enum AwakeDays
    {
        NONE = 0,
        SUNDAY = 1,
        MONDAY = 2,
        TUESDAY = 4,
        WEDNESDAY = 8,
        THURSDAY = 16,
        FRIDAY = 32,
        SATURDAY = 64,
    }
}
