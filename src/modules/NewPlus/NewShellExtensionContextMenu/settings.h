#pragma once

#include <windows.h>
#include <string>

class NewSettings
{
public:
    explicit NewSettings(UINT defaultFolderResource);

    bool GetEnabled();
    bool GetHideFileExtension() const;
    void SetHideFileExtension(const bool hide_file_extension);
    bool GetHideStartingDigits() const;
    void SetHideStartingDigits(const bool hide_starting_digits);
    bool GetReplaceVariables() const;
    void SetReplaceVariables(const bool resolve_variables);
    std::wstring GetTemplateLocation() const;
    void SetTemplateLocation(const std::wstring template_location);
    bool GetHideBuiltInNew();
    void SetHideBuiltInNew(const bool hide_built_in_new);

    void Save();
    void Load();

private:
    struct Settings
    {
        // These values are not used
        bool enabled{ false };
        bool hide_file_extension{ true };
        bool hide_starting_digits{ true };
        bool replace_variables{ true };
        std::wstring template_location;
        bool hide_built_in_new_preference{ false };
    };

    void RefreshEnabledState();
    void InitializeWithDefaultSettings();
    std::wstring GetTemplateLocationDefaultPath() const;

    void Reload();
    void ParseJson();

    UINT default_folder_resource;
    Settings new_settings;
    std::wstring general_settings_json_file_path;
    std::wstring new_settings_json_file_path;
    FILETIME general_settings_last_loaded_timestamp{};
    FILETIME new_settings_last_loaded_timestamp{};
};

NewSettings& NewSettingsInstance();
