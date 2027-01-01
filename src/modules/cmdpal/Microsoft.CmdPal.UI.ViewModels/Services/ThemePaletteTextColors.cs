// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Windows.UI;

namespace Microsoft.CmdPal.UI.ViewModels.Services;

// Transparent entries preserve the native foreground for that panel.
public readonly record struct ThemePaletteTextColors(Color TopBar, Color Content, Color CommandBar, Color Details);
