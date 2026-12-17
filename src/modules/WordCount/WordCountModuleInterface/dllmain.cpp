// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "pch.h"

#include <interface/powertoy_module_interface.h>
#include <common/SettingsAPI/settings_objects.h>
#include <common/logger/logger.h>
#include <common/utils/logger_helper.h>
#include <common/utils/resources.h>

#include "Generated Files/resource.h"
#include "WordCountConstants.h"

class WordCountModuleInterface : public PowertoyModuleIface
{
public:
    WordCountModuleInterface()
    {
        LoggerHelpers::init_logger(WordCountConstants::ModuleKey, L"ModuleInterface", "WordCount");
        m_name = GET_RESOURCE_STRING(IDS_WORDCOUNT_NAME);
        m_terminateEvent = winrt::handle{ CreateDefaultEvent(WordCountConstants::TerminateEvent) };
        winrt::check_bool(static_cast<bool>(m_terminateEvent));
        try
        {
            auto settings = PowerToysSettings::PowerToyValues::load_from_settings_file(get_key());
            parse_hotkey(settings);
        }
        catch (...)
        {
            Logger::info("Word Count is using its default shortcut");
        }
    }

    const wchar_t* get_name() override
    {
        return m_name.c_str();
    }

    const wchar_t* get_key() override
    {
        return WordCountConstants::ModuleKey;
    }

    powertoys_gpo::gpo_rule_configured_t gpo_policy_enabled_configuration() override
    {
        return powertoys_gpo::getConfiguredWordCountEnabledValue();
    }

    bool is_enabled_by_default() const override
    {
        return false;
    }

    bool get_config(wchar_t* buffer, int* buffer_size) override
    {
        PowerToysSettings::Settings settings(reinterpret_cast<HINSTANCE>(&__ImageBase), get_name());
        settings.set_description(GET_RESOURCE_STRING(IDS_WORDCOUNT_DESCRIPTION));
        return settings.serialize_to_buffer(buffer, buffer_size);
    }

    void set_config(const wchar_t* config) override
    {
        try
        {
            auto settings = PowerToysSettings::PowerToyValues::from_json_string(config, get_key());
            parse_hotkey(settings);
            settings.save_to_settings_file();
        }
        catch (...)
        {
            Logger::error("Could not update Word Count settings");
        }
    }

    void enable() override
    {
        m_enabled = true;
    }

    void disable() override
    {
        m_enabled = false;
        // The worker restores any in-flight clipboard transaction before exiting.
        SetEvent(m_terminateEvent.get());
    }

    bool is_enabled() override
    {
        return m_enabled;
    }

    void destroy() override
    {
        disable();
        delete this;
    }

    size_t get_hotkeys(Hotkey* hotkeys, size_t buffer_size) override
    {
        if (hotkeys && buffer_size > 0)
        {
            hotkeys[0] = m_hotkey;
        }
        return 1;
    }

    bool on_hotkey(size_t hotkeyId) override
    {
        if (!m_enabled || hotkeyId != 0)
        {
            return false;
        }
        if (m_process && WaitForSingleObject(m_process.get(), 0) == WAIT_TIMEOUT)
        {
            return true;
        }

        ResetEvent(m_terminateEvent.get());
        const auto arguments = std::to_wstring(GetCurrentProcessId());
        SHELLEXECUTEINFOW info{ sizeof(info) };
        info.fMask = SEE_MASK_NOCLOSEPROCESS | SEE_MASK_FLAG_NO_UI;
        info.lpFile = L"WinUI3Apps\\PowerToys.WordCount.exe";
        info.lpParameters = arguments.c_str();
        info.nShow = SW_HIDE;
        if (ShellExecuteExW(&info))
        {
            m_process = winrt::handle{ info.hProcess };
        }
        else
        {
            Logger::error(L"Could not start Word Count, error: {}", GetLastError());
        }
        return true;
    }

private:
    void parse_hotkey(PowerToysSettings::PowerToyValues& settings)
    {
        try
        {
            const auto shortcut = settings.get_raw_json()
                                      .GetNamedObject(L"properties")
                                      .GetNamedObject(L"ActivationShortcut");
            Hotkey candidate;
            candidate.win = shortcut.GetNamedBoolean(L"win");
            candidate.ctrl = shortcut.GetNamedBoolean(L"ctrl");
            candidate.shift = shortcut.GetNamedBoolean(L"shift");
            candidate.alt = shortcut.GetNamedBoolean(L"alt");
            const auto key = shortcut.GetNamedNumber(L"code");
            if (key < 0 || key > 255 || std::floor(key) != key ||
                (key != 0 && !candidate.win && !candidate.ctrl && !candidate.shift && !candidate.alt))
            {
                throw winrt::hresult_invalid_argument();
            }
            candidate.key = static_cast<unsigned char>(key);
            m_hotkey = candidate;
        }
        catch (...)
        {
            Logger::warn("Invalid Word Count shortcut; keeping the current shortcut");
        }
    }

    bool m_enabled = false;
    std::wstring m_name;
    Hotkey m_hotkey{ .ctrl = true, .shift = true, .alt = true, .key = 'C' };
    winrt::handle m_terminateEvent;
    winrt::handle m_process;
};

extern "C" __declspec(dllexport) PowertoyModuleIface* __cdecl powertoy_create()
{
    try
    {
        return new WordCountModuleInterface();
    }
    catch (...)
    {
        Logger::error("Could not initialize Word Count");
        return nullptr;
    }
}
