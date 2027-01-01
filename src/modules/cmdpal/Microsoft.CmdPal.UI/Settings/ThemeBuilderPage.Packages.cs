// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using ManagedCommon;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using RS_ = Microsoft.CmdPal.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.CmdPal.UI.Settings;

public sealed partial class ThemeBuilderPage
{
    private async void ImportTheme_Click(object sender, RoutedEventArgs e) => await HandlePackageAsync(export: false);

    private async void ExportTheme_Click(object sender, RoutedEventArgs e) => await HandlePackageAsync(export: true);

    private async Task HandlePackageAsync(bool export)
    {
        if (_disposed || IsConfirming || XamlRoot?.ContentIslandEnvironment is not { } environment ||
            !(export ? ViewModel.IsDraftValid : ViewModel.CanAddTheme))
        {
            return;
        }

        IsConfirming = true;
        PackageInfoBar.IsOpen = false;
        try
        {
            if (export)
            {
                await ExportThemeAsync(environment.AppWindowId);
            }
            else
            {
                await ImportThemeAsync(environment.AppWindowId);
            }
        }
        catch (OperationCanceledException)
        {
            // The picker was dismissed.
        }
        catch (Exception ex)
        {
            Logger.LogError("Theme package operation failed.", ex);
            ShowPackageMessage(export ? "ExportError" : "ImportError", InfoBarSeverity.Error);
        }
        finally
        {
            IsConfirming = false;
        }
    }

    private async Task ImportThemeAsync(WindowId windowId)
    {
        var picker = new FileOpenPicker(windowId);
        picker.FileTypeFilter!.Add(ThemePackage.FileExtension);
        var file = await picker.PickSingleFileAsync()!;
        if (file?.Path is not { } path)
        {
            return;
        }

        var theme = await ViewModel.ReadPackageAsync(path);
        if (_disposed || !ViewModel.CanAddTheme || await ShowPackageDialogAsync(theme, export: false) is null)
        {
            return;
        }

        if (ViewModel.TryImportTheme(theme))
        {
            FocusThemeName();
        }
        else
        {
            ShowPackageMessage("ImportError", InfoBarSeverity.Error);
        }
    }

    private async Task ExportThemeAsync(WindowId windowId)
    {
        var theme = ViewModel.Draft;
        var metadata = await ShowPackageDialogAsync(theme, export: true);
        if (metadata is null)
        {
            return;
        }

        var name = theme.Name.Trim().TrimEnd('.');
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            name = RS_.GetString("Settings_ThemeBuilder_InspectorTheme/Header");
        }

        var picker = new FileSavePicker(windowId)
        {
            SuggestedFileName = name + ThemePackage.FileExtension,
            DefaultFileExtension = ThemePackage.FileExtension,
        };
        picker.FileTypeChoices!.Add(PackageString("FileType"), new List<string> { ThemePackage.FileExtension });
        var file = await picker.PickSaveFileAsync()!;
        if (file?.Path is { } path)
        {
            await ViewModel.ExportPackageAsync(path, metadata);
            ShowPackageMessage("Exported", InfoBarSeverity.Success);
        }
    }

    private async Task<ThemeMetadata?> ShowPackageDialogAsync(ThemeDefinition theme, bool export)
    {
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(new TextBlock { Text = theme.Name, TextWrapping = TextWrapping.Wrap });
        var author = new TextBox
        {
            Header = PackageString("Author"),
            MaxLength = ThemeMetadata.MaximumAuthorLength,
            Text = theme.Metadata?.Author ?? string.Empty,
        };
        var description = new TextBox
        {
            Header = PackageString("Description"),
            MaxLength = ThemeMetadata.MaximumDescriptionLength,
            Text = theme.Metadata?.Description ?? string.Empty,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 88,
            MaxHeight = 160,
        };
        if (export)
        {
            AutomationProperties.SetAutomationId(author, "CmdPal_ThemeBuilder_PackageAuthor");
            AutomationProperties.SetAutomationId(description, "CmdPal_ThemeBuilder_PackageDescription");
            content.Children.Add(author);
            content.Children.Add(description);
        }
        else
        {
            foreach (var text in new[] { author.Text, description.Text })
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    content.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
                }
            }
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = PackageString(export ? "ExportTitle" : "ImportTitle"),
            Content = content,
            PrimaryButtonText = PackageString(export ? "Export" : "Import"),
            CloseButtonText = PackageString("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary
            ? new ThemeMetadata { Author = author.Text.Trim(), Description = description.Text.Trim() }
            : null;
    }

    private void ShowPackageMessage(string key, InfoBarSeverity severity)
    {
        PackageInfoBar.Severity = severity;
        PackageInfoBar.Message = PackageString(key);
        PackageInfoBar.IsOpen = true;
    }

    private static string PackageString(string key) => RS_.GetString($"Settings_ThemeBuilder_Package_{key}");
}
