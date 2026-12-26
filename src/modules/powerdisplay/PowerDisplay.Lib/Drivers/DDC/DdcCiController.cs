// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using ManagedCommon;
using PowerDisplay.Common.Interfaces;
using PowerDisplay.Common.Models;
using PowerDisplay.Common.Services;
using PowerDisplay.Common.Utils;
using PowerDisplay.Models;
using static PowerDisplay.Common.Drivers.NativeConstants;
using static PowerDisplay.Common.Drivers.NativeDelegates;
using static PowerDisplay.Common.Drivers.PInvoke;
using Monitor = PowerDisplay.Common.Models.Monitor;

// Type aliases matching Windows API naming conventions for better readability when working with native structures.
// These uppercase aliases are used consistently throughout this file to match Win32 API documentation.
using MONITORINFOEX = PowerDisplay.Common.Drivers.MonitorInfoEx;
using PHYSICAL_MONITOR = PowerDisplay.Common.Drivers.PhysicalMonitor;

namespace PowerDisplay.Common.Drivers.DDC
{
    /// <summary>
    /// DDC/CI monitor controller for controlling external monitors
    /// </summary>
    public partial class DdcCiController : IMonitorController, IDisposable
    {
        private readonly PhysicalMonitorHandleManager _handleManager = new();
        private readonly MonitorDiscoveryHelper _discoveryHelper;
        private readonly IKnownGoodVcpStore _knownGoodStore;
        private readonly IVcpFeatureReader _vcpReader;
        private readonly VcpFeatureProbeService _probeService;
        private readonly ContinuousVcpInitializer _continuousInitializer;
        private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
        private readonly Func<IntPtr, string?> _capabilitiesReader;
        private readonly Action<IntPtr> _destroyPhysicalMonitor;

        private bool _disposed;

        /// <summary>
        /// Gets or sets a value indicating whether to probe each supported VCP feature directly
        /// when the cap string cannot be obtained or parsed. Set by <see cref="MonitorManager"/>
        /// from the PowerDisplay settings before each discovery pass.
        /// </summary>
        public bool MaxCompatibilityMode { get; set; }

        /// <param name="knownGoodStore">
        /// Persisted store for known-good VCP observations. Required: a controller without one
        /// silently loses the discovery cache that maximum compatibility mode depends on.
        /// </param>
        public DdcCiController(IKnownGoodVcpStore knownGoodStore)
            : this(
                knownGoodStore,
                new NativeVcpFeatureReader())
        {
        }

        /// <param name="knownGoodStore">Persisted store for known-good VCP observations.</param>
        /// <param name="reader">VCP feature reader; the production implementation wraps Dxva2.</param>
        /// <param name="delayAsync">
        /// Pacing delay for the capabilities retry loop and the VCP probe. Injected so tests can
        /// drive the discovery pipeline without waiting out the real inter-transaction intervals.
        /// </param>
        /// <param name="capabilitiesReader">
        /// Raw MCCS capabilities reader; defaults to <see cref="DdcCiNative.TryGetCapabilitiesString"/>.
        /// Injected in tests to simulate duplicated-monitor capabilities responses without I2C calls.
        /// </param>
        /// <param name="destroyPhysicalMonitor">
        /// Handle cleanup callback; defaults to Win32 <c>DestroyPhysicalMonitor</c>.
        /// </param>
        internal DdcCiController(
            IKnownGoodVcpStore knownGoodStore,
            IVcpFeatureReader reader,
            Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
            Func<IntPtr, string?>? capabilitiesReader = null,
            Action<IntPtr>? destroyPhysicalMonitor = null)
        {
            _knownGoodStore = knownGoodStore;
            _vcpReader = reader;
            _delayAsync = delayAsync ?? Task.Delay;
            _capabilitiesReader = capabilitiesReader ?? DdcCiNative.TryGetCapabilitiesString;
            _destroyPhysicalMonitor = destroyPhysicalMonitor ?? (handle => DestroyPhysicalMonitor(handle));
            _probeService = new VcpFeatureProbeService(_vcpReader, _delayAsync);
            _continuousInitializer = new ContinuousVcpInitializer(_vcpReader, _knownGoodStore);
            _discoveryHelper = new MonitorDiscoveryHelper();
        }

        internal static string DeriveMonitorId(MonitorDisplayInfo info) =>
            MonitorIdentity.FromDevicePath(info.DevicePath);

        public string Name => "DDC/CI Monitor Controller";

        /// <inheritdoc />
        public async Task<VcpFeatureValue> GetBrightnessAsync(Monitor monitor, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(monitor);
            return await GetVcpFeatureAsync(monitor, VcpCodeBrightness, cancellationToken);
        }

        /// <inheritdoc />
        public Task<MonitorOperationResult> SetBrightnessAsync(Monitor monitor, int brightness, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(monitor);
            var raw = VcpFeatureValue.FromPercentage(brightness, monitor.BrightnessVcpMax);
            return SetVcpFeatureAsync(monitor, NativeConstants.VcpCodeBrightness, raw, cancellationToken);
        }

        /// <inheritdoc />
        public async Task<VcpFeatureValue> GetContrastAsync(Monitor monitor, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(monitor);
            return await GetVcpFeatureAsync(monitor, VcpCodeContrast, cancellationToken);
        }

        /// <inheritdoc />
        public Task<MonitorOperationResult> SetContrastAsync(Monitor monitor, int contrast, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(monitor);
            var raw = VcpFeatureValue.FromPercentage(contrast, monitor.ContrastVcpMax);
            return SetVcpFeatureAsync(monitor, NativeConstants.VcpCodeContrast, raw, cancellationToken);
        }

        /// <inheritdoc />
        public async Task<VcpFeatureValue> GetVolumeAsync(Monitor monitor, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(monitor);
            return await GetVcpFeatureAsync(monitor, VcpCodeVolume, cancellationToken);
        }

        /// <inheritdoc />
        public Task<MonitorOperationResult> SetVolumeAsync(Monitor monitor, int volume, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(monitor);
            var raw = VcpFeatureValue.FromPercentage(volume, monitor.VolumeVcpMax);
            return SetVcpFeatureAsync(monitor, NativeConstants.VcpCodeVolume, raw, cancellationToken);
        }

        /// <summary>
        /// Get monitor color temperature using VCP code 0x14 (Select Color Preset)
        /// Returns the raw VCP preset value (e.g., 0x05 for 6500K), not Kelvin temperature
        /// </summary>
        public async Task<VcpFeatureValue> GetColorTemperatureAsync(Monitor monitor, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(monitor);
            return await GetVcpFeatureAsync(monitor, VcpCodeSelectColorPreset, cancellationToken);
        }

        /// <summary>
        /// Set monitor color temperature using VCP code 0x14 (Select Color Preset)
        /// </summary>
        public Task<MonitorOperationResult> SetColorTemperatureAsync(Monitor monitor, int colorTemperature, CancellationToken cancellationToken = default)
            => SetVcpFeatureAsync(monitor, VcpCodeSelectColorPreset, colorTemperature, cancellationToken);

        /// <summary>
        /// Get current input source using VCP code 0x60
        /// Returns the raw VCP value (e.g., 0x11 for HDMI-1)
        /// </summary>
        public async Task<VcpFeatureValue> GetInputSourceAsync(Monitor monitor, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(monitor);
            return await GetVcpFeatureAsync(monitor, VcpCodeInputSource, cancellationToken);
        }

        /// <summary>
        /// Set input source using VCP code 0x60
        /// </summary>
        public Task<MonitorOperationResult> SetInputSourceAsync(Monitor monitor, int inputSource, CancellationToken cancellationToken = default)
            => SetVcpFeatureAsync(monitor, VcpCodeInputSource, inputSource, cancellationToken);

        /// <summary>
        /// Set power state using VCP code 0xD6 (Power Mode).
        /// Values: 0x01=On, 0x02=Standby, 0x03=Suspend, 0x04=Off(DPM), 0x05=Off(Hard).
        /// Note: Setting any value other than 0x01 (On) will turn off the display.
        /// </summary>
        public Task<MonitorOperationResult> SetPowerStateAsync(Monitor monitor, int powerState, CancellationToken cancellationToken = default)
            => SetVcpFeatureAsync(monitor, VcpCodePowerMode, powerState, cancellationToken);

        /// <summary>
        /// Get current power state using VCP code 0xD6 (Power Mode).
        /// Returns the raw VCP value (0x01=On, 0x02=Standby, etc.)
        /// </summary>
        public async Task<VcpFeatureValue> GetPowerStateAsync(Monitor monitor, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(monitor);
            return await GetVcpFeatureAsync(monitor, VcpCodePowerMode, cancellationToken);
        }

        /// <summary>
        /// Discovers external DDC/CI-managed monitors. Each enumerated hMonitor runs its own
        /// async pipeline (filter → physical-handle retrieval → caps fetch + VCP init); all
        /// pipelines run concurrently via Task.WhenAll. Caller (MonitorManager) supplies the
        /// displays it did not route to WMI — i.e. everything WmiMonitorBrightness did not expose.
        /// </summary>
        /// <param name="targets">Displays MonitorManager did not claim via WMI (not exposed by WmiMonitorBrightness).</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>List of DDC/CI-managed external monitors.</returns>
        public Task<IEnumerable<Monitor>> DiscoverMonitorsAsync(
            IReadOnlyList<MonitorDisplayInfo> targets,
            CancellationToken cancellationToken = default)
        {
            var descriptors = targets
                .Select(t => new DdcTargetDescriptor(t, DdcTargetDisposition.Eligible))
                .ToList();

            // Direct callers via IBasicMonitorController pass pre-filtered external targets without
            // WMI/blacklisted siblings, so mark topologyComplete=false to keep elimination guards safe.
            return DiscoverMonitorsAsync(descriptors, topologyComplete: false, cancellationToken);
        }

        /// <summary>
        /// Full-topology discovery entry point used by <see cref="MonitorManager"/>. Receiving all
        /// active targets per GDI source (including WMI-claimed and blacklisted entries) preserves
        /// exact target cardinality on duplicated displays so physical handles are matched safely.
        /// </summary>
        internal async Task<IEnumerable<Monitor>> DiscoverMonitorsAsync(
            IReadOnlyList<DdcTargetDescriptor> targets,
            bool topologyComplete,
            CancellationToken cancellationToken = default)
        {
            var stopwatch = Stopwatch.StartNew();

            var handles = EnumerateMonitorHandles();
            var targetsByGdi = BuildGdiLookup(targets);
            var eligibleCount = targets.Count(t => t.Disposition == DdcTargetDisposition.Eligible);
            Logger.LogInfo(
                $"DDC: Discovery start — {handles.Count} candidate handles, {eligibleCount} external targets ({targets.Count} total)");

            if (handles.Count == 0)
            {
                Logger.LogInfo($"DDC: Discovery complete in {stopwatch.ElapsedMilliseconds}ms — 0 monitors (no handles)");
                return Enumerable.Empty<Monitor>();
            }

            // Wrap the whole parallel discovery in a CrashDetectionScope: it writes discovery.lock
            // on Begin and deletes it on Dispose, so if the process is killed during capabilities
            // I/O (BSOD, FailFast, TerminateProcess) the surviving lock is picked up by
            // CrashRecovery on the next startup. A single Begin/Dispose wraps the entire
            // Task.WhenAll because CrashDetectionScope uses FileMode.CreateNew + FileShare.None
            // and cannot be nested across the per-handle pipelines.
            IReadOnlyList<Monitor>[] results;
            CrashDetectionScope? scope;
            try
            {
                scope = CrashDetectionScope.Begin();
            }
            catch (Exception scopeEx)
            {
                // Lock could not be written (e.g. read-only %LOCALAPPDATA%). Proceed without
                // crash protection rather than failing discovery — log so this is diagnosable.
                Logger.LogWarning(
                    $"DDC: CrashDetectionScope.Begin failed ({scopeEx.GetType().Name}: {scopeEx.Message}); proceeding without crash protection");
                scope = null;
            }

            try
            {
                var pipelines = handles
                    .Select(h => DiscoverFromHandleAsync(h, targetsByGdi, topologyComplete, cancellationToken))
                    .ToList();
                results = await Task.WhenAll(pipelines);
            }
            finally
            {
                scope?.Dispose();
            }

            var monitors = results.SelectMany(r => r).ToList();
            var newHandleMap = new Dictionary<string, IntPtr>(MonitorIdComparer.Instance);
            foreach (var m in monitors)
            {
                newHandleMap[m.Id] = m.Handle;
            }

            _handleManager.UpdateHandleMap(newHandleMap);

            Logger.LogInfo(
                $"DDC: Discovery complete in {stopwatch.ElapsedMilliseconds}ms — " +
                $"{monitors.Count}/{handles.Count} monitors");
            return monitors;
        }

        /// <summary>
        /// Enumerate all logical monitor handles using Win32 API.
        /// </summary>
        private List<IntPtr> EnumerateMonitorHandles()
        {
            var handles = new List<IntPtr>();

            bool EnumProc(IntPtr hMonitor, IntPtr hdcMonitor, IntPtr lprcMonitor, IntPtr dwData)
            {
                handles.Add(hMonitor);
                return true;
            }

            if (!EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, EnumProc, IntPtr.Zero))
            {
                Logger.LogWarning("DDC: EnumDisplayMonitors failed");
            }

            return handles;
        }

        /// <summary>
        /// Group active targets by GDI device name (case-insensitive) into a lookup keyed by name.
        /// Mirror mode can have multiple targets share one GDI source — hence the value is a List.
        /// </summary>
        private static Dictionary<string, List<DdcTargetDescriptor>> BuildGdiLookup(
            IReadOnlyList<DdcTargetDescriptor> targets)
        {
            return targets
                .Where(t => !string.IsNullOrEmpty(t.DisplayInfo.GdiDeviceName))
                .GroupBy(t => t.DisplayInfo.GdiDeviceName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Get GDI device name for a monitor handle (e.g., "\\.\DISPLAY1").
        /// </summary>
        private unsafe string? GetGdiDeviceName(IntPtr hMonitor)
        {
            var monitorInfo = new MONITORINFOEX { CbSize = (uint)sizeof(MONITORINFOEX) };
            if (GetMonitorInfo(hMonitor, &monitorInfo))
            {
                return monitorInfo.GetDeviceName();
            }

            return null;
        }

        /// <summary>
        /// Construct a Monitor and initialize its VCP feature values using pre-fetched
        /// evidence (obtained on the async side via <see cref="FetchCapabilitiesWithFallbackAsync"/>).
        /// Returns null when capabilities are unavailable or the physical-monitor handle becomes
        /// invalid during initialization. Any monitor with at least one supported VCP code from
        /// capabilities, a live probe, or the exact monitor's cache is otherwise kept; the
        /// per-feature SupportsXxx flags on Monitor gate UI controls.
        /// </summary>
        /// <remarks>
        /// Pure synchronous work — callers wrap this in <see cref="Task.Run"/> to dispatch
        /// to the threadpool. Within a single physical monitor the VCP reads serialize on
        /// one I²C bus; parallelism across physical monitors happens at the caller.
        /// </remarks>
        private Monitor? BuildMonitorFromPhysical(
            PHYSICAL_MONITOR physical,
            MonitorDisplayInfo info,
            string monitorId,
            VcpDiscoveryEvidence evidence)
        {
            // The caller already skipped the unusable-capabilities and dead-handle cases, each with
            // its own log line; this null check only carries that contract into the nullable flow.
            if (evidence.Capabilities == null)
            {
                return null;
            }

            try
            {
                var monitor = _discoveryHelper.CreateMonitorFromPhysical(physical, info, monitorId);
                if (monitor == null)
                {
                    return null;
                }

                if (!string.IsNullOrEmpty(evidence.CapabilitiesRaw))
                {
                    monitor.CapabilitiesRaw = evidence.CapabilitiesRaw;
                }

                monitor.VcpCapabilitiesInfo = evidence.Capabilities;
                UpdateMonitorCapabilitiesFromVcp(monitor, evidence.Capabilities);

                // Continuous (percent-scaled) VCPs first, then the discrete-enum ones. Only the
                // continuous stage can discard the monitor, and that is a policy choice rather
                // than a property of the stage: losing a whole display because 0xD6 answered
                // badly is worse than showing it without a power control. Note the check is not
                // on every path — a caps string that parses but advertises none of 0x10/0x12/0x62
                // leaves the continuous stage nothing to read and suppresses the probe, so such a
                // monitor is published with a handle no VCP read has exercised.
                if (!_continuousInitializer.Initialize(monitor, evidence))
                {
                    Logger.LogWarning(
                        $"DDC: [DevicePath={info.DevicePath}] monitor ignored — physical monitor handle became unavailable during continuous VCP initialization");
                    return null;
                }

                if (monitor.SupportsColorTemperature)
                {
                    InitializeColorTemperature(monitor, physical.HPhysicalMonitor);
                }

                if (monitor.SupportsInputSource)
                {
                    InitializeInputSource(monitor, physical.HPhysicalMonitor);
                }

                if (monitor.SupportsPowerState)
                {
                    InitializePowerState(monitor, physical.HPhysicalMonitor);
                }

                return monitor;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Logger.LogError(
                    $"DDC: [DevicePath={info.DevicePath}] BuildMonitorFromPhysical exception: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Releases a physical-monitor handle that discovery abandoned.
        /// </summary>
        /// <remarks>
        /// Handles only reach <see cref="PhysicalMonitorHandleManager"/> through monitors that were
        /// successfully built: the map is rebuilt from the returned monitor list, and its cleanup pass
        /// only destroys handles that were in the previous map. A handle dropped on an abandon path
        /// therefore never gets destroyed, and every discovery over a monitor that keeps failing leaks
        /// one more — and a discovery runs on every display-topology change, so a docking-station
        /// user accumulates them for the process lifetime.
        /// </remarks>
        private void ReleaseAbandonedPhysical(PHYSICAL_MONITOR physical)
        {
            if (physical.HPhysicalMonitor == IntPtr.Zero)
            {
                return;
            }

            try
            {
                _destroyPhysicalMonitor(physical.HPhysicalMonitor);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Logger.LogWarning(
                    $"DDC: failed to destroy abandoned physical monitor handle 0x{physical.HPhysicalMonitor:X}: {ex.Message}");
            }
        }

        private void ReleaseAllPhysicals(PHYSICAL_MONITOR[]? physicals)
        {
            if (physicals == null)
            {
                return;
            }

            for (int i = 0; i < physicals.Length; i++)
            {
                ReleaseAbandonedPhysical(physicals[i]);
            }
        }

        /// <summary>
        /// Identity-free result of probing a single physical-monitor handle over DDC/CI.
        /// Kept separate from <see cref="VcpDiscoveryEvidence"/> so duplicated-display matching can
        /// inspect the MCCS <c>model(...)</c> field before reading or writing <see cref="_knownGoodStore"/>
        /// under a resolved <see cref="Monitor.Id"/>.
        /// </summary>
        private sealed class RawCapabilityProbeResult
        {
            public string CapabilitiesRaw { get; init; } = string.Empty;

            public string? CapabilitiesModel { get; init; }

            public VcpCapabilities? ParsedCapabilities { get; init; }

            public IReadOnlyDictionary<byte, VcpProbeObservation> LiveObservations { get; init; } =
                new Dictionary<byte, VcpProbeObservation>();
        }

        /// <summary>
        /// Fetches DDC/CI capabilities with retry, falling back to direct VCP probing
        /// when <see cref="MaxCompatibilityMode"/> is on and the cap string is missing
        /// or unparsable. Cancellation is honored both during the cap-string fetch
        /// (cooperative — checked between attempts) and during the 1 s delay between
        /// retries.
        /// </summary>
        internal async Task<VcpDiscoveryEvidence> FetchCapabilitiesWithFallbackAsync(
            IntPtr hPhysicalMonitor,
            string monitorId,
            CancellationToken cancellationToken)
        {
            // Snapshot the mode once. The property is settable from the UI thread whenever settings
            // are reloaded, and this method awaits several times, so reading it at each decision
            // point could let one monitor's evidence be gathered under one mode and reconciled under
            // the other.
            var maxCompatibility = MaxCompatibilityMode;
            var rawProbe = await ProbeCapabilitiesRawAsync(hPhysicalMonitor, maxCompatibility, cancellationToken);
            return ReconcileAndPersistEvidence(hPhysicalMonitor, monitorId, rawProbe, maxCompatibility);
        }

        /// <summary>
        /// Performs the identity-free hardware probe for a physical monitor handle: capabilities
        /// string fetch with retry, MCCS parsing, and (when <paramref name="maxCompatibility"/> is
        /// enabled and capabilities are unusable) direct VCP probing. Does not read or write
        /// <see cref="_knownGoodStore"/>.
        /// </summary>
        private async Task<RawCapabilityProbeResult> ProbeCapabilitiesRawAsync(
            IntPtr hPhysicalMonitor,
            bool maxCompatibility,
            CancellationToken cancellationToken)
        {
            const int maxAttempts = 3;
            const int retryDelayMs = 1000;

            string? capsString = null;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // The Win32 cap-string fetch is synchronous (~4 s I²C). Dispatch to the
                // threadpool so the calling pipeline can interleave with siblings.
                capsString = await Task.Run(
                    () => _capabilitiesReader(hPhysicalMonitor),
                    cancellationToken);

                if (!string.IsNullOrEmpty(capsString))
                {
                    break;
                }

                if (attempt < maxAttempts)
                {
                    Logger.LogWarning(
                        $"DDC: cap string fetch attempt {attempt} returned empty " +
                        $"(handle=0x{hPhysicalMonitor:X}); retrying in {retryDelayMs}ms");
                    await _delayAsync(TimeSpan.FromMilliseconds(retryDelayMs), cancellationToken);
                }
            }

            VcpCapabilities? caps = null;
            string? parsedModel = null;
            if (!string.IsNullOrEmpty(capsString))
            {
                var parseResult = MccsCapabilitiesParser.Parse(capsString);
                if (!string.IsNullOrWhiteSpace(parseResult.Capabilities.Model))
                {
                    parsedModel = parseResult.Capabilities.Model.Trim();
                }

                if (parseResult.Capabilities.SupportedVcpCodes.Count > 0)
                {
                    caps = parseResult.Capabilities;
                }
                else
                {
                    Logger.LogWarning(
                        $"DDC: parsed capabilities have no VCP codes " +
                        $"(handle=0x{hPhysicalMonitor:X}, parseErrors={parseResult.Errors.Count})");
                }
            }
            else
            {
                Logger.LogWarning(
                    $"DDC: cap string still empty after {maxAttempts} attempts (handle=0x{hPhysicalMonitor:X})");
            }

            IReadOnlyDictionary<byte, VcpProbeObservation> live =
                new Dictionary<byte, VcpProbeObservation>();

            if (caps == null && maxCompatibility)
            {
                Logger.LogInfo(
                    $"DDC: [max-compat] caps unusable for handle=0x{hPhysicalMonitor:X}; probing VCP features directly");

                live = await _probeService.ProbeAsync(hPhysicalMonitor, cancellationToken);
            }

            return new RawCapabilityProbeResult
            {
                CapabilitiesRaw = capsString ?? string.Empty,
                CapabilitiesModel = parsedModel,
                ParsedCapabilities = caps,
                LiveObservations = live,
            };
        }

        /// <summary>
        /// Reconciles raw hardware probe observations with the known-good cache for a resolved
        /// <paramref name="monitorId"/> and persists any live successful readings under that ID.
        /// </summary>
        private VcpDiscoveryEvidence ReconcileAndPersistEvidence(
            IntPtr hPhysicalMonitor,
            string monitorId,
            RawCapabilityProbeResult rawProbe,
            bool maxCompatibility)
        {
            var live = rawProbe.LiveObservations;
            var cached = maxCompatibility
                ? _knownGoodStore.GetKnownGoodFeatures(monitorId)
                : new Dictionary<byte, KnownGoodVcpFeature>();

            var evidence = VcpDiscoveryEvidence.Reconcile(
                rawProbe.CapabilitiesRaw,
                rawProbe.ParsedCapabilities,
                live,
                cached);

            // Persisted even when Reconcile discarded this pass. ProbeAsync stops at the first
            // handle-class failure, so every successful observation here was answered while the
            // handle was still live — the value is proven, only the pass is not. Reconcile empties
            // InitialValues to tell BuildMonitorFromPhysical to skip this monitor, which is a
            // different question from whether the reading was real. Keeping it is the point: a dead
            // handle usually means a cable or KVM switch, and the next rediscovery is exactly the
            // pass that wants the value this one managed to read.
            foreach (var observation in live.Values.Where(value => value.IsSuccess))
            {
                _knownGoodStore.UpsertKnownGoodFeature(
                    monitorId,
                    KnownGoodVcpFeature.From(observation.Code, observation.Value));
            }

            if (live.Count > 0)
            {
                var liveSuccessCount = live.Values.Count(value => value.IsSuccess);
                var cachedValueCount = evidence.InitialValues.Values.Count(value => !value.IsLive);
                var message =
                    $"DDC: [max-compat] probe outcome for handle=0x{hPhysicalMonitor:X}: " +
                    $"{liveSuccessCount}/{live.Count} live feature(s), {cachedValueCount} cached feature(s)";

                if (liveSuccessCount > 0)
                {
                    Logger.LogInfo(message);
                }
                else
                {
                    Logger.LogWarning(message);
                }
            }

            if (evidence.CacheSupplementedCodes.Count > 0)
            {
                // Logged on its own rather than folded into the probe-outcome block above, which is
                // gated on live.Count and therefore silent on the caps-parsed path. The two overlap
                // when a probe ran but no reply proved the code — a duplicate line is cheaper than a
                // support log that cannot tell a cache-supplied control from an advertised one. See
                // VcpDiscoveryEvidence.CacheSupplementedCodes.
                var detail = string.Join(
                    ", ",
                    evidence.CacheSupplementedCodes.Select(code => $"0x{code:X2}"));

                Logger.LogInfo(
                    $"DDC: [max-compat] cached evidence added feature(s) not advertised by capabilities " +
                    $"for handle=0x{hPhysicalMonitor:X}: {detail}");
            }

            return evidence;
        }

        /// <summary>
        /// Initialize input source value for a monitor using VCP 0x60.
        /// </summary>
        private static void InitializeInputSource(Monitor monitor, IntPtr handle)
        {
            if (TryGetVcpFeature(handle, VcpCodeInputSource, monitor.Id, out uint current, out uint _))
            {
                monitor.CurrentInputSource = (int)current;
                monitor.ReadValues |= MonitorReadFlags.InputSource;
            }
        }

        /// <summary>
        /// Initialize color temperature value for a monitor using VCP 0x14.
        /// </summary>
        private static void InitializeColorTemperature(Monitor monitor, IntPtr handle)
        {
            if (TryGetVcpFeature(handle, VcpCodeSelectColorPreset, monitor.Id, out uint current, out uint _))
            {
                monitor.CurrentColorTemperature = (int)current;
                monitor.ReadValues |= MonitorReadFlags.ColorTemperature;
            }
        }

        /// <summary>
        /// Initialize power state value for a monitor using VCP 0xD6.
        /// </summary>
        private static void InitializePowerState(Monitor monitor, IntPtr handle)
        {
            if (TryGetVcpFeature(handle, VcpCodePowerMode, monitor.Id, out uint current, out uint _))
            {
                monitor.CurrentPowerState = (int)current;
                monitor.ReadValues |= MonitorReadFlags.PowerState;
            }
        }

        /// <summary>
        /// Wrapper for GetVCPFeatureAndVCPFeatureReply that logs errors on failure.
        /// </summary>
        /// <param name="handle">Physical monitor handle</param>
        /// <param name="vcpCode">VCP code to read</param>
        /// <param name="monitorId">Monitor ID for logging (optional)</param>
        /// <param name="currentValue">Output: current value</param>
        /// <param name="maxValue">Output: maximum value</param>
        /// <returns>True if successful, false otherwise</returns>
        private static bool TryGetVcpFeature(IntPtr handle, byte vcpCode, string? monitorId, out uint currentValue, out uint maxValue)
        {
            if (GetVCPFeatureAndVCPFeatureReply(handle, vcpCode, IntPtr.Zero, out currentValue, out maxValue))
            {
                return true;
            }

            var lastError = Marshal.GetLastWin32Error();
            var monitorPrefix = string.IsNullOrEmpty(monitorId) ? string.Empty : $"[{monitorId}] ";
            Logger.LogError($"{monitorPrefix}Failed to read VCP 0x{vcpCode:X2}, error code: {lastError}");
            return false;
        }

        /// <summary>
        /// Update monitor capability flags based on parsed VCP capabilities.
        /// </summary>
        private static void UpdateMonitorCapabilitiesFromVcp(Monitor monitor, VcpCapabilities vcpCaps)
        {
            // Check for Brightness support (VCP 0x10)
            if (vcpCaps.SupportsVcpCode(VcpCodeBrightness))
            {
                monitor.Capabilities |= MonitorCapabilities.Brightness;
            }

            // Check for Contrast support (VCP 0x12)
            if (vcpCaps.SupportsVcpCode(VcpCodeContrast))
            {
                monitor.Capabilities |= MonitorCapabilities.Contrast;
            }

            // Check for Volume support (VCP 0x62)
            if (vcpCaps.SupportsVcpCode(VcpCodeVolume))
            {
                monitor.Capabilities |= MonitorCapabilities.Volume;
            }

            // Check for Color Temperature support (VCP 0x14)
            if (vcpCaps.SupportsVcpCode(VcpCodeSelectColorPreset))
            {
                monitor.SupportsColorTemperature = true;
            }
        }

        /// <summary>
        /// Get raw physical monitors (preserving NULL slot positions) with retry logic to handle
        /// Windows API occasionally returning NULL handles. Any non-NULL handles from a discarded
        /// retry attempt are destroyed before retrying so handles never leak.
        /// </summary>
        /// <param name="hMonitor">Handle to the monitor</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>Raw array of physical monitors with at least one valid handle, or null if failed after retries</returns>
        private async Task<PHYSICAL_MONITOR[]?> GetRawPhysicalMonitorsWithRetryAsync(
            IntPtr hMonitor,
            CancellationToken cancellationToken)
        {
            const int maxRetries = 3;
            const int retryDelayMs = 200;

            for (int attempt = 0; attempt < maxRetries; attempt++)
            {
                if (attempt > 0)
                {
                    await _delayAsync(TimeSpan.FromMilliseconds(retryDelayMs), cancellationToken);
                }

                // Sync Win32 call wrapped on the threadpool so concurrent callers
                // (one per hMonitor pipeline) dispatch to separate threads rather
                // than serializing on the calling thread before the first await.
                var (monitors, hasNullHandles) = await Task.Run(
                    () =>
                    {
                        var m = _discoveryHelper.GetRawPhysicalMonitors(hMonitor, out bool nulls);
                        return (m, nulls);
                    },
                    cancellationToken);

                if (monitors != null && !hasNullHandles)
                {
                    return monitors;
                }

                if (monitors != null && hasNullHandles && attempt < maxRetries - 1)
                {
                    Logger.LogWarning($"DDC: Some monitors had NULL handles on attempt {attempt + 1}, will retry");
                    ReleaseAllPhysicals(monitors);
                    continue;
                }

                if (monitors == null && attempt < maxRetries - 1)
                {
                    Logger.LogWarning($"DDC: GetRawPhysicalMonitors returned null on attempt {attempt + 1}, will retry");
                    continue;
                }

                if (monitors != null && hasNullHandles)
                {
                    Logger.LogWarning($"DDC: NULL handles still present after {maxRetries} attempts, preserving raw slot positions");
                }

                return monitors;
            }

            return null;
        }

        /// <summary>
        /// Full per-hMonitor pipeline: GDI-name filter, get physical handles, match handles to
        /// targets (single-target fast path or two-phase duplicated-display matcher), and build
        /// Monitor instances. Physical monitors sharing an hMonitor (mirror mode) process
        /// sequentially — they share the GDI source and I2C arbitration. Parallelism across
        /// hMonitors is the caller's job (see <see cref="DiscoverMonitorsAsync(IReadOnlyList{DdcTargetDescriptor}, bool, CancellationToken)"/>).
        /// </summary>
        /// <remarks>
        /// Catches all exceptions except <see cref="OperationCanceledException"/> and
        /// <see cref="OutOfMemoryException"/> — those propagate to Task.WhenAll and the
        /// surrounding MonitorManager.SafeDiscoverDdcAsync wrapper.
        /// </remarks>
        private async Task<IReadOnlyList<Monitor>> DiscoverFromHandleAsync(
            IntPtr hMonitor,
            IReadOnlyDictionary<string, List<DdcTargetDescriptor>> targetsByGdi,
            bool topologyComplete,
            CancellationToken cancellationToken)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                var gdiName = GetGdiDeviceName(hMonitor);
                if (string.IsNullOrEmpty(gdiName))
                {
                    Logger.LogWarning($"DDC: Failed to get GDI device name for hMonitor 0x{hMonitor:X}");
                    return Array.Empty<Monitor>();
                }

                if (!targetsByGdi.TryGetValue(gdiName, out var sourceTargets) ||
                    !sourceTargets.Any(t => t.Disposition == DdcTargetDisposition.Eligible))
                {
                    // Either QueryDisplayConfig did not enumerate this source or every target on
                    // it is WMI-claimed / blacklisted. Skip BEFORE GetPhysicalMonitorsFromHMONITOR.
                    Logger.LogDebug($"DDC skipping {gdiName}: no eligible external targets on this source");
                    return Array.Empty<Monitor>();
                }

                var rawPhysicals = await GetRawPhysicalMonitorsWithRetryAsync(hMonitor, cancellationToken);
                if (rawPhysicals == null || rawPhysicals.Length == 0)
                {
                    Logger.LogWarning($"DDC: Failed to get physical monitors for {gdiName} after retries");
                    return Array.Empty<Monitor>();
                }

                IReadOnlyList<GdiDisplayDeviceInfo> gdiDevices = Array.Empty<GdiDisplayDeviceInfo>();
                if (sourceTargets.Count > 1 || rawPhysicals.Length > 1)
                {
                    try
                    {
                        gdiDevices = await Task.Run(
                            () => DisplayConfigInventory.GetActiveDisplayDevicesForSource(gdiName),
                            cancellationToken);
                    }
                    catch
                    {
                        ReleaseAllPhysicals(rawPhysicals);
                        throw;
                    }
                }

                return await DiscoverMonitorsForSourceAsync(
                    gdiName,
                    rawPhysicals,
                    sourceTargets,
                    gdiDevices,
                    topologyComplete,
                    cancellationToken);
            }
            catch (Exception ex) when (
                ex is not OperationCanceledException &&
                ex is not OutOfMemoryException)
            {
                Logger.LogError($"DDC: pipeline exception for hMonitor=0x{hMonitor:X}: {ex.Message}");
                return Array.Empty<Monitor>();
            }
        }

        /// <summary>
        /// Matches and discovers DDC/CI monitors for a single GDI source from already-acquired
        /// raw physical monitor slots. Exposed internally so unit tests can drive the complete
        /// duplicated-display matching, blacklist safety gate, delayed cache reconciliation, and
        /// handle-ownership cleanup without native Win32 handles.
        /// </summary>
        internal async Task<IReadOnlyList<Monitor>> DiscoverMonitorsForSourceAsync(
            string gdiName,
            PHYSICAL_MONITOR[] rawPhysicals,
            IReadOnlyList<DdcTargetDescriptor> sourceTargets,
            IReadOnlyList<GdiDisplayDeviceInfo> gdiDevices,
            bool topologyComplete,
            CancellationToken cancellationToken)
        {
            var monitors = new List<Monitor>();
            var retainedSlotIndices = new HashSet<int>();

            try
            {
                var maxCompatibility = MaxCompatibilityMode;

                // Fast path for the common Extended-mode case: 1 eligible target, 1 valid handle.
                if (sourceTargets.Count == 1 &&
                    rawPhysicals.Length == 1 &&
                    sourceTargets[0].Disposition == DdcTargetDisposition.Eligible &&
                    rawPhysicals[0].HPhysicalMonitor != IntPtr.Zero)
                {
                    var monitor = await DiscoverSingleMatchedMonitorAsync(
                        rawPhysicals[0],
                        sourceTargets[0].DisplayInfo,
                        rawProbe: null,
                        matchReason: PhysicalMonitorMatchReason.SingleTargetFastPath,
                        maxCompatibility,
                        cancellationToken);

                    if (monitor != null)
                    {
                        monitors.Add(monitor);
                        retainedSlotIndices.Add(0);
                    }

                    return monitors;
                }

                var rawSlots = new PhysicalMonitorSlot[rawPhysicals.Length];
                for (int i = 0; i < rawPhysicals.Length; i++)
                {
                    rawSlots[i] = new PhysicalMonitorSlot(
                        i,
                        rawPhysicals[i].HPhysicalMonitor,
                        (rawPhysicals[i].GetDescription() ?? string.Empty).Trim());
                }

                // Phase A (zero I2C): unique description matching + fail-closed blacklist gate.
                var preProbe = PhysicalMonitorMatcher.MatchBeforeProbe(
                    rawSlots,
                    sourceTargets,
                    gdiDevices,
                    topologyComplete);

                if (preProbe.BlockedByUnresolvedBlacklist)
                {
                    Logger.LogWarning(
                        $"DDC: {gdiName} has an unresolved blacklisted display sharing this duplicated source; " +
                        $"skipping DDC/CI probing for {preProbe.UnmatchedSlotIndices.Count} unmatched physical handle(s) to preserve crash safety");
                }

                // Phase B (identity-free hardware probe): probe remaining valid handles only when
                // no blacklisted target is unresolved and at least one eligible target remains.
                var rawProbesBySlot = new Dictionary<int, RawCapabilityProbeResult>();
                var probedModelsBySlot = new Dictionary<int, string?>();

                var hasUnmatchedEligibleTargets = preProbe.UnmatchedTargetIndices.Any(
                    t => sourceTargets[t].Disposition == DdcTargetDisposition.Eligible);

                if (!preProbe.BlockedByUnresolvedBlacklist && hasUnmatchedEligibleTargets)
                {
                    var probeOrder = PhysicalMonitorMatcher.OrderSlotsForProbing(
                        preProbe.UnmatchedSlotIndices,
                        rawSlots,
                        sourceTargets,
                        preProbe.TargetGdiOrderByIndex);

                    if (probeOrder.Count > 0)
                    {
                        SimulateCrashIfConfigured();

                        // Log every candidate EdidId / DevicePath BEFORE the first DDC/CI syscall
                        // so a kernel crash inside win32kfull remains attributable from disk logs.
                        var candidateSummary = string.Join(
                            ", ",
                            preProbe.UnmatchedTargetIndices.Select(t =>
                            {
                                var d = sourceTargets[t].DisplayInfo;
                                var edidId = MonitorIdentity.EdidIdFromMonitorId(d.DevicePath);
                                return $"[EdidId={edidId} FriendlyName='{d.FriendlyName}' DevicePath={d.DevicePath} Route={sourceTargets[t].Disposition}]";
                            }));
                        Logger.LogInfo(
                            $"DDC: probing duplicated source {gdiName} ({probeOrder.Count} physical handle(s)) for candidate target(s): {candidateSummary}");

                        // When WMI-claimed panels share the source with external DDC/CI monitors and
                        // topology cardinality is complete, stop probing as soon as every eligible
                        // external target has been uniquely claimed by its MCCS model(...).
                        var canEarlyStopForWmi =
                            topologyComplete &&
                            rawSlots.Length == sourceTargets.Count &&
                            preProbe.UnmatchedTargetIndices.Any(t => sourceTargets[t].Disposition == DdcTargetDisposition.WmiClaimed);

                        var remainingEligibleTargets = canEarlyStopForWmi
                            ? preProbe.UnmatchedTargetIndices
                                .Where(t => sourceTargets[t].Disposition == DdcTargetDisposition.Eligible)
                                .ToHashSet()
                            : null;
                        var remainingCandidateTargets = canEarlyStopForWmi
                            ? new List<int>(preProbe.UnmatchedTargetIndices)
                            : null;

                        foreach (var slotIdx in probeOrder)
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            var rawProbe = await ProbeCapabilitiesRawAsync(
                                rawPhysicals[slotIdx].HPhysicalMonitor,
                                maxCompatibility,
                                cancellationToken);

                            rawProbesBySlot[slotIdx] = rawProbe;
                            probedModelsBySlot[slotIdx] = rawProbe.CapabilitiesModel;

                            if (canEarlyStopForWmi &&
                                PhysicalMonitorMatcher.TryMatchUniqueModel(
                                    rawProbe.CapabilitiesModel,
                                    remainingCandidateTargets!,
                                    sourceTargets,
                                    out var matchedTargetIdx,
                                    out _))
                            {
                                remainingCandidateTargets!.Remove(matchedTargetIdx);
                                remainingEligibleTargets!.Remove(matchedTargetIdx);

                                if (remainingEligibleTargets.Count == 0)
                                {
                                    Logger.LogInfo(
                                        $"DDC: all eligible DDC/CI target(s) on {gdiName} identified by capabilities model; skipping remaining WMI-claimed physical handle(s)");
                                    break;
                                }
                            }
                        }
                    }
                }

                // Phase C (post-probe matching): MCCS model(...) -> guarded elimination -> logged fallback.
                var finalMatch = PhysicalMonitorMatcher.MatchAfterProbe(
                    preProbe,
                    rawSlots,
                    sourceTargets,
                    probedModelsBySlot,
                    topologyComplete);

                if (finalMatch.UsedFallbackOrdering)
                {
                    Logger.LogWarning(
                        $"DDC: {gdiName} could not uniquely match all duplicated displays by description or MCCS model; " +
                        "fell back to display device enumeration order");
                }

                // Phase D (identity-bound cache reconciliation + monitor construction).
                foreach (var match in finalMatch.Matches.OrderBy(m => m.SlotIndex))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (!rawSlots[match.SlotIndex].HasValidHandle)
                    {
                        continue;
                    }

                    var descriptor = sourceTargets[match.TargetIndex];
                    if (descriptor.Disposition != DdcTargetDisposition.Eligible)
                    {
                        Logger.LogDebug(
                            $"DDC: releasing physical handle 0x{rawPhysicals[match.SlotIndex].HPhysicalMonitor:X} (slot {match.SlotIndex}) matched to {descriptor.Disposition} target '{descriptor.DisplayInfo.FriendlyName}' via {match.Reason}");
                        continue;
                    }

                    rawProbesBySlot.TryGetValue(match.SlotIndex, out var preFetchedProbe);
                    var monitor = await DiscoverSingleMatchedMonitorAsync(
                        rawPhysicals[match.SlotIndex],
                        descriptor.DisplayInfo,
                        preFetchedProbe,
                        match.Reason,
                        maxCompatibility,
                        cancellationToken);

                    if (monitor != null)
                    {
                        monitors.Add(monitor);
                        retainedSlotIndices.Add(match.SlotIndex);
                    }
                }

                return monitors;
            }
            finally
            {
                // Every physical handle not handed off to a returned Monitor must be destroyed
                // here — including handles abandoned on blacklist fail-closed, WMI skip, early
                // stop, capabilities failure, build failure, or cancellation.
                for (int i = 0; i < rawPhysicals.Length; i++)
                {
                    if (!retainedSlotIndices.Contains(i))
                    {
                        ReleaseAbandonedPhysical(rawPhysicals[i]);
                    }
                }
            }
        }

        private async Task<Monitor?> DiscoverSingleMatchedMonitorAsync(
            PHYSICAL_MONITOR physical,
            MonitorDisplayInfo info,
            RawCapabilityProbeResult? rawProbe,
            PhysicalMonitorMatchReason matchReason,
            bool maxCompatibility,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var monitorId = DeriveMonitorId(info);

            // No DevicePath means no stable Id, and every later stage needs one: settings
            // persisted under an unstable key would not survive the next reboot, and the
            // known-good store rejects an empty key outright.
            if (string.IsNullOrEmpty(monitorId))
            {
                Logger.LogWarning(
                    $"DDC: Skipping monitor #{info.MonitorNumber} (name='{info.FriendlyName}') — " +
                    $"DevicePath unavailable, cannot derive a stable Id");
                return null;
            }

            if (rawProbe == null)
            {
                SimulateCrashIfConfigured();

                // Log identity of the monitor we are about to touch via DDC/CI BEFORE the
                // first syscall. If the call triggers a kernel stack-cookie overrun inside
                // win32kfull (see GH #47556 / #47968), this is the last log line that
                // survives — it has to carry enough to identify the offending hardware:
                // EdidId for blacklist matching, plus the human-readable name and full
                // DevicePath.
                var edidId = MonitorIdentity.EdidIdFromMonitorId(info.DevicePath);
                Logger.LogInfo(
                    $"DDC: probing capabilities [EdidId={edidId}] [FriendlyName='{info.FriendlyName}'] [DevicePath={info.DevicePath}] [Match={matchReason}]");

                rawProbe = await ProbeCapabilitiesRawAsync(
                    physical.HPhysicalMonitor,
                    maxCompatibility,
                    cancellationToken);
            }
            else
            {
                Logger.LogInfo(
                    $"DDC: matched physical handle 0x{physical.HPhysicalMonitor:X} -> [FriendlyName='{info.FriendlyName}'] [DevicePath={info.DevicePath}] [Match={matchReason}]");
            }

            var evidence = ReconcileAndPersistEvidence(
                physical.HPhysicalMonitor,
                monitorId,
                rawProbe,
                maxCompatibility);

            if (evidence.IsPhysicalMonitorUnavailable)
            {
                Logger.LogWarning(
                    $"DDC: [DevicePath={info.DevicePath}] monitor ignored — physical monitor handle is no longer valid");
                return null;
            }

            if (evidence.Capabilities == null)
            {
                Logger.LogWarning(
                    $"DDC: [DevicePath={info.DevicePath}] monitor ignored — capabilities unavailable");
                return null;
            }

            // Heavy sync block (VCP reads on this one I2C bus, minus whatever the probe
            // already answered). Dispatch to the threadpool; await before the next physical
            // because they share the same hMonitor's I2C arbitration.
            return await Task.Run(
                () => BuildMonitorFromPhysical(physical, info, monitorId, evidence),
                cancellationToken);
        }

        private static void SimulateCrashIfConfigured()
        {
#if DEBUG
            if (Environment.GetEnvironmentVariable("POWERDISPLAY_SIMULATE_CRASH") == "1")
            {
                // Debug-only: simulate a hard process kill to test the crash recovery
                // pipeline without invoking the kernel BSOD path. FailFast does not run
                // finally blocks, so the discovery.lock written by CrashDetectionScope
                // survives — just like a real BSOD.
                Logger.LogWarning("DEBUG: POWERDISPLAY_SIMULATE_CRASH=1 — invoking FailFast");
                Environment.FailFast("Simulated crash for quarantine testing");
            }
#endif
        }

        /// <summary>
        /// Generic method to get VCP feature value.
        /// </summary>
        /// <param name="monitor">Monitor to query</param>
        /// <param name="vcpCode">VCP code to read</param>
        /// <param name="cancellationToken">Cancellation token</param>
        private async Task<VcpFeatureValue> GetVcpFeatureAsync(
            Monitor monitor,
            byte vcpCode,
            CancellationToken cancellationToken = default)
        {
            return await Task.Run(
                () =>
                {
                    if (monitor.Handle == IntPtr.Zero)
                    {
                        return VcpFeatureValue.Invalid;
                    }

                    var read = _vcpReader.Read(monitor.Handle, vcpCode);
                    if (read.IsSuccess)
                    {
                        return new VcpFeatureValue((int)read.Current, 0, (int)read.Maximum);
                    }

                    var monitorPrefix = string.IsNullOrEmpty(monitor.Id) ? string.Empty : $"[{monitor.Id}] ";
                    Logger.LogError($"{monitorPrefix}Failed to read VCP 0x{vcpCode:X2}, error code: {read.ErrorCode}");
                    return VcpFeatureValue.Invalid;
                },
                cancellationToken);
        }

        /// <summary>
        /// Generic method to set VCP feature value directly.
        /// </summary>
        private Task<MonitorOperationResult> SetVcpFeatureAsync(
            Monitor monitor,
            byte vcpCode,
            int value,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(monitor);

            return Task.Run(
                () =>
                {
                    if (monitor.Handle == IntPtr.Zero)
                    {
                        return MonitorOperationResult.Failure("Invalid monitor handle");
                    }

                    try
                    {
                        if (SetVCPFeature(monitor.Handle, vcpCode, (uint)value))
                        {
                            RefreshKnownGoodAfterWrite(monitor, vcpCode, value);
                            return MonitorOperationResult.Success();
                        }

                        var lastError = Marshal.GetLastWin32Error();
                        return MonitorOperationResult.Failure($"Failed to set VCP 0x{vcpCode:X2}", lastError);
                    }
                    catch (Exception ex)
                    {
                        return MonitorOperationResult.Failure($"Exception setting VCP 0x{vcpCode:X2}: {ex.Message}");
                    }
                },
                cancellationToken);
        }

        /// <summary>
        /// Keeps an existing known-good cache entry aligned with a successful write. The cache is
        /// otherwise only refreshed by a successful read, so a slider move would leave it holding the
        /// pre-write value; maximum compatibility mode then republishes that stale value on a later
        /// discovery whose probe touched the code but could not read it, and
        /// <see cref="ContinuousVcpInitializer"/> applies it without re-reading.
        /// </summary>
        /// <remarks>
        /// Only an entry a real read already established is refreshed, and only when the value was
        /// scaled against the very maximum that entry holds. A successful SetVCPFeature is not
        /// evidence that the device implements the code, and a monitor whose discovery read failed
        /// still carries the placeholder <see cref="Monitor.BrightnessVcpMax"/> of 100 — writing that
        /// back would replace a read-proven device range (e.g. 0-50) with the placeholder and
        /// mis-scale every later write.
        /// </remarks>
        /// <param name="monitor">The monitor that just accepted the write.</param>
        /// <param name="vcpCode">The VCP code written.</param>
        /// <param name="rawValue">The device-native value handed to SetVCPFeature.</param>
        internal void RefreshKnownGoodAfterWrite(Monitor monitor, byte vcpCode, int rawValue)
        {
            if (string.IsNullOrEmpty(monitor.Id) ||
                !_knownGoodStore.GetKnownGoodFeatures(monitor.Id).TryGetValue(vcpCode, out var existing))
            {
                return;
            }

            var maximum = vcpCode switch
            {
                VcpCodeBrightness => monitor.BrightnessVcpMax,
                VcpCodeContrast => monitor.ContrastVcpMax,
                VcpCodeVolume => monitor.VolumeVcpMax,
                _ => 0,
            };

            var written = new VcpFeatureValue(rawValue, 0, existing.Maximum);
            if (maximum != existing.Maximum || !written.IsValid)
            {
                return;
            }

            _knownGoodStore.UpsertKnownGoodFeature(
                monitor.Id,
                KnownGoodVcpFeature.From(vcpCode, written));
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
                _handleManager?.Dispose();
                _disposed = true;
            }
        }
    }
}
