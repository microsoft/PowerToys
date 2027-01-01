#pragma once

#include <functional>
#include <string>
#include <vector>

#include <common/utils/json.h>

// Checked writes of Keyboard Manager's JSON files (a profile's mappings, settings.json).
namespace KeyboardManagerSettingsFile
{
    // Replaces `filePath` with `object` as a whole: the text is written to a temporary file next to
    // it, which is then renamed over it, so a failed write leaves the previous file as it was and a
    // reader never sees a half-written one. A reader that has the file open can block the rename
    // for a moment, so the rename is retried for about half a second (not for a read-only file,
    // which no retry can replace). Returns false, with the previous file intact and no temporary
    // file left, when it could not be done.
    bool WriteJsonAtomically(const std::wstring& filePath, const json::JsonObject& object);

    // Sets properties.activeConfiguration.value in the settings.json at `settingsPath` to `profile`
    // and keeps everything else in the file. Returns true only when the new file is in place, or
    // when the file already names exactly `profile` (it is then not written again). A
    // settings.json that cannot be read or parsed is left untouched (writing it back as an empty
    // object would erase the profile list and the other Keyboard Manager settings). When the file is
    // busy, the whole step is tried again from the read, so that a change another program (the
    // editor) saved in the meantime is not written over with an older copy.
    bool WriteActiveConfiguration(const std::wstring& settingsPath, const std::wstring& profile);

    // Whether two profile names are the same profile. A profile's name is the name of its file, and
    // the file system does not distinguish letter case, so neither does this.
    bool IsSameProfile(const std::wstring& left, const std::wstring& right) noexcept;

    // Whether "{name}.json" in the Keyboard Manager folder is one of the module's own files and not
    // a remapping profile: settings, the editor's stores ("editorSettings*"), the keyboard
    // assignments ("deviceProfiles"), the profile display names ("profileMetadata"), and dotted
    // names such as backups and files being deleted. The same rule as the editor's and Settings'
    // KeyboardManagerSettings.IsReservedProfileFileStem. Such a name is never activated, also when a
    // settings.json (restored from a backup, or edited by hand) lists it as a profile.
    bool IsReservedProfileName(const std::wstring& name) noexcept;

    // Whether `name` can be the name of a profile that is activated or loaded: not empty, not
    // reserved (IsReservedProfileName), and without a character that cannot be part of a file name.
    // A name with a path separator would otherwise reach a file outside the rule above
    // ("\\deviceProfiles" is deviceProfiles.json all the same).
    bool IsActivatableProfileName(const std::wstring& name) noexcept;

    // The profile names in properties.keyboardConfigurations.value of a settings.json, in order. An
    // entry that is not a string is skipped, as the editor does; without a usable list the result is
    // empty.
    std::vector<std::wstring> ListedProfiles(const json::JsonObject& properties) noexcept;

    // The profile the cycle hotkey goes to from `current`: the next entry of `profiles` after it
    // (wrapping around) for which `canActivate` is true. Entries that differ only in letter case are
    // one profile (the first spelling is used). "default" is part of the cycle also when
    // the list does not name it (it then comes first), as it is in the editor's picker. An entry
    // that cannot be activated (its file is gone) is skipped, so that it does not stop the cycle in
    // front of the profiles after it. A `current` that is not in the list counts as standing before
    // the first entry. Returns an empty string when there is no other profile to go to.
    std::wstring NextProfileInCycle(const std::vector<std::wstring>& profiles, const std::wstring& current, const std::function<bool(const std::wstring&)>& canActivate);
}
