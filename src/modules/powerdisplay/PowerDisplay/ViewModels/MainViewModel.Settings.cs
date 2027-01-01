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
using Microsoft.PowerToys.Telemetry;
using PowerDisplay.Common.Models;
using PowerDisplay.Common.Services;
using PowerDisplay.Common.Utils;
using PowerDisplay.Contracts;
using PowerDisplay.Ipc;
using PowerDisplay.Models;
using PowerDisplay.Serialization;
using PowerDisplay.Services;
using PowerDisplay.Telemetry.Events;
using PowerToys.Interop;

namespace PowerDisplay.ViewModels;

/// <summary>
/// MainViewModel - Settings UI synchronization and Profile management methods
/// </summary>
public partial class MainViewModel
{
    /// <summary>
    /// Persist the link-levels toggle state to settings.json. Called from
    /// <c>OnLinkedLevelsActiveChanged</c> in <c>MainViewModel.LinkedBrightness.cs</c>
    /// (which owns the source-generator hook plus the broadcast/seed side effects).
    /// </summary>
    private void SaveLinkedLevelsActive(bool value)
    {
        try
        {
            var settings = _settingsUtils.GetSettingsOrDefault<PowerDisplaySettings>(PowerDisplaySettings.ModuleName);
            if (settings.Properties.LinkedLevelsActive == value)
            {
                return;
            }

            settings.Properties.LinkedLevelsActive = value;

            _settingsUtils.SaveSettings(
                System.Text.Json.JsonSerializer.Serialize(settings, AppJsonContext.Default.PowerDisplaySettings),
                PowerDisplaySettings.ModuleName);
        }
        catch (Exception ex)
        {
            Logger.LogError($"[Settings] Failed to save LinkedLevelsActive: {ex.Message}");
        }
    }

    /// <summary>
    /// Persist the linked-brightness exclusion set to settings.json. Called from
    /// <c>SetMonitorExcludedFromSync</c> in <c>MainViewModel.LinkedBrightness.cs</c> after the
    /// runtime <c>_excludedMonitorIds</c> set has been mutated.
    /// </summary>
    private void SaveExcludedMonitorIds()
    {
        try
        {
            var settings = _settingsUtils.GetSettingsOrDefault<PowerDisplaySettings>(PowerDisplaySettings.ModuleName);
            settings.Properties.ExcludedFromSyncMonitorIds.Clear();
            settings.Properties.ExcludedFromSyncMonitorIds.AddRange(_excludedMonitorIds);

            _settingsUtils.SaveSettings(
                System.Text.Json.JsonSerializer.Serialize(settings, AppJsonContext.Default.PowerDisplaySettings),
                PowerDisplaySettings.ModuleName);
        }
        catch (Exception ex)
        {
            Logger.LogError($"[Settings] Failed to save ExcludedFromSyncMonitorIds: {ex.Message}");
        }
    }

    /// <summary>
    /// Queues an absolute write of <paramref name="savedValue"/> onto the monitor.
    /// </summary>
    /// <remarks>
    /// The write is unconditional. A restore used to be skipped when the saved value already equalled
    /// the value the UI was showing, but that value is only an observation when the discovery-time VCP
    /// read succeeded. Otherwise it is a placeholder — 50 brightness from
    /// <c>MonitorDiscoveryHelper</c>, or <c>Monitor</c>'s never-read backing-field defaults of 50
    /// contrast, 50 volume and <c>0x05</c> color temperature — and a saved value that happened to match
    /// one of those silently dropped the restore.
    /// </remarks>
    private static void TryRestore(
        List<Task> tasks,
        int? savedValue,
        bool isVisible,
        Func<int, Task> setter)
    {
        if (savedValue.HasValue && isVisible)
        {
            tasks.Add(setter(savedValue.Value));
        }
    }

    /// <summary>
    /// Apply settings changes from Settings UI (IPC event handler entry point)
    /// Only applies UI configuration changes. Hardware parameter changes (e.g., color temperature)
    /// should be triggered via custom actions to avoid unwanted side effects when non-hardware
    /// settings (like RestoreSettingsOnStartup) are changed.
    /// </summary>
    public void ApplySettingsFromUI()
    {
        try
        {
            // Rebuild monitor list with updated hidden monitor settings
            // UpdateMonitorList already handles filtering hidden monitors
            UpdateMonitorList(_monitorManager.Monitors);

            // Reload UI display settings first (includes custom VCP mappings)
            // Must be loaded before ApplyUIConfiguration so names are available for UI refresh
            LoadUIDisplaySettings();

            // Apply UI configuration changes only (feature visibility toggles, etc.)
            // Hardware parameters (brightness, color temperature) are applied via custom actions
            var settings = _settingsUtils.GetSettingsOrDefault<PowerDisplaySettings>(PowerDisplaySettings.ModuleName);
            ApplyUIConfiguration(settings);

            // Push the toggle to the DDC/CI controller so the next refresh / hot-plug
            // discovery picks it up. The value is also re-read inside InitializeAsync /
            // RefreshMonitorsAsync, so this is a no-op-safe redundant push.
            _monitorManager.SetMaxCompatibilityMode(settings.Properties.MaxCompatibilityMode);

            // Reload profiles in case they were added/updated/deleted in Settings UI.
            _ = ReloadProfilesAsync(_cancellationTokenSource.Token);

            // Notify MonitorViewModels to refresh their custom VCP name displays
            foreach (var monitor in Monitors)
            {
                monitor.RefreshCustomVcpNames();
                monitor.RefreshMouseWheelIncrement();
            }
        }
        catch (Exception ex)
        {
            Logger.LogError($"[Settings] Failed to apply settings from UI: {ex.Message}");
        }
    }

    /// <summary>
    /// Apply UI-only configuration changes (feature visibility toggles)
    /// Synchronous, lightweight operation
    /// </summary>
    private void ApplyUIConfiguration(PowerDisplaySettings settings)
    {
        try
        {
            foreach (var monitorVm in Monitors)
            {
                ApplyFeatureVisibility(monitorVm, settings);
            }

            // Trigger UI refresh
            UIRefreshRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Logger.LogError($"[Settings] Failed to apply UI configuration: {ex.Message}");
        }
    }

    /// <summary>
    /// Loads the saved profiles and returns the valid profile with the given id, or null (logging a
    /// warning under <paramref name="logPrefix"/>) when it is missing or invalid.
    /// </summary>
    private static async Task<PowerDisplayProfile?> LoadValidProfileByIdAsync(
        int profileId,
        string logPrefix,
        CancellationToken cancellationToken = default)
    {
        var profile = (await ProfileHelper.LoadProfilesAsync(cancellationToken)).GetById(profileId);
        if (profile == null || !profile.IsValid())
        {
            Logger.LogWarning($"{logPrefix} Profile id {profileId} not found or invalid");
            return null;
        }

        return profile;
    }

    /// <summary>
    /// Apply profile by id (called via Named Pipe from Settings UI). Preserves GUI behavior;
    /// only the lookup key changed from name to the stable id.
    /// </summary>
    /// <param name="profileId">The stable id of the profile to apply.</param>
    public async Task ApplyProfileByIdAsync(int profileId)
    {
        try
        {
            Logger.LogInfo($"[Profile] Applying profile by id: {profileId}");

            var profile = await LoadValidProfileByIdAsync(
                profileId,
                "[Profile]",
                _cancellationTokenSource.Token);
            if (profile == null)
            {
                return;
            }

            await ApplyProfileAsync(profile.MonitorSettings);
            Logger.LogInfo($"[Profile] Successfully applied profile id: {profileId}");
        }
        catch (Exception ex)
        {
            Logger.LogError($"[Profile] Failed to apply profile id {profileId}: {ex.Message}");
        }
    }

    /// <summary>
    /// Applies a saved profile by id for the CLI/IPC path (best-effort). Loads the profile and,
    /// when found, awaits the shared GUI <see cref="ApplyProfileAsync"/> path. Per-setting hardware
    /// outcomes are not surfaced: profile application remains best-effort, and the returned name
    /// only confirms that the profile was resolved and processed. It is returned so the IPC handler
    /// can report it directly, without a second <c>LoadProfiles</c> call that would re-read the file
    /// and could observe a renamed/deleted/different profile than the one just applied.
    /// </summary>
    /// <param name="profileId">The id of the profile to apply.</param>
    /// <param name="ct">Cancellation token; observed before the writes begin.</param>
    /// <returns>
    /// The resolved profile's name after best-effort processing; <see langword="null"/> when the
    /// profile id is unknown or invalid. This does not attest that any hardware write succeeded.
    /// The IPC handler maps <see langword="null"/> to ARGUMENT_ERROR / exit code 7.
    /// </returns>
    public async Task<string?> ApplyProfileForCliAsync(int profileId, CancellationToken ct = default)
    {
        try
        {
            Logger.LogInfo($"[Profile] Applying profile for CLI: id {profileId}");

            var profile = await LoadValidProfileByIdAsync(profileId, "[Profile] CLI", ct);
            if (profile == null)
            {
                return null;
            }

            ct.ThrowIfCancellationRequested();

            await ApplyProfileAsync(profile.MonitorSettings);
            Logger.LogInfo($"[Profile] Completed applying profile for CLI: id {profileId}");
            return profile.Name;
        }
        catch (Exception ex)
        {
            Logger.LogError($"[Profile] Failed to apply profile for CLI id {profileId}: {ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// Handle theme change from LightSwitch by applying the appropriate profile.
    /// Called from App.xaml.cs when LightSwitch theme events are received.
    /// </summary>
    /// <param name="isLightMode">Whether the theme changed to light mode.</param>
    public void ApplyLightSwitchProfile(bool isLightMode)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var profileId = LightSwitchService.GetProfileIdForTheme(isLightMode);
                if (profileId is null)
                {
                    return;
                }

                Logger.LogInfo($"[LightSwitch Integration] Applying profile id: {profileId.Value}");

                var profile = await LoadValidProfileByIdAsync(
                    profileId.Value,
                    "[LightSwitch Integration]",
                    _cancellationTokenSource.Token);
                if (profile == null)
                {
                    return;
                }

                // Apply the profile - need to dispatch to UI thread since MonitorViewModels are UI-bound
                var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                if (!_dispatcherQueue.TryEnqueue(
                    () => _ = ApplyProfileAndCompleteAsync(profile.MonitorSettings, tcs)))
                {
                    Logger.LogError($"[LightSwitch Integration] Failed to enqueue profile application to UI thread");
                    return;
                }

                await tcs.Task;
            }
            catch (Exception ex)
            {
                Logger.LogError($"[LightSwitch Integration] Failed to apply profile: {ex.GetType().Name}: {ex.Message}");
                if (ex.InnerException != null)
                {
                    Logger.LogError($"[LightSwitch Integration] Inner exception: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}");
                }
            }
        });
    }

    /// <summary>
    /// Helper method to apply profile and signal completion.
    /// </summary>
    private async Task ApplyProfileAndCompleteAsync(List<ProfileMonitorSetting> monitorSettings, TaskCompletionSource<bool> tcs)
    {
        try
        {
            await ApplyProfileAsync(monitorSettings);
            tcs.SetResult(true);
        }
        catch (Exception ex)
        {
            tcs.SetException(ex);
        }
    }

    /// <summary>
    /// Apply profile settings to monitors. Profiles are per-monitor snapshots, so applying one
    /// turns off linked brightness before writing individual monitor values.
    /// <para>
    /// This method is the GUI code path. It is preserved exactly as-is: settings are dispatched
    /// in parallel via <c>Task.WhenAll</c> and no per-setting outcome is captured. All existing
    /// callers (<see cref="ApplyProfileByIdAsync"/>, <see cref="ApplyProfileAndCompleteAsync"/>)
    /// continue to call this overload.
    /// </para>
    /// </summary>
    private async Task ApplyProfileAsync(List<ProfileMonitorSetting> monitorSettings)
    {
        if (LinkedLevelsActive)
        {
            Logger.LogInfo("[Profile] Disabling linked brightness before applying per-monitor profile values");
            LinkedLevelsActive = false;
        }

        var updateTasks = new List<Task>();

        foreach (var setting in monitorSettings)
        {
            // Find monitor by Id (unique identifier)
            var monitorVm = Monitors.FirstOrDefault(m => MonitorIdComparer.Equal(m.Id, setting.MonitorId));

            if (monitorVm == null)
            {
                continue;
            }

            // Apply brightness if included in profile
            TryRestore(updateTasks, setting.Brightness, monitorVm.ShowBrightness, monitorVm.SetBrightnessAsync);

            // Apply contrast if supported and value provided
            TryRestore(updateTasks, setting.Contrast, monitorVm.ShowContrast, monitorVm.SetContrastAsync);

            // Apply volume if supported and value provided
            TryRestore(updateTasks, setting.Volume, monitorVm.ShowVolume, monitorVm.SetVolumeAsync);

            // Apply color temperature if included in profile
            TryRestore(updateTasks, setting.ColorTemperatureVcp, monitorVm.ShowColorTemperature, monitorVm.SetColorTemperatureAsync);
        }

        // Wait for all updates to complete
        if (updateTasks.Count > 0)
        {
            await Task.WhenAll(updateTasks);
        }
    }

    /// <summary>
    /// Restore monitor settings from state file - ONLY called at startup when RestoreSettingsOnStartup is enabled.
    /// Writes every saved value the monitor exposes a control for.
    /// </summary>
    public async Task RestoreMonitorSettingsAsync()
    {
        try
        {
            IsLoading = true;
            var updateTasks = new List<Task>();

            foreach (var monitorVm in Monitors)
            {
                var savedState = _stateManager.GetMonitorParameters(monitorVm.Id);
                if (!savedState.HasValue)
                {
                    continue;
                }

                var (brightness, colorTemp, contrast, volume, refreshRate) = savedState.Value;

                TryRestore(updateTasks, brightness, monitorVm.ShowBrightness, monitorVm.SetBrightnessAsync);
                TryRestore(updateTasks, colorTemp, monitorVm.ShowColorTemperature, monitorVm.SetColorTemperatureAsync);
                TryRestore(updateTasks, contrast, monitorVm.ShowContrast, monitorVm.SetContrastAsync);
                TryRestore(updateTasks, volume, monitorVm.ShowVolume, monitorVm.SetVolumeAsync);
                TryRestore(updateTasks, refreshRate, monitorVm.ShowRefreshRate, monitorVm.SetRefreshRateAsync);
            }

            if (updateTasks.Count > 0)
            {
                await Task.WhenAll(updateTasks);
            }
        }
        catch (Exception ex)
        {
            Logger.LogError($"[RestoreMonitorSettings] Failed: {ex.Message}");
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// Apply feature visibility settings to a monitor ViewModel.
    /// Only shows features that are both enabled by user AND supported by hardware.
    /// </summary>
    private void ApplyFeatureVisibility(MonitorViewModel monitorVm, PowerDisplaySettings settings)
    {
        var monitorSettings = settings.Properties.Monitors.FirstOrDefault(m =>
            MonitorIdComparer.Equal(m.Id, monitorVm.Id));

        if (monitorSettings != null)
        {
            // Only show features that are both enabled by user AND supported by hardware
            monitorVm.ShowContrast = monitorSettings.EnableContrast && monitorVm.SupportsContrast;
            monitorVm.ShowVolume = monitorSettings.EnableVolume && monitorVm.SupportsVolume;
            monitorVm.ShowInputSource = monitorSettings.EnableInputSource && monitorVm.SupportsInputSource;
            monitorVm.ShowRotation = monitorSettings.EnableRotation;
            monitorVm.IsRefreshRateEnabled = monitorSettings.EnableRefreshRate;
            monitorVm.ShowColorTemperature = monitorSettings.EnableColorTemperature && monitorVm.SupportsColorTemperature;
            monitorVm.ShowPowerState = monitorSettings.EnablePowerState && monitorVm.SupportsPowerState;
        }
    }

    /// <summary>
    /// Thread-safe save method that can be called from background threads.
    /// Does not access UI collections or update UI properties.
    /// </summary>
    public void SaveMonitorSettingDirect(string monitorId, string property, int value)
    {
        try
        {
            // This is thread-safe - _stateManager has internal locking
            // No UI thread operations, no ObservableCollection access
            _stateManager.UpdateMonitorParameter(monitorId, property, value);
        }
        catch (Exception ex)
        {
            // Only log, don't update UI from background thread
            Logger.LogError($"Failed to queue setting save for monitorId '{monitorId}': {ex.Message}");
        }
    }

    /// <summary>
    /// Save monitor information to settings.json for Settings UI to read
    /// </summary>
    private void SaveMonitorsToSettings()
    {
        try
        {
            // Load current settings to preserve user preferences (including IsHidden)
            var settings = _settingsUtils.GetSettingsOrDefault<PowerDisplaySettings>(PowerDisplaySettings.ModuleName);

            // Create lookup of existing monitors by Id to preserve settings
            // Filter out monitors with empty IDs to avoid dictionary key collision errors
            var existingMonitorSettings = settings.Properties.Monitors
                .Where(m => !string.IsNullOrEmpty(m.Id))
                .GroupBy(m => m.Id, MonitorIdComparer.Instance)
                .ToDictionary(g => g.Key, g => g.First(), MonitorIdComparer.Instance);

            // Build monitor list using Settings UI's MonitorInfo model
            // Only include monitors with valid (non-empty) IDs to auto-fix corrupted settings
            var monitors = new List<Microsoft.PowerToys.Settings.UI.Library.MonitorInfo>();

            foreach (var vm in Monitors)
            {
                // Skip monitors with empty IDs - they are invalid and would cause issues
                if (string.IsNullOrEmpty(vm.Id))
                {
                    Logger.LogWarning($"[SaveMonitors] Skipping monitor '{vm.Name}' with empty Id");
                    continue;
                }

                var monitorInfo = CreateMonitorInfo(vm);
                ApplyPreservedUserSettings(monitorInfo, existingMonitorSettings);
                monitors.Add(monitorInfo);
            }

            // One-shot upgrade migration: PowerDisplay versions before PR #47712 wrote
            // monitor Ids as "{Source}_{EdidId}_{MonitorNumber}". Partition the on-disk
            // entries into legacy + keep, copy preferences from any legacy entry onto the
            // matching DevicePath-based monitor (strict (EdidId, MonitorNumber) match), and
            // feed only the keep set into the retention pass so a stale Id never lingers.
            var legacyEntries = new List<Microsoft.PowerToys.Settings.UI.Library.MonitorInfo>();
            var retentionInput = new List<Microsoft.PowerToys.Settings.UI.Library.MonitorInfo>();
            foreach (var m in settings.Properties.Monitors)
            {
                (MonitorIdentity.IsLegacyId(m.Id) ? legacyEntries : retentionInput).Add(m);
            }

            // Use the original discovery candidates (kept separate from the live monitor list) so
            // a topology reorder or monitor drop during startup refresh cannot swap or delete saved
            // preferences during one-shot legacy ID migration.
            var migrationCandidates = _monitorManager.DiscoveryMigrationCandidates;
            var migratedRetainedIds = new HashSet<string>(MonitorIdComparer.Instance);

            foreach (var legacy in legacyEntries)
            {
                var newId = MonitorIdMigrator.MatchNewId(legacy.Id, migrationCandidates);
                if (newId is null)
                {
                    Logger.LogWarning(
                        $"[LegacyMigration] Dropping settings entry '{legacy.Id}': no current monitor with matching EdidId+MonitorNumber.");
                    continue;
                }

                // If the target already has a new-format entry on disk, ApplyPreservedUserSettings
                // has restored those preferences just above — do not let the legacy entry overwrite
                // them (this happens when a user upgraded pre-#47712 → #47712 → this PR and customized
                // preferences during the #47712 phase).
                if (existingMonitorSettings.ContainsKey(newId))
                {
                    continue;
                }

                var target = monitors.FirstOrDefault(m => MonitorIdComparer.Equal(m.Id, newId));
                if (target != null)
                {
                    CopyUserFlags(target, legacy);
                }
                else if (migratedRetainedIds.Add(newId))
                {
                    // The monitor was discovered during startup but dropped before SaveMonitorsToSettings
                    // ran; migrate its preferences under the stable DevicePath Id into retentionInput so
                    // settings.json preserves them instead of dropping the legacy entry.
                    legacy.Id = newId;
                    legacy.MonitorNumber = 0;
                    legacy.LastSeenUtc = _clock.UtcNow;
                    retentionInput.Add(legacy);
                }
            }

            // Replace the manually-built `monitors` list with the rebuilt list that
            // applies the 30-day retention rule for non-hidden disconnected monitors.
            monitors = MonitorSettingsRebuilder.Rebuild(
                currentlyDiscovered: monitors,
                existing: retentionInput,
                clock: _clock,
                retentionDays: PowerDisplaySettings.MonitorEntryRetentionDays);

            // Refresh MonitorNumber across both visible and hidden active monitors by ID without
            // altering user visibility/feature flags, and clear colliding numbers on inactive retained rows.
            MonitorSettingsRebuilder.SyncMonitorNumbers(
                monitors,
                _monitorManager.Monitors.Select(m => (m.Id, m.MonitorNumber)));

            // Update monitors list
            settings.Properties.Monitors.Clear();
            settings.Properties.Monitors.AddRange(monitors);

            // Save back to settings.json using source-generated context for AOT
            _settingsUtils.SaveSettings(
                System.Text.Json.JsonSerializer.Serialize(settings, AppJsonContext.Default.PowerDisplaySettings),
                PowerDisplaySettings.ModuleName);

            // Signal Settings UI that monitor list has been updated
            SignalMonitorsRefreshEvent();
        }
        catch (Exception ex)
        {
            Logger.LogError($"Failed to save monitors to settings.json: {ex.Message}");
        }
    }

    /// <summary>
    /// Create MonitorInfo object from MonitorViewModel
    /// </summary>
    private Microsoft.PowerToys.Settings.UI.Library.MonitorInfo CreateMonitorInfo(MonitorViewModel vm)
    {
        // Validate monitor Id - this should never be empty for properly discovered monitors
        if (string.IsNullOrEmpty(vm.Id))
        {
            Logger.LogWarning($"[CreateMonitorInfo] Monitor '{vm.Name}' has empty Id - this may cause issues with Settings UI");
        }

        var monitorInfo = new Microsoft.PowerToys.Settings.UI.Library.MonitorInfo
        {
            Name = vm.Name,
            Id = vm.Id,
            CommunicationMethod = vm.CommunicationMethod,
            CurrentBrightness = vm.Brightness,
            ColorTemperatureVcp = vm.ColorTemperature,
            CapabilitiesRaw = vm.CapabilitiesRaw,
            VcpCodesFormatted = vm.VcpCapabilitiesInfo?.GetSortedVcpCodes()
                .Select(info => FormatVcpCodeForDisplay(info.Code, info))
                .ToList() ?? new List<Microsoft.PowerToys.Settings.UI.Library.VcpCodeDisplayInfo>(),

            // Infer support flags from VCP capabilities
            // VCP 0x12 (18) = Contrast, 0x14 (20) = Color Temperature, 0x60 (96) = Input Source, 0x62 (98) = Volume, 0xD6 (214) = Power Mode
            SupportsContrast = vm.VcpCapabilitiesInfo?.SupportedVcpCodes.ContainsKey(0x12) ?? false,
            SupportsColorTemperature = vm.VcpCapabilitiesInfo?.SupportedVcpCodes.ContainsKey(0x14) ?? false,
            SupportsInputSource = vm.VcpCapabilitiesInfo?.SupportedVcpCodes.ContainsKey(0x60) ?? false,
            SupportsVolume = vm.VcpCapabilitiesInfo?.SupportedVcpCodes.ContainsKey(0x62) ?? false,
            SupportsPowerState = vm.VcpCapabilitiesInfo?.SupportedVcpCodes.ContainsKey(0xD6) ?? false,
            SupportsRefreshRate = vm.SupportsRefreshRate,

            // Default Enable* for new monitors (first-time setup):
            // - Contrast / Volume: enabled if the monitor advertises the VCP code (low-risk features).
            // - InputSource / ColorTemperature / PowerState: always disabled by default. These can leave
            //   the monitor in a state recoverable only via physical buttons; users opt-in via the
            //   Settings UI checkbox, which raises a confirmation dialog (HandleDangerousFeatureClickAsync).
            // - RefreshRate: disabled by default; users opt in via the Settings UI checkbox. Once
            //   enabled, the flyout hides it unless the current mode offers more than one rate and
            //   the display source is verified and not shared, so the preference survives resolution
            //   and topology changes.
            // ApplyPreservedUserSettings will override these with saved user preferences if they exist.
            EnableContrast = vm.VcpCapabilitiesInfo?.SupportedVcpCodes.ContainsKey(0x12) ?? false,
            EnableVolume = vm.VcpCapabilitiesInfo?.SupportedVcpCodes.ContainsKey(0x62) ?? false,
            EnableInputSource = false,
            EnableColorTemperature = false,
            EnablePowerState = false,
            EnableRefreshRate = false,

            // Monitor number for display name formatting
            MonitorNumber = vm.MonitorNumber,
            LastSeenUtc = _clock.UtcNow,
        };

        return monitorInfo;
    }

    /// <summary>
    /// Apply preserved user settings from existing monitor settings
    /// </summary>
    private static void ApplyPreservedUserSettings(
        Microsoft.PowerToys.Settings.UI.Library.MonitorInfo monitorInfo,
        Dictionary<string, Microsoft.PowerToys.Settings.UI.Library.MonitorInfo> existingSettings)
    {
        if (existingSettings.TryGetValue(monitorInfo.Id, out var existingMonitor))
        {
            CopyUserFlags(monitorInfo, existingMonitor);
        }
    }

    /// <summary>
    /// Copy the user-managed flags (IsHidden + Enable*) from <paramref name="source"/>
    /// onto <paramref name="target"/>. Shared by the regular new-format restore path
    /// (<see cref="ApplyPreservedUserSettings"/>) and the one-shot legacy-Id migration
    /// so the field list stays in one place.
    /// </summary>
    private static void CopyUserFlags(
        Microsoft.PowerToys.Settings.UI.Library.MonitorInfo target,
        Microsoft.PowerToys.Settings.UI.Library.MonitorInfo source)
    {
        target.IsHidden = source.IsHidden;
        target.EnableContrast = source.EnableContrast;
        target.EnableVolume = source.EnableVolume;
        target.EnableInputSource = source.EnableInputSource;
        target.EnableRotation = source.EnableRotation;
        target.EnableColorTemperature = source.EnableColorTemperature;
        target.EnablePowerState = source.EnablePowerState;
        target.EnableRefreshRate = source.EnableRefreshRate;
    }

    /// <summary>
    /// Companion one-shot migration for the two side files that
    /// <see cref="SaveMonitorsToSettings"/> does not touch:
    /// <c>profiles.json</c> (user-saved presets) and <c>monitor_state.json</c>
    /// (last-known hardware state used by <c>RestoreSettingsOnStartup</c>).
    /// Invoked from the first successful discovery; on subsequent runs every entry is
    /// already in new-format and the filters short-circuit.
    /// </summary>
    private async Task MigrateLegacySideFilesAsync(
        List<(string Id, int MonitorNumber)> discovered,
        CancellationToken cancellationToken)
    {
        PowerDisplayProfiles? migratedProfiles = null;
        var profilesChanged = false;

        try
        {
            await RunProfileOperationAsync(
                async token =>
                {
                    PowerDisplayProfiles? loadedProfiles = null;
                    profilesChanged = await ProfileHelper.UpdateProfilesAsync(
                        profiles =>
                        {
                            var changed = ProfileMigration.Migrate(profiles, discovered);
                            loadedProfiles = profiles;
                            return changed;
                        },
                        token);
                    token.ThrowIfCancellationRequested();

                    if (loadedProfiles is null)
                    {
                        throw new InvalidOperationException("Profile update completed without loaded profiles.");
                    }

                    migratedProfiles = loadedProfiles;
                    ReplaceProfiles(loadedProfiles);
                },
                cancellationToken);

            if (profilesChanged)
            {
                Logger.LogInfo("[LegacyMigration] profiles.json updated with stable profile and monitor ids.");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            Logger.LogError($"[LegacyMigration] Failed to migrate profiles.json: {ex.Message}");
            await ReloadProfilesAsync(cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }
        }

        if (migratedProfiles is not null)
        {
            LightSwitchService.MigrateLegacyProfileReferences(migratedProfiles);
        }

        if (discovered.Count == 0)
        {
            return;
        }

        try
        {
            await Task.Run(
                () => _stateManager.MigrateLegacyKeys(discovered),
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            Logger.LogError($"[LegacyMigration] Failed to migrate monitor_state.json: {ex.Message}");
        }
    }

    /// <summary>
    /// Signal Settings UI that the monitor list has been refreshed
    /// </summary>
    private void SignalMonitorsRefreshEvent()
    {
        EventHelper.SignalEvent(Constants.RefreshPowerDisplayMonitorsEvent());
    }

    /// <summary>
    /// Format VCP code information for display in Settings UI
    /// </summary>
    private Microsoft.PowerToys.Settings.UI.Library.VcpCodeDisplayInfo FormatVcpCodeForDisplay(byte code, VcpCodeInfo info)
    {
        var result = new Microsoft.PowerToys.Settings.UI.Library.VcpCodeDisplayInfo
        {
            Code = info.FormattedCode,
            Title = info.FormattedTitle,
        };

        if (info.IsContinuous)
        {
            result.Values = "Continuous range";
            result.HasValues = true;
        }
        else if (info.HasDiscreteValues)
        {
            var formattedValues = info.SupportedValues
                .Select(v => Common.Utils.VcpNames.GetFormattedValueName(code, v))
                .ToList();
            result.Values = $"Values: {string.Join(", ", formattedValues)}";
            result.HasValues = true;

            // Populate value list for Settings UI ComboBox
            // Store raw name (without formatting) so Settings UI can format it consistently
            result.ValueList.AddRange(info.SupportedValues
                .Select(v => new Microsoft.PowerToys.Settings.UI.Library.VcpValueInfo
                {
                    Value = $"0x{v:X2}",
                    Name = Common.Utils.VcpNames.GetValueName(code, v),
                }));
        }
        else
        {
            result.HasValues = false;
        }

        return result;
    }

    /// <summary>
    /// Send settings telemetry event (triggered by Runner via send_settings_telemetry())
    /// </summary>
    public void SendSettingsTelemetry()
    {
        try
        {
            // Load current settings to get hotkey and tray icon status
            var settings = _settingsUtils.GetSettingsOrDefault<PowerDisplaySettings>(PowerDisplaySettings.ModuleName);

            var telemetryEvent = new PowerDisplaySettingsTelemetryEvent
            {
                HotkeyEnabled = settings.Properties.ActivationShortcut?.IsValid() ?? false,
                TrayIconEnabled = settings.Properties.ShowSystemTrayIcon,
                MonitorCount = Monitors.Count,
                ProfileCount = Profiles.Count,
            };

            PowerToysTelemetry.Log.WriteEvent(telemetryEvent);
        }
        catch (Exception ex)
        {
            Logger.LogError($"[Telemetry] Failed to send settings telemetry: {ex.Message}");
        }
    }
}
