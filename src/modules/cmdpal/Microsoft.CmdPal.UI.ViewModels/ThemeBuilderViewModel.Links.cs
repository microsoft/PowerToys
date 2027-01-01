// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CmdPal.UI.ViewModels.Settings;

namespace Microsoft.CmdPal.UI.ViewModels;

public sealed partial class ThemeBuilderViewModel
{
    public int UnlinkedCount => ThemeStructuralProperty.All.Values.Count(property => property.Target == CurrentTarget && !IsLinked(property));

    // The inspector reuses rows across surfaces and dock regions. Only resolved keys
    // are persisted, so a change to one island cannot unlink its neighbors.
    public string ResolveLinkKey(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return string.Empty;
        }

        var surface = CurrentTarget == ThemeTarget.Dock ? DockRegionIndex switch
        {
            1 => "Dock.Start",
            2 => "Dock.Center",
            3 => "Dock.End",
            4 => "Dock.Items",
            _ => "Dock",
        } : CurrentTarget.ToString();

        var resolved = key switch
        {
            "Surface.Border" => $"{surface}.Border",
            "Surface.Shape" => $"{surface}.Shape",
            "Geometry.Contour" when IsDockRegionSurface => $"{surface}.Geometry",
            "Geometry.CustomPath" when IsDockRegionSurface => $"{surface}.Geometry",
            _ when key.StartsWith("Geometry.", StringComparison.Ordinal) => IsDockCanvasSurface ? $"Dock.{key[9..]}" : string.Empty,
            _ when key.StartsWith("Font.", StringComparison.Ordinal) => $"{CurrentTarget}.{key}",
            _ => key,
        };

        return ThemeStructuralProperty.All.ContainsKey(resolved) ? resolved : string.Empty;
    }

    public bool IsLinked(string key) =>
        ThemeStructuralProperty.All.TryGetValue(key, out var property) && IsLinked(property);

    public void Unlink(string key)
    {
        if (IsLinked(key))
        {
            var keys = _draft.UnlinkedProperties ?? ImmutableHashSet<string>.Empty;
            UpdateDraft(WithLinks(_draft, keys.Add(key)), synchronize: false);
        }
    }

    public void LinkFrom(string key, bool dark)
    {
        if (!ThemeStructuralProperty.All.TryGetValue(key, out var property) || IsLinked(property))
        {
            return;
        }

        var draft = _draft;
        if (!property.Equal(draft.Light, draft.Dark))
        {
            var destination = property.Copy(draft.Variant(dark), draft.Variant(!dark));
            destination = MakeEditable(destination, property.Target);
            draft = dark ? draft with { Light = destination } : draft with { Dark = destination };
        }

        UpdateDraft(WithLinks(draft, draft.UnlinkedProperties?.Remove(key)), synchronize: false);
    }

    public string? LinkValue(string key, bool dark)
    {
        var variant = _draft.Variant(dark);
        var value = key switch
        {
            "Dock.IslandSpacing" => variant.DockAppearance.IslandSpacing,
            "Dock.EdgeStripThickness" => variant.DockAppearance.EdgeStripThickness,
            "Dock.SlantAngle" => variant.DockAppearance.SlantAngle,
            "Palette.Font.Size" => variant.PaletteFont?.Size,
            "Dock.Font.Size" => variant.DockFont?.Size,
            "Flyout.Font.Size" => variant.FlyoutFont?.Size,
            _ => (int?)null,
        };

        return value?.ToString(CultureInfo.CurrentCulture);
    }

    // Existing themes may have been authored before links existed. Respect their
    // differences even if another property in the same section has been linked.
    private bool IsLinked(ThemeStructuralProperty property) =>
        _draft.UnlinkedProperties?.Contains(property.Key) != true && property.Equal(_draft.Light, _draft.Dark);

    private ThemeDefinition SynchronizeVariants(ThemeDefinition draft)
    {
        var dark = VariantIndex == 1;
        var previous = _draft.Variant(dark);
        var source = draft.Variant(dark);
        if (ReferenceEquals(previous, source))
        {
            return draft;
        }

        var destination = draft.Variant(!dark);
        var keys = draft.UnlinkedProperties;
        foreach (var property in ThemeStructuralProperty.All.Values)
        {
            if (keys?.Contains(property.Key) == true || property.Equal(previous, source))
            {
                continue;
            }

            if (property.Equal(previous, destination))
            {
                destination = MakeEditable(property.Copy(source, destination), property.Target);
            }
            else if (property.Equal(source, destination))
            {
                // A legacy difference has converged. Remember that it was independent.
                keys = (keys ?? ImmutableHashSet<string>.Empty).Add(property.Key);
            }
        }

        if (!ReferenceEquals(destination, draft.Variant(!dark)))
        {
            draft = dark ? draft with { Light = destination } : draft with { Dark = destination };
        }

        return WithLinks(draft, keys);
    }

    private static ThemeVariantDefinition MakeEditable(ThemeVariantDefinition variant, ThemeTarget target) =>
        variant.GetStyle(target) is { BuiltIn: true } style
            ? variant.WithStyle(target, style with { BuiltIn = false })
            : variant;

    private ThemeDefinition WithLinks(ThemeDefinition theme, ImmutableHashSet<string>? keys)
    {
        // Record equality compares immutable collections by reference. Restore the
        // saved instance when undoing an edit so the dirty flag clears as well.
        var saved = _savedSelection?.UnlinkedProperties;
        if (keys is { Count: 0 })
        {
            keys = null;
        }
        else if (keys is not null && saved is not null && !ReferenceEquals(saved, keys) && saved.SetEquals(keys))
        {
            keys = saved;
        }

        return ReferenceEquals(theme.UnlinkedProperties, keys) ? theme : theme with { UnlinkedProperties = keys };
    }
}
