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
    const int MAX_INPUT_STRING_LEN = 1024;

    const wchar_t c_rootRegPath[] = L"Software\\Microsoft\\PowerRename";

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

std::wstring GetRegString(const std::wstring& valueName, const std::wstring& subPath)
{
    wchar_t value[MAX_INPUT_STRING_LEN];
    value[0] = L'\0';
    DWORD type = REG_SZ;
    DWORD size = MAX_INPUT_STRING_LEN * sizeof(wchar_t);
    std::wstring completePath = std::wstring(c_rootRegPath) + subPath;
    if (SHGetValue(HKEY_CURRENT_USER, completePath.c_str(), valueName.c_str(), &type, value, &size) == ERROR_SUCCESS)
    {
        return std::wstring(value);
    }
    return std::wstring{};
}

unsigned int GetRegNumber(const std::wstring& valueName, unsigned int defaultValue)
{
    DWORD type = REG_DWORD;
    DWORD data = 0;
    DWORD size = sizeof(DWORD);
    if (SHGetValue(HKEY_CURRENT_USER, c_rootRegPath, valueName.c_str(), &type, &data, &size) == ERROR_SUCCESS)
    {
        return data;
    }
    return defaultValue;
}

void SetRegNumber(const std::wstring& valueName, unsigned int value)
{
    SHSetValue(HKEY_CURRENT_USER, c_rootRegPath, valueName.c_str(), REG_DWORD, &value, sizeof(value));
}

bool GetRegBoolean(const std::wstring& valueName, bool defaultValue)
{
    DWORD value = GetRegNumber(valueName.c_str(), defaultValue ? 1 : 0);
    return (value == 0) ? false : true;
}

void SetRegBoolean(const std::wstring& valueName, bool value)
{
    SetRegNumber(valueName, value ? 1 : 0);
}

bool LastModifiedTime(const std::wstring& filePath, FILETIME* lpFileTime)
{
    WIN32_FILE_ATTRIBUTE_DATA attr{};
    if (GetFileAttributesExW(filePath.c_str(), GetFileExInfoStandard, &attr))
    {
        *lpFileTime = attr.ftLastWriteTime;
        return true;
    }
    return false;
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

        Save();
        WriteFlags();
    }
    else
    {
        flagsLoaded = false;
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
    settings.flags = GetRegNumber(c_flags, 0);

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
    std::ifstream file(UIFlagsFilePath, std::ios::binary);
    if (file.is_open())
    {
        file >> settings.flags;
    }
    flagsLoaded = true;
}

void CSettings::WriteFlags()
{
    std::ofstream file(UIFlagsFilePath, std::ios::binary);
    if (file.is_open())
    {
        file << settings.flags;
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
