#include "DistributionQuery.h"

#include <Windows.h>

#include <algorithm>

#include <common/SettingsAPI/settings_objects.h>
#include <common/utils/exec.h>

#include "Distributions.h"
#include "WslPathResources.h"

namespace
{
    constexpr wchar_t lxss_key[] = LR"(Software\Microsoft\Windows\CurrentVersion\Lxss)";
    constexpr DWORD installed_state = 1;

    std::wstring read_string(HKEY key, PCWSTR subkey, PCWSTR value)
    {
        wchar_t buffer[128]{};
        DWORD size = sizeof(buffer);
        if (RegGetValueW(key, subkey, value, RRF_RT_REG_SZ, nullptr, buffer, &size) != ERROR_SUCCESS)
        {
            return {};
        }
        return buffer;
    }

    bool equals_ignore_case(std::wstring_view left, std::wstring_view right)
    {
        return CompareStringOrdinal(left.data(), static_cast<int>(left.size()), right.data(), static_cast<int>(right.size()), TRUE) == CSTR_EQUAL;
    }

    std::wstring wsl_command(std::wstring_view arguments)
    {
        wchar_t system[MAX_PATH]{};
        const auto length = GetSystemDirectoryW(system, ARRAYSIZE(system));
        if (length == 0 || length >= ARRAYSIZE(system))
        {
            return {};
        }
        return L"\"" + std::wstring{ system } + L"\\wsl.exe\" " + std::wstring{ arguments };
    }

    bool is_running(const std::wstring& distribution)
    {
        const auto command = wsl_command(L"--list --running --quiet");
        const auto output = command.empty() ? std::nullopt : exec_and_read_output(command, 5000);
        if (!output)
        {
            return false;
        }
        return std::ranges::any_of(wsl_path::parse_distribution_list(*output), [&](const auto& name) { return equals_ignore_case(name, distribution); });
    }
}

std::vector<std::wstring> wsl_path::registered_distributions()
{
    HKEY rawKey = nullptr;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, lxss_key, 0, KEY_READ, &rawKey) != ERROR_SUCCESS)
    {
        return {};
    }
    const auto closeKey = wil::scope_exit([&] { RegCloseKey(rawKey); });

    const auto defaultId = read_string(rawKey, nullptr, L"DefaultDistribution");
    std::wstring defaultName;
    std::vector<std::wstring> names;
    for (DWORD index = 0;; ++index)
    {
        wchar_t id[64]{};
        DWORD idLength = ARRAYSIZE(id);
        const auto status = RegEnumKeyExW(rawKey, index, id, &idLength, nullptr, nullptr, nullptr, nullptr);
        if (status == ERROR_NO_MORE_ITEMS)
        {
            break;
        }
        if (status != ERROR_SUCCESS)
        {
            continue;
        }

        DWORD state = installed_state;
        DWORD stateSize = sizeof(state);
        RegGetValueW(rawKey, id, L"State", RRF_RT_REG_DWORD, nullptr, &state, &stateSize);
        auto name = read_string(rawKey, id, L"DistributionName");
        // Docker Desktop's internal distributions are not meant for interactive use.
        if (state != installed_state || !is_valid_distribution_name(name) || name.starts_with(L"docker-desktop"))
        {
            continue;
        }

        if (equals_ignore_case(id, defaultId))
        {
            defaultName = std::move(name);
        }
        else
        {
            names.push_back(std::move(name));
        }
    }

    std::ranges::sort(names, [](const auto& left, const auto& right) {
        return CompareStringOrdinal(left.c_str(), -1, right.c_str(), -1, TRUE) == CSTR_LESS_THAN;
    });
    if (!defaultName.empty())
    {
        names.insert(names.begin(), std::move(defaultName));
    }
    return names;
}

bool wsl_path::start_stopped_distributions_enabled()
{
    try
    {
        const auto values = PowerToysSettings::PowerToyValues::load_from_settings_file(module_key);
        return values.get_bool_value(start_stopped_distributions_setting).value_or(false);
    }
    catch (...)
    {
        return false;
    }
}

wsl_path::distribution_drive_roots::distribution_drive_roots(std::wstring distribution, bool start_if_stopped) :
    m_distribution(std::move(distribution)),
    m_use_default(!is_valid_distribution_name(m_distribution) || (!start_if_stopped && !is_running(m_distribution))),
    m_timeout_ms(start_if_stopped ? 15000 : 5000)
{
}

std::optional<std::wstring> wsl_path::distribution_drive_roots::operator()(wchar_t drive)
{
    if (m_use_default)
    {
        return std::wstring{ L"/mnt/" } + drive;
    }

    if (const auto cached = std::ranges::find(m_cache, drive, &decltype(m_cache)::value_type::first); cached != m_cache.end())
    {
        return cached->second;
    }

    auto root = query(drive);
    if (!root && drive != L'c')
    {
        // wslpath fails for drives the distribution has not mounted, such as ones added after it started.
        if (const auto systemRoot = (*this)(L'c'))
        {
            root = sibling_drive_root(*systemRoot, drive);
        }
    }
    m_cache.emplace_back(drive, root);
    return root;
}

std::optional<std::wstring> wsl_path::distribution_drive_roots::query(wchar_t drive) const
{
    std::wstring arguments = L"-d " + m_distribution + L" --exec wslpath -u ";
    arguments += drive;
    arguments += L":/";
    const auto command = wsl_command(arguments);
    const auto output = command.empty() ? std::nullopt : exec_and_read_output(command, m_timeout_ms);
    return output ? parse_drive_root(*output) : std::nullopt;
}
