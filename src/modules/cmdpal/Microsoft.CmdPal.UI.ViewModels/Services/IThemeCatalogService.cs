// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.ViewModels.Settings;

namespace Microsoft.CmdPal.UI.ViewModels.Services;

public interface IThemeCatalogService
{
    ThemeCatalog Catalog { get; }

    string? LoadError { get; }

    bool TryGetTheme(string id, out ThemeDefinition? theme);

    bool TrySave(ThemeCatalog catalog, out string? errorMessage);

    event EventHandler? CatalogChanged;
}
