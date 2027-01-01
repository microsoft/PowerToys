// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace MouseJump.Telemetry;

/// <summary>
/// Provides lightweight, opt-in diagnostic telemetry - timers (<see cref="BeginTimer"/>)
/// and events (<see cref="WriteEvent"/>) written to a structured <see cref="ITelemetryWriter"/>.
/// Nested timers and events are correlated automatically, and scopes
/// (<see cref="BeginScope"/>) attach key-value pairs that every timer and event
/// inside them inherits. Has negligible performance impact until <see cref="Start"/>
/// is called. Implemented as a plain instance class so it's easy to construct more
/// than one (e.g. in tests).
/// </summary>
/// <remarks>
/// Passing the context around explicitly doesn't lose any nesting - parent/child relationships
/// between timers come from <see cref="Activity.Current"/>, which flows across async calls on
/// its own regardless of how the context itself reaches each call site.
///
/// Built on <see cref="System.Diagnostics.Activity"/>, which provides the async context flow,
/// nesting and no-op path when nothing is listening, so only a thin adapter is bespoke. This is
/// local diagnostic output for development, not PowerToys product telemetry, and is disabled
/// by default.
/// </remarks>
public sealed class TelemetryContext : IDisposable
{
    /// <summary>
    /// Tag name distinguishing <see cref="BeginScope"/>/<see cref="BeginTimer"/>/<see cref="WriteEvent"/>
    /// activities from each other in <see cref="TelemetryAdapter"/>'s output - set once, here,
    /// rather than left as a convention callers could get wrong.
    /// </summary>
    internal const string KindTag = "telemetry.kind";

    private readonly ActivitySource activitySource;

    private TelemetryAdapter? adapter;

    /// <summary>
    /// Initializes a new instance of the <see cref="TelemetryContext"/> class, backed by its own
    /// <see cref="ActivitySource"/> named <paramref name="sourceName"/> - call <see cref="Start"/>
    /// to actually route anything it records anywhere.
    /// </summary>
    public TelemetryContext(string sourceName)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourceName);
        this.activitySource = new ActivitySource(sourceName);
    }

    /// <summary>
    /// Starts routing everything this context records to <paramref name="writer"/>. Safe to call
    /// again later (with the same or a different writer) - e.g. reacting to a runtime config
    /// toggle without restarting the app - implicitly stopping whatever was previously running
    /// first.
    /// </summary>
    public void Start(ITelemetryWriter writer)
    {
        this.Stop();
        this.adapter = TelemetryAdapter.Start(this.activitySource, writer);
    }

    /// <summary>
    /// Blocks until every record recorded before this call has reached the writer, then flushes
    /// the writer itself. A no-op if <see cref="Start"/> hasn't been called. <see cref="Stop"/>
    /// already does this as part of shutting down - call <see cref="Flush"/> explicitly when you
    /// want the guarantee without also stopping collection, e.g. before inspecting an
    /// <see cref="InMemoryTelemetryWriter"/>'s <see cref="InMemoryTelemetryWriter.Records"/> mid-test.
    /// </summary>
    internal void Flush()
        => this.adapter?.Flush();

    /// <summary>
    /// Stops the writer from doing any actual work (writing, flushing) until <see cref="ResumeWriting"/>
    /// - collection is untouched, so every <see cref="BeginScope"/>/<see cref="BeginTimer"/>/
    /// <see cref="WriteEvent"/> call site keeps firing and queuing exactly as normal, just
    /// backing up instead of reaching the writer. A no-op if <see cref="Start"/> hasn't been
    /// called. For ruling out the writer's own work (e.g. disk I/O) as a source of latency around
    /// a hot path, without losing what happened during it - see <see cref="TelemetryAdapter.PauseWriting"/>.
    /// </summary>
    public void PauseWriting()
        => this.adapter?.PauseWriting();

    /// <summary>
    /// Undoes <see cref="PauseWriting"/>.
    /// </summary>
    public void ResumeWriting()
        => this.adapter?.ResumeWriting();

    /// <summary>
    /// Stops routing anywhere - <see cref="BeginScope"/>/<see cref="BeginTimer"/>/
    /// <see cref="WriteEvent"/> keep working but go nowhere (see the class remarks). Blocks until
    /// any already-queued records have been flushed to the previous writer. If that final flush
    /// throws, the exception is passed on to the caller, but the context is still stopped.
    /// </summary>
    public void Stop()
    {
        // detach before disposing - if the writer's final flush throws, the adapter has already
        // shut down, and a later Flush (or Stop) mustn't try to use it again
        var adapter = this.adapter;
        this.adapter = null;
        adapter?.Dispose();
    }

    /// <summary>
    /// Stops routing anywhere (see <see cref="Stop"/>, so queued records are flushed first) and
    /// releases the underlying <see cref="ActivitySource"/>. Whoever created the context owns it
    /// and disposes it - code it's merely passed to just uses it.
    /// </summary>
    public void Dispose()
    {
        this.Stop();
        this.activitySource.Dispose();
    }

    /// <summary>
    /// Adds ambient key-value context for anything recorded (by this context, on this async
    /// flow) while the returned scope is open. Records no duration and writes nothing for the
    /// scope itself - e.g. wrap a whole activation in
    /// <c>BeginScope(new { activation = id })</c> so every timer/event inside it automatically
    /// carries that, without threading it through every method signature.
    /// </summary>
    internal TelemetryScope BeginScope(object properties, [CallerMemberName] string caller = "")
    {
        var activity = this.activitySource.StartActivity(caller);
        TelemetryContext.ApplyProperties(activity, properties);
        activity?.SetTag(TelemetryContext.KindTag, "scope");
        return new TelemetryScope(activity);
    }

    /// <summary>
    /// Measures a span of work - starts timing now, and when the returned
    /// <see cref="TelemetryTimer"/> is disposed, its duration becomes final and (if
    /// <see cref="Start"/> has been called) gets written out, tagged with
    /// <paramref name="properties"/> plus anything ambient from any enclosing
    /// <see cref="BeginScope"/>.
    /// </summary>
    public TelemetryTimer BeginTimer(object properties, [CallerMemberName] string caller = "")
    {
        var activity = this.activitySource.StartActivity(caller);
        TelemetryContext.ApplyProperties(activity, properties);
        activity?.SetTag(TelemetryContext.KindTag, "timer");
        return new TelemetryTimer(activity);
    }

    /// <summary>
    /// Records a single point-in-time fact - no duration, no scope opened - but still carries
    /// whatever's currently ambient from any enclosing <see cref="BeginScope"/>/<see cref="BeginTimer"/>.
    /// </summary>
    public void WriteEvent(object properties, [CallerMemberName] string caller = "")
    {
        using var activity = this.activitySource.StartActivity(caller);
        TelemetryContext.ApplyProperties(activity, properties);
        activity?.SetTag(TelemetryContext.KindTag, "event");
    }

    /// <summary>
    /// Copies <paramref name="properties"/>'s own public instance properties onto
    /// <paramref name="activity"/> as tags - reflection-based, but only ever runs when
    /// <paramref name="activity"/> is non-null, i.e. only when something is actually listening
    /// (see the class remarks) - so this cost is never paid in the common case where telemetry
    /// is disabled.
    /// </summary>
    private static void ApplyProperties(Activity? activity, object properties)
    {
        if (activity is null)
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(properties);

        foreach (var property in properties.GetType().GetProperties())
        {
            activity.SetTag(property.Name, property.GetValue(properties));
        }
    }
}
