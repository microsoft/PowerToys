// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#nullable enable

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// The snippets file, and whether it's in the default location: this PC's own folder, which is created when it's
/// missing, as is the file, with the starter. A file the user chose is read where it is, and nothing is ever created
/// there: one that's gone, or on a drive or in a sync service that isn't ready yet, is reported instead.
/// </summary>
internal readonly record struct SnippetPathResolution(string FilePath, bool IsDefault)
{
    /// <summary>The snippets file's name in the default location, and the name Move snippets to… suggests.</summary>
    public const string DefaultFileName = "snippets.json";

    /// <summary>
    /// Selects the snippets file for <paramref name="configuredPath"/>. Trims outer whitespace and expands environment
    /// variables only when the trimmed value is not already a fully qualified path. Returns null for blank, relative or
    /// invalid values so the caller uses the default location.
    /// </summary>
    public static SnippetPathResolution? FromConfiguredPath(string? configuredPath, Func<string, string>? expandEnvironmentVariables = null)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            return null;
        }

        string trimmed = configuredPath.Trim();
        string expanded = Path.IsPathFullyQualified(trimmed)
            ? trimmed
            : (expandEnvironmentVariables ?? Environment.ExpandEnvironmentVariables)(trimmed);
        if (string.IsNullOrEmpty(expanded) || !Path.IsPathFullyQualified(expanded))
        {
            return null;
        }

        try
        {
            return new SnippetPathResolution(Path.GetFullPath(expanded), IsDefault: false);
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>Gets the snippets file in <paramref name="folder"/>, the default location.</summary>
    public static SnippetPathResolution Default(string folder)
        => new(Path.Combine(folder, DefaultFileName), IsDefault: true);
}
