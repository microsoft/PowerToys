// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Microsoft.CmdPal.UI.ViewModels.Services;

// The button and its flyout use separate WinUI resource scopes.
public readonly record struct ThemeFilterAppearance(
    Brush? Background,
    Brush? BorderBrush,
    int? BorderThickness,
    Color Foreground);
