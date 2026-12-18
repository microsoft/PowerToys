// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics.CodeAnalysis;
using Awake.ViewModels;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;

namespace Awake
{
    /// <summary>
    /// Lets the user configure a custom keep-awake duration (hours/minutes) or an "until a
    /// specific date and time" expiration. Edits stay local to this page until Apply, so going
    /// Back discards them and a running session isn't restarted on every keystroke.
    /// </summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicMethods)]
    public sealed partial class AwakeCustomTimePage : Page
    {
        private AwakeFlyoutNavigationContext? _context;
        private bool _loading;

        public AwakeCustomTimePage()
        {
            InitializeComponent();

            // Keyboard users land on the duration/date selector rather than the flyout's previous focus.
            Loaded += (_, _) => CustomTypeSelector.Focus(FocusState.Programmatic);
        }

        public AwakeFlyoutViewModel ViewModel { get; private set; } = default!;

        private bool IsUntilSelected => CustomTypeSelector.SelectedIndex == 1;

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            if (e.Parameter is AwakeFlyoutNavigationContext context)
            {
                _context = context;
                ViewModel = context.ViewModel;

                _loading = true;
                try
                {
                    IntervalHoursInput.Value = ViewModel.CustomHours;
                    IntervalMinutesInput.Value = ViewModel.CustomMinutes;
                    DateTimeOffset until = ViewModel.CustomUntil.ToLocalTime();
                    ExpirationDatePicker.Date = new DateTimeOffset(until.Date, until.Offset);
                    ExpirationTimePicker.Time = new TimeSpan(until.Hour, until.Minute, 0);

                    // Open on the tab that matches the running session, otherwise the last choice.
                    // The SwitchPresenter swaps the duration/until panels off this selection in XAML.
                    CustomTypeSelector.SelectedIndex = ViewModel.Mode switch
                    {
                        AwakeMode.EXPIRABLE => 1,
                        AwakeMode.TIMED => 0,
                        _ => ViewModel.PendingCustomIsUntil ? 1 : 0,
                    };
                }
                finally
                {
                    _loading = false;
                }

                UpdateApplyState();
            }
        }

        private void OnApplyClick(object sender, RoutedEventArgs e)
        {
            if (!CanApply())
            {
                return;
            }

            if (IsUntilSelected)
            {
                ViewModel.SetCustomUntil(AwakeFlyoutViewModel.CombineDateAndTime(ExpirationDatePicker.Date, ExpirationTimePicker.Time)!.Value);
            }
            else
            {
                ViewModel.SetCustomDuration(ReadWholeNumber(IntervalHoursInput), ReadWholeNumber(IntervalMinutesInput));
            }

            GoBack();
        }

        private void OnCustomTypeChanged(object sender, SelectionChangedEventArgs e) => UpdateApplyState();

        private void OnCustomValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => UpdateApplyState();

        private void OnCustomDateChanged(object sender, DatePickerValueChangedEventArgs e) => UpdateApplyState();

        private void OnCustomTimeChanged(object sender, TimePickerValueChangedEventArgs e) => UpdateApplyState();

        private void UpdateApplyState()
        {
            if (!_loading && CustomApplyButton is not null)
            {
                CustomApplyButton.IsEnabled = CanApply();
            }
        }

        // A zero duration or an end time in the past would end the session immediately; a local time
        // skipped by a daylight saving change doesn't exist.
        private bool CanApply()
        {
            if (IsUntilSelected)
            {
                return AwakeFlyoutViewModel.CombineDateAndTime(ExpirationDatePicker.Date, ExpirationTimePicker.Time) is { } until
                    && until > DateTimeOffset.Now;
            }

            return ReadWholeNumber(IntervalHoursInput) + ReadWholeNumber(IntervalMinutesInput) > 0;
        }

        // A cleared NumberBox reports NaN; treat it (and anything out of range) as the nearest valid value.
        private static uint ReadWholeNumber(NumberBox box)
        {
            double value = box.Value;
            if (double.IsNaN(value) || value <= 0)
            {
                return 0;
            }

            return (uint)Math.Round(Math.Min(value, box.Maximum));
        }

        private void OnBackClick(object sender, RoutedEventArgs e) => GoBack();

        private void OnKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Escape)
            {
                GoBack();
                e.Handled = true;
            }
        }

        private void GoBack()
        {
            if (Frame != null && Frame.CanGoBack)
            {
                Frame.GoBack();
            }
        }
    }
}
