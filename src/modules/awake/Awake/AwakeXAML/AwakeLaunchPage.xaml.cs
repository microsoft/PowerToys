// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using Awake.ViewModels;
using Microsoft.PowerToys.Settings.UI.Library;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Awake
{
    /// <summary>
    /// The flyout's main page: the idle/active header (with the composition glow) and the
    /// duration selection. The "Custom" and "While app runs" cards navigate the shell frame to
    /// their own pages instead of opening flyouts.
    /// </summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicMethods)]
    public sealed partial class AwakeLaunchPage : Page
    {
        private static readonly UISettings SystemUiSettings = new();
        private static readonly AccessibilitySettings SystemAccessibilitySettings = new();

        private ContainerVisual? _glowRoot;
        private AwakeSunriseEffect? _sunrise;
        private SunriseIntro? _pendingIntro;
        private Vector2? _startClickOrigin;
        private Vector2 _burstOrigin;
        private CompositionGeometricClip? _revealClip;
        private bool _wasActive;
        private AwakeFlyoutNavigationContext? _context;
        private bool _subscribed;
        private bool _isFlyoutVisible;
        private bool _isCurrentPage;

        public AwakeLaunchPage()
        {
            InitializeComponent();

            HeaderGlowHost.Loaded += OnHeaderGlowLoaded;
            HeaderGlowHost.SizeChanged += OnHeaderGlowSizeChanged;
        }

        public AwakeFlyoutViewModel ViewModel { get; private set; } = default!;

        /// <summary>
        /// Moves keyboard focus into the page so Escape and tab navigation work.
        /// </summary>
        public void FocusContent() => RootGrid.Focus(FocusState.Programmatic);

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            if (e.Parameter is AwakeFlyoutNavigationContext context)
            {
                _context = context;
                ViewModel = context.ViewModel;
                this.Bindings.Update();

                if (!_subscribed)
                {
                    ViewModel.PropertyChanged += OnViewModelPropertyChanged;
                    ViewModel.Refreshed += OnViewModelRefreshed;
                    _subscribed = true;
                }
            }

            // Only realign the pending selection with the running mode on a fresh open / forward
            // navigation. On Back navigation the user may have just chosen a custom duration or an
            // app on a sub-page; re-syncing here would clobber that pending selection.
            if (e.NavigationMode != NavigationMode.Back)
            {
                ViewModel?.SyncPendingFromMode();
            }

            HighlightSelectedCard();
            RefreshWhileAppVisuals();

            _isCurrentPage = true;
            _wasActive = ViewModel?.IsActive == true;
            UpdateGlow();
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);

            if (_subscribed && ViewModel is not null)
            {
                ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
                ViewModel.Refreshed -= OnViewModelRefreshed;
                _subscribed = false;
            }

            // The page stays cached behind the sub-pages; stop the glow while it is covered.
            _isCurrentPage = false;
            UpdateGlow();
        }

        private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(AwakeFlyoutViewModel.Mode):
                    // Awake turning on while the flyout is open gets the full sunrise.
                    bool started = ViewModel.IsActive && !_wasActive;
                    _wasActive = ViewModel.IsActive;
                    UpdateGlow(started ? SunriseIntro.Ignite : SunriseIntro.None);
                    break;

                case nameof(AwakeFlyoutViewModel.WhileAppCardIcon):
                    RefreshWhileAppVisuals();
                    break;

                case nameof(AwakeFlyoutViewModel.PendingSelection):
                    HighlightSelectedCard();
                    break;
            }
        }

        // Re-derive the selected card once the view model holds a consistent snapshot (mode, duration,
        // end time and app binding together); reacting to each property change in between could pair
        // a new duration with a stale mode.
        private void OnViewModelRefreshed(object? sender, EventArgs e)
        {
            ViewModel?.SyncPendingFromMode();
            HighlightSelectedCard();
            RefreshWhileAppVisuals();
        }

        // Highlights the card matching the current pending selection so the buttons and the header
        // state stay in lockstep.
        private void HighlightSelectedCard()
        {
            if (ViewModel is null)
            {
                return;
            }

            ToggleButton? selected = ViewModel.PendingSelection switch
            {
                FlyoutSelectionKind.Forever => CardForever,
                FlyoutSelectionKind.Custom => CardCustom,
                FlyoutSelectionKind.WhileApp => CardWhileApp,
                _ => CardForMinutes(ViewModel.PendingMinutes),
            };

            SetSelectedCard(selected);
        }

        // Shows the captured app icon on the While-app card when one is available, otherwise falls
        // back to the generic glyph.
        private void RefreshWhileAppVisuals()
        {
            bool hasIcon = ViewModel?.WhileAppCardIcon is not null;
            CardWhileAppIcon.Visibility = hasIcon ? Visibility.Visible : Visibility.Collapsed;
            CardWhileAppGlyph.Visibility = hasIcon ? Visibility.Collapsed : Visibility.Visible;
        }

        private ToggleButton? CardForMinutes(uint minutes) => ViewModel.IndexOfPreset(minutes) switch
        {
            0 => Card30,
            1 => Card60,
            2 => Card120,
            _ => null,
        };

        private void SetSelectedCard(ToggleButton? selected)
        {
            foreach (ToggleButton card in new[] { Card30, Card60, Card120, CardForever, CardCustom, CardWhileApp })
            {
                card.IsChecked = ReferenceEquals(card, selected);
            }
        }

        private void OnDurationCardClick(object sender, RoutedEventArgs e)
        {
            if (sender is ToggleButton button
                && button.Tag is string tag
                && int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out int presetIndex))
            {
                ViewModel.PendingMinutes = ViewModel.GetPresetMinutes(presetIndex);
                ViewModel.PendingSelection = FlyoutSelectionKind.Timed;
                SetSelectedCard(button);
                ViewModel.ApplyPendingIfActive();
            }
        }

        private void OnForeverCardClick(object sender, RoutedEventArgs e)
        {
            ViewModel.PendingSelection = FlyoutSelectionKind.Forever;
            SetSelectedCard(CardForever);
            ViewModel.ApplyPendingIfActive();
        }

        // Left segment of the Custom split tile: select the custom duration or end time shown on the
        // card. With nothing chosen yet (or an end time that has passed), open the editor instead.
        private void OnCustomToggleClick(object sender, RoutedEventArgs e)
        {
            if (!ViewModel.HasCustomChoice)
            {
                HighlightSelectedCard();
                NavigateToCustomEditor();
                return;
            }

            ViewModel.PendingSelection = FlyoutSelectionKind.Custom;
            HighlightSelectedCard();
            if (!ViewModel.ApplyPendingIfActive())
            {
                NavigateToCustomEditor();
            }
        }

        // Right chevron of the Custom split tile: navigate to the custom-time editor.
        private void OnCustomNavClick(object sender, RoutedEventArgs e) => NavigateToCustomEditor();

        private void NavigateToCustomEditor()
        {
            if (_context != null && Frame != null)
            {
                Frame.Navigate(typeof(AwakeCustomTimePage), _context, new SlideNavigationTransitionInfo { Effect = SlideNavigationTransitionEffect.FromRight });
            }
        }

        // Left segment of the While-app split tile: select the existing app binding if one was
        // already chosen; otherwise jump straight to the picker since there is nothing to select.
        private void OnWhileAppToggleClick(object sender, RoutedEventArgs e)
        {
            if (ViewModel.PendingProcessId != 0)
            {
                ViewModel.PendingSelection = FlyoutSelectionKind.WhileApp;
                HighlightSelectedCard();
                if (!ViewModel.ApplyPendingIfActive())
                {
                    OnAppNoLongerRunning();
                }
            }
            else
            {
                HighlightSelectedCard();
                NavigateToAppPicker();
            }
        }

        // Right chevron of the While-app split tile: navigate to the app picker.
        private void OnWhileAppNavClick(object sender, RoutedEventArgs e) => NavigateToAppPicker();

        private void NavigateToAppPicker()
        {
            if (_context != null && Frame != null)
            {
                Frame.Navigate(typeof(AwakeAppPickerPage), _context, new SlideNavigationTransitionInfo { Effect = SlideNavigationTransitionEffect.FromRight });
            }
        }

        private void OnStartButtonClick(object sender, RoutedEventArgs e)
        {
            // The sunrise bursts from where the user pressed Start.
            Point center = StartButton.TransformToVisual(IdleHeader).TransformPoint(new Point(StartButton.ActualWidth / 2, StartButton.ActualHeight / 2));
            _startClickOrigin = new Vector2((float)center.X, (float)center.Y);

            FlyoutSelectionKind selection = ViewModel.PendingSelection;
            if (ViewModel.ApplyPendingSelection())
            {
                return;
            }

            // Nothing started: take the user to what needs their input instead of failing silently.
            if (selection == FlyoutSelectionKind.WhileApp)
            {
                OnAppNoLongerRunning();
            }
            else if (selection == FlyoutSelectionKind.Custom)
            {
                NavigateToCustomEditor();
            }
        }

        // The app picked earlier has exited: reset the card and let the user pick a running app.
        private void OnAppNoLongerRunning()
        {
            HighlightSelectedCard();
            RefreshWhileAppVisuals();
            NavigateToAppPicker();
        }

        private void OnStopButtonClick(object sender, RoutedEventArgs e)
        {
            ViewModel.Stop();
        }

        private void OnOpenSettingsClick(object sender, RoutedEventArgs e)
        {
            ViewModel.OpenSettingsCommand.Execute(null);
            _context?.RequestClose();
        }

        private void OnExitClick(object sender, RoutedEventArgs e)
        {
            ViewModel.Exit();
        }

        private void OnKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Escape)
            {
                _context?.RequestClose();
                e.Handled = true;
            }
        }

        private void OnHeaderGlowLoaded(object sender, RoutedEventArgs e) => BuildGlow();

        private void OnHeaderGlowSizeChanged(object sender, SizeChangedEventArgs e)
        {
            // The header collapses (size 0) after Awake stops; only rebuild for a visible, active header.
            if (e.NewSize.Width <= 0 || e.NewSize.Height <= 0 || ViewModel?.IsActive != true)
            {
                return;
            }

            if (_pendingIntro is { } intro)
            {
                ShowSunrise(intro);
            }
            else if (_sunrise?.IsShown == true && e.PreviousSize != e.NewSize)
            {
                ShowSunrise(SunriseIntro.None);
            }
        }

        /// <summary>
        /// Called by the shell when the flyout is shown or hidden. The sunrise only runs while it can
        /// be seen, and is rebuilt on show so it picks up accent or theme changes made while hidden.
        /// </summary>
        public void SetFlyoutVisible(bool visible)
        {
            _isFlyoutVisible = visible;
            UpdateGlow(visible ? SunriseIntro.Rise : SunriseIntro.None, rebuild: visible);
        }

        // Creates the composition root for the header's sunrise once; UpdateGlow fills it.
        private void BuildGlow()
        {
            if (_glowRoot != null)
            {
                return;
            }

            Compositor compositor = ElementCompositionPreview.GetElementVisual(HeaderGlowHost).Compositor;
            _glowRoot = compositor.CreateContainerVisual();
            ElementCompositionPreview.SetElementChildVisual(HeaderGlowHost, _glowRoot);
            _sunrise = new AwakeSunriseEffect(_glowRoot);

            UpdateGlow();
        }

        // Shows the sunrise behind the active header while it is on screen, and sets it when Awake
        // stops with the flyout open. With animation effects turned off in Windows the sunrise is a
        // still image; with a high contrast theme (which replaces the accent colors) it is not drawn.
        // Removing the visuals stops their animations and releases the composition resources.
        private void UpdateGlow(SunriseIntro intro = SunriseIntro.None, bool rebuild = false)
        {
            if (_glowRoot is null || _sunrise is null)
            {
                return;
            }

            bool onScreen = _isFlyoutVisible && _isCurrentPage;
            bool animate = SystemUiSettings.AnimationsEnabled;

            if (!onScreen || ViewModel?.IsActive != true)
            {
                _pendingIntro = null;
                ClearHeaderReveal();
                _sunrise.Hide(sunset: onScreen && animate);
                return;
            }

            if (!animate)
            {
                intro = SunriseIntro.None;
            }

            if (intro == SunriseIntro.Ignite)
            {
                _burstOrigin = _startClickOrigin ?? DefaultBurstOrigin();
                _startClickOrigin = null;
                RevealActiveHeader(_burstOrigin);
                AnimateActiveContentIn();
            }

            if (SystemAccessibilitySettings.HighContrast)
            {
                _sunrise.Hide(sunset: false);
                return;
            }

            if (_sunrise.IsShown && !rebuild && intro == SunriseIntro.None)
            {
                return;
            }

            ShowSunrise(intro);
        }

        private void ShowSunrise(SunriseIntro intro)
        {
            var size = new Vector2((float)HeaderGlowHost.ActualWidth, (float)HeaderGlowHost.ActualHeight);
            if (size.X <= 0 || size.Y <= 0)
            {
                // The active header was collapsed until now; build once it has been laid out.
                _pendingIntro = intro;
                return;
            }

            _pendingIntro = null;
            _sunrise?.Show(size, GetSunrisePalette(), intro, _burstOrigin, SystemUiSettings.AnimationsEnabled);
        }

        private SunrisePalette GetSunrisePalette()
        {
            var resources = Application.Current.Resources;
            Color accent = resources["SystemAccentColor"] is Color a ? a : Color.FromArgb(255, 0, 120, 212);
            Color light1 = resources["SystemAccentColorLight1"] is Color l1 ? l1 : accent;
            Color light2 = resources["SystemAccentColorLight2"] is Color l2 ? l2 : light1;
            Color light3 = resources["SystemAccentColorLight3"] is Color l3 ? l3 : light2;
            return new SunrisePalette(accent, light1, light2, light3, ActualTheme == ElementTheme.Dark);
        }

        // Without a click on Start (e.g. Awake was started elsewhere), burst from where Start sits.
        private Vector2 DefaultBurstOrigin() =>
            new((float)Math.Max(RootGrid.ActualWidth - 72, 0), (float)Math.Max(IdleHeader.ActualHeight / 2, 40));

        // The active header unfolds as a circle growing out of the Start button. Applied in the same
        // UI-thread turn that makes the header visible, so its first frame is already clipped.
        private void RevealActiveHeader(Vector2 origin)
        {
            Visual header = ElementCompositionPreview.GetElementVisual(ActiveHeader);
            Compositor compositor = header.Compositor;

            float width = (float)Math.Max(RootGrid.ActualWidth, 320);
            float height = (float)Math.Max(IdleHeader.ActualHeight, 120) * 1.6f;
            float radius = new Vector2(Math.Max(origin.X, width - origin.X), Math.Max(origin.Y, height - origin.Y)).Length() * 1.05f;

            var ellipse = compositor.CreateEllipseGeometry();
            ellipse.Center = origin;
            ellipse.Radius = Vector2.Zero;
            var clip = compositor.CreateGeometricClip(ellipse);
            header.Clip = clip;
            _revealClip = clip;

            var grow = compositor.CreateVector2KeyFrameAnimation();
            grow.InsertKeyFrame(0f, Vector2.Zero);
            grow.InsertKeyFrame(1f, new Vector2(radius, radius), compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0.85f), new Vector2(0.3f, 1f)));
            grow.Duration = TimeSpan.FromMilliseconds(680);

            var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            ellipse.StartAnimation("Radius", grow);
            batch.End();
            batch.Completed += (_, _) =>
            {
                if (ReferenceEquals(header.Clip, clip))
                {
                    header.Clip = null;
                }
            };
        }

        private void ClearHeaderReveal()
        {
            if (_revealClip is null)
            {
                return;
            }

            Visual header = ElementCompositionPreview.GetElementVisual(ActiveHeader);
            if (ReferenceEquals(header.Clip, _revealClip))
            {
                header.Clip = null;
            }

            _revealClip = null;
        }

        // The badge, countdown, end time and Stop button float up into place one after another as
        // the light spreads.
        private void AnimateActiveContentIn()
        {
            UIElement[] elements = [ActiveBadge, ActiveValuePanel, OffAtText, StopButton];
            for (int i = 0; i < elements.Length; i++)
            {
                ElementCompositionPreview.SetIsTranslationEnabled(elements[i], true);
                Visual visual = ElementCompositionPreview.GetElementVisual(elements[i]);
                Compositor compositor = visual.Compositor;
                var delay = TimeSpan.FromMilliseconds(260 + (i * 70));

                var fade = compositor.CreateScalarKeyFrameAnimation();
                fade.InsertKeyFrame(0f, 0f);
                fade.InsertKeyFrame(1f, 1f);
                fade.Duration = TimeSpan.FromMilliseconds(420);
                fade.DelayTime = delay;
                fade.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;

                var lift = compositor.CreateVector3KeyFrameAnimation();
                lift.InsertKeyFrame(0f, new Vector3(0, 14, 0));
                lift.InsertKeyFrame(1f, Vector3.Zero, compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f)));
                lift.Duration = TimeSpan.FromMilliseconds(700);
                lift.DelayTime = delay;
                lift.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;

                visual.StartAnimation("Opacity", fade);
                visual.StartAnimation("Translation", lift);
            }
        }
    }
}
