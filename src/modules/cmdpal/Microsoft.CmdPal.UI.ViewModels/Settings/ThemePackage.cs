// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

public sealed record ThemePackage
{
    public const string FileExtension = ".cmdpaltheme";
    public const string FormatName = "CommandPaletteTheme";
    public const int CurrentVersion = 1;

    public required string Format { get; init; }

    public required int FormatVersion { get; init; }

    public required ThemeDefinition Theme { get; init; }
}
