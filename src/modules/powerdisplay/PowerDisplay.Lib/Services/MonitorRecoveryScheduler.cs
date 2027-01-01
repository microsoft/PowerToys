// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Threading;
using System.Threading.Tasks;
using ManagedCommon;

namespace PowerDisplay.Common.Services
{
    /// <summary>
    /// Event-triggered, cancellable retry series for monitor rediscovery. Delays are decaying
    /// and strictly capped so the whole series stays within <see cref="MaxRetryBudget"/>
    /// (10 seconds). There is no periodic background polling: a series starts only when
    /// <see cref="Start"/> is called after an event-triggered (or otherwise incomplete)
    /// discovery pass, and it stops as soon as all displays are resolved, a new event
    /// cancels it, or the budget is exhausted.
    /// </summary>
    public sealed partial class MonitorRecoveryScheduler : IDisposable
    {
        /// <summary>
        /// Maximum combined delay of a retry series.
        /// </summary>
        public static readonly TimeSpan MaxRetryBudget = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Default delays after an incomplete discovery pass: 1s, 2s, 3s, 4s (10 seconds total).
        /// </summary>
        public static readonly TimeSpan[] DefaultRetryDelays =
        {
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(3),
            TimeSpan.FromSeconds(4),
        };

        private readonly TimeSpan[] _retryDelays;
        private readonly Func<int, CancellationToken, Task<bool>> _attemptAsync;
        private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
        private readonly Action<string> _log;
        private readonly object _gate = new object();
        private CancellationTokenSource? _cts;
        private Task? _run;
        private bool _disposed;

        /// <summary>
        /// Initializes a new instance of the <see cref="MonitorRecoveryScheduler"/> class.
        /// </summary>
        /// <param name="attemptAsync">
        /// Rediscovery attempt. The first argument is the 1-based attempt number.
        /// Return <see langword="true"/> when every active display is resolved.
        /// </param>
        /// <param name="retryDelays">Optional delay schedule. Must sum to at most 10 seconds.</param>
        /// <param name="delayAsync">Optional delay function, injected so tests can run without waiting.</param>
        /// <param name="log">Optional logger; defaults to <see cref="Logger.LogInfo"/>.</param>
        public MonitorRecoveryScheduler(
            Func<int, CancellationToken, Task<bool>> attemptAsync,
            TimeSpan[]? retryDelays = null,
            Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
            Action<string>? log = null)
        {
            ArgumentNullException.ThrowIfNull(attemptAsync);

            _retryDelays = retryDelays is null ? DefaultRetryDelays : (TimeSpan[])retryDelays.Clone();
            ValidateRetryDelays(_retryDelays);
            _attemptAsync = attemptAsync;
            _delayAsync = delayAsync ?? ((delay, token) => Task.Delay(delay, token));
            _log = log ?? (message => Logger.LogInfo(message));
        }

        /// <summary>
        /// Gets the number of retry attempts in the configured schedule.
        /// </summary>
        public int RetryCount => _retryDelays.Length;

        /// <summary>
        /// Gets a value indicating whether a retry series is currently running.
        /// </summary>
        public bool IsRunning
        {
            get
            {
                lock (_gate)
                {
                    return _run is { IsCompleted: false };
                }
            }
        }

        /// <summary>
        /// Starts a new retry series, cancelling any series that is already running.
        /// The returned task completes when the series resolves, is cancelled, or exhausts its budget.
        /// </summary>
        /// <returns>A task that represents the retry series.</returns>
        public Task Start()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            CancellationTokenSource cts;
            lock (_gate)
            {
                CancelUnlocked();
                cts = new CancellationTokenSource();
                _cts = cts;
                var run = RunAsync(cts.Token);
                _run = run;
                return run;
            }
        }

        /// <summary>
        /// Cancels a running retry series, if any. Safe to call when idle.
        /// </summary>
        public void Cancel()
        {
            lock (_gate)
            {
                CancelUnlocked();
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            lock (_gate)
            {
                _disposed = true;
                CancelUnlocked();
            }

            GC.SuppressFinalize(this);
        }

        internal static TimeSpan Sum(TimeSpan[] delays)
        {
            var total = TimeSpan.Zero;
            foreach (var delay in delays)
            {
                total += delay;
            }

            return total;
        }

        internal static void ValidateRetryDelays(TimeSpan[] delays)
        {
            ArgumentNullException.ThrowIfNull(delays);

            var total = TimeSpan.Zero;
            foreach (var delay in delays)
            {
                if (delay < TimeSpan.Zero)
                {
                    throw new ArgumentOutOfRangeException(nameof(delays), "Retry delays must be non-negative.");
                }

                total += delay;
            }

            if (total > MaxRetryBudget)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(delays),
                    $"Retry delays must not exceed {MaxRetryBudget.TotalSeconds} seconds in total.");
            }
        }

        private async Task RunAsync(CancellationToken cancellationToken)
        {
            try
            {
                for (var index = 0; index < _retryDelays.Length; index++)
                {
                    var delay = _retryDelays[index];
                    var attempt = index + 1;
                    _log($"[MonitorRecovery] Waiting {delay.TotalSeconds}s before retry {attempt}/{_retryDelays.Length}");
                    await _delayAsync(delay, cancellationToken).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();

                    _log($"[MonitorRecovery] Retry {attempt}/{_retryDelays.Length}");
                    var resolved = await _attemptAsync(attempt, cancellationToken).ConfigureAwait(false);
                    if (resolved)
                    {
                        _log($"[MonitorRecovery] Retry {attempt}/{_retryDelays.Length} resolved all active displays");
                        return;
                    }

                    _log($"[MonitorRecovery] Retry {attempt}/{_retryDelays.Length} still has unresolved displays");
                }

                _log($"[MonitorRecovery] Retry budget of {MaxRetryBudget.TotalSeconds}s exhausted; waiting for the next display event or manual refresh");
            }
            catch (OperationCanceledException)
            {
                _log("[MonitorRecovery] Retry series cancelled");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[MonitorRecovery] Retry series failed: {ex.Message}");
            }
        }

        private void CancelUnlocked()
        {
            try
            {
                _cts?.Cancel();
                _cts?.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed.
            }

            _cts = null;
        }
    }
}
