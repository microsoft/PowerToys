// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

using Windows.Foundation;
using Windows.System;
using WorkspacesEditor.Helpers;
using WorkspacesEditor.ViewModels;

using Application = WorkspacesEditor.Models.Application;
using Project = WorkspacesEditor.Models.Project;

namespace WorkspacesEditor.Views
{
    public sealed partial class WorkspacesEditorPage : Page
    {
        public MainViewModel ViewModel { get; private set; }

        public Project EditedProject { get; private set; }

        public WorkspacesEditorPage()
        {
            this.InitializeComponent();

            this.KeyDown += (s, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Escape)
                {
                    ViewModel?.SwitchToMainView();
                    e.Handled = true;
                }
            };
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter is (MainViewModel vm, Project project))
            {
                ViewModel = vm;
                UpdateProject(project);

                // Set focus to the name field so Narrator announces the page context
                this.Loaded -= OnLoaded;
                this.Loaded += OnLoaded;
            }
        }

        public void UpdateProject(Project project)
        {
            ArgumentNullException.ThrowIfNull(project);
            EditedProject = project;
            this.DataContext = project;
            Bindings.Update();
            ViewModel?.SaveProjectName(project);

            if (IsLoaded)
            {
                EditNameTextBox.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
            }
        }

        internal static bool ShouldUpdateDimension(double current, double target)
        {
            return target > 0 && (double.IsNaN(current) || Math.Abs(current - target) > 0.5);
        }

        internal static bool TryCalculateToggleApplicationInclusionMargin(
            double rowGridWidth,
            Point spacerOrigin,
            double spacerWidth,
            Thickness currentMargin,
            out Thickness updatedMargin)
        {
            updatedMargin = currentMargin;
            if (spacerWidth <= 0 || rowGridWidth <= 0)
            {
                return false;
            }

            double rightMargin = Math.Max(0, rowGridWidth - (spacerOrigin.X + spacerWidth));
            double topMargin = Math.Max(0, spacerOrigin.Y);

            if (Math.Abs(currentMargin.Top - topMargin) <= 0.5 && Math.Abs(currentMargin.Right - rightMargin) <= 0.5)
            {
                return false;
            }

            updatedMargin = new Thickness(0, topMargin, rightMargin, 0);
            return true;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            this.Loaded -= OnLoaded;
            EditNameTextBox.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
        }

        private void SaveButtonClicked(object sender, RoutedEventArgs e)
        {
            ViewModel.SaveOrAddProject(EditedProject);
        }

        private void DeleteButtonClicked(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement element && element.Tag is Application app)
            {
                app.SwitchDeletion();
            }
        }

        private void AppRowGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (sender is Grid rowGrid)
            {
                SyncToggleApplicationInclusionLayout(rowGrid);
            }
        }

        private void ToggleApplicationInclusionButton_Loaded(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement element && element.Parent is Grid rowGrid)
            {
                SyncToggleApplicationInclusionLayout(rowGrid);
            }
        }

        private void ToggleApplicationInclusionButton_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (sender is FrameworkElement element && element.Parent is Grid rowGrid)
            {
                SyncToggleApplicationInclusionLayout(rowGrid);
            }
        }

        private void ToggleApplicationInclusionSpacer_Loaded(object sender, RoutedEventArgs e)
        {
            SyncToggleApplicationInclusionLayout(FindAppRowGrid(sender as DependencyObject));
        }

        private void ToggleApplicationInclusionSpacer_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            SyncToggleApplicationInclusionLayout(FindAppRowGrid(sender as DependencyObject));
        }

        private static Grid FindAppRowGrid(DependencyObject element)
        {
            var current = element;
            while (current != null)
            {
                if (current is Grid grid && grid.Name == "AppRowGrid")
                {
                    return grid;
                }

                current = VisualTreeHelper.GetParent(current);
            }

            return null;
        }

        private static void SyncToggleApplicationInclusionLayout(Grid rowGrid)
        {
            if (rowGrid == null ||
                rowGrid.FindName("ToggleApplicationInclusionButton") is not Button button ||
                rowGrid.FindName("ToggleApplicationInclusionSpacer") is not Border spacer)
            {
                return;
            }

            // Reserve the exact button size in SettingsExpander's Content slot so header/description never overlap it.
            if (ShouldUpdateDimension(spacer.Width, button.ActualWidth))
            {
                spacer.Width = button.ActualWidth;
            }

            if (ShouldUpdateDimension(spacer.Height, button.ActualHeight))
            {
                spacer.Height = button.ActualHeight;
            }

            if (!spacer.IsLoaded || !rowGrid.IsLoaded || spacer.ActualWidth <= 0 || rowGrid.ActualWidth <= 0)
            {
                return;
            }

            try
            {
                // Place the sibling button directly over SettingsExpander's Content slot so its chevron spacing
                // and vertical alignment match the expander header natively while remaining enabled when excluded.
                Point spacerOrigin = spacer.TransformToVisual(rowGrid).TransformPoint(new Point(0, 0));
                if (TryCalculateToggleApplicationInclusionMargin(
                    rowGrid.ActualWidth,
                    spacerOrigin,
                    spacer.ActualWidth,
                    button.Margin,
                    out Thickness updatedMargin))
                {
                    button.Margin = updatedMargin;
                }
            }
            catch (ArgumentException)
            {
                // Visuals can be temporarily disconnected while ItemsRepeater recycles or unloads rows.
            }
        }

        private async void DeleteWorkspaceButtonClicked(object sender, RoutedEventArgs e)
        {
            if (this.DataContext is not Project project)
            {
                return;
            }

            var dialog = new ContentDialog
            {
                Title = ResourceLoaderInstance.ResourceLoader?.GetString("Are_You_Sure") ?? "Are you sure?",
                Content = ResourceLoaderInstance.ResourceLoader?.GetString("Are_You_Sure_Description") ?? "Are you sure you want to delete this Workspace?",
                PrimaryButtonText = ResourceLoaderInstance.ResourceLoader?.GetString("Delete") ?? "Remove",
                CloseButtonText = ResourceLoaderInstance.ResourceLoader?.GetString("Cancel") ?? "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = this.XamlRoot,
            };

            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
            {
                ViewModel.DeleteProjectById(project.Id);
            }
        }

        private void EditNameTextBoxKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                if (this.DataContext is Project project && sender is TextBox textBox)
                {
                    project.Name = textBox.Text;
                }
            }
            else if (e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                if (this.DataContext is Project project)
                {
                    ViewModel.CancelProjectName(project);
                }
            }
        }

        private void EditNameTextBox_GotFocus(object sender, RoutedEventArgs e)
        {
            ViewModel.SaveProjectName(DataContext as Project);
        }

        private void EditNameTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (this.DataContext is Project project && sender is TextBox textBox)
            {
                project.Name = textBox.Text;
            }
        }

        private void LeftTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is TextBox textBox && textBox.DataContext is Application app)
            {
                app.UpdatePositionX(textBox.Text);
            }
        }

        private void TopTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is TextBox textBox && textBox.DataContext is Application app)
            {
                app.UpdatePositionY(textBox.Text);
            }
        }

        private void WidthTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is TextBox textBox && textBox.DataContext is Application app)
            {
                app.UpdatePositionWidth(textBox.Text);
            }
        }

        private void HeightTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is TextBox textBox && textBox.DataContext is Application app)
            {
                app.UpdatePositionHeight(textBox.Text);
            }
        }

        private void CommandLineTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is TextBox textBox && textBox.DataContext is Application app)
            {
                app.CommandLineTextChanged(textBox.Text);
            }
        }

        private void LaunchEditButtonClicked(object sender, RoutedEventArgs e)
        {
            if (this.DataContext is Project project)
            {
                _ = ViewModel.LaunchAndEditAsync(project);
            }
        }

        private void RecaptureCurrentLayoutButtonClicked(object sender, RoutedEventArgs e)
        {
            ViewModel.RecaptureCurrentLayout(EditedProject);
        }

        private void RevertButtonClicked(object sender, RoutedEventArgs e)
        {
            ViewModel.RevertLaunch();
        }
    }
}
