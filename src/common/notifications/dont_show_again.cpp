#include "pch.h"
#include "dont_show_again.h"

namespace
{
    std::optional<time_t> read_last_disabled_time(const wchar_t* registry_path)
    {
        time_t last_disabled_time{};
        DWORD time_size = static_cast<DWORD>(sizeof(last_disabled_time));
        if (RegGetValueW(HKEY_CURRENT_USER,
                         registry_path,
                         nullptr,
                         RRF_RT_REG_QWORD,
                         nullptr,
                         &last_disabled_time,
                         &time_size) != ERROR_SUCCESS)
        {
            return std::nullopt;
        }
        return last_disabled_time;
    }
}

namespace notifications
{
    bool disable_toast(const wchar_t* registry_path)
    {
        HKEY key{};
        if (RegCreateKeyExW(HKEY_CURRENT_USER,
                            registry_path,
                            0,
                            nullptr,
                            REG_OPTION_NON_VOLATILE,
                            KEY_ALL_ACCESS,
                            nullptr,
                            &key,
                            nullptr) != ERROR_SUCCESS)
        {
            return false;
        }
        const auto now = timeutil::now();
        const size_t buf_size = sizeof(now);
        if (RegSetValueExW(key, nullptr, 0, REG_QWORD, reinterpret_cast<const BYTE*>(&now), buf_size) != ERROR_SUCCESS)
        {
            RegCloseKey(key);
            return false;
        }
        RegCloseKey(key);
        return true;
    }

    void enable_toast(const wchar_t* registry_path)
    {
        RegDeleteKeyValueW(HKEY_CURRENT_USER, registry_path, nullptr);
    }

    bool is_toast_disabled(const wchar_t* registry_path, const int64_t disable_interval_in_days)
    {
        const auto last_disabled_time = read_last_disabled_time(registry_path);
        return last_disabled_time.has_value() && timeutil::diff::in_days(timeutil::now(), *last_disabled_time) < disable_interval_in_days;
    }

    bool is_toast_permanently_disabled(const wchar_t* registry_path)
    {
        return read_last_disabled_time(registry_path).has_value();
    }
}
