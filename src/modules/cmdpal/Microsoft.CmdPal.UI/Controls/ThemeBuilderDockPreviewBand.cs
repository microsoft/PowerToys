// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Xaml.Controls;

namespace Microsoft.CmdPal.UI.Controls;

public sealed record ThemeBuilderDockPreviewBand(
    string CommandId,
    IReadOnlyList<ThemeBuilderDockPreviewItem> Items,
    Orientation Orientation,
    string Glyph);
