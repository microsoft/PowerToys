#pragma once
#include "LightSwitchSettings.h"
#include <cstdint>
#include <functional>
#include <optional>
#include <utility>

// Represents runtime-only information (not saved in settings.json).
struct LightSwitchState
{
    bool isManualOverride = false;
    bool isNightLightActive = false;
    std::optional<std::uint64_t> lastEvaluatedDate;
    int effectiveLightMinutes = 0;
    int effectiveDarkMinutes = 0;
};

struct StatusSnapshot
{
    std::optional<bool> systemLight;
    std::optional<bool> appsLight;
    LightSwitchConfig config;
    bool manualOverride = false;
    bool configurationAvailable = false;
};

struct ThemeCommandResult
{
    bool success = false;
    std::wstring errorCode;
    std::wstring message;
    StatusSnapshot status;
};

// Test seams for the existing state manager's Windows and settings operations.
struct LightSwitchStateManagerDependencies
{
    std::function<bool(LightSwitchConfig&, std::wstring&)> loadSettings;
    std::function<LSTATUS(bool system, bool& light)> readTheme;
    std::function<LSTATUS(bool system, bool light)> writeTheme;
    // An unavailable registry value must not be mistaken for Night Light being off.
    std::function<std::optional<bool>()> readNightLight;
    std::function<SYSTEMTIME()> localTime;
    std::function<void(bool light)> notifyThemeChanged;
    std::function<std::pair<int, int>(const LightSwitchConfig&, const SYSTEMTIME&)> updateSunTimes;
    // Optional. Runs on every tick, including during manual overrides, so that a dark period
    // Light Switch did not start invalidates the accent color saved for its light cycle.
    std::function<void()> discardStaleColorPrevalence;
};

class LightSwitchStateManager
{
public:
    LightSwitchStateManager();
    explicit LightSwitchStateManager(LightSwitchStateManagerDependencies dependencies);

    ThemeCommandResult OnSettingsChanged();
    void OnTick();
    void OnNightLightChange();
    void SyncInitialThemeState();

    LightSwitchState GetState() const;
    StatusSnapshot GetStatusSnapshot();
    ThemeCommandResult SetTheme(bool light);
    ThemeCommandResult ToggleTheme();

private:
    LightSwitchState _state;
    mutable std::mutex _stateMutex;
    LightSwitchStateManagerDependencies _dependencies;
    LightSwitchConfig _settingsSnapshot;
    bool _hasSettingsSnapshot = false;
    bool _hasNightLightState = false;
    // Invalidated by effective configuration changes and successful manual choices.
    std::optional<bool> _pendingThemeNotification;
    std::optional<bool> _lastObservedSystemTheme;
    std::optional<bool> _lastObservedAppsTheme;
    std::optional<std::uint64_t> _lastTickTime;
    int _lastTickLightMinutes = 0;
    int _lastTickDarkMinutes = 0;

    bool LoadSettingsLocked(std::wstring& error);
    // nullopt: read failed; false: baseline established/unchanged; true: transition.
    std::optional<bool> RefreshNightLightStateLocked(const LightSwitchConfig& config);
    StatusSnapshot GetStatusSnapshotLocked(const LightSwitchConfig& config);
    void RecordThemeObservationsLocked(const StatusSnapshot& snapshot);
    void DetectExternalThemeChangeLocked(const LightSwitchConfig& config, const SYSTEMTIME& now);
    void UpdateEffectiveTimesLocked(const LightSwitchConfig& config, const SYSTEMTIME& now);
    void RecordEvaluationTimeLocked(const SYSTEMTIME& now);
    bool HasCrossedScheduleBoundaryLocked(const SYSTEMTIME& now) const;
    bool ScheduledThemeLocked(const LightSwitchConfig& config, const SYSTEMTIME& now);
    LSTATUS ApplyThemeLocked(bool light, const LightSwitchConfig& config, bool& changed, StatusSnapshot& snapshot, bool preserveUntouchedObservations = false);
    LSTATUS EvaluateAndApplyIfNeededLocked(const LightSwitchConfig& config, const SYSTEMTIME& now, StatusSnapshot* snapshot = nullptr);
    LSTATUS OnManualOverrideLocked(const LightSwitchConfig& config, const SYSTEMTIME& now, StatusSnapshot& snapshot);
    void NotifyAppliedThemeLocked(const LightSwitchConfig& config, const StatusSnapshot& snapshot);
    ThemeCommandResult CompleteCommandLocked(const LightSwitchConfig& config, const wchar_t* errorCode = L"", const std::wstring& message = L"");
    ThemeCommandResult CompleteCommandLocked(StatusSnapshot snapshot, const wchar_t* errorCode = L"", const std::wstring& message = L"");
    bool CoordinatesAreValid(const std::wstring& lat, const std::wstring& lon);
    void NotifyPowerDisplayThemeChanged(bool isLight);
};
