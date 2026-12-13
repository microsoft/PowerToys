// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Windows.UI;

namespace Awake
{
    /// <summary>
    /// The "sunrise" behind the active header: Awake keeps the PC from sleeping, so turning it on
    /// raises a sun out of the haze at the bottom of the header. Starting Awake ignites it with a
    /// flash and a shockwave from the Start button and a streak of light spreads out from the sun;
    /// while Awake runs the sun breathes, soft light beams turn slowly around it and a few motes
    /// drift up; stopping it sets the sun. The scene fades out toward the bottom of the header, so it
    /// never ends in a hard line. Everything is made of composition visuals and animations, so it
    /// costs no UI-thread work while it runs.
    /// </summary>
    internal sealed class AwakeSunriseEffect
    {
        private const int BeamCount = 14;
        private const int MoteCount = 7;
        private const float BeamTurnSeconds = 140f;

        private static readonly float[] BeamWidths = [0.11f, 0.17f, 0.08f, 0.14f, 0.10f, 0.19f, 0.09f];
        private static readonly float[] BeamJitter = [0f, 9f, -6f, 4f, -11f, 7f, -3f];

        private readonly Compositor _compositor;
        private readonly ContainerVisual _root;
        private readonly ContainerVisual _scene;
        private readonly CompositionVisualSurface _surface;
        private readonly SpriteVisual _view;
        private readonly CubicBezierEasingFunction _easeOutExpo;
        private readonly CubicBezierEasingFunction _easeInOut;
        private readonly CubicBezierEasingFunction _easeIn;

        private ContainerVisual? _sunGroup;
        private ContainerVisual? _beamGroup;
        private ContainerVisual? _moteGroup;
        private ContainerVisual? _streakGroup;
        private Vector2 _size;
        private Vector2 _sunCenter;
        private float _sunDiameter;
        private int _generation;

        public AwakeSunriseEffect(ContainerVisual root)
        {
            _root = root;
            _compositor = root.Compositor;
            _easeOutExpo = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f));
            _easeInOut = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.45f, 0f), new Vector2(0.55f, 1f));
            _easeIn = _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(1f, 1f));

            // The scene is drawn through a vertical alpha mask, so it dissolves toward the bottom of
            // the header instead of being cut off where the content below begins.
            _scene = _compositor.CreateContainerVisual();
            _surface = _compositor.CreateVisualSurface();
            _surface.SourceVisual = _scene;

            var sceneBrush = _compositor.CreateSurfaceBrush(_surface);
            sceneBrush.Stretch = CompositionStretch.Fill;

            var fade = _compositor.CreateLinearGradientBrush();
            fade.StartPoint = new Vector2(0.5f, 0f);
            fade.EndPoint = new Vector2(0.5f, 1f);
            fade.ColorStops.Add(Stop(0f, Colors.White, 1f));
            fade.ColorStops.Add(Stop(0.66f, Colors.White, 1f));
            fade.ColorStops.Add(Stop(0.83f, Colors.White, 0.6f));
            fade.ColorStops.Add(Stop(0.94f, Colors.White, 0.18f));
            fade.ColorStops.Add(Stop(1f, Colors.White, 0f));

            var masked = _compositor.CreateMaskBrush();
            masked.Source = sceneBrush;
            masked.Mask = fade;

            _view = _compositor.CreateSpriteVisual();
            _view.Brush = masked;
            _root.Children.InsertAtTop(_view);
        }

        public bool IsShown => _scene.Children.Count > 0;

        /// <summary>
        /// Builds the scene for a header of <paramref name="size"/>. With <paramref name="animate"/>
        /// false the sun and beams are drawn as a still image (no motion at all).
        /// </summary>
        /// <param name="size">The header size.</param>
        /// <param name="palette">The accent colors to paint with.</param>
        /// <param name="intro">How the scene begins.</param>
        /// <param name="origin">Where an <see cref="SunriseIntro.Ignite"/> bursts from (the Start button).</param>
        /// <param name="animate">Whether motion is allowed.</param>
        public void Show(Vector2 size, SunrisePalette palette, SunriseIntro intro, Vector2 origin, bool animate)
        {
            Clear();
            if (size.X <= 0 || size.Y <= 0)
            {
                return;
            }

            _size = size;
            _root.Size = size;
            _scene.Size = size;
            _surface.SourceSize = size;
            _view.Size = size;

            _sunDiameter = MathF.Max(size.X * 0.95f, size.Y * 2.3f);
            _sunCenter = new Vector2(size.X * 0.8f, size.Y * 0.84f);

            if (!animate)
            {
                intro = SunriseIntro.None;
            }

            float strength = palette.IsDark ? 0.75f : 1f;
            BuildBeams(palette, strength, animate);
            BuildSun(palette, strength, animate);
            BuildStreak(palette, strength, animate);
            if (animate)
            {
                BuildMotes(palette);
            }

            switch (intro)
            {
                case SunriseIntro.Ignite:
                    PlayIgnition(palette, origin);
                    break;
                case SunriseIntro.Rise:
                    PlayRise();
                    break;
            }
        }

        /// <summary>
        /// Removes the scene; with <paramref name="sunset"/> the sun sinks and the beams fold away first.
        /// </summary>
        public void Hide(bool sunset)
        {
            if (!IsShown)
            {
                return;
            }

            if (!sunset || _sunGroup is null || _beamGroup is null)
            {
                Clear();
                return;
            }

            int generation = ++_generation;
            var batch = _compositor.CreateScopedBatch(CompositionBatchTypes.Animation);

            var sink = _compositor.CreateVector3KeyFrameAnimation();
            sink.InsertKeyFrame(1f, new Vector3(_sunCenter.X, _size.Y + (_sunDiameter * 0.55f), 0), _easeIn);
            sink.Duration = TimeSpan.FromMilliseconds(420);
            _sunGroup.StartAnimation("Offset", sink);

            _beamGroup.StartAnimation("Scale", Vector3To(new Vector3(0.55f, 0.55f, 1f), 320, _easeIn));
            _beamGroup.StartAnimation("Opacity", ScalarTo(0f, 320, _easeIn));
            _streakGroup?.StartAnimation("Scale", Vector3To(new Vector3(0f, 1f, 1f), 400, _easeIn));
            _streakGroup?.StartAnimation("Opacity", ScalarTo(0f, 400, _easeIn));
            _moteGroup?.StartAnimation("Opacity", ScalarTo(0f, 220, _easeIn));

            batch.End();
            batch.Completed += (_, _) =>
            {
                // A newer Show/Hide replaced this scene while it was setting.
                if (generation == _generation)
                {
                    Clear();
                }
            };
        }

        public void Clear()
        {
            _generation++;
            _scene.Children.RemoveAll();
            _sunGroup = null;
            _beamGroup = null;
            _moteGroup = null;
            _streakGroup = null;
        }

        // The sun: a bright core fading through the accent ramp, plus a wide, faint corona. The
        // group carries the intro (rise/set); the sprites inside it breathe.
        private void BuildSun(SunrisePalette palette, float strength, bool animate)
        {
            _sunGroup = _compositor.CreateContainerVisual();
            _sunGroup.Offset = new Vector3(_sunCenter, 0);
            _scene.Children.InsertAtTop(_sunGroup);

            var corona = CreateDisc(_sunDiameter * 1.9f, RadialBrush(
                (0f, palette.Light2, 0.42f * strength),
                (0.5f, palette.Light1, 0.17f * strength),
                (1f, palette.Accent, 0f)));
            _sunGroup.Children.InsertAtTop(corona);

            var sun = CreateDisc(_sunDiameter, RadialBrush(
                (0f, Colors.White, 1f * strength),
                (0.1f, palette.Light3, 0.92f * strength),
                (0.25f, palette.Light2, 0.7f * strength),
                (0.5f, palette.Light1, 0.36f * strength),
                (0.75f, palette.Accent, 0.12f * strength),
                (1f, palette.Accent, 0f)));
            _sunGroup.Children.InsertAtTop(sun);

            if (animate)
            {
                // A slow, calm breath: the sun swells and the corona answers half a beat later.
                sun.StartAnimation("Scale", Breathe(1f, 1.07f, 5.2f, 0f));
                corona.StartAnimation("Scale", Breathe(0.96f, 1.05f, 5.2f, 1.3f));
                corona.StartAnimation("Opacity", Pulse(0.8f, 1f, 5.2f, 1.3f));
            }
        }

        // Soft light beams radiating from the sun, turning very slowly. Beams pointing below the
        // horizon are clipped by the header, so only the upper fan is ever visible.
        private void BuildBeams(SunrisePalette palette, float strength, bool animate)
        {
            _beamGroup = _compositor.CreateContainerVisual();
            _beamGroup.Offset = new Vector3(_sunCenter, 0);
            _scene.Children.InsertAtTop(_beamGroup);

            var rotor = _compositor.CreateContainerVisual();
            _beamGroup.Children.InsertAtTop(rotor);

            float length = new Vector2(_size.X, _size.Y * 1.4f).Length() * 1.1f;
            for (int i = 0; i < BeamCount; i++)
            {
                float width = _size.X * BeamWidths[i % BeamWidths.Length];

                var along = _compositor.CreateLinearGradientBrush();
                along.StartPoint = new Vector2(0.5f, 1f);
                along.EndPoint = new Vector2(0.5f, 0f);
                along.ColorStops.Add(Stop(0f, Colors.White, 0.65f * strength));
                along.ColorStops.Add(Stop(0.25f, palette.Light2, 0.42f * strength));
                along.ColorStops.Add(Stop(0.7f, palette.Light1, 0.14f * strength));
                along.ColorStops.Add(Stop(1f, palette.Light1, 0f));

                var across = _compositor.CreateLinearGradientBrush();
                across.StartPoint = new Vector2(0f, 0.5f);
                across.EndPoint = new Vector2(1f, 0.5f);
                across.ColorStops.Add(Stop(0f, Colors.White, 0f));
                across.ColorStops.Add(Stop(0.5f, Colors.White, 1f));
                across.ColorStops.Add(Stop(1f, Colors.White, 0f));

                var mask = _compositor.CreateMaskBrush();
                mask.Source = along;
                mask.Mask = across;

                var beam = _compositor.CreateSpriteVisual();
                beam.Brush = mask;
                beam.Size = new Vector2(width, length);

                // Pivot on the bottom center, which sits on the sun's center.
                beam.AnchorPoint = new Vector2(0.5f, 1f);
                beam.CenterPoint = new Vector3(width / 2f, length, 0);
                beam.RotationAngleInDegrees = (i * 360f / BeamCount) + BeamJitter[i % BeamJitter.Length];
                rotor.Children.InsertAtTop(beam);

                if (animate)
                {
                    beam.StartAnimation("Opacity", Pulse(0.45f, 1f, 3.4f + ((i % 5) * 0.75f), i * 0.37f));
                }
            }

            if (animate)
            {
                var turn = _compositor.CreateScalarKeyFrameAnimation();
                turn.InsertKeyFrame(0f, 0f);
                turn.InsertKeyFrame(1f, 360f, _compositor.CreateLinearEasingFunction());
                turn.Duration = TimeSpan.FromSeconds(BeamTurnSeconds);
                turn.IterationBehavior = AnimationIterationBehavior.Forever;
                rotor.StartAnimation("RotationAngleInDegrees", turn);
            }
        }

        // A soft streak of light running sideways through the sun, brightest at its core. It
        // breathes with the sun.
        private void BuildStreak(SunrisePalette palette, float strength, bool animate)
        {
            _streakGroup = _compositor.CreateContainerVisual();
            _streakGroup.Size = _size;
            _streakGroup.CenterPoint = new Vector3(_sunCenter, 0);
            _scene.Children.InsertAtTop(_streakGroup);

            float sun = _sunCenter.X / _size.X;
            var across = _compositor.CreateLinearGradientBrush();
            across.StartPoint = new Vector2(0f, 0.5f);
            across.EndPoint = new Vector2(1f, 0.5f);
            across.ColorStops.Add(Stop(0f, palette.Light3, 0f));
            across.ColorStops.Add(Stop(sun * 0.45f, palette.Light3, 0.1f * strength));
            across.ColorStops.Add(Stop(sun - 0.1f, palette.Light3, 0.35f * strength));
            across.ColorStops.Add(Stop(sun, Colors.White, 0.85f * strength));
            across.ColorStops.Add(Stop(MathF.Min(1f, sun + 0.1f), palette.Light3, 0.35f * strength));
            across.ColorStops.Add(Stop(1f, palette.Light3, 0.1f * strength));

            var band = _compositor.CreateLinearGradientBrush();
            band.StartPoint = new Vector2(0.5f, 0f);
            band.EndPoint = new Vector2(0.5f, 1f);
            band.ColorStops.Add(Stop(0f, Colors.White, 0f));
            band.ColorStops.Add(Stop(0.5f, Colors.White, 1f));
            band.ColorStops.Add(Stop(1f, Colors.White, 0f));

            var brush = _compositor.CreateMaskBrush();
            brush.Source = across;
            brush.Mask = band;

            const float height = 14f;
            var streak = _compositor.CreateSpriteVisual();
            streak.Brush = brush;
            streak.Size = new Vector2(_size.X, height);
            streak.Offset = new Vector3(0, _sunCenter.Y - (height / 2f), 0);
            _streakGroup.Children.InsertAtTop(streak);

            if (animate)
            {
                streak.StartAnimation("Opacity", Pulse(0.6f, 1f, 5.2f, 0f));
            }
        }

        // A few motes of light drifting up out of the sunlight, like dust in a morning beam.
        private void BuildMotes(SunrisePalette palette)
        {
            _moteGroup = _compositor.CreateContainerVisual();
            _scene.Children.InsertAtTop(_moteGroup);

            for (int i = 0; i < MoteCount; i++)
            {
                float diameter = 4f + ((i * 7) % 4);
                var mote = CreateDisc(diameter, RadialBrush((0f, Colors.White, 1f), (0.4f, Colors.White, 0.85f), (1f, palette.Light3, 0f)));
                mote.Opacity = 0f;
                _moteGroup.Children.InsertAtTop(mote);

                float x = _size.X * (0.4f + (0.085f * i));
                float sway = _size.X * (i % 2 == 0 ? 0.04f : -0.05f);
                float seconds = 4.6f + (((i * 13) % 5) * 0.7f);
                float delay = (i * 0.83f) % 4.2f;

                var drift = _compositor.CreateVector3KeyFrameAnimation();
                drift.InsertKeyFrame(0f, new Vector3(x, _size.Y * 0.98f, 0));
                drift.InsertKeyFrame(0.5f, new Vector3(x + sway, _size.Y * 0.55f, 0), _easeInOut);
                drift.InsertKeyFrame(1f, new Vector3(x - (sway * 0.4f), _size.Y * 0.06f, 0), _easeInOut);
                drift.Duration = TimeSpan.FromSeconds(seconds);
                drift.DelayTime = TimeSpan.FromSeconds(delay);
                drift.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
                drift.IterationBehavior = AnimationIterationBehavior.Forever;
                mote.StartAnimation("Offset", drift);

                var glow = _compositor.CreateScalarKeyFrameAnimation();
                glow.InsertKeyFrame(0f, 0f);
                glow.InsertKeyFrame(0.2f, 0.85f, _easeInOut);
                glow.InsertKeyFrame(0.7f, 0.5f, _easeInOut);
                glow.InsertKeyFrame(1f, 0f, _easeInOut);
                glow.Duration = TimeSpan.FromSeconds(seconds);
                glow.DelayTime = TimeSpan.FromSeconds(delay);
                glow.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
                glow.IterationBehavior = AnimationIterationBehavior.Forever;
                mote.StartAnimation("Opacity", glow);
            }
        }

        // Starting Awake: a flash and a shockwave burst from the Start button, the sun rises over
        // the edge and the beams fan out from it, and the motes follow once the light has settled.
        private void PlayIgnition(SunrisePalette palette, Vector2 origin)
        {
            float reach = MathF.Max(
                new Vector2(origin.X, origin.Y).Length(),
                new Vector2(_size.X - origin.X, _size.Y - origin.Y).Length());
            reach = MathF.Max(reach, new Vector2(origin.X, _size.Y - origin.Y).Length());
            reach = MathF.Max(reach, new Vector2(_size.X - origin.X, origin.Y).Length());

            var flash = CreateDisc(_size.Y * 1.1f, RadialBrush((0f, Colors.White, 0.95f), (0.35f, palette.Light2, 0.6f), (1f, palette.Light1, 0f)));
            flash.Offset = new Vector3(origin, 0);
            flash.Opacity = 0f;
            _scene.Children.InsertAtTop(flash);
            flash.StartAnimation("Scale", Vector3From(new Vector3(0.15f, 0.15f, 1f), new Vector3(1.9f, 1.9f, 1f), 520, 0, _easeOutExpo));
            flash.StartAnimation("Opacity", Keys((0f, 1f), (0.15f, 1f), (1f, 0f), 560, 0));

            var ring = CreateDisc(reach * 2.1f, RadialBrush(
                (0f, Colors.White, 0f),
                (0.88f, Colors.White, 0f),
                (0.95f, Colors.White, 0.9f),
                (0.975f, palette.Light1, 0.5f),
                (1f, palette.Light1, 0f)));
            ring.Offset = new Vector3(origin, 0);
            ring.Opacity = 0f;
            _scene.Children.InsertAtTop(ring);
            ring.StartAnimation("Scale", Vector3From(new Vector3(0.03f, 0.03f, 1f), new Vector3(1f, 1f, 1f), 820, 30, _easeOutExpo));
            ring.StartAnimation("Opacity", Keys((0f, 0.95f), (0.35f, 0.75f), (1f, 0f), 860, 30));

            RiseSun(fromDepth: 0.62f, milliseconds: 1250, delayMs: 140, fromScale: 0.72f);

            _beamGroup!.StartAnimation("Scale", Vector3From(new Vector3(0.15f, 0.15f, 1f), Vector3.One, 1300, 300, _easeOutExpo));
            _beamGroup.StartAnimation("Opacity", Keys((0f, 0f), (1f, 1f), 900, 300));

            // The first light shoots out sideways from the sun.
            _streakGroup!.StartAnimation("Scale", Vector3From(new Vector3(0f, 1f, 1f), Vector3.One, 1100, 220, _easeOutExpo));
            _streakGroup.StartAnimation("Opacity", Keys((0f, 0f), (0.2f, 1f), 1100, 220));

            _moteGroup?.StartAnimation("Opacity", Keys((0f, 0f), (1f, 1f), 600, 1100));
        }

        // Opening the flyout while Awake is on: the sun comes up a little and the light fades in.
        private void PlayRise()
        {
            RiseSun(fromDepth: 0.3f, milliseconds: 750, delayMs: 0, fromScale: 0.9f);
            _beamGroup!.StartAnimation("Opacity", Keys((0f, 0f), (1f, 1f), 650, 80));
            _streakGroup!.StartAnimation("Scale", Vector3From(new Vector3(0.35f, 1f, 1f), Vector3.One, 800, 0, _easeOutExpo));
            _streakGroup.StartAnimation("Opacity", Keys((0f, 0f), (1f, 1f), 500, 0));
            _moteGroup?.StartAnimation("Opacity", Keys((0f, 0f), (1f, 1f), 500, 400));
        }

        private void RiseSun(float fromDepth, int milliseconds, int delayMs, float fromScale)
        {
            var rise = _compositor.CreateVector3KeyFrameAnimation();
            rise.InsertKeyFrame(0f, new Vector3(_sunCenter.X, _sunCenter.Y + (_sunDiameter * fromDepth), 0));
            rise.InsertKeyFrame(1f, new Vector3(_sunCenter, 0), _easeOutExpo);
            rise.Duration = TimeSpan.FromMilliseconds(milliseconds);
            rise.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            rise.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            _sunGroup!.StartAnimation("Offset", rise);
            _sunGroup.StartAnimation("Scale", Vector3From(new Vector3(fromScale, fromScale, 1f), Vector3.One, milliseconds, delayMs, _easeOutExpo));
        }

        private SpriteVisual CreateDisc(float diameter, CompositionBrush brush)
        {
            var disc = _compositor.CreateSpriteVisual();
            disc.Brush = brush;
            disc.Size = new Vector2(diameter, diameter);
            disc.AnchorPoint = new Vector2(0.5f, 0.5f);
            disc.CenterPoint = new Vector3(diameter / 2f, diameter / 2f, 0);
            return disc;
        }

        private CompositionRadialGradientBrush RadialBrush(params (float Offset, Color Color, float Alpha)[] stops)
        {
            var brush = _compositor.CreateRadialGradientBrush();
            foreach (var (offset, color, alpha) in stops)
            {
                brush.ColorStops.Add(Stop(offset, color, alpha));
            }

            return brush;
        }

        private CompositionColorGradientStop Stop(float offset, Color color, float alpha) =>
            _compositor.CreateColorGradientStop(offset, Color.FromArgb((byte)Math.Clamp(alpha * 255f, 0f, 255f), color.R, color.G, color.B));

        private Vector3KeyFrameAnimation Breathe(float from, float to, float seconds, float delay)
        {
            var breathe = _compositor.CreateVector3KeyFrameAnimation();
            breathe.InsertKeyFrame(0f, new Vector3(from, from, 1f));
            breathe.InsertKeyFrame(0.5f, new Vector3(to, to, 1f), _easeInOut);
            breathe.InsertKeyFrame(1f, new Vector3(from, from, 1f), _easeInOut);
            breathe.Duration = TimeSpan.FromSeconds(seconds);
            breathe.DelayTime = TimeSpan.FromSeconds(delay);
            breathe.IterationBehavior = AnimationIterationBehavior.Forever;
            return breathe;
        }

        private ScalarKeyFrameAnimation Pulse(float low, float high, float seconds, float delay)
        {
            var pulse = _compositor.CreateScalarKeyFrameAnimation();
            pulse.InsertKeyFrame(0f, low);
            pulse.InsertKeyFrame(0.5f, high, _easeInOut);
            pulse.InsertKeyFrame(1f, low, _easeInOut);
            pulse.Duration = TimeSpan.FromSeconds(seconds);
            pulse.DelayTime = TimeSpan.FromSeconds(delay);
            pulse.IterationBehavior = AnimationIterationBehavior.Forever;
            return pulse;
        }

        private ScalarKeyFrameAnimation Keys((float Progress, float Value) first, (float Progress, float Value) second, int milliseconds, int delayMs) =>
            Keys(first, second, null, milliseconds, delayMs);

        private ScalarKeyFrameAnimation Keys((float Progress, float Value) first, (float Progress, float Value) second, (float Progress, float Value)? third, int milliseconds, int delayMs)
        {
            var animation = _compositor.CreateScalarKeyFrameAnimation();
            animation.InsertKeyFrame(first.Progress, first.Value);
            animation.InsertKeyFrame(second.Progress, second.Value, _easeInOut);
            if (third is { } last)
            {
                animation.InsertKeyFrame(last.Progress, last.Value, _easeInOut);
            }

            animation.Duration = TimeSpan.FromMilliseconds(milliseconds);
            animation.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            animation.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            return animation;
        }

        private Vector3KeyFrameAnimation Vector3From(Vector3 from, Vector3 to, int milliseconds, int delayMs, CompositionEasingFunction easing)
        {
            var animation = _compositor.CreateVector3KeyFrameAnimation();
            animation.InsertKeyFrame(0f, from);
            animation.InsertKeyFrame(1f, to, easing);
            animation.Duration = TimeSpan.FromMilliseconds(milliseconds);
            animation.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            animation.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            return animation;
        }

        private Vector3KeyFrameAnimation Vector3To(Vector3 to, int milliseconds, CompositionEasingFunction easing)
        {
            var animation = _compositor.CreateVector3KeyFrameAnimation();
            animation.InsertKeyFrame(1f, to, easing);
            animation.Duration = TimeSpan.FromMilliseconds(milliseconds);
            return animation;
        }

        private ScalarKeyFrameAnimation ScalarTo(float to, int milliseconds, CompositionEasingFunction easing)
        {
            var animation = _compositor.CreateScalarKeyFrameAnimation();
            animation.InsertKeyFrame(1f, to, easing);
            animation.Duration = TimeSpan.FromMilliseconds(milliseconds);
            return animation;
        }
    }

    /// <summary>
    /// How the sunrise begins when the active header appears.
    /// </summary>
    internal enum SunriseIntro
    {
        /// <summary>Show the steady state right away (e.g. coming back from a sub-page).</summary>
        None,

        /// <summary>A short rise, for opening the flyout while Awake is already on.</summary>
        Rise,

        /// <summary>The full sequence for the moment Awake is started.</summary>
        Ignite,
    }

    /// <summary>
    /// The accent colors the sunrise is painted with, resolved from the current theme.
    /// </summary>
    internal readonly record struct SunrisePalette(Color Accent, Color Light1, Color Light2, Color Light3, bool IsDark);
}
