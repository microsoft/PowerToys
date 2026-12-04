// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ManagedCommon;
using Microsoft.PowerToys.Settings.UI.Library;
using PowerDisplay.Common.Models;
using PowerDisplay.Common.Services;
using PowerDisplay.Helpers;
using PowerDisplay.Models;
using Monitor = PowerDisplay.Common.Models.Monitor;

namespace PowerDisplay.ViewModels;

/// <summary>
/// MainViewModel - Monitor discovery and management methods
/// </summary>
public partial class MainViewModel
{
    private async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            IsScanning = true;

            // Forward the latest max-compatibility flag before each discovery so the
            // DDC/CI controller picks up toggle changes without a process restart.
            var settings = _settingsUtils.GetSettingsOrDefault<PowerDisplaySettings>(PowerDisplaySettings.ModuleName);
            _monitorManager.SetMaxCompatibilityMode(settings.Properties.MaxCompatibilityMode);

            // Discover monitors
            var monitors = await _monitorManager.DiscoverMonitorsAsync(cancellationToken);

            // Update UI on the dispatcher thread, then complete initialization asynchronously
            _dispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    UpdateMonitorList(monitors);

                    // Complete initialization asynchronously (restore settings if enabled)
                    // IsScanning remains true until restore completes
                    _ = CompleteInitializationAsync();
                }
                catch (Exception lambdaEx)
                {
                    Logger.LogError($"[InitializeAsync] UI update failed: {lambdaEx.Message}");
                    IsScanning = false;
                }
            });
        }
        catch (Exception ex)
        {
            Logger.LogError($"[InitializeAsync] Monitor discovery failed: {ex.Message}");
            _dispatcherQueue.TryEnqueue(() =>
            {
                IsScanning = false;
            });
        }
    }

    /// <summary>
    /// Complete initialization by restoring settings (if enabled) and firing completion event.
    /// IsScanning remains true until this method completes, so user sees discovery UI during restore.
    /// </summary>
    private async Task CompleteInitializationAsync()
    {
        try
        {
            var discovered = Monitors
                .Where(monitor => !string.IsNullOrEmpty(monitor.Id))
                .Select(monitor => (monitor.Id, monitor.MonitorNumber))
                .ToList();

            await MigrateLegacySideFilesAsync(discovered, _cancellationTokenSource.Token);

            // Check if we should restore settings on startup
            var settings = _settingsUtils.GetSettingsOrDefault<PowerDisplaySettings>(PowerDisplaySettings.ModuleName);
            if (settings.Properties.RestoreSettingsOnStartup)
            {
                await RestoreMonitorSettingsAsync();
            }
        }
        catch (Exception ex)
        {
            Logger.LogError($"[CompleteInitializationAsync] Failed to restore settings: {ex.Message}");
        }
        finally
        {
            // Always complete initialization, even if restore failed
            IsScanning = false;
            IsInitialized = true;

            // Start watching for display changes after initialization
            StartDisplayWatching();

            // Notify listeners that initialization is complete
            InitializationCompleted?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Refresh monitors list asynchronously.
    /// </summary>
    /// <param name="skipScanningCheck">If true, skip the IsScanning reentry guard. Used by the watcher path where IsScanning was already set upstream by <see cref="MainViewModel.OnDisplayChanging"/>.</param>
    public async Task RefreshMonitorsAsync(bool skipScanningCheck = false)
    {
        if (!skipScanningCheck && IsScanning)
        {
            return;
        }

        try
        {
            CancelPendingLinkedBrightnessCommit();
            IsScanning = true;

            var settings = _settingsUtils.GetSettingsOrDefault<PowerDisplaySettings>(PowerDisplaySettings.ModuleName);
            _monitorManager.SetMaxCompatibilityMode(settings.Properties.MaxCompatibilityMode);

            var monitors = await _monitorManager.DiscoverMonitorsAsync(_cancellationTokenSource.Token);

            _dispatcherQueue.TryEnqueue(() =>
            {
                UpdateMonitorList(monitors);
                IsScanning = false;
            });
        }
        catch (Exception ex)
        {
            Logger.LogError($"[RefreshMonitorsAsync] Refresh failed: {ex.Message}");
            _dispatcherQueue.TryEnqueue(() =>
            {
                IsScanning = false;
            });
        }
    }

    /// <summary>
    /// After an event-triggered rescan, start a bounded decaying retry series when
    /// any active QueryDisplayConfig display is still missing from the discovered
    /// list (typically DDC/CI capabilities were not yet available). No-ops when
    /// every active display is already resolved. The series is capped at
    /// <see cref="MonitorRecoveryScheduler.MaxRetryBudget"/> (10 seconds) and is
    /// cancelled by a later display event, a manual refresh, or disposal.
    /// </summary>
    private void StartRecoveryIfNeeded()
    {
        IReadOnlyList<string> unresolved;
        try
        {
            unresolved = _monitorManager.GetUnresolvedActiveDisplayIds();
        }
        catch (Exception ex)
        {
            Logger.LogError($"[MainViewModel] Failed to evaluate unresolved displays: {ex.Message}");
            return;
        }

        if (unresolved.Count == 0)
        {
            Logger.LogInfo("[MainViewModel] Event-triggered rescan resolved all active displays");
            return;
        }

        Logger.LogInfo(
            $"[MainViewModel] Event-triggered rescan left {unresolved.Count} active display(s) unresolved; starting recovery retries (budget {MonitorRecoveryScheduler.MaxRetryBudget.TotalSeconds}s): {string.Join(", ", unresolved)}");
        _ = _recoveryScheduler.Start();
    }

    private async Task<bool> AttemptMonitorRecoveryAsync(int attempt, CancellationToken cancellationToken)
    {
        Logger.LogInfo($"[MainViewModel] Recovery rediscovery attempt {attempt}");

        var settings = _settingsUtils.GetSettingsOrDefault<PowerDisplaySettings>(PowerDisplaySettings.ModuleName);
        _monitorManager.SetMaxCompatibilityMode(settings.Properties.MaxCompatibilityMode);

        var monitors = await _monitorManager.DiscoverMonitorsAsync(cancellationToken).ConfigureAwait(false);
        var unresolved = _monitorManager.GetUnresolvedActiveDisplayIds();

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_dispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    UpdateMonitorList(monitors);
                    tcs.TrySetResult();
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            }))
        {
            tcs.TrySetResult();
        }

        await tcs.Task.ConfigureAwait(false);

        if (unresolved.Count == 0)
        {
            Logger.LogInfo($"[MainViewModel] Recovery attempt {attempt} resolved all active displays");
            return true;
        }

        Logger.LogInfo($"[MainViewModel] Recovery attempt {attempt} still has {unresolved.Count} unresolved display(s): {string.Join(", ", unresolved)}");
        return false;
    }

    private void UpdateMonitorList(IReadOnlyList<Monitor> monitors)
    {
        CancelPendingLinkedBrightnessCommit();

        var settings = _settingsUtils.GetSettingsOrDefault<PowerDisplaySettings>(PowerDisplaySettings.ModuleName);
        var hiddenMonitorIds = GetHiddenMonitorIds(settings);

        var discoveredVisible = monitors
            .Where(monitor => !hiddenMonitorIds.Contains(monitor.Id))
            .ToList();

        // Keep cards for monitors that are still in the active topology but were not
        // materialized this pass (typically DDC/CI unreadiness). They stay on screen
        // until a later retry resolves them or they leave the inventory entirely.
        IReadOnlyList<string> unresolved;
        try
        {
            unresolved = _monitorManager.GetUnresolvedActiveDisplayIds();
        }
        catch (Exception ex)
        {
            Logger.LogWarning($"[UpdateMonitorList] Could not evaluate unresolved displays: {ex.Message}");
            unresolved = Array.Empty<string>();
        }

        var unresolvedSet = new HashSet<string>(unresolved, MonitorIdComparer.Instance);
        var discoveredIds = new HashSet<string>(
            discoveredVisible.Select(monitor => monitor.Id),
            MonitorIdComparer.Instance);

        var incoming = discoveredVisible
            .Select(monitor => new MonitorListEntry(monitor.Id, monitor, monitor.MonitorNumber))
            .Concat(Monitors
                .Where(vm => unresolvedSet.Contains(vm.Id)
                    && !discoveredIds.Contains(vm.Id)
                    && !hiddenMonitorIds.Contains(vm.Id))
                .Select(vm => new MonitorListEntry(vm.Id, Model: null, vm.MonitorNumber)))
            .OrderBy(entry => entry.MonitorNumber)
            .ToList();

        MonitorListReconciler.Reconcile(
            Monitors,
            incoming,
            vm => vm.Id,
            entry => entry.Id,
            entry => CreateMonitorViewModel(entry.Model!, settings),
            (vm, entry) =>
            {
                if (entry.Model is not null)
                {
                    vm.UpdateFromDiscovered(entry.Model);
                    ApplyFeatureVisibility(vm, settings);
                }
            },
            vm => vm.Dispose());

        OnPropertyChanged(nameof(HasMonitors));
        OnPropertyChanged(nameof(ShowNoMonitorsMessage));
        OnPropertyChanged(nameof(ShowScanningPlaceholder));
        OnPropertyChanged(nameof(ShowBackgroundScanningIndicator));
        OnPropertyChanged(nameof(IsInteractionEnabled));
        OnPropertyChanged(nameof(ShowLinkLevelsToggle));
        RecomputeLinkedBrightnessAvailability();

        // Save monitor information to settings
        SaveMonitorsToSettings();

        // Note: RestoreMonitorSettingsAsync is now called from InitializeAsync/CompleteInitializationAsync
        // to ensure scanning state is maintained until restore completes
    }

    private MonitorViewModel CreateMonitorViewModel(Monitor monitor, PowerDisplaySettings settings)
    {
        var vm = new MonitorViewModel(monitor, _monitorManager, this);
        ApplyFeatureVisibility(vm, settings);
        return vm;
    }

    private readonly record struct MonitorListEntry(string Id, Monitor? Model, int MonitorNumber);

    /// <summary>
    /// Re-read display modes after a resolution, refresh-rate, or Extend/Duplicate change made
    /// outside PowerDisplay. Lightweight: no DDC/CI rescan. The refresh-rate rows update
    /// themselves from the monitor models.
    /// </summary>
    public void RefreshDisplayModes()
    {
        if (IsScanning || Monitors.Count == 0)
        {
            return;
        }

        var supportedBefore = Monitors.Select(vm => vm.SupportsRefreshRate).ToList();

        _monitorManager.RefreshDisplayModes();

        // A resolution change can add or remove refresh-rate options. Publish the new
        // capability so Settings enables or disables the checkbox; user flags are preserved.
        if (!Monitors.Select(vm => vm.SupportsRefreshRate).SequenceEqual(supportedBefore))
        {
            SaveMonitorsToSettings();
        }

        UIRefreshRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Get set of hidden monitor IDs from settings
    /// </summary>
    private HashSet<string> GetHiddenMonitorIds(PowerDisplaySettings settings)
        => new HashSet<string>(
            settings.Properties.Monitors
                .Where(m => m.IsHidden)
                .Select(m => m.Id),
            MonitorIdComparer.Instance);

    /// <summary>
    /// Returns the set of monitor IDs that are currently hidden in persisted settings.
    /// Uses a case-insensitive comparer consistent with the rest of the settings layer.
    /// Intended for IPC reads; does NOT trigger monitor hardware discovery.
    /// </summary>
    public IReadOnlySet<string> GetHiddenMonitorIds()
    {
        var settings = _settingsUtils.GetSettingsOrDefault<PowerDisplaySettings>(PowerDisplaySettings.ModuleName);
        return GetHiddenMonitorIds(settings);
    }

    /// <summary>
    /// Returns a point-in-time copy of the app's already-discovered monitor list for IPC reads.
    /// Does NOT trigger hardware discovery. Hidden-monitor filtering is applied by the caller.
    /// A materialized copy (rather than the live <c>_monitorManager.Monitors</c> view) is returned so
    /// callers can iterate it safely even if a concurrent discovery rebuilds the underlying list.
    /// </summary>
    public IReadOnlyList<Monitor> SnapshotMonitors()
        => _monitorManager.Monitors.ToList();

    /// <summary>
    /// The app's live monitor manager exposed through the <see cref="IMonitorManager"/> hardware-write
    /// abstraction — used by the IPC set/apply-profile executors to perform hardware writes
    /// (SetBrightnessAsync, SetContrastAsync, etc.) on the single hardware-owning instance. Returning
    /// the interface (not the concrete <c>MonitorManager</c>) keeps the IPC path decoupled and fakeable,
    /// which is the reason the interface exists.
    /// </summary>
    public IMonitorManager MonitorManager => _monitorManager;
}
