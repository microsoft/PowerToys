// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels.Settings;

namespace Microsoft.CmdPal.UI.ViewModels;

public static class ThemeSearch
{
    // Keep the caller's ordering and the original objects so filtering never
    // changes which saved theme a list selection refers to.
    public static IReadOnlyList<ThemeDefinition> Filter(IReadOnlyList<ThemeDefinition> themes, string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return themes;
        }

        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return themes.Where(theme => words.All(word =>
            theme.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase) ||
            theme.Metadata?.Author?.Contains(word, StringComparison.CurrentCultureIgnoreCase) == true)).ToArray();
    }
}
