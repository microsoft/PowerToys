// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using ManagedCommon;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;

namespace Microsoft.CmdPal.UI.Services;

// Each rendered surface owns its overrides. A flyout and the palette reuse the
// same controls, but must never override each other's fonts or the editor's.
internal sealed class ThemeFonts(bool dock = false)
{
    private static readonly Lazy<string[]> _families = new(LoadFamilies);

    private ResourceDictionary? _overrides;
    private ThemeFontDefinition? _font;
    private bool _classic;

    public static IReadOnlyList<string> Families => _families.Value;

    public static bool IsInstalled(string family) => Families.Contains(family, StringComparer.OrdinalIgnoreCase);

    public bool Apply(FrameworkElement scope, ThemeFontDefinition? font, bool classic)
    {
        if (_font == font && (_classic == classic || font is null))
        {
            return false;
        }

        var merged = scope.Resources.MergedDictionaries;
        if (_overrides is not null)
        {
            merged.Remove(_overrides);
            _overrides = null;
        }

        if (font is not null)
        {
            _overrides = CreateOverrides(font, classic);
            merged.Add(_overrides);
        }

        _font = font;
        _classic = classic;
        return true;
    }

    private static string[] LoadFamilies()
    {
        try
        {
            return CanvasTextFormat.GetSystemFontFamilies()
                .Where(ThemeDefinitionValidator.IsValidFontFamily)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"Could not enumerate system fonts. {ex.Message}");
            return [];
        }
    }

    private ResourceDictionary CreateOverrides(ThemeFontDefinition font, bool classic)
    {
        var resources = new ResourceDictionary();

        var surface = ThemeFontResolver.ForSurface(font, IsInstalled);
        var family = surface.Family is { } name ? new FontFamily(name) : null;
        var title = surface.ForElement(font.ItemTitle, IsInstalled);
        var subtitle = surface.ForElement(font.ItemSubtitle, IsInstalled, caption: dock);
        if (dock)
        {
            SetFont("CmdPal.Dock.Item", title);
            SetFont("CmdPal.Dock.ItemSubtitle", subtitle);
            return resources;
        }

        if (family is not null)
        {
            resources["ContentControlThemeFontFamily"] = family;
        }

        if (surface.Weight is int weight)
        {
            resources["CmdPal.List.FontWeight"] = new FontWeight { Weight = (ushort)weight };
        }

        if (surface.Size is int size)
        {
            resources["ControlContentThemeFontSize"] = (double)size;
            resources["CmdPal.Caption.FontSize"] = (double)surface.CaptionSize!.Value;
        }

        SetFont("CmdPal.SearchBox.", surface.ForElement(font.SearchBox, IsInstalled));
        SetFont("CmdPal.ItemTitle.", title);
        SetFont("CmdPal.ItemSubtitle.", subtitle);
        if (title.Size is not null || subtitle.Size is not null)
        {
            resources["CmdPal.List.RowHeight"] = ThemeFontResolver.RowHeight(title, subtitle, classic);
        }

        SetFont("CmdPal.CommandBar.", surface.ForElement(font.CommandBar, IsInstalled, caption: true));
        SetFont("CmdPal.FlyoutCommandBar.", surface.ForElement(font.CommandBar, IsInstalled));
        var details = surface.ForElement(font.Details, IsInstalled);
        SetFont("CmdPal.Details.", details);
        if (details.Size is int bodySize)
        {
            resources["CmdPal.Details.CaptionFontSize"] = (double)details.CaptionSize!.Value;
            resources["CmdPal.Details.TitleFontSize"] = (double)(bodySize + 4);
        }

        if (details.Weight is int bodyWeight)
        {
            var titleWeight = font.Details?.Weight ?? Math.Max(600, bodyWeight);
            resources["CmdPal.Details.TitleFontWeight"] = new FontWeight { Weight = (ushort)titleWeight };
        }

        return resources;

        void SetFont(string prefix, ThemeFontResolver resolved)
        {
            if (resolved.Family is { } fontName)
            {
                resources[prefix + "FontFamily"] = fontName == surface.Family ? family! : new FontFamily(fontName);
            }

            if (resolved.Size is int fontSize)
            {
                resources[prefix + "FontSize"] = (double)fontSize;
            }

            if (resolved.Weight is int fontWeight)
            {
                resources[prefix + "FontWeight"] = new FontWeight { Weight = (ushort)fontWeight };
            }
        }
    }
}
