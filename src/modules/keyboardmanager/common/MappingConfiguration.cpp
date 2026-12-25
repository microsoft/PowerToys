#include "pch.h"
#include "MappingConfiguration.h"

#include <algorithm>
#include <filesystem>

#include <common/SettingsAPI/settings_objects.h>
#include <common/SettingsAPI/settings_helpers.h>
#include <common/logger/logger.h>

#include "KeyboardManagerConstants.h"
#include "Shortcut.h"
#include "ShortcutMappingText.h"
#include "RemapShortcut.h"
#include "Helpers.h"
#include "SettingsFile.h"

namespace
{
    std::wstring NormalizeApplicationName(std::wstring_view app)
    {
        std::wstring processName(app);
        std::transform(processName.begin(), processName.end(), processName.begin(), towlower);
        return processName;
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
    const auto process_name = NormalizeApplicationName(app);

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

bool MappingConfiguration::LoadAppSpecificShortcutRemaps(const json::JsonObject& remapShortcutsData,
                                                          const std::vector<std::wstring_view>& entries,
                                                          std::wstring_view section,
                                                          ElevatedShortcutApproval::Mappings& nextElevatedShortcuts)
{
    bool result = true;

    try
    {
        auto appSpecificRemapShortcuts = remapShortcutsData.GetNamedArray(KeyboardManagerConstants::AppSpecificRemapShortcutsSettingName);
        for (uint32_t index = 0; index < appSpecificRemapShortcuts.Size(); ++index)
        {
            try
            {
                const auto it = appSpecificRemapShortcuts.GetAt(index);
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

                    if (AddAppSpecificShortcut(targetApp.c_str(), originalShortcut, tempShortcut) &&
                        tempShortcut.elevationLevel == Shortcut::ElevationLevel::Elevated)
                    {
                        auto& added = std::get<Shortcut>(appSpecificShortcutReMap.at(NormalizeApplicationName(targetApp.c_str())).at(originalShortcut).targetShortcut);
                        if (entries.size() == appSpecificRemapShortcuts.Size())
                        {
                            added.elevatedProgramApproval = nextElevatedShortcuts.ReuseOrCreateApproval(section, entries[index], elevatedShortcuts);
                        }
                    }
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

bool MappingConfiguration::LoadShortcutRemaps(const json::JsonObject& jsonData, const std::wstring& objectName,
                                              std::wstring_view source, ElevatedShortcutApproval::Mappings& nextElevatedShortcuts)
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
                const auto entries = ShortcutMappingText::ReadEntries(source, objectName, KeyboardManagerConstants::GlobalRemapShortcutsSettingName);
                const auto section = currentConfig + L":" + objectName + L":global";
                for (uint32_t index = 0; index < globalRemapShortcuts.Size(); ++index)
                {
                    try
                    {
                        const auto it = globalRemapShortcuts.GetAt(index);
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

                            if (AddOSLevelShortcut(originalShortcut, tempShortcut) &&
                                tempShortcut.elevationLevel == Shortcut::ElevationLevel::Elevated &&
                                entries.size() == globalRemapShortcuts.Size())
                            {
                                std::get<Shortcut>(osLevelShortcutReMap.at(originalShortcut).targetShortcut).elevatedProgramApproval =
                                    nextElevatedShortcuts.ReuseOrCreateApproval(section, entries[index], elevatedShortcuts);
                            }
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
            result = result && LoadAppSpecificShortcutRemaps(
                remapShortcutsData,
                ShortcutMappingText::ReadEntries(source, objectName, KeyboardManagerConstants::AppSpecificRemapShortcutsSettingName),
                currentConfig + L":" + objectName + L":appSpecific", nextElevatedShortcuts);
        }
    }
    catch (...)
    {
        Logger::error(L"Improper JSON format for shortcut remaps. Skip to next remap type");
        result = false;
    }

    return result;
}

bool MappingConfiguration::LoadSettings(LoadOutcome* outcome)
{
    Logger::trace(L"SettingsHelper::LoadSettings()");
    configurationNameResolved = false;
    LoadOutcome ignoredOutcome;
    LoadOutcome& loadOutcome = outcome ? *outcome : ignoredOutcome;
    loadOutcome = LoadOutcome::Failed;
    try
    {
        PowerToysSettings::PowerToyValues settings = PowerToysSettings::PowerToyValues::load_from_settings_file(KeyboardManagerConstants::ModuleName);
        auto current_config = settings.get_string_value(KeyboardManagerConstants::ActiveConfigurationSettingName);

        if (!current_config)
        {
            return false;
        }

        // A settings.json restored from a backup or edited by hand can name one of the module's own
        // files ("deviceProfiles") as the active profile. Such a file is never loaded as mappings (a
        // later save would also write mappings over it): the built-in profile is used instead.
        if (!KeyboardManagerSettingsFile::IsActivatableProfileName(*current_config))
        {
            Logger::error(L"The active profile named in settings.json is not a profile name; using '{}'", KeyboardManagerConstants::DefaultConfiguration);
            current_config = KeyboardManagerConstants::DefaultConfiguration;
        }

        currentConfig = *current_config;
        configurationNameResolved = true;

        // Read the config file and load the remaps.
        // The text is kept (source): the approvals of elevated shortcuts are keyed by each entry's text
        // (ShortcutMappingText). A file that can't be opened or parsed leaves configFile empty, as
        // json::from_file did.
        const auto configPath = PTSettingsHelper::get_module_save_folder_location(KeyboardManagerConstants::ModuleName) + L"\\" + *current_config + L".json";
        winrt::hstring source;
        std::optional<json::JsonObject> configFile;
        try
        {
            std::ifstream file(configPath, std::ios::binary);
            if (file)
            {
                const std::string bytes{ std::istreambuf_iterator<char>{ file }, std::istreambuf_iterator<char>{} };
                source = winrt::to_hstring(bytes);
                configFile = json::JsonObject::Parse(source);
            }
        }
        catch (...)
        {
            configFile.reset();
        }

        if (!configFile)
        {
            // Distinguish a genuinely absent profile from a transient read failure — the read above
            // gives the same empty result for both, but they need opposite handling. Clear only when the
            // file is *confirmed* absent: std::filesystem::exists also returns false when the check
            // itself fails (ec set, e.g. a momentary directory lock), and that uncertainty must fall to
            // the safe side (keep the tables), never the destructive side (wipe every remap).
            std::error_code ec;
            const bool configExists = std::filesystem::exists(configPath, ec);
            if (!configExists && !ec)
            {
                // The profile's config file does not exist — a deleted profile that another path can
                // still make active (a cycle-hotkey step, or a fresh setup with no default.json yet).
                // Clear every remap table so the previous profile's mappings don't stay live under the
                // now-empty profile; without this the engine returns here with its old tables intact
                // and strands them. Covers every switch path (the editor also guarantees the fallback
                // file exists via ProfileManager.EnsureDefaultProfileExists).
                ClearSingleKeyRemaps();
                ClearSingleKeyToTextRemaps();
                ClearSingleKeyAloneRemaps();
                ClearOSLevelShortcuts();
                ClearAppSpecificShortcuts();
                loadOutcome = LoadOutcome::ConfirmedAbsent;
            }
            else
            {
                // The file exists but couldn't be read/parsed right now (a transient read while another
                // process is mid-write), or the existence check itself failed — either way keep the
                // current tables and let the next settings-changed event retry, rather than disabling
                // every remap on a momentary failure (matching SwitchActiveProfile's "leave it
                // untouched" stance).
                Logger::error(L"MappingConfiguration::LoadSettings: '{}.json' could not be read and is not confirmed absent; keeping current remaps", *current_config);
            }

            return false;
        }

        ElevatedShortcutApproval::Mappings nextElevatedShortcuts;

        bool result = LoadSingleKeyRemaps(*configFile);
        ClearOSLevelShortcuts();
        ClearAppSpecificShortcuts();
        result = LoadShortcutRemaps(*configFile, KeyboardManagerConstants::RemapShortcutsSettingName, source, nextElevatedShortcuts) && result;
        result = LoadShortcutRemaps(*configFile, KeyboardManagerConstants::RemapShortcutsToTextSettingName, source, nextElevatedShortcuts) && result;
        result = LoadSingleKeyToTextRemaps(*configFile) && result;

        loadOutcome = LoadOutcome::Loaded;
        elevatedShortcuts.ReplaceWith(std::move(nextElevatedShortcuts));
        return result;
    }
    catch (...)
    {
        Logger::error(L"SettingsHelper::LoadSettings() failed");
    }

    return false;
}

void MappingConfiguration::SwapMappings(MappingConfiguration& other) noexcept
{
    singleKeyReMap.swap(other.singleKeyReMap);
    aloneSingleKeyReMap.swap(other.aloneSingleKeyReMap);
    scanMap.swap(other.scanMap);
    singleKeyToTextReMap.swap(other.singleKeyToTextReMap);
    osLevelShortcutReMap.swap(other.osLevelShortcutReMap);
    osLevelShortcutReMapSortedKeys.swap(other.osLevelShortcutReMapSortedKeys);
    appSpecificShortcutReMap.swap(other.appSpecificShortcutReMap);
    appSpecificShortcutReMapSortedKeys.swap(other.appSpecificShortcutReMapSortedKeys);
    currentConfig.swap(other.currentConfig);
    std::swap(configurationNameResolved, other.configurationNameResolved);
    elevatedShortcuts.Swap(other.elevatedShortcuts);
}

void MappingConfiguration::ReuseElevatedShortcutApprovalsOf(MappingConfiguration& current) noexcept
{
    // The loaded tables hold approvals of their own. An elevated shortcut whose mapping is the same as
    // one in use gets the approval in use instead, so the swap keeps it, as a load into the
    // configuration in use would (ElevatedShortcutApproval::Mappings::ReuseOrCreateApproval).
    elevatedShortcuts.ReuseApprovalsOf(current.elevatedShortcuts, [this](const ElevatedShortcutApproval::Approval& loaded, const ElevatedShortcutApproval::Approval& inUse) noexcept {
        const auto replace = [&](RemapShortcut& remap) noexcept {
            if (auto* shortcut = std::get_if<Shortcut>(&remap.targetShortcut); shortcut && shortcut->elevatedProgramApproval == loaded)
            {
                shortcut->elevatedProgramApproval = inUse;
            }
        };

        for (auto& [original, remap] : osLevelShortcutReMap)
        {
            replace(remap);
        }

        for (auto& [app, shortcuts] : appSpecificShortcutReMap)
        {
            for (auto& [original, remap] : shortcuts)
            {
                replace(remap);
            }
        }
    });
}

void MappingConfiguration::TakeElevatedShortcutApprovalsOf(MappingConfiguration& loaded) noexcept
{
    // As for a swap: the entries that are unchanged take the approvals in use, and the approvals in
    // use whose entry is gone (or changed) are marked removed.
    loaded.ReuseElevatedShortcutApprovalsOf(*this);

    // The tables in use stay, so their shortcuts take what the loaded ones now hold: the approval in
    // use for an unchanged entry (no change), a fresh one for a changed entry. Equal tables list
    // their entries in the same order (HasSameBindings); a pair that does not match is left alone.
    const auto take = [](ShortcutRemapTable& inUse, const ShortcutRemapTable& from) noexcept {
        auto source = from.begin();
        for (auto target = inUse.begin(); target != inUse.end() && source != from.end(); ++target, ++source)
        {
            auto* shortcut = std::get_if<Shortcut>(&target->second.targetShortcut);
            const auto* loadedShortcut = std::get_if<Shortcut>(&source->second.targetShortcut);
            if (shortcut && loadedShortcut && target->first == source->first)
            {
                shortcut->elevatedProgramApproval = loadedShortcut->elevatedProgramApproval;
            }
        }
    };

    take(osLevelShortcutReMap, loaded.osLevelShortcutReMap);
    for (auto& [app, shortcuts] : appSpecificShortcutReMap)
    {
        if (const auto other = loaded.appSpecificShortcutReMap.find(app); other != loaded.appSpecificShortcutReMap.end())
        {
            take(shortcuts, other->second);
        }
    }

    elevatedShortcuts.Swap(loaded.elevatedShortcuts);
}

namespace
{
    // Every field of a Shortcut that a profile stores; chordStarted is runtime state.
    bool SameShortcut(const Shortcut& a, const Shortcut& b)
    {
        return a.winKey == b.winKey && a.ctrlKey == b.ctrlKey && a.altKey == b.altKey && a.shiftKey == b.shiftKey &&
               a.actionKey == b.actionKey && a.secondKey == b.secondKey && a.exactMatch == b.exactMatch &&
               a.operationType == b.operationType && a.runProgramFilePath == b.runProgramFilePath &&
               a.runProgramArgs == b.runProgramArgs && a.runProgramStartInDir == b.runProgramStartInDir &&
               a.uriToOpen == b.uriToOpen && a.alreadyRunningAction == b.alreadyRunningAction &&
               a.elevationLevel == b.elevationLevel && a.startWindowType == b.startWindowType;
    }

    bool SameTarget(const KeyShortcutTextUnion& a, const KeyShortcutTextUnion& b)
    {
        if (a.index() != b.index())
        {
            return false;
        }

        if (const Shortcut* shortcut = std::get_if<Shortcut>(&a))
        {
            return SameShortcut(*shortcut, std::get<Shortcut>(b));
        }

        return a == b;
    }

    bool SameSingleKeyTable(const SingleKeyRemapTable& a, const SingleKeyRemapTable& b)
    {
        if (a.size() != b.size())
        {
            return false;
        }

        for (const auto& [key, target] : a)
        {
            const auto other = b.find(key);
            if (other == b.end() || !SameTarget(target, other->second))
            {
                return false;
            }
        }

        return true;
    }

    bool SameShortcutVector(const std::vector<Shortcut>& a, const std::vector<Shortcut>& b)
    {
        return std::equal(a.begin(), a.end(), b.begin(), b.end(), SameShortcut);
    }

    // Both maps are ordered by the same key comparison, so equal tables list their entries in the same
    // order.
    bool SameShortcutTable(const ShortcutRemapTable& a, const ShortcutRemapTable& b)
    {
        return std::equal(a.begin(), a.end(), b.begin(), b.end(), [](const auto& x, const auto& y) {
            return SameShortcut(x.first, y.first) && SameTarget(x.second.targetShortcut, y.second.targetShortcut);
        });
    }
}

bool MappingConfiguration::HasSameBindings(const MappingConfiguration& other) const
{
    return SameSingleKeyTable(singleKeyReMap, other.singleKeyReMap) &&
           SameSingleKeyTable(aloneSingleKeyReMap, other.aloneSingleKeyReMap) &&
           SameSingleKeyTable(singleKeyToTextReMap, other.singleKeyToTextReMap) &&
           scanMap == other.scanMap &&
           SameShortcutTable(osLevelShortcutReMap, other.osLevelShortcutReMap) &&
           SameShortcutVector(osLevelShortcutReMapSortedKeys, other.osLevelShortcutReMapSortedKeys) &&
           std::equal(appSpecificShortcutReMap.begin(), appSpecificShortcutReMap.end(), other.appSpecificShortcutReMap.begin(), other.appSpecificShortcutReMap.end(), [](const auto& x, const auto& y) {
               return x.first == y.first && SameShortcutTable(x.second, y.second);
           }) &&
           std::equal(appSpecificShortcutReMapSortedKeys.begin(), appSpecificShortcutReMapSortedKeys.end(), other.appSpecificShortcutReMapSortedKeys.begin(), other.appSpecificShortcutReMapSortedKeys.end(), [](const auto& x, const auto& y) {
               return x.first == y.first && SameShortcutVector(x.second, y.second);
           });
}

bool MappingConfiguration::IsConfigurationNameResolved() const
{
    return configurationNameResolved;
}

// Save the updated configuration.
bool MappingConfiguration::SaveSettingsToFile()
{
    bool result = true;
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
    remapKeysToText.SetNamedValue(KeyboardManagerConstants::InProcessRemapKeysSettingName, inProcessRemapKeysToTextArray);
    configJson.SetNamedValue(KeyboardManagerConstants::RemapKeysSettingName, remapKeys);
    configJson.SetNamedValue(KeyboardManagerConstants::RemapKeysToTextSettingName, remapKeysToText);
    configJson.SetNamedValue(KeyboardManagerConstants::RemapShortcutsSettingName, remapShortcuts);
    configJson.SetNamedValue(KeyboardManagerConstants::RemapShortcutsToTextSettingName, remapShortcutsToText);

    const std::wstring settingsFilePath = PTSettingsHelper::get_module_save_folder_location(KeyboardManagerConstants::ModuleName) + L"\\" + currentConfig + L".json";
    if (!KeyboardManagerSettingsFile::WriteJsonAtomically(settingsFilePath, configJson))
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
