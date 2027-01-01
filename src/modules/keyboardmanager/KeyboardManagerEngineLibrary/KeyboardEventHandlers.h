#pragma once

#include <functional>
#include <optional>
#include <common/hooks/LowlevelKeyboardEvent.h>
#include "State.h"

namespace KeyboardManagerInput
{
    class InputInterface;
}

namespace KeyboardEventHandlers
{
    namespace ProgramLauncher
    {
        // Override only the OS launch boundary, after path resolution and already-running actions.
        // Unit tests can launch isolated targets without requiring an interactive Explorer shell.
        using LaunchCallback = std::function<void(const std::wstring&, const std::wstring&, const std::wstring&)>;

        // Override the low-level OS launch and post-launch hide calls while keeping production
        // show-command computation, elevation/shell routing, and post-launch hide logic intact.
        struct LaunchOperations
        {
            std::function<HANDLE(const std::wstring&, const std::wstring&, const wchar_t*, int, DWORD*)> runElevated{};
            std::function<bool(const std::wstring&, const std::wstring&, const std::wstring&, int)> runNonElevatedExplorer{};
            std::function<bool(const std::wstring&, const std::wstring&, DWORD*, const wchar_t*, int)> runNonElevatedProcess{};
            std::function<HANDLE(const std::wstring&, const std::wstring&, const wchar_t*, int)> runAsDifferentUser{};
            std::function<void(DWORD, const std::wstring&)> hideProgram{};
        };

        constexpr int GetShowWindowCommand(Shortcut::StartWindowType startWindowType) noexcept
        {
            switch (startWindowType)
            {
            case Shortcut::StartWindowType::Hidden:
                return SW_HIDE;
            case Shortcut::StartWindowType::Minimized:
                return SW_SHOWMINNOACTIVE;
            case Shortcut::StartWindowType::Maximized:
                return SW_SHOWMAXIMIZED;
            case Shortcut::StartWindowType::Normal:
            default:
                return SW_SHOWNORMAL;
            }
        }

        constexpr bool ShouldUseExplorerShell(Shortcut::StartWindowType startWindowType) noexcept
        {
            return startWindowType != Shortcut::StartWindowType::Hidden;
        }

        constexpr bool ShouldHideWindowAfterLaunch(Shortcut::StartWindowType startWindowType) noexcept
        {
            return startWindowType == Shortcut::StartWindowType::Hidden;
        }

        std::optional<std::wstring> ExpandAndGetAbsolutePath(const std::wstring& value);

        std::wstring GetWorkingDirectory(const std::wstring& filePath, const std::wstring& configuredDirectory);
    }

    struct ResetChordsResults
    {
        bool CurrentKeyIsModifierKey;
        bool AnyChordStarted;
    };

    // Runs every remap handler on one hook event, in priority order, and returns 1 to suppress the
    // event. This is the whole chain the engine's hook uses (KeyboardManager::HandleKeyboardHookEvent
    // adds only its settings-loading and editor-open checks); the unit tests call it too.
    // `shortcutsAllowed` false keeps a new shortcut from starting; a shortcut that is already invoked is
    // still handled (see ProfileSwapGate::HandleFunction).
    intptr_t HandleRemapEvent(KeyboardManagerInput::InputInterface& ii, LowlevelKeyboardEvent* data, State& state, bool shortcutsAllowed) noexcept;

    // Function to handle a single key remap
    intptr_t HandleSingleKeyRemapEvent(KeyboardManagerInput::InputInterface& ii, LowlevelKeyboardEvent* data, State& state) noexcept;

    // Function to handle an "Alone" single key remap (dual-key / Karabiner to_if_alone): applies the
    // remapped action only when the source key is tapped alone; in combination the original key passes
    // through. Must run before HandleSingleKeyRemapEvent in the hook dispatch chain.
    intptr_t HandleSingleKeyAloneRemapEvent(KeyboardManagerInput::InputInterface& ii, LowlevelKeyboardEvent* data, State& state) noexcept;

    // Promote every currently-pending ("tap candidate") "Alone" key into a started combination by
    // injecting its original key-down as a real key/modifier, so in-combination behavior works (e.g.
    // Right Ctrl acting as Ctrl for Ctrl+H, Ctrl+Click or Ctrl+Wheel). Shared by the keyboard
    // combination path (another key was pressed) and the low-level mouse hook (a click/scroll while an
    // alone key is held). `exceptKey` is left pending (used to skip the alone key's own auto-repeat);
    // pass 0 to promote all pending keys.
    void PromotePendingAloneKeysToCombination(KeyboardManagerInput::InputInterface& ii, State& state, DWORD exceptKey = 0) noexcept;

    // Append a key event that re-injects an "Alone" key's ORIGINAL (source) key while preserving its
    // numpad origin. Alone keys are tracked by the numpad-origin-encoded value of
    // `LowlevelKeyboardEvent::vkCode` (see EncodeKeyNumpadOrigin), whose marker rides in bit 31; a bare
    // `WORD` cast would drop it and re-inject e.g. a NumLock-off numpad navigation key as its extended
    // (arrow-cluster) twin. Exposed for unit testing.
    void AppendAloneSourceKeyEvent(std::vector<INPUT>& keyEventList, DWORD encodedKey, bool keyUp) noexcept;

    /* This feature has not been enabled (code from proof of concept stage)
        // Function to change a key's behavior from toggle to modifier
        __declspec(dllexport) intptr_t HandleSingleKeyToggleToModEvent(InputInterface& ii, LowlevelKeyboardEvent* data, State& state) noexcept;
    */

    // Function to handle a shortcut remap. With `allowNewShortcut` false no shortcut that is not
    // invoked yet can start; one that is already invoked is handled as usual (its repeats, its
    // key-ups, and the hand-over to another shortcut with the same modifiers).
    intptr_t HandleShortcutRemapEvent(KeyboardManagerInput::InputInterface& ii, LowlevelKeyboardEvent* data, State& state, const std::optional<std::wstring>& activatedApp = std::nullopt, bool allowNewShortcut = true) noexcept;

    // Function to reset chord matching
    void ResetAllStartedChords(State& state, const std::optional<std::wstring>& activatedApp);

    // Function to reset chord matching
    void ResetAllOtherStartedChords(State& state, const std::optional<std::wstring>& activatedApp, DWORD keyToKeep);

    std::wstring URL_encode(const std::wstring& value);

    std::wstring ConvertPathToURI(const std::wstring& filePath);

    // Function to reset chord matching if needed
    ResetChordsResults ResetChordsIfNeeded(LowlevelKeyboardEvent* data, State& state, const std::optional<std::wstring>& activatedApp);

    // Function to handle (start or show) programs for shortcuts
    void CreateOrShowProcessForShortcut(Shortcut shortcut, const ProgramLauncher::LaunchCallback& launchProgram = {}) noexcept;
    void CreateOrShowProcessForShortcut(Shortcut shortcut, const ProgramLauncher::LaunchOperations& launchOperations) noexcept;

    void CloseProcessByName(const std::wstring& fileNamePart);

    // Returns whether matching processes were found, even if none could be opened.
    bool CloseAndEndProcessesByName(const std::wstring& fileNamePart);

    namespace ProcessCloser
    {
        // Implementation details exposed for deterministic process-replacement tests.
        struct ProcessSnapshot
        {
            DWORD pid;
            FILETIME creationTime;
            std::wstring imagePath;
        };

        std::optional<ProcessSnapshot> SnapshotProcess(HANDLE process);
        // The caller keeps each identity's query handle open through this call.
        void CloseAndEndProcesses(const std::vector<ProcessSnapshot>& snapshots);
    }

    void TerminateProcessesByName(const std::wstring& fileNamePart);

    void toast(winrt::param::hstring const& message1, winrt::param::hstring const& message2) noexcept;

    // Function to help FindMainWindow
    BOOL CALLBACK EnumWindowsCallback(HWND handle, LPARAM lParam);

    // Function to help FindMainWindow
    BOOL CALLBACK EnumWindowsCallbackAllowNonVisible(HWND handle, LPARAM lParam);

    // Function to FindMainWindow
    HWND FindMainWindow(unsigned long process_id, const bool allowNonVisible);

    // Function to GetProcessIdByName
    DWORD GetProcessIdByName(const std::wstring& processName);

    // Function to GetProcessesIdByName
    std::vector<DWORD> GetProcessesIdByName(const std::wstring& processName);

    // Function to get just the file name from a fill path
    std::wstring GetFileNameFromPath(const std::wstring& fullPath);

    // Function to find and show a running program
    bool TryShowExistingProgram(DWORD pid, const std::wstring& programName);

    bool HideProgram(DWORD pid, std::wstring programName, int retryCount);

    // Function to handle an os-level shortcut remap
    intptr_t HandleOSLevelShortcutRemapEvent(KeyboardManagerInput::InputInterface& ii, LowlevelKeyboardEvent* data, State& state) noexcept;

    // Function to handle an app-specific shortcut remap
    intptr_t HandleAppSpecificShortcutRemapEvent(KeyboardManagerInput::InputInterface& ii, LowlevelKeyboardEvent* data, State& state) noexcept;

    // The two functions above with the choice whether a new shortcut may start (see
    // HandleShortcutRemapEvent). They have names of their own so that the functions above keep one
    // signature each (the unit tests bind them).
    intptr_t HandleOSLevelShortcutRemapEventGated(KeyboardManagerInput::InputInterface& ii, LowlevelKeyboardEvent* data, State& state, bool allowNewShortcut) noexcept;
    intptr_t HandleAppSpecificShortcutRemapEventGated(KeyboardManagerInput::InputInterface& ii, LowlevelKeyboardEvent* data, State& state, bool allowNewShortcut) noexcept;

    // Function to generate a unicode string in response to a single keypress
    intptr_t HandleSingleKeyToTextRemapEvent(KeyboardManagerInput::InputInterface& ii, LowlevelKeyboardEvent* data, State& state);

    // Function to ensure Ctrl/Shift/Alt modifier key state is not detected as pressed down by applications which detect keys at a lower level than hooks when it is remapped for scenarios where its required
    void ResetIfModifierKeyForLowerLevelKeyHandlers(KeyboardManagerInput::InputInterface& ii, DWORD key, DWORD target);
};
