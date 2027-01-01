// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;

namespace Microsoft.CmdPal.UI.Helpers;

/// <summary>
/// Resolves the shared semantic color vocabulary used by generated and themed icons.
/// </summary>
internal static class SemanticIconColor
{
    public static string GetDefault(ElementTheme theme) =>
        theme == ElementTheme.Dark ? "#60CDFF" : "#0067C0";

    public static bool IsSemantic(ReadOnlySpan<char> value) =>
        TryResolvePair(value, out _, out _);

    internal static bool CanOverride(string value) =>
        GeneratedIconProtocol.HasSemanticColor(value) || SvgIconProtocol.GetSemanticAccent(value, out _, out _) is not null;

    // Resolve only the requested token before cache lookup. The resulting literal
    // distinguishes a draft from a live theme even when both use the same mode.
    public static string ApplyOverrides(string value, ThemeSemanticColorsDefinition colors)
    {
        var kind = GeneratedIconProtocol.Classify(value);
        return kind == GeneratedIconProtocol.Kind.None
            ? SvgIconProtocol.ApplyOverrides(value, colors)
            : GeneratedIconProtocol.ApplyOverrides(value, kind, colors);
    }

    internal static ThemeSemanticColorDefinition? GetOverride(ReadOnlySpan<char> token, ThemeSemanticColorsDefinition colors) =>
        GetRole(token) is { } role ? colors.Get(role) : null;

    internal static ThemeSemanticRole? GetRole(ReadOnlySpan<char> token)
    {
        if (token.Equals("info", StringComparison.OrdinalIgnoreCase))
        {
            return ThemeSemanticRole.Info;
        }

        if (token.Equals("warning", StringComparison.OrdinalIgnoreCase))
        {
            return ThemeSemanticRole.Warning;
        }

        if (token.Equals("danger", StringComparison.OrdinalIgnoreCase) || token.Equals("error", StringComparison.OrdinalIgnoreCase))
        {
            return ThemeSemanticRole.Error;
        }

        if (token.Equals("success", StringComparison.OrdinalIgnoreCase))
        {
            return ThemeSemanticRole.Success;
        }

        return token.Equals("neutral", StringComparison.OrdinalIgnoreCase) ? ThemeSemanticRole.Neutral : null;
    }

    public static bool TryResolve(
        ReadOnlySpan<char> value,
        ElementTheme theme,
        out string color)
    {
        if (!TryResolvePair(value, out var light, out var dark))
        {
            color = string.Empty;
            return false;
        }

        color = theme == ElementTheme.Dark ? dark : light;
        return true;
    }

    public static bool TryResolvePair(
        ReadOnlySpan<char> value,
        out string light,
        out string dark)
    {
        if (GetRole(value) is { } role)
        {
            (light, dark) = role switch
            {
                ThemeSemanticRole.Info => ("#0067C0", "#60CDFF"),
                ThemeSemanticRole.Warning => ("#9D5D00", "#FCE100"),
                ThemeSemanticRole.Error => ("#C42B1C", "#FF99A4"),
                ThemeSemanticRole.Success => ("#0F7B0F", "#6CCB5F"),
                ThemeSemanticRole.Neutral => ("#8A8A8A", "#9D9D9D"),
                _ => throw new ArgumentOutOfRangeException(nameof(value)),
            };
            return true;
        }

        if (value.Equals("subtle", StringComparison.OrdinalIgnoreCase))
        {
            light = "#616161";
            dark = "#C5C5C5";
            return true;
        }

        if (value.Equals("dark", StringComparison.OrdinalIgnoreCase))
        {
            light = "#1B1A19";
            dark = "#1B1A19";
            return true;
        }

        if (value.Equals("normal", StringComparison.OrdinalIgnoreCase))
        {
            light = "#000000";
            dark = "#FFFFFF";
            return true;
        }

        if (value.Equals("transparent", StringComparison.OrdinalIgnoreCase))
        {
            light = "#00000000";
            dark = "#00000000";
            return true;
        }

        light = string.Empty;
        dark = string.Empty;
        return false;
    }
}
