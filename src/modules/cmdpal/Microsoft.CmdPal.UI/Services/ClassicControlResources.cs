// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Xaml;

namespace Microsoft.CmdPal.UI.Services;

internal static class ClassicControlResources
{
    private static readonly Uri Source = new("ms-appx:///Styles/Theme.Classic.xaml");

    // Keep WinUI control overrides local to the rendered surface. Settings and the
    // editor share the application dictionary with the live palette.
    internal static void SetEnabled(FrameworkElement scope, bool enabled)
    {
        var merged = scope.Resources.MergedDictionaries;
        var current = merged.FirstOrDefault(dictionary => dictionary.Source == Source);
        if (enabled && current is null)
        {
            merged.Add(new ResourceDictionary { Source = Source });
        }
        else if (!enabled && current is not null)
        {
            merged.Remove(current);
        }
    }
}
