// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ManagedCommon;
using PowerDisplay.Common.Drivers;
using PowerDisplay.Common.Drivers.DDC;
using PowerDisplay.Common.Drivers.WMI;
using PowerDisplay.Common.Interfaces;
using PowerDisplay.Common.Models;
using PowerDisplay.Common.Utils;
using PowerDisplay.Models;
using Monitor = PowerDisplay.Common.Models.Monitor;

namespace PowerDisplay.Common.Services
{
    /// <summary>
    /// Monitor manager for unified control of all monitors. Implements <see cref="IMonitorManager"/>
    /// so consumers (e.g. the headless CLI) can depend on the abstraction and be unit-tested against a fake.
    /// </summary>
    // 'partial' is required by the CsWinRT source generator (CsWinRT1028) for AOT/trimming
    // compatibility because the type crosses the WinRT ABI; do not remove it.
    public partial class MonitorManager : IDisposable, IMonitorManager
    {
        private readonly List<Monitor> _monitors = new();
        private readonly Dictionary<string, Monitor> _monitorLookup = new(MonitorIdComparer.Instance);
        private readonly SemaphoreSlim _discoveryLock = new(1, 1);
        private readonly DisplayRotationService _rotationService = new();
        private readonly DisplayRefreshRateService _refreshRateService = new();

        // Built-in entries are loaded automatically by the service constructor.
        private readonly MonitorBlacklistService _blacklistService = new();

        // Controllers stored by type for O(1) lookup based on CommunicationMethod
        private DdcCiController? _ddcController;
        private WmiController? _wmiController;

        // Active display IDs that discovery actually probed and that have remained active since.
        // Lightweight refreshes only shrink this set (via intersection) when displays drop out;
        // newly reactivated IDs are never marked probed until discovery has actually run on them.
        private HashSet<string>? _probedInventoryIds;
        private List<(string Id, int MonitorNumber)> _discoveryMigrationCandidates = new();
        private bool _disposed;

        public IReadOnlyList<Monitor> Monitors => _monitors.AsReadOnly();

        /// <summary>
        /// Gets the (Id, MonitorNumber) pairs captured by the most recent discovery pass before any
        /// topology refresh reorders or removes live monitors. Kept separate from <see cref="Monitors"/>
        /// so one-shot legacy ID migration never swaps or deletes entries for monitors that reordered
        /// or dropped out during startup.
        /// </summary>
        public IReadOnlyList<(string Id, int MonitorNumber)> DiscoveryMigrationCandidates =>
            _discoveryMigrationCandidates.AsReadOnly();

        public MonitorManager(IKnownGoodVcpStore knownGoodStore)
        {
            ArgumentNullException.ThrowIfNull(knownGoodStore);

            // Initialize controllers
            InitializeControllers(knownGoodStore);
        }

        /// <summary>
        /// Initialize controllers
        /// </summary>
        private void InitializeControllers(IKnownGoodVcpStore knownGoodStore)
        {
            try
            {
                // DDC/CI controller (external monitors)
                _ddcController = new DdcCiController(knownGoodStore);
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Failed to initialize DDC/CI controller: {ex.Message}");
            }

            try
            {
                // WMI controller (internal monitors)
                // Always create - DiscoverMonitorsAsync returns empty list if WMI is unavailable
                _wmiController = new WmiController();
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Failed to initialize WMI controller: {ex.Message}");
            }
        }

        /// <summary>
        /// Pushes the max-compatibility-mode flag onto the DDC/CI controller. Callers (the GUI's
        /// MainViewModel and the headless CLI) invoke this before discovery so the value is current.
        /// No-op if the DDC controller failed to initialize.
        /// </summary>
        public void SetMaxCompatibilityMode(bool enabled)
        {
            if (_ddcController != null)
            {
                _ddcController.MaxCompatibilityMode = enabled;
            }
        }

        /// <summary>
        /// Discover all monitors from all controllers.
        /// Each controller is responsible for fully initializing its monitors
        /// (including brightness, capabilities, input source, color temperature, etc.)
        /// </summary>
        public async Task<IReadOnlyList<Monitor>> DiscoverMonitorsAsync(CancellationToken cancellationToken = default)
        {
            await _discoveryLock.WaitAsync(cancellationToken);

            try
            {
                var (discoveredMonitors, discoveredActiveIds) = await DiscoverFromAllControllersAsync(cancellationToken);

                // Update collections
                _monitors.Clear();
                _monitorLookup.Clear();

                var sortedMonitors = discoveredMonitors
                    .OrderBy(m => m.MonitorNumber)
                    .ToList();

                _monitors.AddRange(sortedMonitors);
                foreach (var monitor in sortedMonitors)
                {
                    if (monitor.DiscoveryMonitorNumber <= 0 && monitor.MonitorNumber > 0)
                    {
                        monitor.DiscoveryMonitorNumber = monitor.MonitorNumber;
                    }

                    _monitorLookup[monitor.Id] = monitor;
                }

                // Capture original discovery candidates before the startup refresh can reorder
                // numbers or remove a monitor that temporarily dropped out.
                _discoveryMigrationCandidates = CaptureMigrationCandidates(sortedMonitors);
                _probedInventoryIds = discoveredActiveIds;

                // Controllers leave Orientation at its default (0) during discovery; query the
                // live rotation here so the very first read reflects the panel's real orientation
                // (the CLI relies on this for `get`/`set --orientation` round-tripping, and the GUI
                // shows the correct value on initial load).
                RefreshAllOrientations();
                RefreshDisplayModes();

                return _monitors.AsReadOnly();
            }
            finally
            {
                _discoveryLock.Release();
            }
        }

        /// <summary>
        /// Discover monitors by capability, not by nominal output technology. WMI runs first
        /// over the full QueryDisplayConfig inventory; every display it claims is a
        /// WMI-controllable internal panel. Whatever WMI does not claim is then sent to DDC/CI.
        /// This avoids incorrectly routing a built-in panel that the active (discrete) GPU reports as
        /// DisplayPort-External — the root cause of issue #48587.
        /// </summary>
        private async Task<(List<Monitor> Monitors, HashSet<string>? ActiveDisplayIds)> DiscoverFromAllControllersAsync(CancellationToken cancellationToken)
        {
            var complete = DisplayConfigInventory.TryGetAllMonitorDisplayInfo(out var inventory);
            var activeDisplayIds = complete ? ExtractActiveDisplayIds(inventory.Values) : null;

            // Filter blacklisted monitors before any controller runs, so blocked displays are
            // never opened, probed, or queried (unlike the per-monitor IsHidden flag). Matching
            // is by MonitorIdentity.EdidIdFromMonitorId on each entry's DevicePath.
            var beforeCount = inventory.Count;
            var filteredInventory = new Dictionary<string, MonitorDisplayInfo>(
                inventory.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in inventory)
            {
                if (_blacklistService.IsBlocked(kvp.Value.DevicePath))
                {
                    var edidId = MonitorIdentity.EdidIdFromMonitorId(kvp.Value.DevicePath);
                    Logger.LogInfo(
                        $"[MonitorBlacklist] Skipping '{kvp.Value.FriendlyName}' (EdidId '{edidId}', path '{kvp.Value.DevicePath}') — EdidId is on the blacklist");
                    continue;
                }

                filteredInventory.Add(kvp.Key, kvp.Value);
            }

            if (filteredInventory.Count < beforeCount)
            {
                Logger.LogInfo(
                    $"[MonitorBlacklist] Filtered out {beforeCount - filteredInventory.Count} monitor(s); {filteredInventory.Count} remain");
            }

            inventory = filteredInventory;

            if (inventory.Count == 0)
            {
                Logger.LogWarning("[MonitorManager] QueryDisplayConfig returned no displays — discovery aborted");
                return (new List<Monitor>(), activeDisplayIds);
            }

            var allDisplays = inventory.Values.ToList();

            // Phase 1: WMI over the full inventory — whatever it claims is an internal panel.
            var wmiMonitors = _wmiController != null
                ? (await SafeDiscoverAsync(_wmiController, allDisplays, cancellationToken)).ToList()
                : new List<Monitor>();

            var wmiClaimedIds = new HashSet<string>(
                wmiMonitors.Select(m => m.Id), MonitorIdComparer.Instance);

            // Phase 2: everything WMI did not claim goes to DDC/CI. Accepted trade-off — a
            // monitor exposing both is controlled via WMI only and won't get DDC-only features
            // (contrast/volume/input). Partition once so FromDevicePath runs a single time each.
            var byRoute = allDisplays.ToLookup(
                d => wmiClaimedIds.Contains(MonitorIdentity.FromDevicePath(d.DevicePath)));
            IReadOnlyList<MonitorDisplayInfo> wmiTargets = byRoute[true].ToList();
            IReadOnlyList<MonitorDisplayInfo> ddcTargets = byRoute[false].ToList();

            LogClassificationSummary(wmiTargets, ddcTargets);

            var ddcMonitors = _ddcController != null
                ? (await SafeDiscoverAsync(_ddcController, ddcTargets, cancellationToken)).ToList()
                : new List<Monitor>();

            return (wmiMonitors.Concat(ddcMonitors).ToList(), activeDisplayIds);
        }

        /// <summary>
        /// Logs how each display was routed (WMI vs DDC/CI) at Info level, one line per
        /// display plus a summary. Runs after WMI discovery but before the crash-prone DDC/CI
        /// capability fetch, so every attached model's EdidId is on disk for crash correlation.
        /// </summary>
        private static void LogClassificationSummary(
            IReadOnlyList<MonitorDisplayInfo> wmiTargets,
            IReadOnlyList<MonitorDisplayInfo> ddcTargets)
        {
            Logger.LogInfo($"[DisplayClassification] Found {wmiTargets.Count + ddcTargets.Count} displays:");

            var wmiPaths = new HashSet<string>(wmiTargets.Select(t => t.DevicePath), StringComparer.OrdinalIgnoreCase);

            foreach (var info in wmiTargets.Concat(ddcTargets).OrderBy(i => i.MonitorNumber))
            {
                var route = wmiPaths.Contains(info.DevicePath) ? "WMI (internal)" : "DDC/CI (external)";

                // EdidId (manufacturer+product code) is logged here, before the BSOD-prone DDC
                // capability fetch, so recovered logs identify every attached model (and
                // same-model duplicates) for crash correlation.
                var edidId = MonitorIdentity.EdidIdFromMonitorId(info.DevicePath);
                var edidIdField = string.IsNullOrEmpty(edidId) ? "?" : edidId;

                Logger.LogInfo(
                    $"  [Path {info.MonitorNumber}] EdidId={edidIdField} {info.GdiDeviceName} / \"{info.FriendlyName}\" → {route}");
            }

            Logger.LogInfo($"[DisplayClassification] Summary: {wmiTargets.Count} WMI, {ddcTargets.Count} DDC/CI");
        }

        /// <summary>
        /// Safely discover monitors from a controller, returning empty list on failure.
        /// </summary>
        private static async Task<IEnumerable<Monitor>> SafeDiscoverAsync(
            IMonitorController controller,
            IReadOnlyList<MonitorDisplayInfo> targets,
            CancellationToken cancellationToken)
        {
            try
            {
                return await controller.DiscoverMonitorsAsync(targets, cancellationToken);
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"Controller {controller.Name} discovery failed: {ex.Message}");
                return Enumerable.Empty<Monitor>();
            }
        }

        /// <summary>
        /// Set brightness of the specified monitor
        /// </summary>
        public Task<MonitorOperationResult> SetBrightnessAsync(string monitorId, int brightness, CancellationToken cancellationToken = default)
            => ExecuteMonitorOperationAsync(
                monitorId,
                brightness,
                (ctrl, mon, val, ct) => ctrl.SetBrightnessAsync(mon, val, ct),
                (mon, val) =>
                {
                    // A successful write makes the value authoritatively known: set the read flag so
                    // consumers (e.g. the CLI before/after display, relative up/down) can tell a real
                    // value apart from the never-read default even if discovery's read had failed.
                    mon.CurrentBrightness = val;
                    mon.ReadValues |= MonitorReadFlags.Brightness;
                },
                cancellationToken);

        /// <summary>
        /// Set contrast of the specified monitor (DDC/CI controllers only; returns Failure on others).
        /// </summary>
        public Task<MonitorOperationResult> SetContrastAsync(string monitorId, int contrast, CancellationToken cancellationToken = default)
            => ExecuteMonitorOperationAsync(
                monitorId,
                contrast,
                (ctrl, mon, val, ct) => ctrl.SetContrastAsync(mon, val, ct),
                (mon, val) =>
                {
                    mon.CurrentContrast = val;
                    mon.ReadValues |= MonitorReadFlags.Contrast;
                },
                cancellationToken);

        /// <summary>
        /// Set volume of the specified monitor (DDC/CI controllers only; returns Failure on others).
        /// </summary>
        public Task<MonitorOperationResult> SetVolumeAsync(string monitorId, int volume, CancellationToken cancellationToken = default)
            => ExecuteMonitorOperationAsync(
                monitorId,
                volume,
                (ctrl, mon, val, ct) => ctrl.SetVolumeAsync(mon, val, ct),
                (mon, val) =>
                {
                    mon.CurrentVolume = val;
                    mon.ReadValues |= MonitorReadFlags.Volume;
                },
                cancellationToken);

        /// <summary>
        /// Set monitor color temperature (DDC/CI controllers only; returns Failure on others).
        /// </summary>
        public Task<MonitorOperationResult> SetColorTemperatureAsync(string monitorId, int colorTemperature, CancellationToken cancellationToken = default)
            => ExecuteMonitorOperationAsync(
                monitorId,
                colorTemperature,
                (ctrl, mon, val, ct) => ctrl.SetColorTemperatureAsync(mon, val, ct),
                (mon, val) =>
                {
                    mon.CurrentColorTemperature = val;
                    mon.ReadValues |= MonitorReadFlags.ColorTemperature;
                },
                cancellationToken);

        /// <summary>
        /// Set input source for a monitor (DDC/CI controllers only; returns Failure on others).
        /// </summary>
        public Task<MonitorOperationResult> SetInputSourceAsync(string monitorId, int inputSource, CancellationToken cancellationToken = default)
            => ExecuteMonitorOperationAsync(
                monitorId,
                inputSource,
                (ctrl, mon, val, ct) => ctrl.SetInputSourceAsync(mon, val, ct),
                (mon, val) =>
                {
                    mon.CurrentInputSource = val;
                    mon.ReadValues |= MonitorReadFlags.InputSource;
                },
                cancellationToken);

        /// <summary>
        /// Set power state for a monitor using VCP 0xD6 (DDC/CI controllers only; returns Failure on others).
        /// Note: Setting any state other than On (0x01) will turn off the display.
        /// </summary>
        public Task<MonitorOperationResult> SetPowerStateAsync(string monitorId, int powerState, CancellationToken cancellationToken = default)
            => ExecuteMonitorOperationAsync(
                monitorId,
                powerState,
                (ctrl, mon, val, ct) => ctrl.SetPowerStateAsync(mon, val, ct),
                (mon, val) =>
                {
                    mon.CurrentPowerState = val;
                    mon.ReadValues |= MonitorReadFlags.PowerState;
                },
                cancellationToken);

        /// <summary>
        /// Set rotation/orientation for a monitor.
        /// Uses Windows ChangeDisplaySettingsEx API (not DDC/CI).
        /// After successful rotation, refreshes orientation for all monitors sharing the same GdiDeviceName
        /// (important for mirror/clone mode where multiple monitors share one display source).
        /// </summary>
        /// <param name="monitorId">Monitor ID</param>
        /// <param name="orientation">Orientation: 0=normal, 1=90°, 2=180°, 3=270°</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>Operation result</returns>
        public Task<MonitorOperationResult> SetRotationAsync(string monitorId, int orientation, CancellationToken cancellationToken = default)
        {
            var monitor = GetMonitor(monitorId);
            if (monitor == null)
            {
                Logger.LogError($"[MonitorManager] SetRotation: Monitor not found: {monitorId}");
                return Task.FromResult(MonitorOperationResult.Failure("Monitor not found"));
            }

            // Rotation uses Windows display settings API, not DDC/CI controller
            // Prefer using Monitor object which contains GdiDeviceName for accurate adapter targeting
            var result = _rotationService.SetRotation(monitor, orientation);

            if (result.IsSuccess)
            {
                // Refresh orientation for all monitors - rotation affects the GdiDeviceName (display source),
                // and in mirror mode multiple monitors may share the same GdiDeviceName
                RefreshAllOrientations();
            }
            else
            {
                Logger.LogError($"[MonitorManager] SetRotation: Failed for {monitorId}: {result.ErrorMessage}");
            }

            return Task.FromResult(result);
        }

        public Task<MonitorOperationResult> SetRefreshRateAsync(string monitorId, int refreshRate, CancellationToken cancellationToken = default)
        {
            var monitor = GetMonitor(monitorId);
            if (monitor == null)
            {
                return Task.FromResult(MonitorOperationResult.Failure("Monitor not found"));
            }

            // In Duplicate mode each display keeps its own refresh rate, but the source-level API
            // lists the union of their modes and clamps a change per display, which can leave the
            // duplicated displays running at different rates. Refuse instead.
            if (monitor.SharesDisplaySource)
            {
                return Task.FromResult(MonitorOperationResult.Failure("Refresh rate can't be changed while displays are duplicated"));
            }

            // Not sharing is only known after a complete topology read; refuse until then.
            if (!monitor.IsDisplaySourceVerified)
            {
                return Task.FromResult(MonitorOperationResult.Failure("Refresh rate can't be changed until the display topology has been read"));
            }

            var result = _refreshRateService.SetRefreshRate(monitor, refreshRate);
            if (result.IsSuccess)
            {
                // The available-rate list was already validated by the service. Update the
                // current value directly instead of re-enumerating modes while the WinUI
                // ComboBox is processing its selection change. Re-enumeration can temporarily
                // produce an empty list and clear the bound selection.
                monitor.CurrentRefreshRate = refreshRate;
                monitor.ReadValues |= MonitorReadFlags.RefreshRate;
            }
            else
            {
                Logger.LogWarning($"[MonitorManager] SetRefreshRate {refreshRate} Hz for {monitorId} failed: {result.ErrorMessage}");
            }

            return Task.FromResult(result);
        }

        /// <summary>
        /// Lightweight refresh after a display mode or topology change: re-map each monitor to
        /// its current display source, reconcile missing targets on complete topology reads, and
        /// re-read refresh rates. No DDC/CI rescan.
        /// </summary>
        public void RefreshDisplayModes()
        {
            var complete = DisplayConfigInventory.TryGetAllMonitorDisplayInfo(out var inventory);
            RefreshDisplayModes(complete, inventory);
        }

        /// <summary>
        /// Lightweight refresh using a caller-supplied <c>QueryDisplayConfig</c> snapshot so
        /// callers such as Identify can refresh live monitor cards and build overlays from the
        /// exact same numbering snapshot.
        /// </summary>
        public DisplayModeRefreshResult RefreshDisplayModes(
            bool complete,
            IReadOnlyDictionary<string, MonitorDisplayInfo> inventory)
        {
            ArgumentNullException.ThrowIfNull(inventory);

            if (!complete)
            {
                Logger.LogWarning("[MonitorManager] Display topology read failed or was incomplete; refresh-rate changes are blocked until it succeeds");
            }

            var hasNewActiveDisplays = false;
            if (complete)
            {
                var activeIds = ExtractActiveDisplayIds(inventory.Values);
                hasNewActiveDisplays = ReconcileProbedDisplayIds(_probedInventoryIds, activeIds);
            }

            var result = ReconcileDisplaySources(
                _monitors,
                _monitorLookup,
                complete ? inventory.Values : null) with
            {
                HasNewActiveDisplays = hasNewActiveDisplays,
            };

            if (result.DisplaySourcesChanged)
            {
                // Orientation is also read per display source.
                RefreshAllOrientations();
            }

            // Target rates resolve hardware-default (0/1) readings from EnumDisplaySettings.
            var targetRates = new Dictionary<string, double>(MonitorIdComparer.Instance);
            foreach (var display in inventory.Values)
            {
                var id = MonitorIdentity.FromDevicePath(display.DevicePath);
                if (!string.IsNullOrEmpty(id))
                {
                    targetRates[id] = display.RefreshRate;
                }
            }

            RefreshAllRefreshRates(targetRates);

            return result;
        }

        /// <summary>
        /// Reconciles the discovered monitor list against a complete topology snapshot before
        /// publishing refreshed display sources and live <see cref="Monitor.MonitorNumber"/> values.
        /// Monitors absent from a complete snapshot are removed from <paramref name="monitors"/>
        /// and <paramref name="monitorLookup"/> first so a dropped display cannot keep claiming
        /// a number reassigned to another display.
        /// </summary>
        internal static DisplayModeRefreshResult ReconcileDisplaySources(
            List<Monitor> monitors,
            Dictionary<string, Monitor>? monitorLookup,
            IEnumerable<MonitorDisplayInfo>? displays)
        {
            ArgumentNullException.ThrowIfNull(monitors);

            if (displays == null)
            {
                ApplyDisplaySources(monitors, null);
                return default;
            }

            var (displayById, targetsPerSource) = BuildDisplayLookup(displays);
            var numbersBefore = new Dictionary<string, int>(monitors.Count, MonitorIdComparer.Instance);
            foreach (var monitor in monitors)
            {
                if (!string.IsNullOrEmpty(monitor.Id))
                {
                    numbersBefore[monitor.Id] = monitor.MonitorNumber;
                }
            }

            var removedAny = false;
            for (int i = monitors.Count - 1; i >= 0; i--)
            {
                var monitor = monitors[i];
                if (string.IsNullOrEmpty(monitor.Id) || !displayById.ContainsKey(monitor.Id))
                {
                    Logger.LogInfo(
                        $"[MonitorManager] Removing monitor {monitor.Id} (was #{monitor.MonitorNumber}) — no longer present in active display topology");
                    monitor.IsDisplaySourceVerified = false;
                    monitor.MonitorNumber = 0;
                    monitors.RemoveAt(i);
                    if (!string.IsNullOrEmpty(monitor.Id))
                    {
                        monitorLookup?.Remove(monitor.Id);
                    }

                    removedAny = true;
                }
            }

            var sourcesChanged = ApplyDisplaySources(monitors, displayById, targetsPerSource);

            if (monitors.Count > 1)
            {
                monitors.Sort((a, b) => a.MonitorNumber.CompareTo(b.MonitorNumber));
            }

            var numbersChanged = removedAny || monitors.Any(m =>
                !numbersBefore.TryGetValue(m.Id, out var previousNumber) || previousNumber != m.MonitorNumber);

            return new DisplayModeRefreshResult
            {
                DisplaySourcesChanged = sourcesChanged,
                RemovedAnyMonitors = removedAny,
                MonitorNumbersChanged = numbersChanged,
            };
        }

        /// <summary>
        /// Switching between Extend and Duplicate does not add or remove devices, so discovery
        /// does not rerun, but each target's source (GdiDeviceName) can change — in Duplicate
        /// mode several targets share one source. Re-map by monitor Id so display-settings calls
        /// go to the source that is actually active, and flag monitors whose source is shared.
        /// Every active display counts toward sharing, including ones PowerDisplay doesn't
        /// control. Monitors missing from <paramref name="displays"/> keep their current source
        /// and sharing flag, become unverified, and have their stale live <see cref="Monitor.MonitorNumber"/>
        /// cleared to 0 so they cannot collide with renumbered displays; a null <paramref name="displays"/>
        /// (the topology could not be read completely) marks every monitor unverified without changing
        /// its cached values.
        /// </summary>
        /// <returns>True if any monitor's display source changed.</returns>
        internal static bool ApplyDisplaySources(IEnumerable<Monitor> monitors, IEnumerable<MonitorDisplayInfo>? displays)
        {
            if (displays == null)
            {
                foreach (var monitor in monitors)
                {
                    monitor.IsDisplaySourceVerified = false;
                }

                return false;
            }

            var (displayById, targetsPerSource) = BuildDisplayLookup(displays);
            return ApplyDisplaySources(monitors, displayById, targetsPerSource);
        }

        internal static HashSet<string> ExtractActiveDisplayIds(IEnumerable<MonitorDisplayInfo> displays)
        {
            var activeIds = new HashSet<string>(MonitorIdComparer.Instance);
            foreach (var display in displays)
            {
                if (string.IsNullOrEmpty(display.GdiDeviceName))
                {
                    continue;
                }

                var id = MonitorIdentity.FromDevicePath(display.DevicePath);
                if (!string.IsNullOrEmpty(id))
                {
                    activeIds.Add(id);
                }
            }

            return activeIds;
        }

        internal static List<(string Id, int MonitorNumber)> CaptureMigrationCandidates(IEnumerable<Monitor> monitors)
        {
            ArgumentNullException.ThrowIfNull(monitors);

            return monitors
                .Where(m => !string.IsNullOrEmpty(m.Id) && m.GetMigrationMonitorNumber() > 0)
                .Select(m => (m.Id, m.GetMigrationMonitorNumber()))
                .ToList();
        }

        internal static bool HasUnseenDisplayIds(
            IReadOnlyCollection<string> currentActiveIds,
            IReadOnlySet<string>? previousCompleteIds)
        {
            if (previousCompleteIds == null)
            {
                return false;
            }

            foreach (var id in currentActiveIds)
            {
                if (!previousCompleteIds.Contains(id))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Checks whether <paramref name="currentActiveIds"/> contains any display target not yet
        /// probed by discovery, and shrinks <paramref name="probedIds"/> to the subset still active
        /// so dropped targets trigger a rescan if they later reactivate. Unprobed targets are
        /// intentionally kept out of <paramref name="probedIds"/> until discovery probes them.
        /// </summary>
        internal static bool ReconcileProbedDisplayIds(
            HashSet<string>? probedIds,
            IReadOnlyCollection<string> currentActiveIds)
        {
            if (probedIds == null)
            {
                return false;
            }

            var hasUnseen = HasUnseenDisplayIds(currentActiveIds, probedIds);
            probedIds.IntersectWith(currentActiveIds);
            return hasUnseen;
        }

        private static (Dictionary<string, MonitorDisplayInfo> DisplayById, Dictionary<string, int> TargetsPerSource) BuildDisplayLookup(
            IEnumerable<MonitorDisplayInfo> displays)
        {
            var displayById = new Dictionary<string, MonitorDisplayInfo>(MonitorIdComparer.Instance);
            var targetsPerSource = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var display in displays)
            {
                if (string.IsNullOrEmpty(display.GdiDeviceName))
                {
                    continue;
                }

                targetsPerSource.TryGetValue(display.GdiDeviceName, out var count);
                targetsPerSource[display.GdiDeviceName] = count + 1;

                var id = MonitorIdentity.FromDevicePath(display.DevicePath);
                if (!string.IsNullOrEmpty(id))
                {
                    displayById[id] = display;
                }
            }

            return (displayById, targetsPerSource);
        }

        private static bool ApplyDisplaySources(
            IEnumerable<Monitor> monitors,
            Dictionary<string, MonitorDisplayInfo> displayById,
            Dictionary<string, int> targetsPerSource)
        {
            var changed = false;
            foreach (var monitor in monitors)
            {
                if (string.IsNullOrEmpty(monitor.Id) || !displayById.TryGetValue(monitor.Id, out var displayInfo))
                {
                    monitor.IsDisplaySourceVerified = false;
                    if (monitor.MonitorNumber != 0)
                    {
                        Logger.LogInfo($"[MonitorManager] Clearing monitor number for missing target {monitor.Id} (was #{monitor.MonitorNumber})");
                        monitor.MonitorNumber = 0;
                    }

                    continue;
                }

                var gdiDeviceName = displayInfo.GdiDeviceName;
                if (!string.Equals(monitor.GdiDeviceName, gdiDeviceName, StringComparison.OrdinalIgnoreCase))
                {
                    Logger.LogInfo($"[MonitorManager] Display source for {monitor.Id} changed: {monitor.GdiDeviceName} -> {gdiDeviceName}");
                    monitor.GdiDeviceName = gdiDeviceName;
                    changed = true;
                }

                // Keep live MonitorNumber aligned with the latest QueryDisplayConfig snapshot
                // without modifying DiscoveryMonitorNumber (reserved for legacy ID migration).
                if (displayInfo.MonitorNumber > 0 && monitor.MonitorNumber != displayInfo.MonitorNumber)
                {
                    Logger.LogInfo($"[MonitorManager] Monitor number for {monitor.Id} changed: {monitor.MonitorNumber} -> {displayInfo.MonitorNumber}");
                    monitor.MonitorNumber = displayInfo.MonitorNumber;
                }

                monitor.SharesDisplaySource = targetsPerSource[gdiDeviceName] > 1;
                monitor.IsDisplaySourceVerified = true;
            }

            return changed;
        }

        /// <summary>
        /// Re-read the current refresh rate and supported rates for every display source.
        /// Uses EnumDisplaySettings only (no DDC/CI), so it is cheap enough to call on
        /// WM_DISPLAYCHANGE or before the flyout is shown.
        /// </summary>
        public void RefreshAllRefreshRates(IReadOnlyDictionary<string, double> targetRates)
        {
            foreach (var monitor in _monitors)
            {
                if (string.IsNullOrEmpty(monitor.GdiDeviceName))
                {
                    continue;
                }

                // A failed read (null) can happen mid-transition; keep the last known list then.
                // An empty list is a real result and clears the options. Skip unchanged lists so
                // the bound ComboBox isn't rebuilt needlessly.
                var rates = _refreshRateService.GetAvailableRefreshRates(monitor.GdiDeviceName);
                if (rates != null && !rates.SequenceEqual(monitor.AvailableRefreshRates))
                {
                    monitor.AvailableRefreshRates = rates;
                }

                targetRates.TryGetValue(monitor.Id, out var targetRate);
                var currentRate = ResolveCurrentRefreshRate(
                    _refreshRateService.GetCurrentRefreshRate(monitor.GdiDeviceName),
                    targetRate,
                    monitor.AvailableRefreshRates);
                if (currentRate.HasValue)
                {
                    monitor.CurrentRefreshRate = currentRate.Value;
                    if (currentRate.Value > 0)
                    {
                        monitor.ReadValues |= MonitorReadFlags.RefreshRate;
                    }
                    else
                    {
                        monitor.ReadValues &= ~MonitorReadFlags.RefreshRate;
                    }
                }
            }
        }

        /// <summary>
        /// Turn an EnumDisplaySettings reading into the current rate to show. 0 and 1 mean the
        /// hardware default, so the numeric rate comes from the path's target rate instead,
        /// matched to a listed option within 1 Hz (59.94 Hz may be listed as 59 or 60).
        /// </summary>
        /// <returns>
        /// The rate in Hz; -1 if a default reading can't be resolved, which clears the selection
        /// so any listed rate stays selectable; or null if the read failed and the cached value
        /// should be kept.
        /// </returns>
        internal static int? ResolveCurrentRefreshRate(int enumRate, double targetRate, IReadOnlyList<int> availableRates)
        {
            if (enumRate < 0)
            {
                return null;
            }

            if (DisplayRefreshRateService.IsSelectableRefreshRate(enumRate))
            {
                return enumRate;
            }

            if (targetRate <= 1)
            {
                return -1;
            }

            // EnumDisplaySettings usually truncates (59.94 Hz is listed as 59), so prefer that.
            var truncated = (int)targetRate;
            if (availableRates.Contains(truncated))
            {
                return truncated;
            }

            var nearest = availableRates.OrderBy(rate => Math.Abs(rate - targetRate)).FirstOrDefault();
            return nearest > 0 && Math.Abs(nearest - targetRate) < 1 ? nearest : (int)Math.Round(targetRate);
        }

        /// <summary>
        /// Refresh orientation values for all monitors by querying current display settings.
        /// This ensures all monitors reflect the actual system state, which is important
        /// in mirror mode where multiple monitors share the same GdiDeviceName.
        /// </summary>
        public void RefreshAllOrientations()
        {
            foreach (var monitor in _monitors)
            {
                if (string.IsNullOrEmpty(monitor.GdiDeviceName))
                {
                    continue;
                }

                var currentOrientation = _rotationService.GetCurrentOrientation(monitor.GdiDeviceName);
                if (currentOrientation >= 0)
                {
                    // Assigning an unchanged value is a no-op (the setter guards on equality), but the
                    // read flag must be set whenever the query succeeds so consumers can tell a real
                    // "0°/landscape" reading apart from the never-read default.
                    monitor.Orientation = currentOrientation;
                    monitor.ReadValues |= MonitorReadFlags.Orientation;
                }
            }
        }

        /// <summary>
        /// Get monitor by ID. Uses dictionary lookup for O(1) performance.
        /// </summary>
        public Monitor? GetMonitor(string monitorId)
        {
            return _monitorLookup.TryGetValue(monitorId, out var monitor) ? monitor : null;
        }

        /// <summary>
        /// Get controller for the monitor based on CommunicationMethod.
        /// O(1) lookup - no async validation needed since controller type is determined at discovery.
        /// </summary>
        private IMonitorController? GetControllerForMonitor(Monitor monitor)
        {
            return monitor.CommunicationMethod switch
            {
                "WMI" => _wmiController,
                "DDC/CI" => _ddcController,
                _ => null,
            };
        }

        /// <summary>
        /// Generic helper to execute monitor operations with common error handling.
        /// Feature-level capability handling lives on the controller contract itself —
        /// methods that a controller doesn't implement fall through to the default
        /// "unsupported" body on <see cref="IDdcController"/> and return a Failure result.
        /// </summary>
        private async Task<MonitorOperationResult> ExecuteMonitorOperationAsync<TValue>(
            string monitorId,
            TValue value,
            Func<IMonitorController, Monitor, TValue, CancellationToken, Task<MonitorOperationResult>> operation,
            Action<Monitor, TValue> onSuccess,
            CancellationToken cancellationToken = default)
        {
            var monitor = GetMonitor(monitorId);
            if (monitor == null)
            {
                Logger.LogError($"[MonitorManager] Monitor not found: {monitorId}");
                return MonitorOperationResult.Failure("Monitor not found");
            }

            var controller = GetControllerForMonitor(monitor);
            if (controller == null)
            {
                Logger.LogError($"[MonitorManager] No controller available for monitor {monitorId}");
                return MonitorOperationResult.Failure("No controller available for this monitor");
            }

            try
            {
                var result = await operation(controller, monitor, value, cancellationToken);

                if (result.IsSuccess)
                {
                    onSuccess(monitor, value);
                }

                return result;
            }
            catch (Exception ex)
            {
                Logger.LogError($"[MonitorManager] Operation failed for {monitorId}: {ex.Message}");
                return MonitorOperationResult.Failure($"Exception: {ex.Message}");
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed && disposing)
            {
                _discoveryLock?.Dispose();

                // Release controllers
                _ddcController?.Dispose();
                _wmiController?.Dispose();

                _monitors.Clear();
                _monitorLookup.Clear();
                _discoveryMigrationCandidates.Clear();
                _probedInventoryIds = null;
                _disposed = true;
            }
        }
    }
}
