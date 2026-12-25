#pragma once
#include <atomic>
#include <chrono>
#include <memory>
#include <mutex>
#include <string>
#include <unordered_map>

#include <common/hooks/LowlevelKeyboardEvent.h>
#include <common/utils/EventWaiter.h>
#include <keyboardmanager/common/Input.h>
#include "State.h"
#include "ProfileSwapGate.h"
#include "RemapTablesLock.h"
#include "AutoSwitchPolicy.h"
#include "RawInputKeyboardTracker.h"
#include "ProfileCycleHotkey.h"
#include "RateLimitedCount.h"
#include <mutex>

class KeyboardManager
{
public:
    // Posted to the hook thread to run ReconcileHooks.
    static const inline DWORD StartHookMessageID = WM_APP + 1;

    // Constructor
    KeyboardManager();

    ~KeyboardManager()
    {
        // Stop the settings-changed listener first and wait for any in-flight LoadSettings callback
        // to finish (it has a 500 ms retry). It is declared before the profile members below, so
        // without this join it would still be listening while those members — the maps, mutexes,
        // active/requested profile strings and hotkey/tracker pointers it reads — are destroyed in
        // reverse declaration order, letting a resuming callback touch freed state.
        settingsEventWaiter.stop();

        // Stop the worker threads first so they can't call back into a half-destroyed object.
        if (rawInputTracker)
        {
            rawInputTracker->Stop();
        }

        if (profileCycleHotkey)
        {
            profileCycleHotkey->Stop();
        }

        if (editorIsRunningEvent)
        {
            CloseHandle(editorIsRunningEvent);
        }
    }

    void StartLowlevelKeyboardHook();
    void StopLowlevelKeyboardHook();

    // Hook thread (StartHookMessageID): apply a staged profile change if no keyboard hook is installed,
    // then install or remove the keyboard/mouse hooks to match the live remap tables. A stage, or an
    // in-place reload that adds a mapping, arriving while the hook is being removed is acted on right
    // after the removal (ProfileSwapGate::ReconcileHooks). The only place hooks change while running.
    void ReconcileHooks();

    bool HasRegisteredRemappings() const;

private:
    // Returns whether there are any remappings available without waiting for settings to load
    bool HasRegisteredRemappingsUnchecked() const;

    // Install the keyboard hook if it is missing, and install or remove the mouse hook as asked.
    void InstallHooks(bool mouseHook);

    // Ask the hook thread to reconcile the hooks with the live tables (StartHookMessageID); logs a
    // failure to post, after which the hooks follow the tables only from the next reload on.
    void PostReconcileHooks() const;

    // Companion low-level mouse hook, installed alongside the keyboard hook only while "Alone"
    // (dual-key) remaps exist. It promotes a held alone key to a real modifier when a click/scroll
    // arrives, so combinations like Ctrl+Click / Ctrl+Wheel work (the keyboard hook handles the
    // key-combination case). Idle otherwise.
    void StartLowlevelMouseHook();
    void StopLowlevelMouseHook();
    void HandleMouseHookEvent() noexcept;

    // Contains the non localized module name
    std::wstring moduleName = KeyboardManagerConstants::ModuleName;

    // Low level hook handles. Installed and removed on the hook thread (ReconcileHooks; main.cpp at
    // startup and shutdown); atomic because other threads may still read them.
    static std::atomic<HHOOK> hookHandle;

    // Required for Unhook in old versions of Windows
    static HHOOK hookHandleCopy;

    // Companion low-level mouse hook handles (see StartLowlevelMouseHook).
    static std::atomic<HHOOK> mouseHookHandle;
    static HHOOK mouseHookHandleCopy;

    // Static pointer to the current KeyboardManager object required for accessing the HandleKeyboardHookEvent function in the hook procedure
    // Only global or static variables can be accessed in a hook procedure CALLBACK
    static KeyboardManager* keyboardManagerObjectPtr;

    // Variable which stores all the state information to be shared between the UI and back-end
    State state;

    // Decides when a reload that changes the active profile may replace `state`'s tables: on the hook
    // thread, at a fresh key-down while no tracked key is held. Tracked keys are those of a keyboard
    // and those injected by other programs (see ProfileSwapGate.h).
    ProfileSwapGate profileSwapGate{
        [] { return std::chrono::steady_clock::now(); },
        [](DWORD vkCode) { return (GetAsyncKeyState(static_cast<int>(vkCode)) & 0x8000) != 0; },
        [this](const std::vector<INPUT>& inputs) { inputHandler.SendVirtualInput(inputs); }
    };

    // Object of class which implements InputInterface. Required for calling library functions while enabling testing
    KeyboardManagerInput::Input inputHandler;

    // Auto reset event for waiting for settings changes. The event is signaled when settings are changed
    EventWaiter settingsEventWaiter;

    std::atomic_bool loadingSettings = false;

    // Guards `state`'s tables between the hook thread and a reload. The hooks wait for a reload
    // (bounded) instead of passing the event through; see RemapTablesLock.
    RemapTablesLock remappingsLock;

    HANDLE editorIsRunningEvent = nullptr;

    // Detects which physical keyboard is being typed on, for per-keyboard profile auto-switching.
    std::unique_ptr<RawInputKeyboardTracker> rawInputTracker;

    // Global hotkey that cycles through the profiles (definition in deviceProfiles.json).
    std::unique_ptr<ProfileCycleHotkey> profileCycleHotkey;

    // Whether the last deviceProfiles.json that was read held a cycle hotkey that was refused
    // (ProfileCycleHotkey::ParseHotkey), so that the warning is logged once and not on every reload.
    // Used by LoadDeviceProfiles only: the constructor, then the settings thread.
    bool cycleHotkeyRefusalLogged = false;

    // Whether the last LoadDeviceProfiles left the tracker reading key-downs (auto-switch on and at
    // least one keyboard assigned). Used by LoadDeviceProfiles only, like the flag above.
    bool trackingKeys = false;

    // Serializes profile switches (tracker thread and hotkey thread both call SwitchActiveProfile).
    std::mutex switchProfileMutex;

    // Called (on the tracker thread) for each raw keyboard event.
    void OnRawKeyEvent(const RawInputKeyboardTracker::KeyEvent& keyEvent);

    // Reload the device->profile map, the auto-switch enable flag, and the cycle-hotkey
    // definition from deviceProfiles.json.
    void LoadDeviceProfiles();

    // Make the given profile active by writing settings.json + signaling the settings-changed
    // event, so the existing reload path applies it (avoids a second thread mutating `state`).
    // Returns true only when the switch was saved; the reload is requested only then.
    bool SwitchActiveProfile(const std::wstring& profile);

    // A switch to `failedProfile` failed before it reached a reload. If that switch is the request in
    // flight, the engine is still heading to the staged profile (or nowhere, when nothing is staged),
    // so requestedProfile is reset to that, as a failed reload does (OnSettingsChanged). Takes the gate
    // lock, then activeProfileMutex.
    void ResetFailedProfileRequest(const std::wstring& failedProfile);

    // Advance to the next profile in settings.json's keyboardConfigurations list (hotkey action).
    void CycleActiveProfile();

    // Number of consecutive clean keystrokes on a keyboard before its profile is auto-selected
    // (hysteresis to avoid thrashing when two keyboards are used in quick alternation).
    static constexpr int AutoSwitchThreshold = 2;

    // Auto-switch config (shared with the tracker thread; guarded).
    std::atomic_bool autoSwitchEnabled{ false };
    std::unordered_map<std::wstring, std::wstring> deviceProfileMap;
    std::mutex deviceMapMutex;

    // The profile whose tables are live in `state`. Set by the initial load and on the hook thread
    // right after a staged profile is adopted (a same-profile reload replaces tables, not the
    // profile, so it leaves this alone). Read on the tracker thread.
    std::wstring activeProfileName;
    std::mutex activeProfileMutex;

    // How long a profile is left alone after an auto-switch to it failed.
    // The pause doubles each time the same profile fails again right after its pause (whether it
    // could not be saved, its file is gone or its reload failed), up to the maximum: a file that
    // cannot be parsed fails the same way until somebody corrects it, and each try loads it twice
    // and logs the same errors. A corrected file is therefore picked up by typing on that keyboard
    // once the pause of its last failure is over, i.e. at most the maximum after that failure.
    static constexpr uint64_t FailedSwitchRetryDelayMs = 5000;
    static constexpr uint64_t MaxFailedSwitchRetryDelayMs = 60000;

    // Tracker-thread-only: when typing on a keyboard requests its profile (the count of key-downs in a
    // row, and the pause after a failed switch). Times are GetTickCount64 ticks.
    AutoSwitchPolicy autoSwitchPolicy{ AutoSwitchThreshold, FailedSwitchRetryDelayMs, MaxFailedSwitchRetryDelayMs };

    // The profile the engine is heading to but has not adopted yet: set when the tracker requests a
    // switch and when a reload stages a profile change; cleared once that profile is adopted and when a
    // same-profile reload is applied. When a reload fails it is reset to the pending stage's profile,
    // or cleared if nothing is staged (so the tracker can retry). The tracker
    // compares a keyboard's profile with this (or with activeProfileName when it is empty), which both
    // dedupes requests while a switch is in flight and lets typing on the current profile's keyboard
    // cancel a pending switch away from it. Guarded by activeProfileMutex.
    std::wstring requestedProfile;

    // Set on the settings thread when a reload failed while a switch to this profile was requested
    // and that profile is not what remains staged; the tick (GetTickCount64) is when it failed. The
    // tracker thread takes it at its next key-down and hands it to autoSwitchPolicy, which then
    // leaves the profile alone for a while. Guarded by activeProfileMutex.
    std::wstring failedReloadProfile;
    uint64_t failedReloadTick = 0;

    // Tracker-thread-only: key-downs whose keyboard could not be identified, logged as a count at
    // most once a minute (no key code or device path goes to the log; logs are part of bug reports).
    RateLimitedCount unidentifiedKeyboardCount{ 60 * 1000 };

    // Hook procedure definition
    static LRESULT CALLBACK HookProc(int nCode, WPARAM wParam, LPARAM lParam);

    // Mouse hook procedure definition (companion to HookProc for the "Alone" dual-key feature)
    static LRESULT CALLBACK MouseHookProc(int nCode, WPARAM wParam, LPARAM lParam);

    // Initial load of the settings, in place (before any hook or reload callback exists).
    void LoadSettings();

    // Settings-changed callback (settings watcher thread). Parses the configuration into a separate
    // State, then lets profileSwapGate apply it in place (same profile) or stage it (profile change).
    void OnSettingsChanged();

    // Load the active profile into a fresh State, retrying once after 500 ms if a file could not be read.
    static std::unique_ptr<State> LoadConfiguration(MappingConfiguration::LoadOutcome& outcome);

    // Hook thread, under the gate lock: make a staged configuration live and record the new profile.
    void AdoptStagedConfiguration(std::unique_ptr<State> staged);

    // Free a configuration's tables on a thread-pool thread instead of the hook thread.
    static void RetireConfiguration(std::unique_ptr<State> configuration);

    // Keys GetAsyncKeyState reports down right now (left/right modifier variants only).
    static std::vector<ProfileSwapGate::KeySnapshot> SnapshotKeysDown();

    // Function called by the hook procedure to handle the events. This is the starting point function for remapping.
    // shortcutsAllowed comes from the profile-swap gate (ProfileSwapGate::HandleFunction).
    intptr_t HandleKeyboardHookEvent(LowlevelKeyboardEvent* data, bool shortcutsAllowed) noexcept;
};
