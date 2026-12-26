// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using PowerToys.FileLocksmithLib.Interop;
using PowerToys.FileLocksmithUI.Helpers;
using PowerToys.FileLocksmithUI.ViewModels;

namespace PowerToys.FileLocksmithUI.Views
{
    public sealed partial class MainPage : Page
    {
        private bool _isEndTaskInProgress;

        public MainViewModel ViewModel { get; private set; }

        public MainPage()
        {
            this.InitializeComponent();
            ViewModel = new MainViewModel();
            DataContext = ViewModel;
        }

        private async void ShowSelectedPathsButton_Click(object sender, RoutedEventArgs e)
        {
            // WinUI shows only one ContentDialog at a time, and End task may be about to show one.
            if (_isEndTaskInProgress)
            {
                return;
            }

            await SelectedFilesListDialog.ShowAsync();
        }

        private async void ShowProcessFiles_Click(object sender, RoutedEventArgs e)
        {
            // WinUI shows only one ContentDialog at a time, and End task may be about to show one.
            if (_isEndTaskInProgress)
            {
                return;
            }

            var processResult = (ProcessResult)((FrameworkElement)sender).DataContext;
            ProcessFilesListDialogTextBlock.Text = string.Join(Environment.NewLine, processResult.files);

            await ProcessFilesListDialog.ShowAsync();
        }

        private async void EndTask_Click(object sender, RoutedEventArgs e)
        {
            // Read the row before awaiting: the ListView can recycle the sender while awaiting.
            var process = (ProcessResult)((FrameworkElement)sender).DataContext;
            if (_isEndTaskInProgress)
            {
                return;
            }

            try
            {
                _isEndTaskInProgress = true;

                var ownerKind = ProcessOwner.Classify(process.userSid, ProcessOwner.CurrentUserSid);

                // Read the setting now, not when the window opened, so a change in Settings applies to open windows.
                var skipConfirmation = ownerKind == ProcessOwnerKind.CurrentUser && await ViewModel.ReadConfirmOnlyForOthersAsync();

                // The process may have exited, or the list may have been reloaded, while the setting was read.
                if (!ViewModel.Processes.Contains(process))
                {
                    return;
                }

                if (skipConfirmation)
                {
                    ViewModel.EndTask(process);
                    return;
                }

                var loader = ResourceLoaderInstance.ResourceLoader;
                EndTaskConfirmProcessName.Text = process.name;

                // The account name lookup can fail while the SID is still known.
                var ownerName = string.IsNullOrEmpty(process.user) ? process.userSid : process.user;
                EndTaskConfirmMessage.Text = ownerKind == ProcessOwnerKind.OtherUser
                    ? string.Format(CultureInfo.CurrentCulture, loader.GetString("EndTaskConfirmOtherUserMessage"), ownerName)
                    : loader.GetString("EndTaskConfirmMessage");
                EndTaskConfirmSystemWarning.Visibility = ownerKind == ProcessOwnerKind.System ? Visibility.Visible : Visibility.Collapsed;

                // The row is gone if the process exited while the dialog was open; then there is nothing to end.
                if (await EndTaskConfirmDialog.ShowAsync() == ContentDialogResult.Primary && ViewModel.Processes.Contains(process))
                {
                    ViewModel.EndTask(process);
                }
            }
            finally
            {
                _isEndTaskInProgress = false;
            }
        }

        private void EndTaskConfirmDialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
        {
            // The dialog is reused, so start each confirmation at the top of the process name.
            // Done here because the ScrollViewer ignores ChangeView while the dialog is closed.
            EndTaskConfirmScrollViewer.ChangeView(null, 0, null, true);
        }
    }
}
