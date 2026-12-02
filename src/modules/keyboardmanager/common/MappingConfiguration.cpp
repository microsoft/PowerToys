#include "pch.h"
#include "MappingConfiguration.h"

#include <common/SettingsAPI/settings_objects.h>
#include <common/SettingsAPI/settings_helpers.h>
#include <common/logger/logger.h>
#include <common/interop/shared_constants.h>

#include "KeyboardManagerConstants.h"
#include "Shortcut.h"
#include "RemapShortcut.h"
#include "Helpers.h"

namespace
{
    bool WriteJsonAtomically(const std::wstring& filePath, const json::JsonObject& object)
    {
        const std::wstring temporaryPath = filePath + L"." + std::to_wstring(GetCurrentProcessId()) + L"." + std::to_wstring(GetCurrentThreadId()) + L".tmp";

        try
        {
            std::ofstream stream{ temporaryPath, std::ios::binary | std::ios::trunc };
            stream.exceptions(std::ios::failbit | std::ios::badbit);

            const std::string serialized = winrt::to_string(object.Stringify());
            stream.write(serialized.data(), static_cast<std::streamsize>(serialized.size()));
            stream.flush();
            stream.close();

            if (!MoveFileExW(temporaryPath.c_str(), filePath.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH))
            {
                throw winrt::hresult_error(HRESULT_FROM_WIN32(GetLastError()));
            }

            return true;
        }
        catch (...)
        {
            DeleteFileW(temporaryPath.c_str());
            return false;
        }
    }
}

// Function to clear the OS Level shortcut remapping table
void MappingConfiguration::ClearOSLevelShortcuts()
{
    osLevelShortcutReMap.clear();
    osLevelShortcutReMapSortedKeys.clear();
}

// Function to clear the Keys remapping table.
void MappingConfiguration::ClearSingleKeyRemaps()
{
    singleKeyReMap.clear();
    scanMap.clear();
}

// Function to clear the "Alone" single key remapping table.
void MappingConfiguration::ClearSingleKeyAloneRemaps()
{
    aloneSingleKeyReMap.clear();
}

// Function to clear the single-key-to-sequence remapping table.
void MappingConfiguration::ClearSingleKeyToSequenceRemaps()
{
    singleKeyToSequenceReMap.clear();
    storedSequenceRemaps = nullptr;
}

// Function to clear the Keys remapping table.
void MappingConfiguration::ClearSingleKeyToTextRemaps()
{
    singleKeyToTextReMap.clear();
}

// Function to clear the App specific shortcut remapping table
void MappingConfiguration::ClearAppSpecificShortcuts()
{
    appSpecificShortcutReMap.clear();
    appSpecificShortcutReMapSortedKeys.clear();
}

// Function to add a new OS level shortcut remapping
bool MappingConfiguration::AddOSLevelShortcut(const Shortcut& originalSC, const KeyShortcutTextUnion& newSC)
{
    // Check if the shortcut is already remapped
    auto it = osLevelShortcutReMap.find(originalSC);
    if (it != osLevelShortcutReMap.end())
    {
        return false;
    }

    osLevelShortcutReMap[originalSC] = RemapShortcut(newSC);
    osLevelShortcutReMapSortedKeys.push_back(originalSC);
    Helpers::SortShortcutVectorBasedOnSize(osLevelShortcutReMapSortedKeys);

    return true;
}

// Function to add a new single key to key/shortcut remapping
bool MappingConfiguration::AddSingleKeyRemap(const DWORD& originalKey, const KeyShortcutTextUnion& newRemapKey)
{
    // Check if the key is already remapped
    auto it = singleKeyReMap.find(originalKey);
    if (it != singleKeyReMap.end())
    {
        return false;
    }

    singleKeyReMap[originalKey] = newRemapKey;
    if (Helpers::IsNumpadKeyThatIsAffectedByShift(originalKey))
    {
        // Numpad keys might get altered by shift being pressed. We need to save their scancode instead to try and detect that they were unpressed when they are mapped to shift.
        auto scanCode = MapVirtualKey(originalKey, MAPVK_VK_TO_VSC);
        if (scanCode != 0)
        {
            scanMap[MapVirtualKey(originalKey, MAPVK_VK_TO_VSC)] = originalKey;
        }
    }
    return true;
}

bool MappingConfiguration::AddSingleKeyAloneRemap(const DWORD& originalKey, const KeyShortcutTextUnion& aloneRemapKey)
{
    // Reject a duplicate source key within the alone table.
    auto it = aloneSingleKeyReMap.find(originalKey);
    if (it != aloneSingleKeyReMap.end())
    {
        return false;
    }

    aloneSingleKeyReMap[originalKey] = aloneRemapKey;
    return true;
}

bool MappingConfiguration::AddSingleKeyToSequenceRemap(const DWORD& originalKey, const std::vector<DWORD>& sequence)
{
    if (sequence.empty())
    {
        return false;
    }

    // Reject a duplicate source key within the sequence table.
    if (singleKeyToSequenceReMap.find(originalKey) != singleKeyToSequenceReMap.end())
    {
        return false;
    }

    singleKeyToSequenceReMap[originalKey] = sequence;
    storedSequenceRemaps = nullptr; // the table is the one to save from now on
    return true;
}

std::wstring MappingConfiguration::KeySequenceToString(const std::vector<DWORD>& sequence)
{
    std::wstring result;
    for (const DWORD key : sequence)
    {
        if (!result.empty())
        {
            result += L';';
        }
        result += std::to_wstring(key);
    }

    return result;
}

namespace
{
    // Parses a complete decimal key code: ASCII digits only, nothing else (no sign, space, hex prefix,
    // NUL or trailing characters), so a malformed value is rejected instead of becoming a different key.
    DWORD ParseDecimalKeyCode(const std::wstring_view element)
    {
        // A DWORD has at most 10 digits (numpad-origin encodings use bit 31, so they have 10).
        if (element.empty() || element.size() > 10)
        {
            throw std::invalid_argument("invalid key code");
        }

        uint64_t key = 0;
        for (const wchar_t c : element)
        {
            if (c < L'0' || c > L'9')
            {
                throw std::invalid_argument("invalid key code");
            }
            key = key * 10 + static_cast<uint64_t>(c - L'0');
        }

        if (key > MAXDWORD)
        {
            throw std::invalid_argument("invalid key code");
        }

        return static_cast<DWORD>(key);
    }

    // What the log says about the source key of a key-sequence entry that was skipped. The value as
    // written is shown only when it is a short run of digits, i.e. looks like a key code. Anything else
    // is not shown: the list is written by hand, the text can be anything (the keys to send, when the two
    // members are swapped), and the log is part of a bug report.
    std::wstring SequenceSourceKeyForLog(const std::wstring_view originalKey)
    {
        if (originalKey.empty() || originalKey.size() > 10)
        {
            return L"not shown";
        }

        for (const wchar_t c : originalKey)
        {
            if (c < L'0' || c > L'9')
            {
                return L"not shown";
            }
        }

        return std::wstring{ originalKey };
    }
}

std::vector<DWORD> MappingConfiguration::ParseKeySequence(const std::wstring& value)
{
    std::vector<DWORD> sequence;
    if (value.empty())
    {
        return sequence;
    }

    size_t start = 0;
    while (true)
    {
        const size_t end = value.find(L';', start);
        const std::wstring_view element = std::wstring_view(value).substr(start, end == std::wstring::npos ? std::wstring::npos : end - start);

        // Each element is sent with SendInput, whose KEYBDINPUT.wVk takes 1-254. The KBM codes for
        // Disabled (skipped) and Win (sent as Left Win) are handled by the engine. An empty element
        // ("27;;26" or a trailing ';') is rejected like any other malformed element.
        const DWORD key = ParseDecimalKeyCode(element);
        if ((key == 0 || key > 0xFE) && key != CommonSharedConstants::VK_DISABLED && key != CommonSharedConstants::VK_WIN_BOTH)
        {
            throw std::invalid_argument("invalid key code in key sequence");
        }

        sequence.push_back(key);

        if (end == std::wstring::npos)
        {
            break;
        }

        start = end + 1;
    }

    return sequence;
}

std::vector<DWORD> MappingConfiguration::ParseSequenceSourceKeys(const std::wstring& value)
{
    const DWORD key = ParseDecimalKeyCode(value);

    // Codes the keyboard hook never reports for a physical key: expand them to the left and right keys,
    // as the editor does when it saves an ordinary remap (key sequences are written by hand for now).
    switch (key)
    {
    case CommonSharedConstants::VK_WIN_BOTH:
        return { VK_LWIN, VK_RWIN };
    case VK_SHIFT:
        return { VK_LSHIFT, VK_RSHIFT };
    case VK_CONTROL:
        return { VK_LCONTROL, VK_RCONTROL };
    case VK_MENU:
        return { VK_LMENU, VK_RMENU };
    default:
        break;
    }

    // The hook reports 1-254 for the keys that have a virtual-key code, and marks a numpad key that shares
    // its VK code with another key (e.g. NumPad End) with the numpad-origin bit; accept exactly those
    // encodings. 255 (0xFF) is rejected although the hook can report it for a key without a VK code: it is
    // the dummy key Keyboard Manager itself injects (KeyboardManagerConstants::DUMMY_KEY). 231 (VK_PACKET)
    // is rejected too: it carries text sent as Unicode input, not a key, and the engine never tracks it
    // as a press, so a sequence on it could never fire.
    if (key == VK_PACKET)
    {
        throw std::invalid_argument("invalid source key");
    }

    if (key >= 1 && key <= 0xFE)
    {
        return { key };
    }

    if (Helpers::IsNumpadOriginated(key))
    {
        const DWORD baseKey = Helpers::ClearKeyNumpadOrigin(key);
        if (baseKey >= 1 && baseKey <= 0xFE && (Helpers::EncodeKeyNumpadOrigin(baseKey, false) == key || Helpers::EncodeKeyNumpadOrigin(baseKey, true) == key))
        {
            return { key };
        }
    }

    throw std::invalid_argument("invalid source key");
}

bool MappingConfiguration::AddSingleKeyToTextRemap(const DWORD originalKey, const std::wstring& text)
{
    if (auto it = singleKeyToTextReMap.find(originalKey); it != end(singleKeyToTextReMap))
    {
        return false;
    }
    else
    {
        singleKeyToTextReMap[originalKey] = text;
        return true;
    }
}

// Function to add a new App specific shortcut remapping
bool MappingConfiguration::AddAppSpecificShortcut(const std::wstring& app, const Shortcut& originalSC, const KeyShortcutTextUnion& newSC)
{
    // Convert app name to lowercase
    std::wstring process_name;
    process_name.resize(app.length());
    std::transform(app.begin(), app.end(), process_name.begin(), towlower);

    // Check if there are any app specific shortcuts for this app
    auto appIt = appSpecificShortcutReMap.find(process_name);
    if (appIt != appSpecificShortcutReMap.end())
    {
        // Check if the shortcut is already remapped
        auto shortcutIt = appSpecificShortcutReMap[process_name].find(originalSC);
        if (shortcutIt != appSpecificShortcutReMap[process_name].end())
        {
            return false;
        }
    }
    else
    {
        appSpecificShortcutReMapSortedKeys[process_name] = std::vector<Shortcut>();
    }

    appSpecificShortcutReMap[process_name][originalSC] = RemapShortcut(newSC);
    appSpecificShortcutReMapSortedKeys[process_name].push_back(originalSC);
    Helpers::SortShortcutVectorBasedOnSize(appSpecificShortcutReMapSortedKeys[process_name]);
    return true;
}

bool MappingConfiguration::LoadSingleKeyRemaps(const json::JsonObject& jsonData)
{
    bool result = true;

    try
    {
        auto remapKeysData = jsonData.GetNamedObject(KeyboardManagerConstants::RemapKeysSettingName);
        ClearSingleKeyRemaps();
        ClearSingleKeyAloneRemaps();
        ClearSingleKeyToSequenceRemaps();

        if (remapKeysData)
        {
            auto inProcessRemapKeys = remapKeysData.GetNamedArray(KeyboardManagerConstants::InProcessRemapKeysSettingName);
            for (const auto& it : inProcessRemapKeys)
            {
                try
                {
                    auto originalKey = it.GetObjectW().GetNamedString(KeyboardManagerConstants::OriginalKeysSettingName);
                    auto newRemapKey = it.GetObjectW().GetNamedString(KeyboardManagerConstants::NewRemapKeysSettingName);

                    // Optional dual-key condition. Missing field defaults to "always" (legacy behavior),
                    // so preexisting settings files load unchanged. "alone" routes to the alone table.
                    auto condition = it.GetObjectW().GetNamedString(KeyboardManagerConstants::RemapConditionSettingName, KeyboardManagerConstants::RemapConditionAlways);
                    const bool isAloneCondition = (std::wstring(condition) == KeyboardManagerConstants::RemapConditionAlone);

                    // Parse the target: a ';'-separated value is a shortcut; otherwise a single key.
                    const bool remapToShortcut = (std::wstring(newRemapKey).find(L";") != std::string::npos);
                    KeyShortcutTextUnion target;
                    if (remapToShortcut)
                    {
                        target = Shortcut(newRemapKey.c_str());
                    }
                    else
                    {
                        target = static_cast<DWORD>(std::stoul(newRemapKey.c_str()));
                    }

                    if (isAloneCondition)
                    {
                        AddSingleKeyAloneRemap(std::stoul(originalKey.c_str()), target);
                    }
                    else
                    {
                        AddSingleKeyRemap(std::stoul(originalKey.c_str()), target);
                    }
                }
                catch (...)
                {
                    Logger::error(L"Improper Key Data JSON. Try the next remap.");
                    result = false;
                }
            }
        }
    }
    catch (...)
    {
        Logger::error(L"Improper JSON format for single key remaps. Skip to next remap type");
        result = false;
    }

    // Key-sequence remaps live in their own optional array (absent in older settings files), read
    // separately so a problem in inProcess doesn't hide them. They are hand-written for now (no editor
    // UI), so a bad entry is logged and skipped without failing the whole load: a failed load would
    // stop the editor from opening the profile and make the engine retry loading.
    try
    {
        auto remapKeysData = jsonData.GetNamedObject(KeyboardManagerConstants::RemapKeysSettingName);
        json::IJsonValue sequenceValue{ nullptr };
        if (remapKeysData && remapKeysData.HasKey(KeyboardManagerConstants::InProcessSequenceRemapKeysSettingName))
        {
            sequenceValue = remapKeysData.GetNamedValue(KeyboardManagerConstants::InProcessSequenceRemapKeysSettingName);
        }

        // Kept as read (set again after the entries are added below, which drop it).
        const json::IJsonValue storedValue = sequenceValue;

        // The array is optional, so a value of the wrong type (null, an object, ...) is ignored with a
        // warning instead of failing the load, which would also hide the valid ordinary remaps above.
        if (sequenceValue && sequenceValue.ValueType() != json::JsonValueType::Array)
        {
            Logger::warn(L"Ignored the key sequence remaps: {} is not an array.", KeyboardManagerConstants::InProcessSequenceRemapKeysSettingName);
        }
        else if (sequenceValue)
        {
            auto sequenceRemapKeys = sequenceValue.GetArray();

            // The place of the entry in the list, counted from 1, for the warning below
            unsigned int entryNumber = 0;
            for (const auto& it : sequenceRemapKeys)
            {
                ++entryNumber;
                std::wstring originalKey;
                try
                {
                    // Convert with the full length (not c_str()), so a NUL inside the string is validated
                    // as part of it instead of silently cutting the value short.
                    originalKey = std::wstring{ std::wstring_view{ it.GetObjectW().GetNamedString(KeyboardManagerConstants::OriginalKeysSettingName) } };
                    const std::wstring sequence{ std::wstring_view{ it.GetObjectW().GetNamedString(KeyboardManagerConstants::NewRemapKeysSettingName) } };

                    // Both throw on a value that is not a complete decimal key code in range.
                    const auto sourceKeys = ParseSequenceSourceKeys(originalKey);
                    const auto keySequence = ParseKeySequence(sequence);

                    // A generic source key (e.g. 260 = Win) adds one remap for each side.
                    for (const DWORD sourceKey : sourceKeys)
                    {
                        if (!AddSingleKeyToSequenceRemap(sourceKey, keySequence))
                        {
                            Logger::warn(L"Ignored the key sequence remap for key {}: the sequence is empty or the key already has one.", sourceKey);
                        }
                    }
                }
                catch (...)
                {
                    // Not the text of the entry as written: see SequenceSourceKeyForLog
                    Logger::warn(L"Ignored key sequence remap number {} in the list (key: {}): not a valid entry.", entryNumber, SequenceSourceKeyForLog(originalKey));
                }
            }
        }

        storedSequenceRemaps = storedValue;
    }
    catch (...)
    {
        Logger::error(L"Improper JSON format for key sequence remaps. Skip to next remap type");
        result = false;
    }

    return result;
}

bool MappingConfiguration::LoadSingleKeyToTextRemaps(const json::JsonObject& jsonData)
{
    bool result = true;

    try
    {
        auto remapKeysData = jsonData.GetNamedObject(KeyboardManagerConstants::RemapKeysToTextSettingName);
        ClearSingleKeyToTextRemaps();

        if (!remapKeysData)
        {
            return result;
        }

        auto inProcessRemapKeys = remapKeysData.GetNamedArray(KeyboardManagerConstants::InProcessRemapKeysSettingName);
        for (const auto& it : inProcessRemapKeys)
        {
            try
            {
                auto originalKey = it.GetObjectW().GetNamedString(KeyboardManagerConstants::OriginalKeysSettingName);
                auto newText = it.GetObjectW().GetNamedString(KeyboardManagerConstants::NewTextSettingName);

                // undo dummy data for backwards compatibility
                if (newText == L"*Unsupported*")
                {
                    newText == L"";
                }

                AddSingleKeyToTextRemap(std::stoul(originalKey.c_str()), newText.c_str());
            }
            catch (...)
            {
                Logger::error(L"Improper Key Data JSON. Try the next remap.");
                result = false;
            }
        }
    }
    catch (...)
    {
        Logger::error(L"Improper JSON format for single key to text remaps. Skip to next remap type");
        result = false;
    }

    return result;
}

bool MappingConfiguration::LoadAppSpecificShortcutRemaps(const json::JsonObject& remapShortcutsData)
{
    bool result = true;

    try
    {
        auto appSpecificRemapShortcuts = remapShortcutsData.GetNamedArray(KeyboardManagerConstants::AppSpecificRemapShortcutsSettingName);
        for (const auto& it : appSpecificRemapShortcuts)
        {
            try
            {
                auto originalKeys = it.GetObjectW().GetNamedString(KeyboardManagerConstants::OriginalKeysSettingName);
                auto newRemapKeys = it.GetObjectW().GetNamedString(KeyboardManagerConstants::NewRemapKeysSettingName, {});
                auto newRemapText = it.GetObjectW().GetNamedString(KeyboardManagerConstants::NewTextSettingName, {});
                auto targetApp = it.GetObjectW().GetNamedString(KeyboardManagerConstants::TargetAppSettingName);
                auto operationType = it.GetObjectW().GetNamedNumber(KeyboardManagerConstants::ShortcutOperationType, 0);
                auto exactMatch = it.GetObjectW().GetNamedBoolean(KeyboardManagerConstants::ShortcutExactMatch, false);
                auto originalShortcut = Shortcut(originalKeys.c_str());
                originalShortcut.exactMatch = exactMatch;
                // undo dummy data for backwards compatibility
                if (newRemapText == L"*Unsupported*")
                {
                    newRemapText == L"";
                }

                // check Shortcut::OperationType
                if (operationType == 1)
                {
                    auto runProgramFilePath = it.GetObjectW().GetNamedString(KeyboardManagerConstants::RunProgramFilePathSettingName, L"");
                    auto runProgramArgs = it.GetObjectW().GetNamedString(KeyboardManagerConstants::RunProgramArgsSettingName, L"");
                    auto runProgramStartInDir = it.GetObjectW().GetNamedString(KeyboardManagerConstants::RunProgramStartInDirSettingName, L"");
                    auto runProgramElevationLevel = it.GetObjectW().GetNamedNumber(KeyboardManagerConstants::RunProgramElevationLevelSettingName, 0);
                    auto runProgramAlreadyRunningAction = it.GetObjectW().GetNamedNumber(KeyboardManagerConstants::RunProgramAlreadyRunningAction, 0);
                    auto runProgramStartWindowType = it.GetObjectW().GetNamedNumber(KeyboardManagerConstants::RunProgramStartWindowType, 0);

                    auto tempShortcut = Shortcut(newRemapKeys.c_str());
                    tempShortcut.operationType = Shortcut::OperationType::RunProgram;
                    tempShortcut.runProgramFilePath = runProgramFilePath;
                    tempShortcut.runProgramArgs = runProgramArgs;
                    tempShortcut.runProgramStartInDir = runProgramStartInDir;
                    tempShortcut.elevationLevel = static_cast<Shortcut::ElevationLevel>(runProgramElevationLevel);
                    tempShortcut.alreadyRunningAction = static_cast<Shortcut::ProgramAlreadyRunningAction>(runProgramAlreadyRunningAction);
                    tempShortcut.startWindowType = static_cast<Shortcut::StartWindowType>(runProgramStartWindowType);

                    AddAppSpecificShortcut(targetApp.c_str(), originalShortcut, tempShortcut);
                }
                else if (operationType == 2)
                {
                    auto tempShortcut = Shortcut(newRemapKeys.c_str());
                    tempShortcut.operationType = Shortcut::OperationType::OpenURI;
                    tempShortcut.uriToOpen = it.GetObjectW().GetNamedString(KeyboardManagerConstants::ShortcutOpenURI, L"");

                    AddAppSpecificShortcut(targetApp.c_str(), originalShortcut, tempShortcut);
                }

                if (!newRemapKeys.empty())
                {
                    // If remapped to a shortcut
                    if (std::wstring(newRemapKeys).find(L";") != std::string::npos)
                    {
                        AddAppSpecificShortcut(targetApp.c_str(), originalShortcut, Shortcut(newRemapKeys.c_str()));
                    }

                    // If remapped to a key
                    else
                    {
                        AddAppSpecificShortcut(targetApp.c_str(), originalShortcut, std::stoul(newRemapKeys.c_str()));
                    }
                }
                else
                {
                    AddAppSpecificShortcut(targetApp.c_str(), originalShortcut, newRemapText.c_str());
                }
            }
            catch (...)
            {
                Logger::error(L"Improper Key Data JSON. Try the next shortcut.");
                result = false;
            }
        }
    }
    catch (...)
    {
        Logger::error(L"Improper JSON format for os level shortcut remaps. Skip to next remap type");
        result = false;
    }

    return result;
}

bool MappingConfiguration::LoadShortcutRemaps(const json::JsonObject& jsonData, const std::wstring& objectName)
{
    bool result = true;

    try
    {
        auto remapShortcutsData = jsonData.GetNamedObject(objectName);
        if (remapShortcutsData)
        {
            // Load os level shortcut remaps
            try
            {
                auto globalRemapShortcuts = remapShortcutsData.GetNamedArray(KeyboardManagerConstants::GlobalRemapShortcutsSettingName);
                for (const auto& it : globalRemapShortcuts)
                {
                    try
                    {
                        auto originalKeys = it.GetObjectW().GetNamedString(KeyboardManagerConstants::OriginalKeysSettingName);
                        auto newRemapKeys = it.GetObjectW().GetNamedString(KeyboardManagerConstants::NewRemapKeysSettingName, {});
                        auto newRemapText = it.GetObjectW().GetNamedString(KeyboardManagerConstants::NewTextSettingName, {});
                        auto operationType = it.GetObjectW().GetNamedNumber(KeyboardManagerConstants::ShortcutOperationType, 0);

                        auto originalShortcut = Shortcut(originalKeys.c_str());
                        originalShortcut.exactMatch = it.GetObjectW().GetNamedBoolean(KeyboardManagerConstants::ShortcutExactMatch, false);
                        // undo dummy data for backwards compatibility
                        if (newRemapText == L"*Unsupported*")
                        {
                            newRemapText == L"";
                        }

                        // check Shortcut::OperationType
                        if (operationType == 1)
                        {
                            auto runProgramFilePath = it.GetObjectW().GetNamedString(KeyboardManagerConstants::RunProgramFilePathSettingName, L"");
                            auto runProgramArgs = it.GetObjectW().GetNamedString(KeyboardManagerConstants::RunProgramArgsSettingName, L"");
                            auto runProgramStartInDir = it.GetObjectW().GetNamedString(KeyboardManagerConstants::RunProgramStartInDirSettingName, L"");
                            auto runProgramElevationLevel = it.GetObjectW().GetNamedNumber(KeyboardManagerConstants::RunProgramElevationLevelSettingName, 0);
                            auto runProgramStartWindowType = it.GetObjectW().GetNamedNumber(KeyboardManagerConstants::RunProgramStartWindowType, 0);
                            auto runProgramAlreadyRunningAction = it.GetObjectW().GetNamedNumber(KeyboardManagerConstants::RunProgramAlreadyRunningAction, 0);

                            auto tempShortcut = Shortcut(newRemapKeys.c_str());
                            tempShortcut.operationType = Shortcut::OperationType::RunProgram;
                            tempShortcut.runProgramFilePath = runProgramFilePath;
                            tempShortcut.runProgramArgs = runProgramArgs;
                            tempShortcut.runProgramStartInDir = runProgramStartInDir;
                            tempShortcut.elevationLevel = static_cast<Shortcut::ElevationLevel>(runProgramElevationLevel);
                            tempShortcut.alreadyRunningAction = static_cast<Shortcut::ProgramAlreadyRunningAction>(runProgramAlreadyRunningAction);
                            tempShortcut.startWindowType = static_cast<Shortcut::StartWindowType>(runProgramStartWindowType);

                            AddOSLevelShortcut(originalShortcut, tempShortcut);
                        }
                        else if (operationType == 2)
                        {
                            auto tempShortcut = Shortcut(newRemapKeys.c_str());
                            tempShortcut.operationType = Shortcut::OperationType::OpenURI;
                            tempShortcut.uriToOpen = it.GetObjectW().GetNamedString(KeyboardManagerConstants::ShortcutOpenURI, L"");

                            AddOSLevelShortcut(originalShortcut, tempShortcut);
                        }
                        else if (!newRemapKeys.empty())
                        {
                            // If remapped to a shortcut
                            if (std::wstring(newRemapKeys).find(L";") != std::string::npos)
                            {
                                AddOSLevelShortcut(originalShortcut, Shortcut(newRemapKeys.c_str()));
                            }
                            // If remapped to a key
                            else
                            {
                                AddOSLevelShortcut(originalShortcut, std::stoul(newRemapKeys.c_str()));
                            }
                        }
                        else
                        {
                            AddOSLevelShortcut(originalShortcut, newRemapText.c_str());
                        }
                    }
                    catch (...)
                    {
                        Logger::error(L"Improper Key Data JSON. Try the next shortcut.");
                        result = false;
                    }
                }
            }
            catch (...)
            {
                Logger::error(L"Improper JSON format for os level shortcut remaps. Skip to next remap type");
                result = false;
            }

            // Load app specific shortcut remaps
            result = result && LoadAppSpecificShortcutRemaps(remapShortcutsData);
        }
    }
    catch (...)
    {
        Logger::error(L"Improper JSON format for shortcut remaps. Skip to next remap type");
        result = false;
    }

    return result;
}

bool MappingConfiguration::LoadSettings()
{
    Logger::trace(L"SettingsHelper::LoadSettings()");
    configurationNameResolved = false;
    configurationFileRead = false;
    try
    {
        PowerToysSettings::PowerToyValues settings = PowerToysSettings::PowerToyValues::load_from_settings_file(KeyboardManagerConstants::ModuleName);
        auto current_config = settings.get_string_value(KeyboardManagerConstants::ActiveConfigurationSettingName);

        if (!current_config)
        {
            return false;
        }

        currentConfig = *current_config;
    configurationNameResolved = true;

        // Read the config file and load the remaps.
        auto configFile = json::from_file(PTSettingsHelper::get_module_save_folder_location(KeyboardManagerConstants::ModuleName) + L"\\" + *current_config + L".json");
        if (!configFile)
        {
            return false;
        }

        configurationFileRead = true;
        bool result = LoadSingleKeyRemaps(*configFile);
        ClearOSLevelShortcuts();
        ClearAppSpecificShortcuts();
        result = LoadShortcutRemaps(*configFile, KeyboardManagerConstants::RemapShortcutsSettingName) && result;
        result = LoadShortcutRemaps(*configFile, KeyboardManagerConstants::RemapShortcutsToTextSettingName) && result;
        result = LoadSingleKeyToTextRemaps(*configFile) && result;

        return result;
    }
    catch (...)
    {
        Logger::error(L"SettingsHelper::LoadSettings() failed");
    }

    return false;
}

bool MappingConfiguration::IsConfigurationNameResolved() const
{
    return configurationNameResolved;
}

bool MappingConfiguration::IsConfigurationFileRead() const
{
    return configurationFileRead;
}

void MappingConfiguration::TakeLoadedMappingsFrom(MappingConfiguration&& other)
{
    singleKeyReMap = std::move(other.singleKeyReMap);
    aloneSingleKeyReMap = std::move(other.aloneSingleKeyReMap);
    singleKeyToSequenceReMap = std::move(other.singleKeyToSequenceReMap);
    storedSequenceRemaps = std::move(other.storedSequenceRemaps);
    scanMap = std::move(other.scanMap);
    singleKeyToTextReMap = std::move(other.singleKeyToTextReMap);
    osLevelShortcutReMap = std::move(other.osLevelShortcutReMap);
    osLevelShortcutReMapSortedKeys = std::move(other.osLevelShortcutReMapSortedKeys);
    appSpecificShortcutReMap = std::move(other.appSpecificShortcutReMap);
    appSpecificShortcutReMapSortedKeys = std::move(other.appSpecificShortcutReMapSortedKeys);
    currentConfig = std::move(other.currentConfig);
    configurationNameResolved = other.configurationNameResolved;
    configurationFileRead = other.configurationFileRead;
}

// Builds the settings JSON of the current configuration (what SaveSettingsToFile writes).
json::JsonObject MappingConfiguration::ToSettingsJson() const
{
    json::JsonObject configJson;
    json::JsonObject remapShortcuts;
    json::JsonObject remapShortcutsToText;

    json::JsonObject remapKeys;
    json::JsonObject remapKeysToText;

    json::JsonArray inProcessRemapKeysArray;
    json::JsonArray inProcessRemapKeysToTextArray;

    json::JsonArray appSpecificRemapShortcutsArray;
    json::JsonArray appSpecificRemapShortcutsToTextArray;

    json::JsonArray globalRemapShortcutsArray;
    json::JsonArray globalRemapShortcutsToTextArray;

    for (const auto& it : singleKeyReMap)
    {
        json::JsonObject keys;
        keys.SetNamedValue(KeyboardManagerConstants::OriginalKeysSettingName, json::value(winrt::to_hstring(static_cast<unsigned int>(it.first))));

        // For key to key remapping
        if (it.second.index() == 0)
        {
            keys.SetNamedValue(KeyboardManagerConstants::NewRemapKeysSettingName, json::value(winrt::to_hstring((unsigned int)std::get<DWORD>(it.second))));
        }

        // For key to shortcut remapping
        else
        {
            keys.SetNamedValue(KeyboardManagerConstants::NewRemapKeysSettingName, json::value(std::get<Shortcut>(it.second).ToHstringVK()));
        }

        inProcessRemapKeysArray.Append(keys);
    }

    // Serialize "Alone" (dual-key) single key remaps into the same inProcess array, tagged with an
    // explicit condition field so they round-trip back into aloneSingleKeyReMap on load. Regular
    // remaps above omit the field, which the loader treats as "always" (backward compatible).
    for (const auto& it : aloneSingleKeyReMap)
    {
        json::JsonObject keys;
        keys.SetNamedValue(KeyboardManagerConstants::OriginalKeysSettingName, json::value(winrt::to_hstring(static_cast<unsigned int>(it.first))));

        // For key to key remapping
        if (it.second.index() == 0)
        {
            keys.SetNamedValue(KeyboardManagerConstants::NewRemapKeysSettingName, json::value(winrt::to_hstring((unsigned int)std::get<DWORD>(it.second))));
        }
        // For key to shortcut remapping
        else
        {
            keys.SetNamedValue(KeyboardManagerConstants::NewRemapKeysSettingName, json::value(std::get<Shortcut>(it.second).ToHstringVK()));
        }

        keys.SetNamedValue(KeyboardManagerConstants::RemapConditionSettingName, json::value(KeyboardManagerConstants::RemapConditionAlone));

        inProcessRemapKeysArray.Append(keys);
    }
    // Serialize key-sequence remaps from the table into their own array (see
    // InProcessSequenceRemapKeysSettingName). This array is written only when there is no stored list
    // (see storedSequenceRemaps below): a list that was loaded from the file is written back as it was.
    json::JsonArray inProcessSequenceRemapKeysArray;
    for (const auto& [originalKey, sequence] : singleKeyToSequenceReMap)
    {
        json::JsonObject keys;
        keys.SetNamedValue(KeyboardManagerConstants::OriginalKeysSettingName, json::value(winrt::to_hstring(static_cast<unsigned int>(originalKey))));
        keys.SetNamedValue(KeyboardManagerConstants::NewRemapKeysSettingName, json::value(KeySequenceToString(sequence)));
        inProcessSequenceRemapKeysArray.Append(keys);
    }

    for (const auto& [code, text] : singleKeyToTextReMap)
    {
        json::JsonObject keys;
        keys.SetNamedValue(KeyboardManagerConstants::OriginalKeysSettingName, json::value(winrt::to_hstring(static_cast<unsigned int>(code))));
        keys.SetNamedValue(KeyboardManagerConstants::NewTextSettingName, json::value(std::get<std::wstring>(text)));
        inProcessRemapKeysToTextArray.Append(keys);
    }

    for (const auto& it : osLevelShortcutReMap)
    {
        json::JsonObject keys;

        keys.SetNamedValue(KeyboardManagerConstants::OriginalKeysSettingName, json::value(it.first.ToHstringVK()));

        keys.SetNamedValue(KeyboardManagerConstants::ShortcutExactMatch, json::JsonValue::CreateBooleanValue(it.first.exactMatch));
        bool remapToText = false;

        // For shortcut to key remapping
        if (it.second.targetShortcut.index() == 0)
        {
            keys.SetNamedValue(KeyboardManagerConstants::NewRemapKeysSettingName, json::value(winrt::to_hstring((unsigned int)std::get<DWORD>(it.second.targetShortcut))));
        }
        // For shortcut to shortcut remapping
        else if (it.second.targetShortcut.index() == 1)
        {
            auto targetShortcut = std::get<Shortcut>(it.second.targetShortcut);

            if (targetShortcut.operationType == Shortcut::OperationType::RunProgram)
            {
                keys.SetNamedValue(KeyboardManagerConstants::RunProgramElevationLevelSettingName, json::value(static_cast<unsigned int>(targetShortcut.elevationLevel)));

                keys.SetNamedValue(KeyboardManagerConstants::ShortcutOperationType, json::value(static_cast<unsigned int>(targetShortcut.operationType)));
                keys.SetNamedValue(KeyboardManagerConstants::RunProgramAlreadyRunningAction, json::value(static_cast<unsigned int>(targetShortcut.alreadyRunningAction)));
                keys.SetNamedValue(KeyboardManagerConstants::RunProgramStartWindowType, json::value(static_cast<unsigned int>(targetShortcut.startWindowType)));

                keys.SetNamedValue(KeyboardManagerConstants::RunProgramFilePathSettingName, json::value(targetShortcut.runProgramFilePath));
                keys.SetNamedValue(KeyboardManagerConstants::RunProgramArgsSettingName, json::value(targetShortcut.runProgramArgs));
                keys.SetNamedValue(KeyboardManagerConstants::RunProgramStartInDirSettingName, json::value(targetShortcut.runProgramStartInDir));

                // we need to add this dummy data for backwards compatibility
                keys.SetNamedValue(KeyboardManagerConstants::NewTextSettingName, json::value(L"*Unsupported*"));
            }
            else if (targetShortcut.operationType == Shortcut::OperationType::OpenURI)
            {
                keys.SetNamedValue(KeyboardManagerConstants::RunProgramElevationLevelSettingName, json::value(static_cast<unsigned int>(targetShortcut.elevationLevel)));
                keys.SetNamedValue(KeyboardManagerConstants::ShortcutOperationType, json::value(static_cast<unsigned int>(targetShortcut.operationType)));

                keys.SetNamedValue(KeyboardManagerConstants::ShortcutOpenURI, json::value(targetShortcut.uriToOpen));

                // we need to add this dummy data for backwards compatibility
                keys.SetNamedValue(KeyboardManagerConstants::NewTextSettingName, json::value(L"*Unsupported*"));
            }
            else
            {
                keys.SetNamedValue(KeyboardManagerConstants::ShortcutOperationType, json::value(static_cast<unsigned int>(targetShortcut.operationType)));
                keys.SetNamedValue(KeyboardManagerConstants::NewRemapKeysSettingName, json::value(targetShortcut.ToHstringVK()));
            }
        }
        // For shortcut to text remapping
        else if (it.second.targetShortcut.index() == 2)
        {
            remapToText = true;
            keys.SetNamedValue(KeyboardManagerConstants::NewTextSettingName, json::value(std::get<std::wstring>(it.second.targetShortcut)));
        }

        if (!remapToText)
            globalRemapShortcutsArray.Append(keys);
        else
            globalRemapShortcutsToTextArray.Append(keys);
    }

    for (const auto& itApp : appSpecificShortcutReMap)
    {
        // Iterate over apps
        for (const auto& itKeys : itApp.second)
        {
            json::JsonObject keys;
            keys.SetNamedValue(KeyboardManagerConstants::OriginalKeysSettingName, json::value(itKeys.first.ToHstringVK()));
            keys.SetNamedValue(KeyboardManagerConstants::ShortcutExactMatch, json::JsonValue::CreateBooleanValue(itKeys.first.exactMatch));
            bool remapToText = false;

            // For shortcut to key remapping
            if (itKeys.second.targetShortcut.index() == 0)
            {
                keys.SetNamedValue(KeyboardManagerConstants::NewRemapKeysSettingName, json::value(winrt::to_hstring((unsigned int)std::get<DWORD>(itKeys.second.targetShortcut))));
            }

            // For shortcut to shortcut remapping
            else if (itKeys.second.targetShortcut.index() == 1)
            {
                auto targetShortcut = std::get<Shortcut>(itKeys.second.targetShortcut);

                if (targetShortcut.operationType == Shortcut::OperationType::RunProgram)
                {
                    keys.SetNamedValue(KeyboardManagerConstants::RunProgramElevationLevelSettingName, json::value(static_cast<unsigned int>(targetShortcut.elevationLevel)));

                    keys.SetNamedValue(KeyboardManagerConstants::ShortcutOperationType, json::value(static_cast<unsigned int>(targetShortcut.operationType)));
                    keys.SetNamedValue(KeyboardManagerConstants::RunProgramAlreadyRunningAction, json::value(static_cast<unsigned int>(targetShortcut.alreadyRunningAction)));
                    keys.SetNamedValue(KeyboardManagerConstants::RunProgramStartWindowType, json::value(static_cast<unsigned int>(targetShortcut.startWindowType)));

                    keys.SetNamedValue(KeyboardManagerConstants::RunProgramFilePathSettingName, json::value(targetShortcut.runProgramFilePath));
                    keys.SetNamedValue(KeyboardManagerConstants::RunProgramArgsSettingName, json::value(targetShortcut.runProgramArgs));
                    keys.SetNamedValue(KeyboardManagerConstants::RunProgramStartInDirSettingName, json::value(targetShortcut.runProgramStartInDir));

                    // we need to add this dummy data for backwards compatibility
                    keys.SetNamedValue(KeyboardManagerConstants::NewTextSettingName, json::value(L"*Unsupported*"));
                }
                else if (targetShortcut.operationType == Shortcut::OperationType::OpenURI)
                {
                    keys.SetNamedValue(KeyboardManagerConstants::RunProgramElevationLevelSettingName, json::value(static_cast<unsigned int>(targetShortcut.elevationLevel)));
                    keys.SetNamedValue(KeyboardManagerConstants::ShortcutOperationType, json::value(static_cast<unsigned int>(targetShortcut.operationType)));

                    keys.SetNamedValue(KeyboardManagerConstants::ShortcutOpenURI, json::value(targetShortcut.uriToOpen));

                    // we need to add this dummy data for backwards compatibility
                    keys.SetNamedValue(KeyboardManagerConstants::NewTextSettingName, json::value(L"*Unsupported*"));
                }
                else
                {
                    keys.SetNamedValue(KeyboardManagerConstants::ShortcutOperationType, json::value(static_cast<unsigned int>(targetShortcut.operationType)));
                    keys.SetNamedValue(KeyboardManagerConstants::NewRemapKeysSettingName, json::value(std::get<Shortcut>(itKeys.second.targetShortcut).ToHstringVK()));
                }
            }
            else if (itKeys.second.targetShortcut.index() == 2)
            {
                keys.SetNamedValue(KeyboardManagerConstants::NewTextSettingName, json::value(std::get<std::wstring>(itKeys.second.targetShortcut)));
                remapToText = true;
            }

            keys.SetNamedValue(KeyboardManagerConstants::TargetAppSettingName, json::value(itApp.first));

            if (!remapToText)
                appSpecificRemapShortcutsArray.Append(keys);
            else
                appSpecificRemapShortcutsToTextArray.Append(keys);
        }
    }

    remapShortcuts.SetNamedValue(KeyboardManagerConstants::GlobalRemapShortcutsSettingName, globalRemapShortcutsArray);
    remapShortcuts.SetNamedValue(KeyboardManagerConstants::AppSpecificRemapShortcutsSettingName, appSpecificRemapShortcutsArray);

    remapShortcutsToText.SetNamedValue(KeyboardManagerConstants::GlobalRemapShortcutsSettingName, globalRemapShortcutsToTextArray);
    remapShortcutsToText.SetNamedValue(KeyboardManagerConstants::AppSpecificRemapShortcutsSettingName, appSpecificRemapShortcutsToTextArray);

    remapKeys.SetNamedValue(KeyboardManagerConstants::InProcessRemapKeysSettingName, inProcessRemapKeysArray);
    // The key-sequence list as the file had it is written back unchanged (see storedSequenceRemaps).
    // Otherwise the list is written from the table, and only when there is something in it, so files
    // without sequences stay exactly as before.
    if (storedSequenceRemaps)
    {
        remapKeys.SetNamedValue(KeyboardManagerConstants::InProcessSequenceRemapKeysSettingName, storedSequenceRemaps);
    }
    else if (inProcessSequenceRemapKeysArray.Size() > 0)
    {
        remapKeys.SetNamedValue(KeyboardManagerConstants::InProcessSequenceRemapKeysSettingName, inProcessSequenceRemapKeysArray);
    }
    remapKeysToText.SetNamedValue(KeyboardManagerConstants::InProcessRemapKeysSettingName, inProcessRemapKeysToTextArray);
    configJson.SetNamedValue(KeyboardManagerConstants::RemapKeysSettingName, remapKeys);
    configJson.SetNamedValue(KeyboardManagerConstants::RemapKeysToTextSettingName, remapKeysToText);
    configJson.SetNamedValue(KeyboardManagerConstants::RemapShortcutsSettingName, remapShortcuts);
    configJson.SetNamedValue(KeyboardManagerConstants::RemapShortcutsToTextSettingName, remapShortcutsToText);
    return configJson;
}

// Save the updated configuration.
bool MappingConfiguration::SaveSettingsToFile()
{
    bool result = true;
    const json::JsonObject configJson = ToSettingsJson();

    const std::wstring settingsFilePath = PTSettingsHelper::get_module_save_folder_location(KeyboardManagerConstants::ModuleName) + L"\\" + currentConfig + L".json";
    if (!WriteJsonAtomically(settingsFilePath, configJson))
    {
        result = false;
        Logger::error(L"Failed to save the settings");
    }

    if (result)
    {
        auto hEvent = CreateEvent(nullptr, false, false, KeyboardManagerConstants::SettingsEventName.c_str());
        if (hEvent)
        {
            SetEvent(hEvent);
            Logger::trace(L"Signaled {} event", KeyboardManagerConstants::SettingsEventName);
        }
        else
        {
            Logger::error(L"Failed to signal {} event", KeyboardManagerConstants::SettingsEventName);
        }
    }

    return result;
}
