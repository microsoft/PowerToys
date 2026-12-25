#pragma once

#include <common/utils/json.h>

#include <keyboardmanager/common/KeyboardManagerConstants.h>
#include <keyboardmanager/common/Shortcut.h>
#include <keyboardmanager/common/RemapShortcut.h>

using SingleKeyRemapTable = std::unordered_map<DWORD, KeyShortcutTextUnion>;
using SingleKeyToTextRemapTable = SingleKeyRemapTable;
using ShortcutRemapTable = std::map<Shortcut, RemapShortcut>;
using AppSpecificShortcutRemapTable = std::map<std::wstring, ShortcutRemapTable>;

class MappingConfiguration
{
public:
    ~MappingConfiguration() = default;

    // How a LoadSettings call ended, for callers that load into a fresh (staged) configuration and
    // must tell "the active profile has no config file" apart from "the file could not be read now".
    enum class LoadOutcome
    {
        // The active profile's config file was read; the tables hold its remaps (some entries may
        // have been skipped as malformed, in which case LoadSettings returns false).
        Loaded,

        // The active profile's config file is confirmed absent; every remap table was cleared.
        ConfirmedAbsent,

        // settings.json or the profile's config file could not be read right now, or the profile name
        // was not resolved; the tables were left as they were.
        Failed,
    };

    // Whether loading again a moment later can end better than `outcome` did. Only a load that could
    // not read a file can: the file may have been in the middle of being written. A profile without
    // a file, and a file that was read but holds an entry that had to be skipped, give the same
    // result every time.
    static constexpr bool IsWorthRetrying(const LoadOutcome outcome) noexcept
    {
        return outcome == LoadOutcome::Failed;
    }

    // Load the configuration. If `outcome` is not null, it receives how the load ended.
    bool LoadSettings(LoadOutcome* outcome = nullptr);

    // Exchange every remap table, the derived scan-code map and the configuration name with `other`
    // (container swaps only, no copies). Runtime state that is not part of a profile, such as
    // numpadKeyPressed, is not exchanged.
    void SwapMappings(MappingConfiguration& other) noexcept;

    // Call on a loaded configuration right before it is swapped in for current (SwapMappings): every
    // elevated Run Program shortcut whose mapping did not change takes over the approval in use, and
    // the approvals in use whose mapping is gone are marked removed. Same thread and lock as the swap.
    void ReuseElevatedShortcutApprovalsOf(MappingConfiguration& current) noexcept;

    // Call on the configuration in use when `loaded` is a reload of it with the same bindings
    // (HasSameBindings), so its tables are kept and `loaded` is dropped. The approvals follow the
    // same rule as a swap all the same: an elevated Run Program shortcut keeps its approval only
    // when its stored entry is unchanged. One whose entry changed (while its bindings parse the
    // same) takes the fresh approval `loaded` holds for it, and the approval it had is marked
    // removed. Nothing else in the tables is touched. Same thread and lock as the swap.
    void TakeElevatedShortcutApprovalsOf(MappingConfiguration& loaded) noexcept;

    // Whether `other` holds exactly the same remappings: every table's sources and targets, compared
    // field by field (unlike Shortcut::operator==, which compares keys only). Runtime state kept in the
    // tables (shortcut invocation, started chords) and the configuration name are ignored.
    bool HasSameBindings(const MappingConfiguration& other) const;

    bool IsConfigurationNameResolved() const;

    // Save the updated configuration.
    bool SaveSettingsToFile();

    // Function to clear the OS Level shortcut remapping table
    void ClearOSLevelShortcuts();

    // Function to clear the Keys remapping table
    void ClearSingleKeyRemaps();

    // Function to clear the Keys to text remapping table
    void ClearSingleKeyToTextRemaps();

    // Function to clear the "Alone" single key remapping table (dual-key: tap-alone action)
    void ClearSingleKeyAloneRemaps();

    // Function to clear the App specific shortcut remapping table
    void ClearAppSpecificShortcuts();

    // Function to add a new single key to key remapping
    bool AddSingleKeyRemap(const DWORD& originalKey, const KeyShortcutTextUnion& newRemapKey);

    // Function to add a new single key to unicode string remapping
    bool AddSingleKeyToTextRemap(const DWORD originalKey, const std::wstring& text);

    // Function to add a new "Alone" single key remapping (dual-key / Karabiner to_if_alone):
    // the action applied only when originalKey is tapped alone; in combination the original key passes through.
    bool AddSingleKeyAloneRemap(const DWORD& originalKey, const KeyShortcutTextUnion& aloneRemapKey);

    // Function to add a new OS level shortcut remapping
    bool AddOSLevelShortcut(const Shortcut& originalSC, const KeyShortcutTextUnion& newSC);

    // Function to add a new App specific level shortcut remapping
    bool AddAppSpecificShortcut(const std::wstring& app, const Shortcut& originalSC, const KeyShortcutTextUnion& newSC);

    // The map members and their mutexes are left as public since the maps are used extensively in dllmain.cpp.
    // Maps which store the remappings for each of the features. The bool fields should be initialized to false. They are used to check the current state of the shortcut (i.e is that particular shortcut currently pressed down or not).
    // Stores single key remappings
    SingleKeyRemapTable singleKeyReMap;

    // Stores "Alone" single key remappings (dual-key tap-alone action). Same source key may also
    // exist in singleKeyReMap in a fuller implementation; for phase 1 an entry here means
    // "tap alone -> this action, in combination pass the original key through".
    SingleKeyRemapTable aloneSingleKeyReMap;

    std::unordered_map<DWORD, DWORD> scanMap;

    std::unordered_map<DWORD, bool> numpadKeyPressed;

    // Stores single key to text remappings
    SingleKeyToTextRemapTable singleKeyToTextReMap;

    // Stores the os level shortcut remappings
    ShortcutRemapTable osLevelShortcutReMap;
    std::vector<Shortcut> osLevelShortcutReMapSortedKeys;

    // Stores the app-specific shortcut remappings. Maps application name to the shortcut map
    AppSpecificShortcutRemapTable appSpecificShortcutReMap;
    std::map<std::wstring, std::vector<Shortcut>> appSpecificShortcutReMapSortedKeys;

    // Stores the current configuration name.
    std::wstring currentConfig = KeyboardManagerConstants::DefaultConfiguration;

    // Parses the single-key remap section of a settings JSON object into singleKeyReMap /
    // aloneSingleKeyReMap, routing by the optional per-entry "condition" field. Public so the
    // dual-key (tap-alone) condition round-trip can be unit tested without touching disk.
    bool LoadSingleKeyRemaps(const json::JsonObject& jsonData);

protected:
    // The approvals of the elevated Run Program shortcuts, by the text of each one's stored entry.
    // Protected (not private) so that a unit test can give a configuration such entries without a
    // settings file.
    ElevatedShortcutApproval::Mappings elevatedShortcuts;

private:
    bool configurationNameResolved = false;

    bool LoadSingleKeyToTextRemaps(const json::JsonObject& jsonData);
    bool LoadShortcutRemaps(const json::JsonObject& jsonData, const std::wstring& objectName,
                           std::wstring_view source, ElevatedShortcutApproval::Mappings& nextElevatedShortcuts);
    bool LoadAppSpecificShortcutRemaps(const json::JsonObject& remapShortcutsData,
                                       const std::vector<std::wstring_view>& entries,
                                       std::wstring_view section, ElevatedShortcutApproval::Mappings& nextElevatedShortcuts);
};