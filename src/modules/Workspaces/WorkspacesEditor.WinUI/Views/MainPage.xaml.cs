// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using WorkspacesEditor.Helpers;
using WorkspacesEditor.Models;
using WorkspacesEditor.ViewModels;

namespace WorkspacesEditor.Views
{
    public sealed partial class MainPage : Page
    {
        public MainViewModel ViewModel { get; private set; }

        public MainPage()
        {
            this.InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is MainViewModel vm)
            {
                ViewModel = vm;
                this.DataContext = vm;
                Bindings.Update();

                vm.PropertyChanged -= ViewModel_PropertyChanged;
                vm.PropertyChanged += ViewModel_PropertyChanged;
            }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            if (ViewModel != null)
            {
                ViewModel.PropertyChanged -= ViewModel_PropertyChanged;
            }
        }

        private void ViewModel_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if ((args.PropertyName == nameof(MainViewModel.IsWorkspacesViewEmpty) ||
                 args.PropertyName == nameof(MainViewModel.EmptyWorkspacesViewMessage)) &&
                ViewModel.IsWorkspacesViewEmpty)
            {
                var peer = Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(EmptyStateText);
                peer?.RaiseAutomationEvent(Microsoft.UI.Xaml.Automation.Peers.AutomationEvents.LiveRegionChanged);
            }
        }

        private void NewProjectButton_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.EnterSnapshotMode(false);
        }

        private void SortByLastLaunched_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.OrderByIndex = 0;
        }

        private void SortByCreated_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.OrderByIndex = 1;
        }

        private void SortByName_Click(object sender, RoutedEventArgs e)
        {
            ViewModel.OrderByIndex = 2;
        }

        private void WorkspaceCardClicked(object sender, RoutedEventArgs e)
        {
            Project project = GetProjectFromSender(sender);
            if (project != null)
            {
                ViewModel.EditProject(project);
            }
        }

        private void EditMenuItem_Click(object sender, RoutedEventArgs e)
        {
            Project project = GetProjectFromSender(sender);
            if (project != null)
            {
                ViewModel?.EditProject(project);
            }
        }

        private async void DeleteMenuItem_Click(object sender, RoutedEventArgs e)
        {
            Project project = GetProjectFromSender(sender);
            if (project == null || ViewModel == null || ViewModel.WorkspaceSaveConflict || !ViewModel.Workspaces.Contains(project))
            {
                return;
            }

            if (await WorkspaceDeleteDialog.ConfirmDeleteAsync(this) &&
                ViewModel != null &&
                !ViewModel.WorkspaceSaveConflict &&
                ViewModel.Workspaces.Contains(project))
            {
                ViewModel.DeleteProject(project);
            }
        }

        private static Project GetProjectFromSender(object sender)
        {
            if (sender is FrameworkElement element)
            {
                if (element.Tag is Project taggedProject)
                {
                    return taggedProject;
                }

                // Direct DataContext (works for card button with DataContext="{x:Bind}")
                if (element.DataContext is Project project)
                {
                    return project;
                }

                // Walk up the visual tree as a fallback
                var parent = element;
                while (parent != null)
                {
                    if (parent.DataContext is Project p)
                    {
                        return p;
                    }

                    parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(parent) as FrameworkElement;
                }
            }

            return null;
        }

        private async void LaunchButton_Click(object sender, RoutedEventArgs e)
        {
            Project selectedProject = GetProjectFromSender(sender);
            if (selectedProject != null)
            {
                try
                {
                    await ViewModel.LaunchProjectAsync(selectedProject);
                }
                catch (System.Exception ex)
                {
                    ManagedCommon.Logger.LogError($"LaunchProject failed: {ex.Message}");
                }
            }
        }
    }
}
