#pragma once

namespace KeyboardManagerConstants
{
    // Event name for signaling settings changes
    inline const std::wstring SettingsEventName = L"PowerToys_KeyboardManager_Event_Settings";

    inline const std::wstring EditorWindowEventName = L"PowerToys_KeyboardManager_Event_EditorWindow";

    // Name of the powertoy module.
    inline const std::wstring ModuleName = L"Keyboard Manager";

    // Name of the property use to store current active configuration.
    inline const std::wstring ActiveConfigurationSettingName = L"activeConfiguration";

    // Name of the property use to store single keyremaps.
    inline const std::wstring RemapKeysSettingName = L"remapKeys";

    // Name of the property use to store single to text keyremaps.
    inline const std::wstring RemapKeysToTextSettingName = L"remapKeysToText";

    // Name of the property use to store single keyremaps array in case of in process approach.
    inline const std::wstring InProcessRemapKeysSettingName = L"inProcess";
    // Name of the property (inside remapKeys, next to inProcess) that stores key-sequence remaps: a
    // source key -> an ORDERED list of key taps sent one after another (down+up each), stored as
    // ';'-separated VK codes, e.g. Esc -> "27;26" = tap Esc, then tap IME-Off. A separate array, not a
    // "condition" on inProcess entries, so an older PowerToys ignores it instead of reading the list
    // as a simultaneous shortcut.
    inline const std::wstring InProcessSequenceRemapKeysSettingName = L"inProcessSequence";

    // Name of the property use to store shortcut remaps.
    inline const std::wstring RemapShortcutsSettingName = L"remapShortcuts";

    // Name of the property use to store shortcut to text remaps.
    inline const std::wstring RemapShortcutsToTextSettingName = L"remapShortcutsToText";

    // Name of the property use to store shortcut to run-program remaps.
    inline const std::wstring RemapShortcutsToRunProgramSettingName = L"remapShortcutsToRunProgram";

    // Name of the property use to store global shortcut remaps array.
    inline const std::wstring GlobalRemapShortcutsSettingName = L"global";

    // Name of the property use to store app specific shortcut remaps array.
    inline const std::wstring AppSpecificRemapShortcutsSettingName = L"appSpecific";

    // Name of the property use to store original keys.
    inline const std::wstring OriginalKeysSettingName = L"originalKeys";

    // Name of the property use to store new remap keys.
    inline const std::wstring NewRemapKeysSettingName = L"newRemapKeys";

    // Name of the optional property that stores a single key remap's condition for dual-key remaps.
    // Missing/"always" -> applied unconditionally (legacy behavior); "alone" -> applied only when the
    // source key is tapped alone. Kept backward compatible: old settings files omit this field.
    inline const std::wstring RemapConditionSettingName = L"condition";
    inline const std::wstring RemapConditionAlways = L"always";
    inline const std::wstring RemapConditionAlone = L"alone";

    // Name of the property use to store new remapped string.
    inline const std::wstring NewTextSettingName = L"unicodeText";

    // Name of the property use to store runProgramStartInDir.
    inline const std::wstring RunProgramStartInDirSettingName = L"runProgramStartInDir";

    // Name of the property use to store runProgramStartInDir.
    inline const std::wstring RunProgramElevationLevelSettingName = L"runProgramElevationLevel";

    // Name of the property use to store runProgramAlreadyRunningAction.
    inline const std::wstring RunProgramAlreadyRunningAction = L"runProgramAlreadyRunningAction";

    // Name of the property use to store runProgramStartWindowType.
    inline const std::wstring RunProgramStartWindowType = L"runProgramStartWindowType";

    // Name of the property use to store runProgramArgs.
    inline const std::wstring RunProgramArgsSettingName = L"runProgramArgs";

    // Name of the property use to store runProgramFilePath.
    inline const std::wstring RunProgramFilePathSettingName = L"runProgramFilePath";

    // Name of the property use to store openUri.
    inline const std::wstring ShortcutOpenURI = L"openUri";

    // Name of the property use to store shortcutOperationType.
    inline const std::wstring ShortcutOperationType = L"operationType";

    // Name of the property use to store exactMatch.
    inline const std::wstring ShortcutExactMatch = L"exactMatch";

    // Name of the property use to store the target application.
    inline const std::wstring TargetAppSettingName = L"targetApp";

    // Name of the default configuration.
    inline const std::wstring DefaultConfiguration = L"default";

    // monitors with different DPI scaling factor
    inline const int MinimumEditKeyboardWindowWidth = 200;
    inline const int MinimumEditKeyboardWindowHeight = 200;

    // Flags used for distinguishing key events sent by Keyboard Manager
    inline const ULONG_PTR KEYBOARDMANAGER_SINGLEKEY_FLAG = 0x11; // Single key remaps
    inline const ULONG_PTR KEYBOARDMANAGER_SHORTCUT_FLAG = 0x101; // Shortcut remaps
    inline const ULONG_PTR KEYBOARDMANAGER_SUPPRESS_FLAG = 0x111; // Key events which must be suppressed

    // Taps of a key sequence. Every remapping stage passes them on untouched: the single-key stages because
    // bit 0 is set (as for the flags above), the shortcut stages because they skip this value. A tap is never
    // taken out and sent again, so the taps reach the system whole and in the order they were sent, and they
    // do not trigger shortcut remaps. The value is not one of the flags above, nor one that other PowerToys
    // modules use to mark their input (0x5555, 0x5557).
    inline const ULONG_PTR KEYBOARDMANAGER_SEQUENCE_FLAG = 0x1001;

    // A key-down that the shortcut handler sends again ("Case 5" of HandleShortcutRemapEvent) for an event that
    // was not a physical key event: one with bit 0 set (sent by Keyboard Manager, e.g. the target of a single key
    // remap), or one that already carried this value. Bit 0 is not set here, so every remapping stage handles the
    // event as it handles one without extra info. Only the press pairing of the key sequence remap skips it: the
    // event is not a press of that key. A physical key is still sent again without extra info.
    // The value is not one of the flags above, nor 0x110 (CENTRALIZED_KEYBOARD_HOOK_DONT_TRIGGER_FLAG).
    inline const ULONG_PTR KEYBOARDMANAGER_SENT_AGAIN_FLAG = 0x1000;

    // Dummy key event used in between key up and down events to prevent certain global events from happening
    inline const DWORD DUMMY_KEY = 0xFF;

    // Number of key messages required while sending a dummy key event
    inline const size_t DUMMY_KEY_EVENT_SIZE = 2;

    // String constant to represent no activated application in app-specific shortcuts
    inline const std::wstring NoActivatedApp = L"";
}