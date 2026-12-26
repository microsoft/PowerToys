#include "pch.h"
#include "SettingsFile.h"

#include <algorithm>
#include <fstream>

#include "KeyboardManagerConstants.h"

namespace
{
    enum class ReplaceResult
    {
        Done,

        // Another program has the target open (or it is denied for the moment): worth trying again.
        Busy,

        Failed,
    };

    constexpr int ReplaceAttempts = 10;
    constexpr DWORD ReplaceRetryDelayMs = 50;

    // One attempt. Leaves no temporary file behind unless it returns Done (then it is the new file).
    ReplaceResult TryReplaceJsonOnce(const std::wstring& filePath, const json::JsonObject& object) noexcept
    {
        // Declared outside the try because the cleanup below needs it, but built inside: building a
        // string can throw (out of memory), and this function is noexcept.
        std::wstring temporaryPath;
        ReplaceResult result = ReplaceResult::Failed;

        try
        {
            temporaryPath = filePath + L"." + std::to_wstring(GetCurrentProcessId()) + L"." + std::to_wstring(GetCurrentThreadId()) + L".tmp";

            {
                std::ofstream stream{ temporaryPath, std::ios::binary | std::ios::trunc };
                stream.exceptions(std::ios::failbit | std::ios::badbit);

                const std::string serialized = winrt::to_string(object.Stringify());
                stream.write(serialized.data(), static_cast<std::streamsize>(serialized.size()));
                stream.flush();
                stream.close();
            }

            if (MoveFileExW(temporaryPath.c_str(), filePath.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH))
            {
                return ReplaceResult::Done;
            }

            // A reader that opened the target without delete sharing (the editor and the Settings app
            // read it that way) fails the rename with a sharing violation until it closes the file.
            // Access denied can be the same thing, but for a read-only target it is permanent.
            const DWORD error = GetLastError();
            if (error == ERROR_SHARING_VIOLATION)
            {
                result = ReplaceResult::Busy;
            }
            else if (error == ERROR_ACCESS_DENIED)
            {
                const DWORD attributes = GetFileAttributesW(filePath.c_str());
                const bool readOnly = attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_READONLY) != 0;
                result = readOnly ? ReplaceResult::Failed : ReplaceResult::Busy;
            }
        }
        catch (...)
        {
            result = ReplaceResult::Failed;
        }

        if (!temporaryPath.empty())
        {
            DeleteFileW(temporaryPath.c_str());
        }

        return result;
    }
}

namespace KeyboardManagerSettingsFile
{
    bool WriteJsonAtomically(const std::wstring& filePath, const json::JsonObject& object)
    {
        for (int attempt = 1;; ++attempt)
        {
            const ReplaceResult result = TryReplaceJsonOnce(filePath, object);
            if (result != ReplaceResult::Busy || attempt >= ReplaceAttempts)
            {
                return result == ReplaceResult::Done;
            }

            Sleep(ReplaceRetryDelayMs);
        }
    }

    bool WriteActiveConfiguration(const std::wstring& settingsPath, const std::wstring& profile)
    {
        try
        {
            for (int attempt = 1;; ++attempt)
            {
                // Read again on every attempt: what is written must be the file as it is now, with only
                // the active profile changed.
                const auto parsed = json::from_file(settingsPath);
                if (!parsed.has_value())
                {
                    return false;
                }

                json::JsonObject root = parsed.value();
                json::JsonObject properties = root.HasKey(L"properties") ? root.GetNamedObject(L"properties") : json::JsonObject{};

                // The file already names this profile (the switch was saved before and only its reload
                // failed): there is nothing to save. Replacing the file all the same would rewrite
                // settings.json on every repeated request, and each rewrite can lose a change another
                // program saves at that moment. Only the exact name in the expected shape counts;
                // anything else is written as asked.
                if (const auto active = properties.TryLookup(KeyboardManagerConstants::ActiveConfigurationSettingName); active && active.ValueType() == json::JsonValueType::Object)
                {
                    // The type was checked above, so this does not throw. (IJsonValue::GetObject is not
                    // used: <windows.h> defines GetObject as a macro.)
                    const auto value = properties.GetNamedObject(KeyboardManagerConstants::ActiveConfigurationSettingName).TryLookup(L"value");
                    if (value && value.ValueType() == json::JsonValueType::String && std::wstring_view{ value.GetString() } == profile)
                    {
                        return true;
                    }
                }

                json::JsonObject activeConfiguration;
                activeConfiguration.SetNamedValue(L"value", json::JsonValue::CreateStringValue(profile));
                properties.SetNamedValue(KeyboardManagerConstants::ActiveConfigurationSettingName, activeConfiguration);
                root.SetNamedValue(L"properties", properties);

                const ReplaceResult result = TryReplaceJsonOnce(settingsPath, root);
                if (result != ReplaceResult::Busy || attempt >= ReplaceAttempts)
                {
                    return result == ReplaceResult::Done;
                }

                Sleep(ReplaceRetryDelayMs);
            }
        }
        catch (...)
        {
            return false;
        }
    }

    bool IsSameProfile(const std::wstring& left, const std::wstring& right) noexcept
    {
        return CompareStringOrdinal(left.c_str(), static_cast<int>(left.size()), right.c_str(), static_cast<int>(right.size()), TRUE) == CSTR_EQUAL;
    }

    bool IsReservedProfileName(const std::wstring& name) noexcept
    {
        constexpr std::wstring_view editorStores = L"editorSettings";
        return name.find(L'.') != std::wstring::npos ||
               IsSameProfile(name, L"settings") ||
               IsSameProfile(name.substr(0, editorStores.size()), std::wstring{ editorStores }) ||
               IsSameProfile(name, L"deviceProfiles") ||
               IsSameProfile(name, L"profileMetadata");
    }

    bool IsActivatableProfileName(const std::wstring& name) noexcept
    {
        constexpr std::wstring_view invalid = L"\\/:*?\"<>|";
        return !name.empty() && !IsReservedProfileName(name) &&
               std::none_of(name.begin(), name.end(), [invalid](const wchar_t c) { return c < L' ' || invalid.find(c) != std::wstring_view::npos; });
    }

    std::vector<std::wstring> ListedProfiles(const json::JsonObject& properties) noexcept
    {
        std::vector<std::wstring> profiles;
        try
        {
            const auto list = properties.GetNamedObject(L"keyboardConfigurations", nullptr);
            if (!list)
            {
                return profiles;
            }

            const auto value = list.TryLookup(L"value");
            if (!value || value.ValueType() != json::JsonValueType::Array)
            {
                return profiles;
            }

            for (const auto& entry : value.GetArray())
            {
                if (entry.ValueType() == json::JsonValueType::String)
                {
                    profiles.emplace_back(entry.GetString());
                }
            }
        }
        catch (...)
        {
            // keyboardConfigurations is not an object: no list.
        }

        return profiles;
    }

    std::wstring NextProfileInCycle(const std::vector<std::wstring>& listed, const std::wstring& current, const std::function<bool(const std::wstring&)>& canActivate)
    {
        // "default" always exists (it needs no file) and the editor's picker always offers it, but the
        // list holds it only once something has written it there. Without it, a list of only named
        // profiles could be left from "default" and never come back to it.
        std::vector<std::wstring> profiles;
        bool defaultListed = false;
        for (const auto& profile : listed)
        {
            defaultListed = defaultListed || IsSameProfile(profile, KeyboardManagerConstants::DefaultConfiguration);
        }

        if (!defaultListed)
        {
            profiles.emplace_back(KeyboardManagerConstants::DefaultConfiguration);
        }

        // The same profile can be listed twice in different case (a restored settings backup is merged
        // in by exact spelling). Keep the first spelling, as the editor's list does: with both kept, the
        // step after the second one is looked up at the first one, and the entries after the second
        // are never reached.
        for (const auto& profile : listed)
        {
            bool seen = false;
            for (const auto& kept : profiles)
            {
                seen = seen || IsSameProfile(kept, profile);
            }

            if (!seen)
            {
                profiles.push_back(profile);
            }
        }

        const size_t count = profiles.size();
        size_t start = 0; // the entry after `current`; the first entry when `current` is not listed
        for (size_t i = 0; i < count; ++i)
        {
            if (IsSameProfile(profiles[i], current))
            {
                start = i + 1;
                break;
            }
        }

        for (size_t step = 0; step < count; ++step)
        {
            const std::wstring& candidate = profiles[(start + step) % count];
            if (!IsSameProfile(candidate, current) && canActivate(candidate))
            {
                return candidate;
            }
        }

        return {};
    }
}
