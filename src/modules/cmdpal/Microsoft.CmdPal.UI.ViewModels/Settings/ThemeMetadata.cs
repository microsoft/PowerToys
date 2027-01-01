// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.UI.ViewModels.Settings;

public sealed record ThemeMetadata
{
    public const int MaximumAuthorLength = 100;
    public const int MaximumDescriptionLength = 512;

    public string Author { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;
}
