// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.ComponentModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.WinUI;
using Microsoft.CmdPal.UI.Settings;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RS_ = Microsoft.CmdPal.UI.Helpers.ResourceLoaderInstance;

namespace Microsoft.CmdPal.UI.Controls;

public sealed partial class ThemeVariantLink : UserControl
{
    public static readonly DependencyProperty LinkKeyProperty =
        DependencyProperty.Register(nameof(LinkKey), typeof(string), typeof(ThemeVariantLink), new PropertyMetadata(string.Empty, OnPropertyChanged));

    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(string), typeof(ThemeVariantLink), new PropertyMetadata(string.Empty, OnPropertyChanged));

    private static readonly CompositeFormat _valueFormat = CompositeFormat.Parse(RS_.GetString("Settings_ThemeBuilder_LinkValue"));

    private ThemeBuilderViewModel? _editor;
    private FrameworkElement? _row;
    private string _key = string.Empty;
    private bool _linked;
    private bool _pointerInside;
    private bool _focusInside;
    private MenuFlyout? _menu;

    public string LinkKey
    {
        get => (string)GetValue(LinkKeyProperty);
        set => SetValue(LinkKeyProperty, value);
    }

    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public ThemeVariantLink()
    {
        InitializeComponent();
    }

    private static void OnPropertyChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((ThemeVariantLink)sender).Refresh(force: true);

    private void Link_Loaded(object sender, RoutedEventArgs e)
    {
        if (_editor is not null || this.FindAscendant<ThemeBuilderPage>()?.ViewModel is not { } editor)
        {
            return;
        }

        _editor = editor;
        _editor.PropertyChanged += Editor_PropertyChanged;
        _row = this.FindAscendant<ThemeBuilderPropertyRow>() ?? Parent as FrameworkElement ?? this;
        _row.PointerEntered += Row_PointerEntered;
        _row.PointerExited += Row_PointerExited;
        _row.GotFocus += Row_GotFocus;
        _row.LostFocus += Row_LostFocus;
        Refresh(force: true);
    }

    private void Link_Unloaded(object sender, RoutedEventArgs e)
    {
        if (_editor is not null)
        {
            _editor.PropertyChanged -= Editor_PropertyChanged;
            _editor = null;
        }

        if (_row is not null)
        {
            _row.PointerEntered -= Row_PointerEntered;
            _row.PointerExited -= Row_PointerExited;
            _row.GotFocus -= Row_GotFocus;
            _row.LostFocus -= Row_LostFocus;
            _row = null;
        }

        _menu?.Hide();
        _pointerInside = false;
        _focusInside = false;
    }

    private void Editor_PropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ThemeBuilderViewModel.Draft) or nameof(ThemeBuilderViewModel.SurfaceIndex)
            or nameof(ThemeBuilderViewModel.DockRegionIndex) or nameof(ThemeBuilderViewModel.VariantIndex))
        {
            Refresh();
        }
    }

    private void Refresh(bool force = false)
    {
        if (_editor is null)
        {
            return;
        }

        var key = string.IsNullOrEmpty(LinkKey) ? string.Empty : _editor.ResolveLinkKey(LinkKey);
        var linked = !string.IsNullOrEmpty(key) && _editor.IsLinked(key);
        if (!force && _key == key && _linked == linked)
        {
            return;
        }

        _key = key;
        _linked = linked;
        if (string.IsNullOrEmpty(key))
        {
            LinkButton.Visibility = Visibility.Collapsed;
            return;
        }

        LinkButton.Visibility = Visibility.Visible;
        Slash.Visibility = linked ? Visibility.Collapsed : Visibility.Visible;
        var format = RS_.GetString(linked ? "Settings_ThemeBuilder_LinkedProperty" : "Settings_ThemeBuilder_SeparateProperty");
        var label = string.Format(CultureInfo.CurrentCulture, format, string.IsNullOrEmpty(Header) ? RS_.GetString("Settings_ThemeBuilder_Property") : Header);
        AutomationProperties.SetAutomationId(LinkButton, $"CmdPal_ThemeBuilder_Link_{key}");
        AutomationProperties.SetName(LinkButton, label);
        ToolTipService.SetToolTip(LinkButton, label);
        UpdateOpacity();
    }

    private void LinkButton_Click(object sender, RoutedEventArgs e)
    {
        if (_editor is not { } editor || string.IsNullOrEmpty(_key))
        {
            return;
        }

        var key = _key;
        var menu = new MenuFlyout();
        if (_linked)
        {
            AddItem("Settings_ThemeBuilder_Unlink", () => editor.Unlink(key));
        }
        else
        {
            AddItem("Settings_ThemeBuilder_LinkFromLight", () => editor.LinkFrom(key, false), editor.LinkValue(key, false));
            AddItem("Settings_ThemeBuilder_LinkFromDark", () => editor.LinkFrom(key, true), editor.LinkValue(key, true));
        }

        _menu = menu;
        menu.Closed += (_, _) =>
        {
            _menu = null;
            UpdateOpacity();
        };
        menu.ShowAt(LinkButton);

        void AddItem(string resource, Action action, string? value = null)
        {
            var label = RS_.GetString(resource);
            if (!string.IsNullOrEmpty(value))
            {
                label = string.Format(CultureInfo.CurrentCulture, _valueFormat, label, value);
            }

            var item = new MenuFlyoutItem { Text = label };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
    }

    // Keep the hit target and keyboard tab stop available, including on touch screens.
    private void UpdateOpacity() => LinkButton.Opacity = !_linked || _pointerInside || _focusInside || _menu is not null ? 1 : 0;

    private void Row_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _pointerInside = true;
        UpdateOpacity();
    }

    private void Row_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _pointerInside = false;
        UpdateOpacity();
    }

    private void Row_GotFocus(object sender, RoutedEventArgs e)
    {
        _focusInside = true;
        UpdateOpacity();
    }

    private void Row_LostFocus(object sender, RoutedEventArgs e)
    {
        _focusInside = false;
        UpdateOpacity();
    }
}
