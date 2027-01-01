// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace Microsoft.CommandPalette.Extensions.Toolkit;

/// <summary>
/// Starts shared work for the first presentation and stops it when the last one ends.
/// </summary>
/// <remarks>
/// <para>
/// A presentation lasts from <see cref="IPresentationLifecycle.OnPresentationStarted"/>
/// to <see cref="IPresentationLifecycle.OnPresentationEnded"/>.
/// Pass the ID from every notification to the same tracker, including retries.
/// Repeated starts for an active ID count once. Ending an unknown ID leaves other presentations intact.
/// For example, two dock bands can share one timer. Removing one band leaves the timer running for the other.
/// </para>
/// <para>
/// The tracker accepts concurrent calls and runs callbacks one at a time on the calling thread.
/// Keep callbacks short. If a callback invokes <see cref="Start"/> or <see cref="End"/>,
/// the tracker records the change immediately and checks whether to start or stop work after the callback returns.
/// </para>
/// <para>
/// If a callback throws, the exception propagates to the caller and the tracker keeps the updated
/// set of presentations. On the next call, even for a duplicate ID, the tracker invokes <c>start</c> if
/// any presentations remain or <c>stop</c> otherwise. Make both callbacks safe to retry.
/// </para>
/// <para>
/// If the final end notification never arrives, the tracker cannot tell that work should stop.
/// Always release resources at provider shutdown, even if the tracker still has active IDs.
/// </para>
/// </remarks>
public sealed class PresentationTracker
{
    private readonly Lock _gate = new();
    private readonly HashSet<Guid> _presentations = [];
    private readonly Action _start;
    private readonly Action _stop;

    // Null means a callback failed and the current state is unknown.
    private bool? _active = false;
    private bool _updating;

    /// <summary>
    /// Initializes a new instance of the <see cref="PresentationTracker"/> class with no active presentations.
    /// </summary>
    /// <param name="start">Starts the shared work when the first presentation begins.</param>
    /// <param name="stop">Stops the shared work when the last presentation ends.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="start"/> or <paramref name="stop"/> is <see langword="null"/>.
    /// </exception>
    public PresentationTracker(Action start, Action stop)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(stop);

        _start = start;
        _stop = stop;
    }

    /// <summary>
    /// Records a presentation and starts shared work if this is the first one.
    /// </summary>
    /// <param name="presentationId">The presentation ID supplied to <see cref="IPresentationLifecycle.OnPresentationStarted"/>.</param>
    /// <remarks>Repeated calls with the same active ID count as a single presentation.</remarks>
    public void Start(Guid presentationId)
    {
        lock (_gate)
        {
            _presentations.Add(presentationId);
            Update();
        }
    }

    /// <summary>
    /// Ends a presentation and stops shared work if no active presentations remain.
    /// </summary>
    /// <param name="presentationId">The matching presentation ID supplied to <see cref="IPresentationLifecycle.OnPresentationEnded"/>.</param>
    /// <remarks>An unknown or already removed ID leaves the set of active presentations unchanged.</remarks>
    public void End(Guid presentationId)
    {
        lock (_gate)
        {
            _presentations.Remove(presentationId);
            Update();
        }
    }

    private void Update()
    {
        if (_updating)
        {
            return;
        }

        _updating = true;
        try
        {
            // A callback can synchronously close or open another view.
            while (_active != (_presentations.Count != 0))
            {
                var active = _presentations.Count != 0;
                _active = null;
                if (active)
                {
                    _start();
                }
                else
                {
                    _stop();
                }

                _active = active;
            }
        }
        finally
        {
            _updating = false;
        }
    }
}
