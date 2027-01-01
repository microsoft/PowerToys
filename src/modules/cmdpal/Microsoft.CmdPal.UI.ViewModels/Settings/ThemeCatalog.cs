// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

public sealed record ThemeCatalog
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public ImmutableList<ThemeDefinition> Themes { get; init; } = ImmutableList<ThemeDefinition>.Empty;
}
