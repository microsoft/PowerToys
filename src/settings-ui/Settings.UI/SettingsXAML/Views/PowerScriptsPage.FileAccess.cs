// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using PowerScripts.Client;
using ResourceLoaderInstance = PowerScripts.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.PowerToys.Settings.UI.Views;

public sealed partial class PowerScriptsPage
{
    private void AddFileAccessConfigurator(StackPanel panel, SandboxFilesystemAccess access, InfoBar error, Action onChanged)
    {
        var resources = ResourceLoaderInstance.ResourceLoader;
        var tabs = new TabView
        {
            IsAddTabButtonVisible = false,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        AutomationProperties.SetAutomationId(tabs, "PowerScriptsAccessRuleTabs");
        var rules = new[]
        {
            (Name: "ReadPaths", Values: access.ReadOnlyPaths),
            (Name: "WritePaths", Values: access.ReadWritePaths),
            (Name: "BlockedPaths", Values: access.BlockedPaths),
            (Name: "WriteBlockedPaths", Values: access.WriteBlockedPaths),
        };
        foreach (var rule in rules)
        {
            var section = new StackPanel { Spacing = 12, Margin = new Thickness(0, 12, 0, 0) };
            AddFileAccessEditor(section, rule.Name, rule.Values, error, onChanged);
            var tab = new TabViewItem
            {
                Header = resources.GetString($"PowerScripts_Access{rule.Name}Tab"),
                IsClosable = false,
                Content = section,
            };
            AutomationProperties.SetAutomationId(tab, $"PowerScriptsAccess{rule.Name}Tab");
            tabs.TabItems.Add(tab);
        }

        tabs.SelectionChanged += (_, _) => error.IsOpen = false;
        tabs.SelectedIndex = 0;
        panel.Children.Add(tabs);
    }

    private StackPanel AddFileAccessEditor(StackPanel panel, string name, List<string> values, InfoBar error, Action onChanged)
    {
        var resources = ResourceLoaderInstance.ResourceLoader;
        var section = new StackPanel { Spacing = 8 };
        AutomationProperties.SetAutomationId(section, "PowerScriptsAccess" + name);
        section.Children.Add(new TextBlock
        {
            Text = resources.GetString("PowerScripts_AccessLocations"),
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            TextWrapping = TextWrapping.Wrap,
        });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        section.Children.Add(buttons);
        var empty = new TextBlock
        {
            Text = resources.GetString("PowerScripts_AccessNoEntries"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12),
            IsHitTestVisible = false,
        };
        var entries = new ListView { SelectionMode = ListViewSelectionMode.Single };
        entries.ItemContainerStyle = new Style(typeof(ListViewItem))
        {
            Setters = { new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch) },
        };
        AutomationProperties.SetAutomationId(entries, $"PowerScriptsAccess{name}List");
        AutomationProperties.SetName(entries, resources.GetString($"PowerScripts_Access{name}Label"));
        var remove = new Button { Content = resources.GetString("PowerScripts_AccessRemove"), IsEnabled = false };
        AutomationProperties.SetAutomationId(remove, $"PowerScriptsAccess{name}Remove");
        var entryArea = new Grid { Height = 160 };
        entryArea.Children.Add(entries);
        entryArea.Children.Add(empty);
        section.Children.Add(entryArea);
        panel.Children.Add(section);

        bool IsImmutable(string path) => name == "WriteBlockedPaths" &&
            string.Equals(Path.TrimEndingDirectorySeparator(path), Path.TrimEndingDirectorySeparator(Path.GetFullPath(ViewModel.ScriptsFolder)), StringComparison.OrdinalIgnoreCase);

        var displayedPaths = new List<string>();
        void RefreshEntries()
        {
            entries.Items.Clear();
            displayedPaths.Clear();
            if (name == "WriteBlockedPaths")
            {
                displayedPaths.Add(Path.GetFullPath(ViewModel.ScriptsFolder));
            }

            displayedPaths.AddRange(values.Where(path => !IsImmutable(path)));
            empty.Visibility = displayedPaths.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            remove.IsEnabled = false;

            for (var index = 0; index < displayedPaths.Count; index++)
            {
                var path = displayedPaths[index];
                var row = new Grid { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var label = new TextBlock
                {
                    Text = path,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                ToolTipService.SetToolTip(label, path);
                AutomationProperties.SetAutomationId(label, $"PowerScriptsAccess{name}Entry{index}");
                row.Children.Add(label);
                if (IsImmutable(path))
                {
                    AutomationProperties.SetAutomationId(row, "PowerScriptsAccessWriteBlockedPathsBuiltIn");
                    var locked = new TextBlock
                    {
                        Text = resources.GetString("PowerScripts_AccessAlwaysBlocked"),
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    ToolTipService.SetToolTip(locked, resources.GetString("PowerScripts_AccessProtectedNote"));
                    Grid.SetColumn(locked, 1);
                    row.Children.Add(locked);
                }

                AutomationProperties.SetName(row, path);
                entries.Items.Add(row);
            }
        }

        entries.SelectionChanged += (_, _) =>
            remove.IsEnabled = entries.SelectedIndex >= 0 && !IsImmutable(displayedPaths[entries.SelectedIndex]);
        remove.Click += (_, _) =>
        {
            var index = entries.SelectedIndex;
            if (index < 0 || IsImmutable(displayedPaths[index]))
            {
                return;
            }

            values.Remove(displayedPaths[index]);
            RefreshEntries();
            onChanged();
        };

        void AddPickerButton(bool folder)
        {
            var button = new Button { Content = resources.GetString(folder ? "PowerScripts_AccessAddFolder" : "PowerScripts_AccessAddFile") };
            AutomationProperties.SetAutomationId(button, $"PowerScriptsAccess{name}Add{(folder ? "Folder" : "File")}");
            button.Click += async (_, _) =>
            {
                button.IsEnabled = false;
                error.IsOpen = false;
                try
                {
                    if (values.Count >= 128)
                    {
                        throw new InvalidDataException(resources.GetString("PowerScripts_AccessTooManyEntries"));
                    }

                    string path;
                    if (folder)
                    {
                        path = await PickSingleFolderDialog();
                    }
                    else
                    {
                        var picker = new Microsoft.Windows.Storage.Pickers.FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId);
                        picker.FileTypeFilter.Add("*");
                        path = (await picker.PickSingleFileAsync())?.Path;
                    }

                    if (!string.IsNullOrEmpty(path) && !values.Contains(path, StringComparer.OrdinalIgnoreCase))
                    {
                        var scriptsRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ViewModel.ScriptsFolder));
                        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
                        bool Within(string child, string parent) =>
                            child.Equals(parent, StringComparison.OrdinalIgnoreCase) ||
                            child.StartsWith(Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
                        if ((name == "WritePaths" && Within(normalized, scriptsRoot)) ||
                            (name == "BlockedPaths" && (Within(normalized, scriptsRoot) || Within(scriptsRoot, normalized))))
                        {
                            throw new InvalidDataException(resources.GetString("PowerScripts_AccessProtectedConflict"));
                        }

                        if (name == "WriteBlockedPaths" &&
                            string.Equals(normalized, scriptsRoot, StringComparison.OrdinalIgnoreCase))
                        {
                            return;
                        }

                        values.Add(path);
                        RefreshEntries();
                        entries.SelectedIndex = displayedPaths.IndexOf(path);
                        entries.ScrollIntoView(entries.SelectedItem);
                        onChanged();
                    }
                }
                catch (Exception exception)
                {
                    error.Message = exception.Message;
                    error.IsOpen = true;
                }
                finally
                {
                    button.IsEnabled = true;
                }
            };
            buttons.Children.Add(button);
        }

        AddPickerButton(folder: false);
        AddPickerButton(folder: true);
        buttons.Children.Add(remove);
        RefreshEntries();
        return section;
    }
}
