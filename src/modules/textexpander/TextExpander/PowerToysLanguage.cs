// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using System.Text.Json;
using Microsoft.Windows.Globalization;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Applies PowerToys' chosen display language (<c>language.json</c>) to Windows App SDK resources once,
/// without changing <see cref="CultureInfo.CurrentCulture"/> so <c>{{date}}</c> keeps Windows' regional formats.
/// </summary>
internal static class PowerToysLanguage
{
    private static readonly string DefaultFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft",
        "PowerToys",
        "language.json");

    private static readonly Lazy<string?> EffectiveOverride = new(LoadAndApply);

    /// <summary>Applies PowerToys' language override once before loading MRT or XAML resources.</summary>
    public static void Apply() => _ = EffectiveOverride.Value;

    /// <summary>Gets whether the effective PowerToys UI language reads right to left.</summary>
    public static bool IsRightToLeft() => IsRightToLeft(EffectiveOverride.Value, CultureInfo.CurrentUICulture);

    internal static bool IsRightToLeft(string? overrideLanguage, CultureInfo fallbackCulture)
    {
        if (!string.IsNullOrWhiteSpace(overrideLanguage))
        {
            try
            {
                return CultureInfo.GetCultureInfo(overrideLanguage.Trim()).TextInfo.IsRightToLeft;
            }
            catch (CultureNotFoundException)
            {
            }
        }

        return fallbackCulture.TextInfo.IsRightToLeft;
    }

    internal static string? LoadLanguage(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using JsonDocument doc = JsonDocument.Parse(stream);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("language", out JsonElement element)
                || element.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            string? language = element.GetString()?.Trim();
            return string.IsNullOrEmpty(language) ? null : language;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string? LoadAndApply()
    {
        string? language = LoadLanguage(DefaultFilePath);
        if (language is not null)
        {
            try
            {
                ApplicationLanguages.PrimaryLanguageOverride = language;
            }
            catch
            {
            }
        }

        return language;
    }
}
