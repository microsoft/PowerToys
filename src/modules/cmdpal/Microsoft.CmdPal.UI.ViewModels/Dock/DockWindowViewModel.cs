// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.CmdPal.UI.ViewModels.Services;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Microsoft.CmdPal.UI.ViewModels.Dock;

public partial class DockWindowViewModel : ObservableObject
{
    [ObservableProperty]
    public partial ImageSource? BackgroundImageSource { get; private set; }

    [ObservableProperty]
    public partial Stretch BackgroundImageStretch { get; private set; } = Stretch.Fill;

    [ObservableProperty]
    public partial double BackgroundImageOpacity { get; private set; }

    [ObservableProperty]
    public partial Color BackgroundImageTint { get; private set; }

    [ObservableProperty]
    public partial double BackgroundImageTintIntensity { get; private set; }

    [ObservableProperty]
    public partial int BackgroundImageBlurAmount { get; private set; }

    [ObservableProperty]
    public partial double BackgroundImageBrightness { get; private set; }

    [ObservableProperty]
    public partial bool ShowBackgroundImage { get; private set; }

    [ObservableProperty]
    public partial bool ShowColorizationOverlay { get; private set; }

    [ObservableProperty]
    public partial Color ColorizationColor { get; private set; }

    [ObservableProperty]
    public partial double ColorizationOpacity { get; private set; }

    // The window applies the image and tint in the same pass as the resources and backdrop.
    public void ApplyTheme(DockThemeSnapshot snapshot)
    {
        BackgroundImageSource = snapshot.BackgroundImageSource;
        BackgroundImageStretch = snapshot.BackgroundImageStretch;
        BackgroundImageOpacity = snapshot.BackgroundImageOpacity;

        BackgroundImageBrightness = snapshot.BackgroundBrightness;
        BackgroundImageTint = snapshot.Tint;
        BackgroundImageTintIntensity = snapshot.TintIntensity;
        BackgroundImageBlurAmount = snapshot.BlurAmount;

        ShowBackgroundImage = BackgroundImageSource != null;

        // Colorization overlay for transparent backdrop
        ShowColorizationOverlay = snapshot.Material == ThemeMaterialPreset.Inherit &&
            snapshot.Backdrop == DockBackdrop.Transparent && snapshot.TintIntensity > 0;
        ColorizationColor = snapshot.Tint;
        ColorizationOpacity = snapshot.TintIntensity;
    }
}
