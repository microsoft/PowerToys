// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using CommunityToolkit.WinUI;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Helpers;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.PowerToys.Settings.UI.Library.Interfaces;
using Microsoft.UI.Windowing;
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
    private AppWindow _savingWindow;
    private bool _isPageLoaded;
    private bool _closingSave;
    private bool _wslChangeInProgress;

    public PowerScriptsPage()
    {
        ViewModel = new PowerScriptsViewModel(
            SettingsRepository<GeneralSettings>.GetInstance(SettingsUtils.Default),
            ShellPage.SendDefaultIPCMessage);
        ViewModel.PropertyChanged += SettingsSaveStateChanged;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _isPageLoaded = true;
            AttachSavingWindow();
            RefreshEnabledState();
        };
        Unloaded += (_, _) =>
        {
            _isPageLoaded = false;
            if (!ViewModel.IsSettingsSaving && !_closingSave)
            {
                DetachSavingWindow();
            }
        };
    }

    public static Visibility BoolToVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static bool CanEditSettings(bool enabled, bool saving) => enabled && !saving;

    public static string GetPolicyLabel(string key) => ResourceLoaderInstance.ResourceLoader.GetString(key);

    private void SettingsSaveStateChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PowerScriptsViewModel.IsSettingsSaving))
        {
            return;
        }

        if (ViewModel.IsSettingsSaving && _savingWindow is null)
        {
            AttachSavingWindow();
        }
        else if (!ViewModel.IsSettingsSaving && !_isPageLoaded && !_closingSave)
        {
            DetachSavingWindow();
        }
    }

    private void AttachSavingWindow()
    {
        if (_savingWindow is not null)
        {
            return;
        }

        _savingWindow = App.GetSettingsWindow()?.AppWindow ??
            (XamlRoot is null ? null : AppWindow.GetFromWindowId(XamlRoot.ContentIslandEnvironment.AppWindowId));
        if (_savingWindow is not null)
        {
            _savingWindow.Closing += PendingSave_Closing;
        }
    }

    private void DetachSavingWindow()
    {
        if (_savingWindow is not null)
        {
            _savingWindow.Closing -= PendingSave_Closing;
            _savingWindow = null;
        }
    }

    private async void PendingSave_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_closingSave)
        {
            args.Cancel = true;
            return;
        }

        if (!ViewModel.IsSettingsSaving && (!_isPageLoaded ||
            (PythonInterpreterPathTextBox.Text == ViewModel.PythonInterpreterPath &&
             GetWslDistributionDraft(WslDistributionComboBox) == ViewModel.WslDistribution &&
             LinuxContainerImageTextBox.Text == ViewModel.LinuxContainerImage)))
        {
            return;
        }

        args.Cancel = true;
        _closingSave = true;
        try
        {
            if (!await ViewModel.WaitForPendingSettingsSavesAsync())
            {
                return;
            }

            if (_isPageLoaded)
            {
                // Closing can happen before text inputs lose focus. Snapshot drafts before saving changes focus.
                var path = PythonInterpreterPathTextBox.Text;
                var distribution = GetWslDistributionDraft(WslDistributionComboBox);
                var image = LinuxContainerImageTextBox.Text;
                await ViewModel.SetPythonInterpreterPathAsync(path);
                await ViewModel.SetWslDistributionAsync(distribution);
                await ViewModel.SetLinuxContainerImageAsync(image);
                EditorError.IsOpen = false;
            }
        }
        catch (Exception exception)
        {
            PythonInterpreterPathTextBox.Text = ViewModel.PythonInterpreterPath;
            RestoreWslDistributionInput(WslDistributionComboBox);
            LinuxContainerImageTextBox.Text = ViewModel.LinuxContainerImage;
            ShowError(exception);
            return;
        }
        finally
        {
            _closingSave = false;
            if (!_isPageLoaded)
            {
                DetachSavingWindow();
            }
        }

        App.GetSettingsWindow()?.Close();
    }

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
        if (sender is not ComboBox combo || combo.SelectedIndex < 0 || combo.SelectedIndex == ViewModel.PythonModeIndex)
        {
            return;
        }

        var mode = combo.SelectedIndex;
        await SaveSettingChangeAsync(
            async () =>
            {
                await ViewModel.SetPythonModeAsync(mode);
                if (ViewModel.IsManagedLinuxMode)
                {
                    await ViewModel.RefreshLinuxContainerAsync();
                }
            },
            () => combo.SelectedIndex = ViewModel.PythonModeIndex);
    }

    private async void PythonInterpreterPath_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_closingSave && sender is TextBox box && box.Text != ViewModel.PythonInterpreterPath)
        {
            var path = box.Text;
            await SaveSettingChangeAsync(
                () => ViewModel.SetPythonInterpreterPathAsync(path),
                () => box.Text = ViewModel.PythonInterpreterPath);
        }
    }

    private async void WslDistribution_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: string distribution } combo && distribution != ViewModel.WslDistribution)
        {
            await SaveWslDistributionAsync(combo, distribution);
        }
    }

    private async void WslDistribution_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is ComboBox combo)
        {
            await SaveWslDistributionAsync(combo, GetWslDistributionDraft(combo));
        }
    }

    private async void WslDistribution_TextSubmitted(ComboBox sender, ComboBoxTextSubmittedEventArgs args)
    {
        args.Handled = true;
        await SaveWslDistributionAsync(sender, args.Text);
    }

    private static string GetWslDistributionDraft(ComboBox combo) =>
        combo.FindDescendant<TextBox>()?.Text ?? combo.Text;

    private void RestoreWslDistributionInput(ComboBox combo)
    {
        combo.Text = ViewModel.WslDistribution;
        if (combo.FindDescendant<TextBox>() is TextBox input)
        {
            input.Text = ViewModel.WslDistribution;
        }
    }

    private async Task SaveWslDistributionAsync(ComboBox combo, string distribution)
    {
        if (_closingSave || _wslChangeInProgress || distribution == ViewModel.WslDistribution)
        {
            return;
        }

        _wslChangeInProgress = true;
        try
        {
            await SaveSettingChangeAsync(
                () => ViewModel.SetWslDistributionAsync(distribution),
                () => RestoreWslDistributionInput(combo));
        }
        finally
        {
            _wslChangeInProgress = false;
        }
    }

    private async void LinuxContainerImage_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_closingSave && sender is TextBox box && box.Text != ViewModel.LinuxContainerImage)
        {
            var image = box.Text;
            await SaveSettingChangeAsync(
                () => ViewModel.SetLinuxContainerImageAsync(image),
                () => box.Text = ViewModel.LinuxContainerImage);
        }
    }

    private async Task SaveSettingChangeAsync(Func<Task> save, Action restore)
    {
        try
        {
            await save();
            EditorError.IsOpen = false;
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
        finally
        {
            restore();
        }
    }

    private async void CheckLinuxContainer_Click(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsSettingsSaving)
        {
            await ViewModel.RefreshLinuxContainerAsync();
        }
    }

    private async void WslDistribution_DropDownOpened(object sender, object e) =>
        await ViewModel.LoadWslDistributionsAsync();

    private async void RecoverLinuxContainer_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsSettingsSaving)
        {
            return;
        }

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
        if (ViewModel.IsSettingsSaving)
        {
            return;
        }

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
                await ViewModel.SetScriptsFolderAsync(folder);
            }
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private async void ResetScriptsFolderButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await ViewModel.ResetScriptsFolderAsync();
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private async void BrowsePythonInterpreterButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var resources = ResourceLoaderInstance.ResourceLoader;
            var filter = $"{resources.GetString("PowerScripts_PythonExecutables")}\0python.exe;python3.exe;py.exe\0{resources.GetString("PowerScripts_AllExecutables")}\0*.exe\0";
            var file = PickFileDialog(filter, resources.GetString("PowerScripts_SelectInterpreter"));
            if (!string.IsNullOrWhiteSpace(file))
            {
                await ViewModel.SetPythonInterpreterPathAsync(file.Trim());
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
            if (!await ViewModel.TrySetMxcEnabledAsync(toggle.IsOn, isConfirmed))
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
            if (!await ViewModel.TrySetGlobalMxcPolicyAsync(policy, toggle.IsOn, isConfirmed))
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
            var baseline = ViewModel.GetAdvancedAccess();
            var proposed = PowerScriptsViewModel.WithDesktopRestriction(baseline, policy, toggle.IsOn);
            await SaveAdvancedAccessAsync(proposed, baseline);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
        finally
        {
            toggle.IsOn = ViewModel.IsDesktopRestrictionEnabled(policy);
            SandboxSettings.IsEnabled = CanEditSettings(ViewModel.IsEnabled, ViewModel.IsSettingsSaving);
            _accessChangeInProgress = false;
        }
    }

    private async Task SaveAdvancedAccessAsync(SandboxAccessSettings proposed, SandboxAccessSettings baseline)
    {
        var confirmed = !PowerScriptsViewModel.RequiresAdvancedAccessConfirmation(proposed, baseline) ||
            await ShowMxcWeakeningWarningAsync(ResourceLoaderInstance.ResourceLoader.GetString("PowerScripts_AccessGrantWarning"));
        await ViewModel.TrySetAdvancedAccessAsync(proposed, confirmed, baseline);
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
            var baseline = ViewModel.GetAdvancedAccess();
            var proposed = baseline.Clone();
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
                await SaveAdvancedAccessAsync(proposed, baseline);
            }
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
        finally
        {
            SandboxSettings.IsEnabled = CanEditSettings(ViewModel.IsEnabled, ViewModel.IsSettingsSaving);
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
