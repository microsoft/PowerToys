// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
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
        private const int MaxVerifiedWriteAttempts = 3;
        private const int MaxVerifyReadAttempts = 4;

        private static readonly TimeSpan PostWriteSettleDelay = TimeSpan.FromMilliseconds(350);
        private static readonly TimeSpan VerifyReadInterval = TimeSpan.FromMilliseconds(85);
        private static readonly TimeSpan WriteRetryDelay = TimeSpan.FromMilliseconds(150);

        private readonly PhysicalMonitorHandleManager _handleManager = new();
        private readonly MonitorDiscoveryHelper _discoveryHelper;
        private readonly IKnownGoodVcpStore _knownGoodStore;
        private readonly IVcpFeatureReader _vcpReader;
        private readonly IVcpFeatureWriter _vcpWriter;
        private readonly VcpFeatureProbeService _probeService;
        private readonly ContinuousVcpInitializer _continuousInitializer;
        private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
        private readonly object _lifecycleLock = new();
        private readonly Dictionary<IntPtr, HandleWriteState> _handleQueues = new();

        private bool _disposed;

        /// <summary>
        /// Gets or sets a value indicating whether to enable maximum compatibility fallbacks:
        /// probing supported VCP features directly when capabilities cannot be read, and verifying
        /// and retrying continuous VCP writes (brightness, contrast, volume) via readback. Set by
        /// <see cref="MonitorManager"/> from PowerDisplay settings.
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
        /// Pacing delay for the capabilities retry loop, VCP probe, and verified writes. Injected so
        /// tests can drive the controller without waiting out real inter-transaction intervals.
        /// </param>
        /// <param name="writer">VCP feature writer; the production implementation wraps Dxva2.</param>
        internal DdcCiController(
            IKnownGoodVcpStore knownGoodStore,
            IVcpFeatureReader reader,
            Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
            IVcpFeatureWriter? writer = null)
        {
            _knownGoodStore = knownGoodStore;
            _vcpReader = reader;
            _vcpWriter = writer ?? new NativeVcpFeatureWriter();
            _delayAsync = delayAsync ?? Task.Delay;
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
        public async Task<IEnumerable<Monitor>> DiscoverMonitorsAsync(
            IReadOnlyList<MonitorDisplayInfo> targets,
            CancellationToken cancellationToken = default)
        {
            var stopwatch = Stopwatch.StartNew();

            var handles = EnumerateMonitorHandles();
            var targetsByGdi = BuildGdiLookup(targets);
            Logger.LogInfo(
                $"DDC: Discovery start — {handles.Count} candidate handles, {targets.Count} external targets");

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
                    .Select(h => DiscoverFromHandleAsync(h, targetsByGdi, cancellationToken))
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

            _handleManager.UpdateHandleMap(newHandleMap, CancelAndDrainHandles, ReleaseDestroyedHandleTombstones);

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
        /// Group external targets by GDI device name (case-insensitive) into a lookup keyed by name.
        /// Mirror mode can have multiple targets share one GDI source — hence the value is a List.
        /// </summary>
        private static Dictionary<string, List<MonitorDisplayInfo>> BuildGdiLookup(
            IReadOnlyList<MonitorDisplayInfo> externalTargets)
        {
            return externalTargets
                .Where(t => !string.IsNullOrEmpty(t.GdiDeviceName))
                .GroupBy(t => t.GdiDeviceName, StringComparer.OrdinalIgnoreCase)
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
        private static void ReleaseAbandonedPhysical(PHYSICAL_MONITOR physical)
        {
            if (physical.HPhysicalMonitor == IntPtr.Zero)
            {
                return;
            }

            try
            {
                DestroyPhysicalMonitor(physical.HPhysicalMonitor);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Logger.LogWarning(
                    $"DDC: failed to destroy abandoned physical monitor handle 0x{physical.HPhysicalMonitor:X}: {ex.Message}");
            }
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
            const int maxAttempts = 3;
            const int retryDelayMs = 1000;

            // Snapshot the mode once. The property is settable from the UI thread whenever settings
            // are reloaded, and this method awaits several times, so reading it at each decision
            // point could let one monitor's evidence be gathered under one mode and reconciled under
            // the other.
            var maxCompatibility = MaxCompatibilityMode;

            string? capsString = null;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // The Win32 cap-string fetch is synchronous (~4 s I²C). Dispatch to the
                // threadpool so the calling pipeline can interleave with siblings.
                capsString = await Task.Run(
                    () => DdcCiNative.TryGetCapabilitiesString(hPhysicalMonitor),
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
            if (!string.IsNullOrEmpty(capsString))
            {
                var parseResult = MccsCapabilitiesParser.Parse(capsString);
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

            var cached = maxCompatibility
                ? _knownGoodStore.GetKnownGoodFeatures(monitorId)
                : new Dictionary<byte, KnownGoodVcpFeature>();

            var evidence = VcpDiscoveryEvidence.Reconcile(
                capsString ?? string.Empty,
                caps,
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
        /// Get physical monitors with retry logic to handle Windows API occasionally returning NULL handles.
        /// NULL handles are automatically filtered out by GetPhysicalMonitors; retry if any were filtered.
        /// </summary>
        /// <param name="hMonitor">Handle to the monitor</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>Array of valid physical monitors, or null if failed after retries</returns>
        private async Task<PHYSICAL_MONITOR[]?> GetPhysicalMonitorsWithRetryAsync(
            IntPtr hMonitor,
            CancellationToken cancellationToken)
        {
            const int maxRetries = 3;
            const int retryDelayMs = 200;
            PHYSICAL_MONITOR[]? lastResult = null;

            for (int attempt = 0; attempt < maxRetries; attempt++)
            {
                if (attempt > 0)
                {
                    await Task.Delay(retryDelayMs, cancellationToken);
                }

                // Sync Win32 call wrapped on the threadpool so concurrent callers
                // (one per hMonitor pipeline) dispatch to separate threads rather
                // than serializing on the calling thread before the first await.
                var (monitors, hasNullHandles) = await Task.Run(
                    () =>
                    {
                        var m = _discoveryHelper.GetPhysicalMonitors(hMonitor, out bool nulls);
                        return (m, nulls);
                    },
                    cancellationToken);

                if (monitors != null && !hasNullHandles)
                {
                    return monitors;
                }

                lastResult = monitors;

                if (monitors != null && hasNullHandles && attempt < maxRetries - 1)
                {
                    Logger.LogWarning($"DDC: Some monitors had NULL handles on attempt {attempt + 1}, will retry");
                    continue;
                }

                if (monitors == null && attempt < maxRetries - 1)
                {
                    Logger.LogWarning($"DDC: GetPhysicalMonitors returned null on attempt {attempt + 1}, will retry");
                    continue;
                }

                if (monitors != null && hasNullHandles)
                {
                    Logger.LogWarning($"DDC: NULL handles still present after {maxRetries} attempts, using filtered result");
                }

                return monitors;
            }

            return lastResult;
        }

        /// <summary>
        /// Full per-hMonitor pipeline: GDI-name filter, get physical handles, and for each
        /// matching physical run <see cref="BuildMonitorFromPhysical"/> on the threadpool.
        /// Physical monitors that share an hMonitor (mirror mode) process sequentially —
        /// they share the GDI source and I2C arbitration. Parallelism across hMonitors is
        /// the caller's job (see <see cref="DiscoverMonitorsAsync"/>'s Task.WhenAll).
        /// </summary>
        /// <remarks>
        /// Catches all exceptions except <see cref="OperationCanceledException"/> and
        /// <see cref="OutOfMemoryException"/> — those propagate to Task.WhenAll and the
        /// surrounding MonitorManager.SafeDiscoverAsync wrapper.
        /// </remarks>
        private async Task<IReadOnlyList<Monitor>> DiscoverFromHandleAsync(
            IntPtr hMonitor,
            IReadOnlyDictionary<string, List<MonitorDisplayInfo>> targetsByGdi,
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

                if (!targetsByGdi.TryGetValue(gdiName, out var matchingInfos))
                {
                    // GDI name not in the DDC target list — either a panel already claimed by
                    // WMI or a target QueryDisplayConfig didn't enumerate. Skip BEFORE the
                    // expensive GetPhysicalMonitorsFromHMONITOR call.
                    Logger.LogDebug($"DDC skipping {gdiName}: not in external targets list");
                    return Array.Empty<Monitor>();
                }

                var physicals = await GetPhysicalMonitorsWithRetryAsync(hMonitor, cancellationToken);
                if (physicals == null || physicals.Length == 0)
                {
                    Logger.LogWarning($"DDC: Failed to get physical monitors for {gdiName} after retries");
                    return Array.Empty<Monitor>();
                }

                var monitors = new List<Monitor>();
                for (int i = 0; i < physicals.Length; i++)
                {
                    if (i >= matchingInfos.Count)
                    {
                        Logger.LogWarning(
                            $"DDC: Physical monitor index {i} exceeds available QueryDisplayConfig entries " +
                            $"({matchingInfos.Count}) for {gdiName}");

                        for (int unmatched = i; unmatched < physicals.Length; unmatched++)
                        {
                            ReleaseAbandonedPhysical(physicals[unmatched]);
                        }

                        break;
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    var physical = physicals[i];
                    var info = matchingInfos[i];
                    var monitorId = DeriveMonitorId(info);

                    // No DevicePath means no stable Id, and every later stage needs one: settings
                    // persisted under an unstable key would not survive the next reboot, and the
                    // known-good store rejects an empty key outright. Deciding it here — before any
                    // I2C traffic — is what keeps that rejection from surfacing as an exception
                    // mid-pipeline, which the catch below would turn into "drop this hMonitor's
                    // remaining physicals and leak their handles".
                    if (string.IsNullOrEmpty(monitorId))
                    {
                        Logger.LogWarning(
                            $"DDC: Skipping monitor #{info.MonitorNumber} (name='{info.FriendlyName}') — " +
                            $"DevicePath unavailable, cannot derive a stable Id");
                        ReleaseAbandonedPhysical(physical);
                        continue;
                    }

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

                    // Log identity of the monitor we are about to touch via DDC/CI BEFORE the
                    // first syscall. If the call triggers a kernel stack-cookie overrun inside
                    // win32kfull (see GH #47556 / #47968), this is the last log line that
                    // survives — it has to carry enough to identify the offending hardware:
                    // EdidId for blacklist matching, plus the human-readable name and full
                    // DevicePath.
                    var edidId = MonitorIdentity.EdidIdFromMonitorId(info.DevicePath);
                    Logger.LogInfo(
                        $"DDC: probing capabilities [EdidId={edidId}] [FriendlyName='{info.FriendlyName}'] [DevicePath={info.DevicePath}]");

                    // Async caps fetch (retry + max-compat probe). Awaits Task.Delay between
                    // retries instead of blocking the threadpool.
                    var evidence = await FetchCapabilitiesWithFallbackAsync(
                        physical.HPhysicalMonitor,
                        monitorId,
                        cancellationToken);

                    if (evidence.IsPhysicalMonitorUnavailable)
                    {
                        Logger.LogWarning(
                            $"DDC: [DevicePath={info.DevicePath}] monitor ignored — physical monitor handle is no longer valid");
                        ReleaseAbandonedPhysical(physical);
                        continue;
                    }

                    if (evidence.Capabilities == null)
                    {
                        Logger.LogWarning(
                            $"DDC: [DevicePath={info.DevicePath}] monitor ignored — capabilities unavailable");
                        ReleaseAbandonedPhysical(physical);
                        continue;
                    }

                    // Heavy sync block (VCP reads on this one I2C bus, minus whatever the probe
                    // already answered). Dispatch to the threadpool; await before the next physical
                    // because they share the same hMonitor's I2C arbitration.
                    var monitor = await Task.Run(
                        () => BuildMonitorFromPhysical(physical, info, monitorId, evidence),
                        cancellationToken);

                    if (monitor != null)
                    {
                        monitors.Add(monitor);
                    }
                    else
                    {
                        // Construction failed, threw, or the handle died during continuous VCP
                        // initialization. Either way this physical never becomes a Monitor, so it
                        // never reaches the handle manager.
                        ReleaseAbandonedPhysical(physical);
                    }
                }

                return monitors;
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
        /// Generic method to get VCP feature value, serialized per physical monitor handle.
        /// </summary>
        /// <param name="monitor">Monitor to query</param>
        /// <param name="vcpCode">VCP code to read</param>
        /// <param name="cancellationToken">Cancellation token</param>
        private async Task<VcpFeatureValue> GetVcpFeatureAsync(
            Monitor monitor,
            byte vcpCode,
            CancellationToken cancellationToken = default)
        {
            if (monitor.Handle == IntPtr.Zero || !TryGetOrCreateHandleState(monitor.Handle, out var handleState))
            {
                return VcpFeatureValue.Invalid;
            }

            VcpReadAttempt read;
            try
            {
                read = await handleState.RunExclusiveAsync(
                    () => _vcpReader.Read(monitor.Handle, vcpCode),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return VcpFeatureValue.Invalid;
            }

            if (read.IsSuccess)
            {
                return new VcpFeatureValue((int)read.Current, 0, (int)read.Maximum);
            }

            var monitorPrefix = string.IsNullOrEmpty(monitor.Id) ? string.Empty : $"[{monitor.Id}] ";
            Logger.LogError($"{monitorPrefix}Failed to read VCP 0x{vcpCode:X2}, error code: {read.ErrorCode}");
            return VcpFeatureValue.Invalid;
        }

        /// <summary>
        /// Generic method to set VCP feature value. All writes for a physical monitor handle are
        /// serialized through a per-handle queue that coalesces to the latest target per VCP code so
        /// native DDC/CI calls cannot interleave on the same I²C bus and stale writes cannot
        /// overwrite newer targets. When <see cref="MaxCompatibilityMode"/> is enabled, transient
        /// write failures are retried and continuous VCP writes (brightness, contrast, volume) are
        /// verified via readback.
        /// </summary>
        private async Task<MonitorOperationResult> SetVcpFeatureAsync(
            Monitor monitor,
            byte vcpCode,
            int value,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(monitor);
            cancellationToken.ThrowIfCancellationRequested();

            if (monitor.Handle == IntPtr.Zero)
            {
                return MonitorOperationResult.Failure("Invalid monitor handle");
            }

            if (!TryGetOrCreateHandleState(monitor.Handle, out var handleState))
            {
                return MonitorOperationResult.Failure("DDC/CI controller has been disposed or monitor handle is being closed");
            }

            if (!handleState.TryRegisterWrite(vcpCode, cancellationToken, out var ticket))
            {
                return MonitorOperationResult.Failure("Monitor handle is no longer valid");
            }

            var maxCompatibility = MaxCompatibilityMode;
            var verifyContinuous = maxCompatibility && IsContinuousVcpCode(vcpCode);
            var previousRaw = verifyContinuous ? TryGetKnownRawValue(monitor, vcpCode) : null;
            var effectiveToken = ticket.Token;

            try
            {
                if (!maxCompatibility)
                {
                    VcpWriteAttempt write;
                    try
                    {
                        write = await handleState.RunExclusiveAsync(
                            () => _vcpWriter.Write(monitor.Handle, vcpCode, (uint)value),
                            effectiveToken,
                            ticket).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (
                        ex is not OperationCanceledException &&
                        ex is not OutOfMemoryException)
                    {
                        return MonitorOperationResult.Failure($"Exception setting VCP 0x{vcpCode:X2}: {ex.Message}");
                    }

                    if (ticket.IsTornDown)
                    {
                        return MonitorOperationResult.Failure("Monitor handle was closed before write completed");
                    }

                    if (ticket.IsSuperseded)
                    {
                        return MonitorOperationResult.Superseded();
                    }

                    effectiveToken.ThrowIfCancellationRequested();

                    if (write.IsSuccess)
                    {
                        RefreshKnownGoodAfterWrite(monitor, vcpCode, value);
                        return MonitorOperationResult.Success();
                    }

                    return MonitorOperationResult.Failure($"Failed to set VCP 0x{vcpCode:X2}", write.ErrorCode);
                }

                uint? firstObservedMismatch = null;

                for (var attempt = 1; attempt <= MaxVerifiedWriteAttempts; attempt++)
                {
                    effectiveToken.ThrowIfCancellationRequested();

                    VcpWriteAttempt write;
                    try
                    {
                        write = await handleState.RunExclusiveAsync(
                            () => _vcpWriter.Write(monitor.Handle, vcpCode, (uint)value),
                            effectiveToken,
                            ticket).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (
                        ex is not OperationCanceledException &&
                        ex is not OutOfMemoryException)
                    {
                        return MonitorOperationResult.Failure($"Exception setting VCP 0x{vcpCode:X2}: {ex.Message}");
                    }

                    if (ticket.IsTornDown)
                    {
                        return MonitorOperationResult.Failure("Monitor handle was closed before write completed");
                    }

                    if (ticket.IsSuperseded)
                    {
                        return MonitorOperationResult.Superseded();
                    }

                    if (!write.IsSuccess)
                    {
                        if (DdcErrorClassifier.IsPhysicalMonitorUnavailable(write.ErrorCode) ||
                            !DdcErrorClassifier.IsTransient(write.ErrorCode) ||
                            attempt == MaxVerifiedWriteAttempts)
                        {
                            return MonitorOperationResult.Failure($"Failed to set VCP 0x{vcpCode:X2}", write.ErrorCode);
                        }

                        Logger.LogDebug(
                            $"DDC: [max-compat] VCP 0x{vcpCode:X2} write failed transiently " +
                            $"(attempt={attempt}/{MaxVerifiedWriteAttempts}, error={DdcErrorClassifier.Format(write.ErrorCode)}); retrying");
                        await _delayAsync(WriteRetryDelay, effectiveToken).ConfigureAwait(false);
                        continue;
                    }

                    if (!verifyContinuous)
                    {
                        effectiveToken.ThrowIfCancellationRequested();
                        RefreshKnownGoodAfterWrite(monitor, vcpCode, value);
                        return MonitorOperationResult.Success();
                    }

                    await _delayAsync(PostWriteSettleDelay, effectiveToken).ConfigureAwait(false);

                    var verification = await VerifyWrittenVcpValueAsync(
                        handleState,
                        monitor.Handle,
                        vcpCode,
                        (uint)value,
                        ticket,
                        effectiveToken).ConfigureAwait(false);

                    if (ticket.IsTornDown)
                    {
                        return MonitorOperationResult.Failure("Monitor handle was closed during write verification");
                    }

                    if (ticket.IsSuperseded)
                    {
                        return MonitorOperationResult.Superseded();
                    }

                    if (verification.IsVerified || verification.IsReadNotSupported)
                    {
                        effectiveToken.ThrowIfCancellationRequested();
                        RefreshKnownGoodAfterWrite(monitor, vcpCode, verification.ObservedValue is uint confirmed ? (int)confirmed : value);
                        return MonitorOperationResult.Success();
                    }

                    if (verification.IsHandleUnavailable)
                    {
                        return MonitorOperationResult.Failure(
                            $"Monitor handle became unavailable while verifying VCP 0x{vcpCode:X2}",
                            verification.ErrorCode);
                    }

                    // On retry, distinguish monitors that quantize/clamp or fade slowly from a
                    // dropped packet:
                    // - Actively converging (observed moved strictly closer than firstObservedMismatch):
                    //   panel is fading toward target — accept without hammering more writes.
                    // - Stabilized (observed == firstObservedMismatch) and strictly closer than the
                    //   pre-write value: panel quantized/clamped the request — accept and cache the
                    //   observed hardware value.
                    // Requiring a second attempt avoids falsely accepting a dropped write right after
                    // a superseded slider move left monitor.Current* stale.
                    if (verification.ObservedValue is uint currentObserved)
                    {
                        if (firstObservedMismatch is uint priorObserved)
                        {
                            var activelyConverging =
                                Math.Abs((long)currentObserved - value) < Math.Abs((long)priorObserved - value);
                            var quantizedOrClamped =
                                currentObserved == priorObserved &&
                                previousRaw.HasValue &&
                                Math.Abs((long)currentObserved - value) < Math.Abs((long)previousRaw.Value - value);

                            if (activelyConverging || quantizedOrClamped)
                            {
                                effectiveToken.ThrowIfCancellationRequested();
                                RefreshKnownGoodAfterWrite(monitor, vcpCode, (int)currentObserved);
                                return MonitorOperationResult.Success();
                            }
                        }
                        else
                        {
                            firstObservedMismatch = currentObserved;
                        }
                    }

                    if (attempt < MaxVerifiedWriteAttempts)
                    {
                        Logger.LogDebug(
                            $"DDC: [max-compat] VCP 0x{vcpCode:X2} write not confirmed " +
                            $"(attempt={attempt}/{MaxVerifiedWriteAttempts}, target={value}, " +
                            $"observed={verification.ObservedValue?.ToString(CultureInfo.InvariantCulture) ?? "none"}, " +
                            $"error={DdcErrorClassifier.Format(verification.ErrorCode)}); retrying");
                        await _delayAsync(WriteRetryDelay, effectiveToken).ConfigureAwait(false);
                    }
                    else
                    {
                        effectiveToken.ThrowIfCancellationRequested();

                        Logger.LogWarning(
                            $"DDC: [max-compat] VCP 0x{vcpCode:X2} write could not be confirmed after " +
                            $"{MaxVerifiedWriteAttempts} attempts (target={value}, " +
                            $"observed={verification.ObservedValue?.ToString(CultureInfo.InvariantCulture) ?? "none"}, " +
                            $"error={DdcErrorClassifier.Format(verification.ErrorCode)})");

                        if (verification.ObservedValue is uint observedValue)
                        {
                            RefreshKnownGoodAfterWrite(monitor, vcpCode, (int)observedValue);
                            return MonitorOperationResult.Failure(
                                $"VCP 0x{vcpCode:X2} write was not applied by monitor (target={value}, observed={observedValue})");
                        }

                        // Optimistic fallback only when readback could not return a value at all.
                        RefreshKnownGoodAfterWrite(monitor, vcpCode, value);
                        return MonitorOperationResult.Success();
                    }
                }

                return MonitorOperationResult.Failure($"Failed to set VCP 0x{vcpCode:X2}");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return ticket.IsTornDown
                    ? MonitorOperationResult.Failure("DDC/CI write aborted because the monitor handle was closed or the controller was disposed")
                    : MonitorOperationResult.Superseded();
            }
            finally
            {
                handleState.CompleteWrite(vcpCode, ticket);
            }
        }

        private async Task<VcpWriteVerification> VerifyWrittenVcpValueAsync(
            HandleWriteState handleState,
            IntPtr handle,
            byte vcpCode,
            uint expectedValue,
            WriteTicket ticket,
            CancellationToken cancellationToken)
        {
            int? lastError = null;

            for (var attempt = 1; attempt <= MaxVerifyReadAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                VcpReadAttempt read;
                try
                {
                    read = await handleState.RunExclusiveAsync(
                        () => _vcpReader.Read(handle, vcpCode),
                        cancellationToken,
                        ticket).ConfigureAwait(false);
                }
                catch (Exception ex) when (
                    ex is not OperationCanceledException &&
                    ex is not OutOfMemoryException)
                {
                    return VcpWriteVerification.MismatchOrTransient(null, lastError);
                }

                if (read.IsSuccess)
                {
                    return read.Current == expectedValue
                        ? VcpWriteVerification.Verified(read.Current)
                        : VcpWriteVerification.MismatchOrTransient(read.Current, null);
                }

                lastError = read.ErrorCode;

                if (DdcErrorClassifier.IsPhysicalMonitorUnavailable(read.ErrorCode))
                {
                    return VcpWriteVerification.HandleUnavailable(read.ErrorCode);
                }

                if (!DdcErrorClassifier.IsTransient(read.ErrorCode))
                {
                    // Definitive refusal (e.g. VCP_NOT_SUPPORTED on a write-only code): do not
                    // burn retries or treat the successful SetVCPFeature as a failure.
                    return VcpWriteVerification.ReadNotSupported(read.ErrorCode);
                }

                if (attempt < MaxVerifyReadAttempts)
                {
                    await _delayAsync(VerifyReadInterval, cancellationToken).ConfigureAwait(false);
                }
            }

            return VcpWriteVerification.MismatchOrTransient(null, lastError);
        }

        private static int? TryGetKnownRawValue(Monitor monitor, byte vcpCode) => vcpCode switch
        {
            VcpCodeBrightness when monitor.ReadValues.HasFlag(MonitorReadFlags.Brightness) =>
                VcpFeatureValue.FromPercentage(monitor.CurrentBrightness, monitor.BrightnessVcpMax),
            VcpCodeContrast when monitor.ReadValues.HasFlag(MonitorReadFlags.Contrast) =>
                VcpFeatureValue.FromPercentage(monitor.CurrentContrast, monitor.ContrastVcpMax),
            VcpCodeVolume when monitor.ReadValues.HasFlag(MonitorReadFlags.Volume) =>
                VcpFeatureValue.FromPercentage(monitor.CurrentVolume, monitor.VolumeVcpMax),
            _ => null,
        };

        private bool TryGetOrCreateHandleState(IntPtr handle, out HandleWriteState handleState)
        {
            lock (_lifecycleLock)
            {
                if (_disposed)
                {
                    handleState = null!;
                    return false;
                }

                if (_handleQueues.TryGetValue(handle, out handleState!))
                {
                    if (handleState.IsTornDown)
                    {
                        handleState = null!;
                        return false;
                    }

                    return true;
                }

                handleState = new HandleWriteState();
                _handleQueues[handle] = handleState;
                return true;
            }
        }

        internal void CancelAndDrainHandles(IReadOnlyList<IntPtr> handles)
        {
            var pendingDrains = new List<(HandleWriteState State, List<WriteTicket>? Tickets)>(handles.Count);

            lock (_lifecycleLock)
            {
                foreach (var handle in handles)
                {
                    if (_handleQueues.TryGetValue(handle, out var state))
                    {
                        // Mark torn down atomically under _lifecycleLock so TryGetOrCreateHandleState
                        // immediately rejects concurrent calls before we even leave the lock.
                        var tickets = state.BeginTearDown();
                        pendingDrains.Add((state, tickets));
                    }
                    else if (!_disposed)
                    {
                        // Insert a pre-torn-down tombstone so concurrent calls using the stale
                        // Monitor object cannot create a live HandleWriteState while
                        // DestroyPhysicalMonitor is running. Skipped when _disposed is already true.
                        _handleQueues[handle] = HandleWriteState.CreateTornDown();
                    }
                }
            }

            // Cancel all handles immediately before draining so no handle waits behind another.
            foreach (var (state, tickets) in pendingDrains)
            {
                state.CancelTearDown(tickets);
            }

            foreach (var (state, tickets) in pendingDrains)
            {
                state.DrainTearDown(tickets != null);
            }
        }

        internal void ReleaseDestroyedHandleTombstones(IReadOnlyList<IntPtr> handles)
        {
            lock (_lifecycleLock)
            {
                foreach (var handle in handles)
                {
                    if (_handleQueues.TryGetValue(handle, out var state) && state.IsTornDown)
                    {
                        _handleQueues.Remove(handle);
                    }
                }
            }
        }

        private static bool IsContinuousVcpCode(byte vcpCode) =>
            vcpCode is VcpCodeBrightness or VcpCodeContrast or VcpCodeVolume;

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
            if (!disposing)
            {
                return;
            }

            List<(HandleWriteState State, List<WriteTicket>? Tickets)> pendingDrains;
            lock (_lifecycleLock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                pendingDrains = new List<(HandleWriteState, List<WriteTicket>?)>(_handleQueues.Count);

                // Keep entries in _handleQueues until draining finishes so a concurrent
                // UpdateHandleMap -> CancelAndDrainHandles still finds the in-flight state and
                // waits on _drainCompleted before calling DestroyPhysicalMonitor.
                foreach (var state in _handleQueues.Values)
                {
                    pendingDrains.Add((state, state.BeginTearDown()));
                }
            }

            // Cancel all handles immediately before draining them.
            foreach (var (state, tickets) in pendingDrains)
            {
                state.CancelTearDown(tickets);
            }

            foreach (var (state, tickets) in pendingDrains)
            {
                state.DrainTearDown(tickets != null);
            }

            lock (_lifecycleLock)
            {
                _handleQueues.Clear();
            }

            _handleManager?.Dispose();
        }

        private readonly record struct VcpWriteVerification(
            bool IsVerified,
            bool IsReadNotSupported,
            bool IsHandleUnavailable,
            uint? ObservedValue,
            int? ErrorCode)
        {
            public static VcpWriteVerification Verified(uint observedValue) =>
                new(true, false, false, observedValue, null);

            public static VcpWriteVerification ReadNotSupported(int errorCode) =>
                new(false, true, false, null, errorCode);

            public static VcpWriteVerification HandleUnavailable(int errorCode) =>
                new(false, false, true, null, errorCode);

            public static VcpWriteVerification MismatchOrTransient(uint? observedValue, int? errorCode) =>
                new(false, false, false, observedValue, errorCode);
        }

        private sealed class WriteTicket
        {
            private readonly object _ctsLock = new();
            private readonly CancellationTokenSource _cts;
            private bool _cancelling;
            private bool _disposeRequested;
            private bool _ctsDisposed;
            private volatile bool _isSuperseded;
            private volatile bool _isTornDown;

            public WriteTicket(CancellationToken callerToken)
            {
                _cts = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
                Token = _cts.Token;
            }

            public CancellationToken Token { get; }

            public bool IsSuperseded => _isSuperseded;

            public bool IsTornDown => _isTornDown;

            public void MarkSuperseded() => _isSuperseded = true;

            public void MarkTornDown() => _isTornDown = true;

            /// <summary>
            /// Cancels the CTS outside any outer lock so synchronous continuations cannot re-enter
            /// <see cref="HandleWriteState"/> while its lock is held. Defers disposal if
            /// <see cref="RequestDispose"/> runs re-entrantly during <c>Cancel()</c>.
            /// </summary>
            public void CancelOutsideLock()
            {
                lock (_ctsLock)
                {
                    if (_ctsDisposed || _cancelling)
                    {
                        return;
                    }

                    _cancelling = true;
                }

                try
                {
                    _cts.Cancel();
                }
                finally
                {
                    lock (_ctsLock)
                    {
                        _cancelling = false;
                        if (_disposeRequested && !_ctsDisposed)
                        {
                            _ctsDisposed = true;
                            _cts.Dispose();
                        }
                    }
                }
            }

            public void RequestDispose()
            {
                lock (_ctsLock)
                {
                    _disposeRequested = true;
                    if (!_cancelling && !_ctsDisposed)
                    {
                        _ctsDisposed = true;
                        _cts.Dispose();
                    }
                }
            }
        }

        private sealed partial class HandleWriteState : IDisposable
        {
            private readonly object _sync = new();
            private readonly SemaphoreSlim _busLock = new(1, 1);
            private readonly CancellationTokenSource _teardownCts = new();
            private readonly ManualResetEventSlim _drainedEvent = new(true);
            private readonly TaskCompletionSource _drainCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly Dictionary<byte, WriteTicket> _latestByVcp = new();
            private int _activeUsers;
            private volatile bool _tornDown;

            public bool IsTornDown => _tornDown;

            public static HandleWriteState CreateTornDown()
            {
                var state = new HandleWriteState();
                state.TearDownAndDrain();
                return state;
            }

            public bool TryRegisterWrite(byte vcpCode, CancellationToken callerToken, out WriteTicket ticket)
            {
                WriteTicket? previous = null;

                lock (_sync)
                {
                    if (_tornDown)
                    {
                        ticket = null!;
                        return false;
                    }

                    ticket = new WriteTicket(callerToken);
                    if (_latestByVcp.TryGetValue(vcpCode, out previous))
                    {
                        previous.MarkSuperseded();
                    }

                    // Publish the new ticket BEFORE cancelling the previous one outside _sync so
                    // inline continuations cannot observe stale state or overwrite the new entry.
                    _latestByVcp[vcpCode] = ticket;
                }

                previous?.CancelOutsideLock();
                return true;
            }

            public void CompleteWrite(byte vcpCode, WriteTicket ticket)
            {
                lock (_sync)
                {
                    if (_latestByVcp.TryGetValue(vcpCode, out var current) && ReferenceEquals(current, ticket))
                    {
                        _latestByVcp.Remove(vcpCode);
                    }
                }

                ticket.RequestDispose();
            }

            public async Task<T> RunExclusiveAsync<T>(
                Func<T> nativeCall,
                CancellationToken token,
                WriteTicket? ticket = null)
            {
                CancellationToken teardownToken;
                lock (_sync)
                {
                    if (_tornDown || (ticket != null && (ticket.IsSuperseded || ticket.IsTornDown)))
                    {
                        throw new OperationCanceledException();
                    }

                    _activeUsers++;
                    _drainedEvent.Reset();
                    teardownToken = _teardownCts.Token;
                }

                CancellationTokenSource? linkedCts = null;
                try
                {
                    CancellationToken waitToken;
                    if (token.CanBeCanceled)
                    {
                        linkedCts = CancellationTokenSource.CreateLinkedTokenSource(token, teardownToken);
                        waitToken = linkedCts.Token;
                    }
                    else
                    {
                        waitToken = teardownToken;
                    }

                    await _busLock.WaitAsync(waitToken).ConfigureAwait(false);
                    try
                    {
                        if (_tornDown || (ticket != null && (ticket.IsSuperseded || ticket.IsTornDown)))
                        {
                            throw new OperationCanceledException();
                        }

                        waitToken.ThrowIfCancellationRequested();
                        return await Task.Run(nativeCall, CancellationToken.None).ConfigureAwait(false);
                    }
                    finally
                    {
                        _busLock.Release();
                    }
                }
                finally
                {
                    linkedCts?.Dispose();
                    lock (_sync)
                    {
                        _activeUsers--;
                        if (_activeUsers == 0)
                        {
                            _drainedEvent.Set();
                        }
                    }
                }
            }

            /// <summary>
            /// Marks the handle torn down under <see cref="_sync"/> and returns the active tickets
            /// to cancel if this caller won the teardown transition; returns <c>null</c> if another
            /// caller already initiated teardown (in which case <see cref="DrainTearDown"/>
            /// still waits for that caller's drain to complete).
            /// </summary>
            public List<WriteTicket>? BeginTearDown()
            {
                lock (_sync)
                {
                    if (_tornDown)
                    {
                        return null;
                    }

                    var ticketsToCancel = new List<WriteTicket>(_latestByVcp.Values);
                    foreach (var ticket in ticketsToCancel)
                    {
                        ticket.MarkTornDown();
                    }

                    // Set _tornDown AFTER marking every active ticket so any writer observing
                    // _tornDown == true outside _sync also observes ticket.IsTornDown == true.
                    _tornDown = true;
                    _latestByVcp.Clear();
                    return ticketsToCancel;
                }
            }

            public void CancelTearDown(List<WriteTicket>? ticketsToCancel)
            {
                if (ticketsToCancel == null)
                {
                    return;
                }

                // Cancel outside _sync so inline Task.Delay / WaitAsync continuations cannot
                // re-enter _sync or race with ticket disposal.
                _teardownCts.Cancel();
                foreach (var ticket in ticketsToCancel)
                {
                    ticket.CancelOutsideLock();
                }
            }

            public void DrainTearDown(bool isOwner)
            {
                if (!isOwner)
                {
                    // Another caller (e.g. CancelAndDrainHandles vs. Dispose) already started
                    // teardown; wait for its drain to finish so DestroyPhysicalMonitor cannot race
                    // with an in-flight native call.
                    _drainCompleted.Task.GetAwaiter().GetResult();
                    return;
                }

                try
                {
                    // Wait until every active reader and writer has unwound past _busLock.Release()
                    // and linkedCts.Dispose() before disposing the synchronization primitives.
                    _drainedEvent.Wait();
                    Dispose();
                }
                finally
                {
                    _drainCompleted.TrySetResult();
                }
            }

            public void TearDownAndDrain()
            {
                var tickets = BeginTearDown();
                CancelTearDown(tickets);
                DrainTearDown(tickets != null);
            }

            public void Dispose()
            {
                _busLock.Dispose();
                _teardownCts.Dispose();
                _drainedEvent.Dispose();
            }
        }
    }
}
