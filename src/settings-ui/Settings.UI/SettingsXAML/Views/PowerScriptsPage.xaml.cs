// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PowerScripts.Client;
using PowerScripts.UI.ViewModels;
using ResourceLoaderInstance = PowerScripts.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.PowerToys.Settings.UI.Views;

public sealed partial class PowerScriptsPage : NavigablePage, IRefreshablePage
{
    private static readonly char[] AccessLineSeparators = { '\r', '\n' };

    private PowerScriptsViewModel ViewModel { get; }

    private bool _accessChangeInProgress;

    public PowerScriptsPage()
    {
        ViewModel = new PowerScriptsViewModel(
            SettingsRepository<GeneralSettings>.GetInstance(SettingsUtils.Default),
            ShellPage.SendDefaultIPCMessage);
        InitializeComponent();
        Loaded += (_, _) => RefreshEnabledState();
    }

    public static Visibility BoolToVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static string GetPolicyLabel(string key) => ResourceLoaderInstance.ResourceLoader.GetString(key);

    public async void RefreshEnabledState()
    {
        try
        {
            ViewModel.RefreshConfiguration();
            await ViewModel.RefreshConsumersAsync();
            await ViewModel.RefreshMxcPlatformSupportAsync();
            if (ViewModel.IsManagedLinuxMode)
            {
                await ViewModel.RefreshLinuxContainerAsync();
            }

            EditorError.IsOpen = false;
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private async void PowerScriptsEnabledToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggle && ViewModel.CanChangePowerScriptsEnabled && toggle.IsOn != ViewModel.IsEnabled)
        {
            try
            {
                ViewModel.IsEnabled = toggle.IsOn;
                await ViewModel.RefreshConsumersAsync();
                EditorError.IsOpen = false;
            }
            catch (Exception exception)
            {
                ShowError(exception);
            }
        }
    }

    private void OpenEditor_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "PowerToys.PowerScriptsEditor.exe");
            using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = false })
                ?? throw new InvalidOperationException("Unable to start the PowerScripts editor.");
            EditorError.IsOpen = false;
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void OpenScriptsFolderButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(ViewModel.ScriptsFolder);
            using var process = Process.Start(new ProcessStartInfo(ViewModel.ScriptsFolder) { UseShellExecute = true })
                ?? throw new InvalidOperationException("Unable to open the scripts folder.");
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private async void PythonEnvironment_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedIndex: 2 } && ViewModel.IsMxcEnabled)
        {
            await ViewModel.RefreshLinuxContainerAsync();
        }
    }

    private async void CheckLinuxContainer_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.RefreshLinuxContainerAsync();

    private async void WslDistribution_DropDownOpened(object sender, object e) =>
        await ViewModel.LoadWslDistributionsAsync();

    private async void RecoverLinuxContainer_Click(object sender, RoutedEventArgs e)
    {
        var resources = ResourceLoaderInstance.ResourceLoader;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = resources.GetString("PowerScripts_LinuxRecoverTitle"),
            Content = resources.GetString("PowerScripts_LinuxRecoverHelp"),
            PrimaryButtonText = resources.GetString("PowerScripts_LinuxRecoverConfirm"),
            CloseButtonText = resources.GetString("PowerScripts_Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.RefreshLinuxContainerAsync(recover: true);
        }
    }

    private async void SetupLinuxContainer_Click(object sender, RoutedEventArgs e)
    {
        var resources = ResourceLoaderInstance.ResourceLoader;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = resources.GetString("PowerScripts_LinuxSetupTitle"),
            Content = resources.GetString("PowerScripts_LinuxSetupHelp")
                .Replace("{0}", ViewModel.LinuxContainerImage, StringComparison.Ordinal),
            PrimaryButtonText = resources.GetString("PowerScripts_LinuxSetupConfirm"),
            CloseButtonText = resources.GetString("PowerScripts_Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.RefreshLinuxContainerAsync(prepare: true);
        }
    }

    private async void BrowseScriptsFolderButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = await PickSingleFolderDialog();
            if (!string.IsNullOrWhiteSpace(folder))
            {
                ViewModel.SetScriptsFolder(folder);
            }
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void ResetScriptsFolderButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ViewModel.ResetScriptsFolder();
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void BrowsePythonInterpreterButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var file = PickFileDialog(
                "Python Executable\0python.exe;python3.exe;py.exe\0All Executables\0*.exe\0",
                "Select Python interpreter");
            if (!string.IsNullOrWhiteSpace(file))
            {
                ViewModel.SetPythonInterpreterPath(file);
            }
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private async void MxcEnabledToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleSwitch toggle || toggle.IsOn == ViewModel.IsMxcEnabled)
        {
            return;
        }

        try
        {
            var isConfirmed = toggle.IsOn ||
                              await ShowMxcWeakeningWarningAsync(
                                  ResourceLoaderInstance.ResourceLoader.GetString("PowerScripts_MxcDisableWarning"));
            if (!ViewModel.TrySetMxcEnabled(toggle.IsOn, isConfirmed))
            {
                toggle.IsOn = ViewModel.IsMxcEnabled;
            }
            else if (ViewModel.IsManagedLinuxMode)
            {
                await ViewModel.RefreshLinuxContainerAsync();
            }
        }
        catch (Exception exception)
        {
            toggle.IsOn = ViewModel.IsMxcEnabled;
            ShowError(exception);
        }
    }

    private async void GlobalMxcPolicyToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleSwitch { Tag: string policy } toggle ||
            toggle.IsOn == ViewModel.IsGlobalMxcPolicyEnabled(policy))
        {
            return;
        }

        try
        {
            var isConfirmed = toggle.IsOn ||
                              await ShowMxcWeakeningWarningAsync(
                                  ResourceLoaderInstance.ResourceLoader
                                      .GetString("PowerScripts_MxcDisablePolicyWarning")
                                      .Replace(
                                          "{0}",
                                          PowerScriptListItem.GetMxcPolicyDisplayName(policy),
                                          StringComparison.Ordinal));
            if (!ViewModel.TrySetGlobalMxcPolicy(policy, toggle.IsOn, isConfirmed))
            {
                toggle.IsOn = ViewModel.IsGlobalMxcPolicyEnabled(policy);
            }
        }
        catch (Exception exception)
        {
            toggle.IsOn = ViewModel.IsGlobalMxcPolicyEnabled(policy);
            ShowError(exception);
        }
    }

    private async Task<bool> ShowMxcWeakeningWarningAsync(string changeDescription)
    {
        var resourceLoader = ResourceLoaderInstance.ResourceLoader;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = resourceLoader.GetString("PowerScripts_MxcRiskDialogTitle"),
            Content = resourceLoader.GetString("PowerScripts_MxcRiskDialogContent")
                .Replace("{0}", changeDescription, StringComparison.Ordinal),
            PrimaryButtonText = resourceLoader.GetString("PowerScripts_MxcRiskDialogAccept"),
            CloseButtonText = resourceLoader.GetString("PowerScripts_Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private async void DesktopRestrictionToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_accessChangeInProgress || sender is not ToggleSwitch { Tag: string policy } toggle ||
            toggle.IsOn == ViewModel.IsDesktopRestrictionEnabled(policy))
        {
            return;
        }

        _accessChangeInProgress = true;
        SandboxSettings.IsEnabled = false;
        try
        {
            var proposed = PowerScriptsViewModel.WithDesktopRestriction(ViewModel.GetAdvancedAccess(), policy, toggle.IsOn);
            await SaveAdvancedAccessAsync(proposed);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
        finally
        {
            toggle.IsOn = ViewModel.IsDesktopRestrictionEnabled(policy);
            SandboxSettings.IsEnabled = ViewModel.IsEnabled;
            _accessChangeInProgress = false;
        }
    }

    private async Task SaveAdvancedAccessAsync(SandboxAccessSettings proposed)
    {
        var confirmed = !ViewModel.RequiresAdvancedAccessConfirmation(proposed) ||
            await ShowMxcWeakeningWarningAsync(ResourceLoaderInstance.ResourceLoader.GetString("PowerScripts_AccessGrantWarning"));
        ViewModel.TrySetAdvancedAccess(proposed, confirmed);
    }

    private async void ConfigureAccess_Click(object sender, RoutedEventArgs e)
    {
        if (_accessChangeInProgress || sender is not Button { Tag: string scope })
        {
            return;
        }

        _accessChangeInProgress = true;
        SandboxSettings.IsEnabled = false;
        try
        {
            var resources = ResourceLoaderInstance.ResourceLoader;
            var proposed = ViewModel.GetAdvancedAccess();
            var panel = new StackPanel { Spacing = 12, MinWidth = 320 };
            var error = new InfoBar { IsClosable = false, Severity = InfoBarSeverity.Error };
            AutomationProperties.SetAutomationId(error, "PowerScriptsAccessValidationError");
            var updates = new List<Action>();
            var pending = new TextBlock
            {
                Text = resources.GetString("PowerScripts_AccessSaveCancelHelp"),
                TextWrapping = TextWrapping.Wrap,
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            };
            AutomationProperties.SetAutomationId(pending, "PowerScriptsAccessPendingChanges");
            var titleKey = "PowerScripts_AccessFilesTitle";
            var noteKey = "PowerScripts_AccessFilesNote.Text";
            switch (scope)
            {
                case "filesystem":
                    AddFileAccessConfigurator(panel, proposed.Filesystem, error, () =>
                        pending.Text = resources.GetString("PowerScripts_AccessUnsavedChanges"));
                    break;
                case "applications":
                    titleKey = "PowerScripts_AccessApplicationsTitle";
                    noteKey = "PowerScripts_AccessDesktopNote.Text";
                    AddAccessEditor(panel, updates, "Applications", proposed.Desktop.AllowedApplications);
                    AddAccessEditor(panel, updates, "OpenFiles", proposed.Desktop.AllowedFilePaths);
                    AddAccessEditor(panel, updates, "UrlHosts", proposed.Desktop.AllowedUrlHosts);
                    break;
                case "registry":
                    titleKey = "PowerScripts_AccessRegistryTitle";
                    noteKey = "PowerScripts_AccessDesktopNote.Text";
                    AddAccessEditor(panel, updates, "RegistryRead", proposed.Desktop.RegistryReadKeys);
                    AddAccessEditor(panel, updates, "RegistryWrite", proposed.Desktop.RegistryWriteKeys);
                    break;
                default:
                    throw new ArgumentException("Unknown access scope.", nameof(sender));
            }

            panel.Children.Insert(0, new TextBlock { Text = resources.GetString(noteKey), TextWrapping = TextWrapping.Wrap });
            var content = new StackPanel { Spacing = 12 };
            content.Children.Add(error);
            content.Children.Add(scope == "filesystem" ? panel : new ScrollViewer { Content = panel, MaxHeight = 440, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            if (scope == "filesystem")
            {
                content.Children.Add(pending);
            }

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = resources.GetString(titleKey),
                Content = content,
                PrimaryButtonText = resources.GetString(scope == "filesystem" ? "PowerScripts_AccessSaveRules" : "PowerScripts_AccessSave.Content"),
                CloseButtonText = resources.GetString("PowerScripts_Cancel"),
                DefaultButton = ContentDialogButton.Close,
            };
            if (scope == "filesystem")
            {
                dialog.Resources["ContentDialogMaxWidth"] = 760d;
            }

            AutomationProperties.SetAutomationId(dialog, "PowerScriptsAccessDialog");
            dialog.PrimaryButtonClick += async (_, args) =>
            {
                var deferral = args.GetDeferral();
                args.Cancel = true;
                try
                {
                    foreach (var update in updates)
                    {
                        update();
                    }

                    await PowerScriptsViewModel.ValidateAdvancedAccessAsync(proposed);
                    args.Cancel = false;
                }
                catch (Exception exception)
                {
                    error.Message = exception.Message;
                    error.IsOpen = true;
                }
                finally
                {
                    deferral.Complete();
                }
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                await SaveAdvancedAccessAsync(proposed);
            }
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
        finally
        {
            SandboxSettings.IsEnabled = ViewModel.IsEnabled;
            _accessChangeInProgress = false;
        }
    }

    private static void AddAccessEditor(StackPanel panel, List<Action> updates, string name, List<string> values)
    {
        var editor = new TextBox
        {
            Header = ResourceLoaderInstance.ResourceLoader.GetString($"PowerScripts_Access{name}.Header"),
            Text = string.Join(Environment.NewLine, values),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 72,
            MaxHeight = 128,
            MaxLength = 8192,
        };
        AutomationProperties.SetAutomationId(editor, "PowerScriptsAccess" + name);
        AutomationProperties.SetName(editor, editor.Header.ToString());
        panel.Children.Add(editor);
        updates.Add(() =>
        {
            values.Clear();
            values.AddRange(editor.Text.Split(AccessLineSeparators, StringSplitOptions.RemoveEmptyEntries));
        });
    }

    // Uses the Win32 OpenFileName dialog as FileOpenPicker doesn't work when Settings runs elevated.
    private static string PickFileDialog(string filter, string title)
    {
        OpenFileName openFileName = new OpenFileName();
        openFileName.StructSize = Marshal.SizeOf(openFileName);
        openFileName.Filter = filter;

        // Make buffer double MAX_PATH since it can use 2 chars per char.
        openFileName.File = new string(new char[260 * 2]);
        openFileName.MaxFile = openFileName.File.Length;
        openFileName.FileTitle = new string(new char[260 * 2]);
        openFileName.MaxFileTitle = openFileName.FileTitle.Length;
        openFileName.Title = title;
        openFileName.DefExt = null;
        openFileName.Flags = (int)OpenFileNameFlags.OFN_NOCHANGEDIR;
        openFileName.Hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.GetSettingsWindow());

        return NativeMethods.GetOpenFileName(openFileName) ? openFileName.File : null;
    }

    private async Task<string> PickSingleFolderDialog()
    {
        var picker = new Microsoft.Windows.Storage.Pickers.FolderPicker(XamlRoot.ContentIslandEnvironment.AppWindowId);
        return (await picker.PickSingleFolderAsync())?.Path;
    }

    private void ShowError(Exception exception)
    {
        Logger.LogError("Unable to open or configure PowerScripts.", exception);
        EditorError.Message = exception.Message;
        EditorError.IsOpen = true;
    }
}
