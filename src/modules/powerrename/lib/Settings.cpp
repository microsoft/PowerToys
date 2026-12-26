#include "pch.h"
#include "Settings.h"
#include "PowerRenameInterfaces.h"
#include "Helpers.h"
#include <common/SettingsAPI/settings_helpers.h>

#include <filesystem>
#include <commctrl.h>
#include <algorithm>
#include <cmath>
#include <fstream>
#include <dll/PowerRenameConstants.h>

namespace
{
    const wchar_t c_powerRenameDataFilePath[] = L"\\power-rename-settings.json";
    const wchar_t c_powerRenameLastRunFilePath[] = L"\\power-rename-last-run-data.json";
    const wchar_t c_powerRenameUIFlagsFilePath[] = L"\\power-rename-ui-flags";

    const wchar_t c_enabled[] = L"Enabled";
    const wchar_t c_showIconOnMenu[] = L"ShowIcon";
    const wchar_t c_extendedContextMenuOnly[] = L"ExtendedContextMenuOnly";
    const wchar_t c_persistState[] = L"PersistState";
    const wchar_t c_maxMRUSize[] = L"MaxMRUSize";
    const wchar_t c_flags[] = L"Flags";
    const wchar_t c_searchText[] = L"SearchText";
    const wchar_t c_replaceText[] = L"ReplaceText";
    const wchar_t c_mruEnabled[] = L"MRUEnabled";
    const wchar_t c_useBoostLib[] = L"UseBoostLib";
    // Persist window size under explicit DIP keys so legacy files storing physical
    // pixels under LastWindowWidth/LastWindowHeight safely fall back to defaults.
    const wchar_t c_lastWindowWidthDip[] = L"LastWindowWidthDip";
    const wchar_t c_lastWindowHeightDip[] = L"LastWindowHeightDip";

    bool TryReadDipDimension(const json::JsonObject& json, const wchar_t* key, int& outValue)
    {
        try
        {
            if (!json::has(json, key, json::JsonValueType::Number))
            {
                return false;
            }

            constexpr double maxWindowDimensionDip = 100000.0;
            const double rawValue = json.GetNamedNumber(key);
            if (!std::isfinite(rawValue) || rawValue <= 0.0 || rawValue > maxWindowDimensionDip)
            {
                return false;
            }

            const int roundedValue = static_cast<int>(std::lround(rawValue));
            if (roundedValue <= 0)
            {
                return false;
            }

            outValue = roundedValue;
            return true;
        }
        catch (const winrt::hresult_error&)
        {
            return false;
        }
    }
}

CSettings::CSettings() :
    CSettings(
        PTSettingsHelper::get_powertoys_general_save_file_location(),
        PTSettingsHelper::get_module_save_folder_location(PowerRenameConstants::ModuleKey))
{
}

CSettings::CSettings(const std::wstring& generalJsonPath, const std::wstring& moduleFolderPath)
{
    generalJsonFilePath = generalJsonPath;
    moduleJsonFilePath = moduleFolderPath + std::wstring(c_powerRenameDataFilePath);
    UIFlagsFilePath = moduleFolderPath + std::wstring(c_powerRenameUIFlagsFilePath);
    RefreshEnabledState();
    Load();
}

void CSettings::Save()
{
    json::JsonObject jsonData;

    jsonData.SetNamedValue(c_showIconOnMenu, json::value(settings.showIconOnMenu));
    jsonData.SetNamedValue(c_extendedContextMenuOnly, json::value(settings.extendedContextMenuOnly));
    jsonData.SetNamedValue(c_persistState, json::value(settings.persistState));
    jsonData.SetNamedValue(c_mruEnabled, json::value(settings.MRUEnabled));
    jsonData.SetNamedValue(c_maxMRUSize, json::value(settings.maxMRUSize));
    jsonData.SetNamedValue(c_useBoostLib, json::value(settings.useBoostLib));

    json::to_file(moduleJsonFilePath, jsonData);
    GetSystemTimeAsFileTime(&lastLoadedTime);
}

void CSettings::Load()
{
    if (!std::filesystem::exists(moduleJsonFilePath))
    {
        MigrateFromRegistry();
        flagsLoaded = true;
        hasPersistedFlags = true;

        Save();
        WriteFlags();
    }
    else
    {
        flagsLoaded = false;
        hasPersistedFlags = false;
        ParseJson();
    }
}

void CSettings::Reload()
{
    // Load json settings from data file if it is modified in the meantime.
    FILETIME lastModifiedTime{};
    if (LastModifiedTime(moduleJsonFilePath, &lastModifiedTime) &&
            CompareFileTime(&lastModifiedTime, &lastLoadedTime) == 1)
    {
        Load();
    }
}

void CSettings::RefreshEnabledState()
{
    // Load json settings from data file if it is modified in the meantime.
    FILETIME lastModifiedTime{};
    if (!(LastModifiedTime(generalJsonFilePath, &lastModifiedTime) &&
          CompareFileTime(&lastModifiedTime, &lastLoadedGeneralSettingsTime) == 1))
        return;

    lastLoadedGeneralSettingsTime = lastModifiedTime;

    auto json = json::from_file(generalJsonFilePath);
    if (!json)
        return;

    const json::JsonObject& jsonSettings = json.value();
    try
    {
        json::JsonObject modulesEnabledState;
        json::get(jsonSettings, L"enabled", modulesEnabledState, json::JsonObject{});
        json::get(modulesEnabledState, L"PowerRename", settings.enabled, true);
    }
    catch (const winrt::hresult_error&)
    {
    }
}

void CSettings::MigrateFromRegistry()
{
    //settings.enabled = GetRegBoolean(c_enabled, true);
    settings.showIconOnMenu = GetRegBoolean(c_showIconOnMenu, true);
    settings.extendedContextMenuOnly = GetRegBoolean(c_extendedContextMenuOnly, false); // Disabled by default.
    settings.persistState = GetRegBoolean(c_persistState, true);
    settings.MRUEnabled = GetRegBoolean(c_mruEnabled, true);
    settings.maxMRUSize = GetRegNumber(c_maxMRUSize, 10);
    settings.flags = GetRegNumber(c_flags, EnumerateItems);

    LastRunSettingsInstance().SetSearchText(GetRegString(c_searchText, L""));
    LastRunSettingsInstance().SetReplaceText(GetRegString(c_replaceText, L""));

    settings.useBoostLib = false; // Never existed in registry, disabled by default.
}

void CSettings::ParseJson()
{
    auto json = json::from_file(moduleJsonFilePath);
    if (json)
    {
        const json::JsonObject& jsonSettings = json.value();
        try
        {
            if (json::has(jsonSettings, c_showIconOnMenu, json::JsonValueType::Boolean))
            {
                settings.showIconOnMenu = jsonSettings.GetNamedBoolean(c_showIconOnMenu);
            }
            if (json::has(jsonSettings, c_extendedContextMenuOnly, json::JsonValueType::Boolean))
            {
                settings.extendedContextMenuOnly = jsonSettings.GetNamedBoolean(c_extendedContextMenuOnly);
            }
            if (json::has(jsonSettings, c_persistState, json::JsonValueType::Boolean))
            {
                settings.persistState = jsonSettings.GetNamedBoolean(c_persistState);
            }
            if (json::has(jsonSettings, c_mruEnabled, json::JsonValueType::Boolean))
            {
                settings.MRUEnabled = jsonSettings.GetNamedBoolean(c_mruEnabled);
            }
            if (json::has(jsonSettings, c_maxMRUSize, json::JsonValueType::Number))
            {
                settings.maxMRUSize = static_cast<unsigned int>(jsonSettings.GetNamedNumber(c_maxMRUSize));
            }
            if (json::has(jsonSettings, c_useBoostLib, json::JsonValueType::Boolean))
            {
                settings.useBoostLib = jsonSettings.GetNamedBoolean(c_useBoostLib);
            }
        }
        catch (const winrt::hresult_error&)
        {
        }
    }
    GetSystemTimeAsFileTime(&lastLoadedTime);
}

void CSettings::ReadFlags() const
{
    unsigned int parsedFlags = 0;
    std::string token;
    std::string trailing;
    std::ifstream file(UIFlagsFilePath, std::ios::binary);
    if (file.is_open() && (file >> token) && !(file >> trailing))
    {
        const char* const begin = token.data();
        const char* const end = begin + token.size();
        const auto result = std::from_chars(begin, end, parsedFlags);
        if (result.ec == std::errc{} && result.ptr == end)
        {
            settings.flags = parsedFlags;
            hasPersistedFlags = true;
            flagsLoaded = true;
            return;
        }
    }

    settings.flags = 0;
    hasPersistedFlags = false;
    flagsLoaded = true;
}

void CSettings::WriteFlags()
{
    std::ofstream file(UIFlagsFilePath, std::ios::binary);
    if (file.is_open())
    {
        // Format with std::to_chars so process-wide std::locale::global changes
        // (e.g., from Helpers.cpp date formatting) never insert thousands separators.
        char buffer[16]{};
        const auto result = std::to_chars(buffer, buffer + sizeof(buffer), settings.flags);
        if (result.ec == std::errc{})
        {
            file.write(buffer, result.ptr - buffer);
        }
    }
}

CSettings& CSettingsInstance()
{
    static CSettings instance;
    return instance;
}

LastRunSettings& LastRunSettingsInstance()
{
    static LastRunSettings instance;
    return instance;
}

WindowRect CalculateCenteredWindowRect(int widthDip, int heightDip, unsigned int targetDpi, int workAreaX, int workAreaY, int workAreaWidth, int workAreaHeight) noexcept
{
    constexpr unsigned int defaultDpi = USER_DEFAULT_SCREEN_DPI;
    const unsigned int effectiveDpi = targetDpi == 0 ? defaultDpi : targetDpi;
    const int effectiveWidthDip = widthDip <= 0 ? LastRunSettings::DEFAULT_WINDOW_WIDTH : widthDip;
    const int effectiveHeightDip = heightDip <= 0 ? LastRunSettings::DEFAULT_WINDOW_HEIGHT : heightDip;

    const int scaledWidth = static_cast<int>(std::lround(static_cast<double>(effectiveWidthDip) * static_cast<double>(effectiveDpi) / static_cast<double>(defaultDpi)));
    const int scaledHeight = static_cast<int>(std::lround(static_cast<double>(effectiveHeightDip) * static_cast<double>(effectiveDpi) / static_cast<double>(defaultDpi)));

    const int width = workAreaWidth > 0 ? std::min(scaledWidth, workAreaWidth) : scaledWidth;
    const int height = workAreaHeight > 0 ? std::min(scaledHeight, workAreaHeight) : scaledHeight;

    const int x = workAreaWidth > 0 ? workAreaX + (workAreaWidth - width) / 2 : workAreaX;
    const int y = workAreaHeight > 0 ? workAreaY + (workAreaHeight - height) / 2 : workAreaY;

    return WindowRect{ x, y, width, height };
}

std::pair<int, int> PhysicalPixelsToDips(int widthPx, int heightPx, unsigned int windowDpi) noexcept
{
    constexpr unsigned int defaultDpi = USER_DEFAULT_SCREEN_DPI;
    const unsigned int effectiveDpi = windowDpi == 0 ? defaultDpi : windowDpi;

    const int widthDip = static_cast<int>(std::lround(static_cast<double>(widthPx) * static_cast<double>(defaultDpi) / static_cast<double>(effectiveDpi)));
    const int heightDip = static_cast<int>(std::lround(static_cast<double>(heightPx) * static_cast<double>(defaultDpi) / static_cast<double>(effectiveDpi)));

    return { widthDip, heightDip };
}

#pragma warning(suppress : 26497)
unsigned int ResolveInitialUIFlags(bool persistState, std::optional<unsigned int> persistedFlags) noexcept
{
    if (persistState && persistedFlags.has_value())
    {
        return *persistedFlags;
    }

    return static_cast<unsigned int>(EnumerateItems);
}

#pragma warning(suppress : 26497)
PowerRenameUIFlagState FlagsToUIState(unsigned int flags) noexcept
{
    PowerRenameUIFlagState state{};
    state.caseSensitive = (flags & CaseSensitive) != 0;
    state.matchAllOccurrences = (flags & MatchAllOccurrences) != 0;
    state.useRegularExpressions = (flags & UseRegularExpressions) != 0;
    state.enumerateItems = (flags & EnumerateItems) != 0;
    state.randomizeItems = (flags & RandomizeItems) != 0;
    state.includeFiles = (flags & ExcludeFiles) == 0;
    state.includeFolders = (flags & ExcludeFolders) == 0;
    state.includeSubfolders = (flags & ExcludeSubfolders) == 0;

    if (flags & NameOnly)
    {
        state.renamePartsIndex = 1;
    }
    else if (flags & ExtensionOnly)
    {
        state.renamePartsIndex = 2;
    }
    else
    {
        state.renamePartsIndex = 0;
    }

    if (flags & Uppercase)
    {
        state.uppercase = true;
    }
    else if (flags & Lowercase)
    {
        state.lowercase = true;
    }
    else if (flags & TitleCase)
    {
        state.titleCase = true;
    }
    else if (flags & Capitalized)
    {
        state.capitalized = true;
    }
    else if (flags & SentenceCase)
    {
        state.sentenceCase = true;
    }

    if (flags & ModificationTime)
    {
        state.fileTimePartsIndex = 1;
    }
    else if (flags & AccessTime)
    {
        state.fileTimePartsIndex = 2;
    }
    else
    {
        state.fileTimePartsIndex = 0;
    }

    state.metadataSourceIndex = (flags & MetadataSourceXMP) != 0 ? 1 : 0;

    return state;
}

bool PersistPowerRenameSettings(
    CSettings& settings,
    LastRunSettings& lastRunSettings,
    unsigned int flags,
    const std::wstring& searchTerm,
    const std::wstring& replaceTerm,
    const std::function<void(const wchar_t*)>& addSearchMRU,
    const std::function<void(const wchar_t*)>& addReplaceMRU)
{
    const bool persistState = settings.GetPersistState();
    if (persistState)
    {
        settings.SetFlags(flags);
        lastRunSettings.SetSearchText(searchTerm);
        lastRunSettings.SetReplaceText(replaceTerm);
    }

    if (settings.GetMRUEnabled())
    {
        if (!searchTerm.empty() && addSearchMRU)
        {
            addSearchMRU(searchTerm.c_str());
        }

        if (!replaceTerm.empty() && addReplaceMRU)
        {
            addReplaceMRU(replaceTerm.c_str());
        }
    }

    return persistState;
}

LastRunSettings::LastRunSettings() :
    LastRunSettings(PTSettingsHelper::get_module_save_folder_location(PowerRenameConstants::ModuleKey) + c_powerRenameLastRunFilePath)
{
}

LastRunSettings::LastRunSettings(const std::wstring& settingsFilePath) :
    lastRunSettingsFilePath(settingsFilePath)
{
    Load();
}

void LastRunSettings::Load()
{
    searchText.clear();
    replaceText.clear();
    lastWindowWidth = DEFAULT_WINDOW_WIDTH;
    lastWindowHeight = DEFAULT_WINDOW_HEIGHT;

    auto json = json::from_file(lastRunSettingsFilePath);
    if (!json)
    {
        return;
    }

    json::get(*json, c_searchText, searchText, L"");
    json::get(*json, c_replaceText, replaceText, L"");

    int loadedWidthDip = DEFAULT_WINDOW_WIDTH;
    int loadedHeightDip = DEFAULT_WINDOW_HEIGHT;
    if (TryReadDipDimension(*json, c_lastWindowWidthDip, loadedWidthDip) &&
        TryReadDipDimension(*json, c_lastWindowHeightDip, loadedHeightDip))
    {
        lastWindowWidth = std::max(loadedWidthDip, DEFAULT_WINDOW_WIDTH);
        lastWindowHeight = std::max(loadedHeightDip, DEFAULT_WINDOW_HEIGHT);
    }
}

void LastRunSettings::Save()
{
    json::JsonObject json;

    json.SetNamedValue(c_searchText, json::value(searchText));
    json.SetNamedValue(c_replaceText, json::value(replaceText));
    json.SetNamedValue(c_lastWindowWidthDip, json::value(lastWindowWidth));
    json.SetNamedValue(c_lastWindowHeightDip, json::value(lastWindowHeight));

    const auto parentPath = std::filesystem::path(lastRunSettingsFilePath).parent_path();
    if (!parentPath.empty())
    {
        std::error_code ec;
        std::filesystem::create_directories(parentPath, ec);
    }

    json::to_file(lastRunSettingsFilePath, json);
}
