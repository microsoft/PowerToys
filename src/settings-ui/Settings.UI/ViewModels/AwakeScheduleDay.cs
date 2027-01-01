// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;

using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;

namespace Microsoft.PowerToys.Settings.UI.ViewModels
{
    /// <summary>
    /// A day of the week on which the schedule of Awake can begin.
    /// </summary>
    public sealed partial class AwakeScheduleDay(AwakeViewModel viewModel, DayOfWeek day, DateTimeFormatInfo names) : Observable
    {
        private readonly AwakeDays _day = (AwakeDays)(1 << (int)day);

        public string Name { get; } = names.GetDayName(day);

        public string ShortName { get; } = names.GetAbbreviatedDayName(day);

        public bool IsOn
        {
            get => viewModel.ModuleSettings.Properties.ScheduleDays.HasFlag(_day);
            set
            {
                if (IsOn != value)
                {
                    viewModel.ModuleSettings.Properties.ScheduleDays ^= _day;
                    viewModel.NotifyPropertyChanged(nameof(viewModel.ScheduleDays));
                }
            }
        }

        public void Refresh() => OnPropertyChanged(nameof(IsOn));
    }
}
