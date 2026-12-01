#pragma once

// What the hook thread does with a Stop message (KeyboardManager::StopLowlevelKeyboardHookWhenIdle),
// which is posted when the settings have no remapping left. Kept apart from KeyboardManager as a
// function of its inputs alone, so that the unit tests can check every combination without hooks
// or threads.
struct HookStopDecision
{
    // Remove the companion mouse hook of the "Alone" (dual-key) remaps
    bool removeMouseHook;

    // Remove the keyboard hook
    bool removeKeyboardHook;

    // The new value of KeyboardManager::hookStopPending: the removal still has to happen, and the
    // next key event posts the Stop message again once no replaced press is held
    bool stopPending;

    friend constexpr bool operator==(const HookStopDecision&, const HookStopDecision&) = default;
};

// loadingSettings: a settings load is running, so noRemappingsLoaded still stands for the settings
//   from before and may be about to change.
// noRemappingsLoaded: the settings loaded last have no remapping.
// keyboardHookInstalled: the keyboard hook is installed.
// replacedPressHeld: a press that a key sequence replaced has not ended yet
//   (SequencePressTracker::HasSuppressedPress); without the hook the rest of it would reach the app.
constexpr HookStopDecision DecideHookStop(const bool loadingSettings, const bool noRemappingsLoaded, const bool keyboardHookInstalled, const bool replacedPressHeld) noexcept
{
    // Nothing is decided while settings are being loaded: removing a hook now could remove one the
    // new settings need. The loading thread posts Start or Stop itself when it is done; should the
    // load fail instead, the next key event posts Stop again (stopPending), if there is a hook to
    // deliver one. This comes first: noRemappingsLoaded means nothing yet.
    if (loadingSettings)
    {
        return { .removeMouseHook = false, .removeKeyboardHook = false, .stopPending = keyboardHookInstalled };
    }

    // Remappings were loaded again since the message was posted.
    if (!noRemappingsLoaded)
    {
        return { .removeMouseHook = false, .removeKeyboardHook = false, .stopPending = false };
    }

    // No remapping is left, so no "Alone" remap either: the mouse hook goes now, also when the
    // keyboard hook has to wait. It suppresses nothing, so no press depends on it.
    if (!keyboardHookInstalled)
    {
        return { .removeMouseHook = true, .removeKeyboardHook = false, .stopPending = false };
    }

    // A press that a key sequence replaced is still held. Without the hook its auto-repeats and its
    // key-up would reach the app, for a key-down the app never got: the keyboard hook waits.
    if (replacedPressHeld)
    {
        return { .removeMouseHook = true, .removeKeyboardHook = false, .stopPending = true };
    }

    return { .removeMouseHook = true, .removeKeyboardHook = true, .stopPending = false };
}
