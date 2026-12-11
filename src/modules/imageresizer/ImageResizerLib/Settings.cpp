#include "pch.h"
#include "Settings.h"
#include "ImageResizerConstants.h"

#include <common/utils/json.h>
#include <common/SettingsAPI/settings_helpers.h>
#include <filesystem>
#include <commctrl.h>

namespace
{
    const wchar_t c_imageResizerDataFilePath[] = L"\\image-resizer-settings.json";
    const wchar_t c_rootRegPath[] = L"Software\\Microsoft\\ImageResizer";
    const wchar_t c_enabled[] = L"enabled";
    const wchar_t c_ImageResizer[] = L"Image Resizer";

    unsigned int RegReadInteger(const std::wstring& valueName, unsigned int defaultValue)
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

    bool RegReadBoolean(const std::wstring& valueName, bool defaultValue)
    {
        DWORD value = RegReadInteger(valueName.c_str(), defaultValue ? 1 : 0);
        return (value == 0) ? false : true;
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
}

ImageResizerSettings::ImageResizerSettings()
{
    const std::wstring rootSavePath = PTSettingsHelper::get_root_save_folder_location();
    generalJsonFilePath = rootSavePath + L"\\settings.json";
    const std::wstring savePath = rootSavePath + L"\\" + ImageResizerConstants::ModuleSaveFolderKey;
    jsonFilePath = savePath + std::wstring(c_imageResizerDataFilePath);

    // Fast path: when image-resizer-settings.json already exists, skip legacy folder/registry
    // migration and skip parsing the empty marker file.
    if (GetFileAttributesW(jsonFilePath.c_str()) == INVALID_FILE_ATTRIBUTES)
    {
        const std::wstring oldSavePath = rootSavePath + L"\\" + ImageResizerConstants::ModuleOldSaveFolderKey;
        std::error_code ec;
        if (GetFileAttributesW(oldSavePath.c_str()) != INVALID_FILE_ATTRIBUTES)
        {
            std::filesystem::create_directories(savePath, ec);
            std::filesystem::copy(oldSavePath, savePath, std::filesystem::copy_options::recursive | std::filesystem::copy_options::skip_existing, ec);
            std::filesystem::remove_all(oldSavePath, ec);
        }

        if (GetFileAttributesW(jsonFilePath.c_str()) == INVALID_FILE_ATTRIBUTES)
        {
            std::filesystem::create_directories(savePath, ec);
            MigrateFromRegistry();
            Save();
        }
    }

    RefreshEnabledState();
}

void ImageResizerSettings::Save()
{
    json::JsonObject jsonData;

    json::to_file(jsonFilePath, jsonData);
    GetSystemTimeAsFileTime(&lastLoadedTime);
}

void ImageResizerSettings::Load()
{
    if (GetFileAttributesW(jsonFilePath.c_str()) == INVALID_FILE_ATTRIBUTES)
    {
        std::error_code ec;
        std::filesystem::create_directories(std::filesystem::path(jsonFilePath).parent_path(), ec);
        MigrateFromRegistry();

        Save();
    }
    else
    {
        ParseJson();
    }
}

void ImageResizerSettings::RefreshEnabledState()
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
        json::get(jsonSettings, c_enabled, modulesEnabledState, json::JsonObject{});
        json::get(modulesEnabledState, c_ImageResizer, settings.enabled, true);
    }
    catch (const winrt::hresult_error&)
    {
    }
}

void ImageResizerSettings::Reload()
{
    // Load json settings from data file if it is modified in the meantime.
    FILETIME lastModifiedTime{};
    if (LastModifiedTime(jsonFilePath, &lastModifiedTime) &&
        CompareFileTime(&lastModifiedTime, &lastLoadedTime) == 1)
    {
        Load();
    }
}

void ImageResizerSettings::MigrateFromRegistry()
{
    settings.enabled = RegReadBoolean(c_enabled, true);
}

void ImageResizerSettings::ParseJson()
{
    // NB: image-resizer-settings.json currently stores no settings (only acts as a migration marker).
    // Avoid reading and JSON-parsing an empty file until settings are added here.
    GetSystemTimeAsFileTime(&lastLoadedTime);
}

ImageResizerSettings& ImageResizerSettingsInstance()
{
    static ImageResizerSettings instance;
    return instance;
}