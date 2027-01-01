// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Microsoft.CmdPal.UI.Controls;

// WinUI selects icon and background resources by severity, but shares a single
// message foreground. Keep that default unless this severity overrides it.
public sealed partial class StatusInfoBar : InfoBar
{
    private SolidColorBrush? _foreground;

    public StatusInfoBar()
    {
        Loaded += (_, _) => UpdateForeground();
        ActualThemeChanged += (_, _) => UpdateForeground();
        RegisterPropertyChangedCallback(SeverityProperty, (_, _) => UpdateForeground());
    }

    private void UpdateForeground()
    {
        if (!IsLoaded)
        {
            return;
        }

        var role = Severity switch
        {
            InfoBarSeverity.Error => ThemeSemanticRole.Error,
            InfoBarSeverity.Warning => ThemeSemanticRole.Warning,
            InfoBarSeverity.Success => ThemeSemanticRole.Success,
            _ => ThemeSemanticRole.Info,
        };

        if (ThemeSemanticResources.Find(this)?.Get(role)?.Foreground is { } color)
        {
            _foreground ??= new SolidColorBrush();
            _foreground.Color = ThemeMaterialResolver.ParseColor(color);
            Foreground = _foreground;
        }
        else if (_foreground is not null)
        {
            ClearValue(ForegroundProperty);
            _foreground = null;
        }
    }
}
