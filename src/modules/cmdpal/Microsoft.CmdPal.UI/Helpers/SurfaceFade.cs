// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;

namespace Microsoft.CmdPal.UI.Helpers;

/// <summary>
/// Fades a surface in place. Keep its contents alive until the exit completes, and
/// let a new request reverse the fade without running the previous completion.
/// </summary>
internal sealed class SurfaceFade
{
    private Storyboard? _animation;
    private DispatcherQueueTimer? _exitTimer;
    private Action? _onHidden;

    public bool IsHiding => _onHidden is not null;

    public void Show(UIElement surface)
    {
        // Start partly visible so the search box is readable on the first frame.
        var storyboard = new Storyboard();
        AddFade(storyboard, surface, from: IsHiding ? surface.Opacity : 0.4, to: 1, milliseconds: 100);
        Start(storyboard);
    }

    public void Hide(UIElement surface, Action onHidden)
    {
        if (IsHiding)
        {
            return;
        }

        var storyboard = new Storyboard();
        AddFade(storyboard, surface, surface.Opacity, to: 0, milliseconds: 60);

        // A slow compositor can deliver Completed several frames late. Don't
        // keep keyboard focus or the outgoing details column waiting for it.
        Start(storyboard, onHidden);
        _exitTimer = surface.DispatcherQueue.CreateTimer();
        _exitTimer.Interval = TimeSpan.FromMilliseconds(75);
        _exitTimer.IsRepeating = false;
        _exitTimer.Tick += ExitTimer_Tick;
        _exitTimer.Start();
    }

    private void ExitTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        if (ReferenceEquals(sender, _exitTimer))
        {
            Complete();
        }
    }

    public void CrossFade(UIElement previous, UIElement current, Action onCompleted)
    {
        var storyboard = new Storyboard();
        AddFade(storyboard, previous, from: 1, to: 0, milliseconds: 150);
        AddFade(storyboard, current, from: 0, to: 1, milliseconds: 150);
        Start(storyboard, onCompleted);
    }

    public void Stop()
    {
        var animation = _animation;
        _animation = null;
        _onHidden = null;
        if (_exitTimer is not null)
        {
            _exitTimer.Tick -= ExitTimer_Tick;
            _exitTimer.Stop();
            _exitTimer = null;
        }

        if (animation is not null)
        {
            animation.Completed -= Storyboard_Completed;
            animation.Stop();
        }
    }

    private static void AddFade(Storyboard storyboard, UIElement surface, double from, double to, int milliseconds)
    {
        var opacity = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = TimeSpan.FromMilliseconds(milliseconds),
            EasingFunction = new QuadraticEase { EasingMode = to == 0 ? EasingMode.EaseIn : EasingMode.EaseOut },
        };
        Storyboard.SetTarget(opacity, surface);
        Storyboard.SetTargetProperty(opacity, nameof(UIElement.Opacity));
        storyboard.Children.Add(opacity);
    }

    private void Start(Storyboard storyboard, Action? onCompleted = null)
    {
        Stop();
        _onHidden = onCompleted;
        storyboard.Completed += Storyboard_Completed;
        _animation = storyboard;
        storyboard.Begin();
    }

    private void Storyboard_Completed(object? sender, object args)
    {
        if (ReferenceEquals(sender, _animation))
        {
            Complete();
        }
    }

    private void Complete()
    {
        var completed = _onHidden;
        Stop();
        completed?.Invoke();
    }
}
