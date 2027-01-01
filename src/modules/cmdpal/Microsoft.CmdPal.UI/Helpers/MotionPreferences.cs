// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CmdPal.UI.Helpers;

internal static class MotionPreferences
{
    public static bool AreAnimationsEnabled(bool disableAnimationsSetting, bool systemAnimationsEnabled)
    {
        return !disableAnimationsSetting && systemAnimationsEnabled;
    }

    public static bool ShouldFadePage(bool animatePageNavigation, bool systemAnimationsEnabled, bool withAnimation, bool isVisible)
    {
        return animatePageNavigation && systemAnimationsEnabled && withAnimation && isVisible;
    }
}
