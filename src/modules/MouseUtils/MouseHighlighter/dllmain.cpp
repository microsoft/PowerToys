#include "pch.h"
#include <algorithm>
#include <array>
#include <interface/powertoy_module_interface.h>
#include <common/SettingsAPI/settings_objects.h>
#include "trace.h"
#include "MouseHighlighter.h"
#include "common/utils/color.h"
#include <common/utils/EventWaiter.h>
#include <common/interop/shared_constants.h>

namespace
{
    const wchar_t JSON_KEY_PROPERTIES[] = L"properties";
    const wchar_t JSON_KEY_VALUE[] = L"value";
    const wchar_t JSON_KEY_ACTIVATION_SHORTCUT[] = L"activation_shortcut";
    const wchar_t JSON_KEY_LEFT_BUTTON_CLICK_COLOR[] = L"left_button_click_color";
    const wchar_t JSON_KEY_RIGHT_BUTTON_CLICK_COLOR[] = L"right_button_click_color";
    const wchar_t JSON_KEY_HIGHLIGHT_OPACITY[] = L"highlight_opacity";
    const wchar_t JSON_KEY_ALWAYS_COLOR[] = L"always_color";
    const wchar_t JSON_KEY_HIGHLIGHT_RADIUS[] = L"highlight_radius";
    const wchar_t JSON_KEY_HIGHLIGHT_FADE_DELAY_MS[] = L"highlight_fade_delay_ms";
    const wchar_t JSON_KEY_HIGHLIGHT_FADE_DURATION_MS[] = L"highlight_fade_duration_ms";
    const wchar_t JSON_KEY_AUTO_ACTIVATE[] = L"auto_activate";
    const wchar_t JSON_KEY_SPOTLIGHT_MODE[] = L"spotlight_mode";
    const wchar_t JSON_KEY_RIPPLE_MODE[] = L"ripple_mode";
    const wchar_t JSON_KEY_RIPPLE_SIZE[] = L"ripple_size";
    const wchar_t JSON_KEY_RIPPLE_INTENSITY[] = L"ripple_intensity";
    const wchar_t JSON_KEY_RIPPLE_DURATION_MS[] = L"ripple_duration_ms";
    const wchar_t JSON_KEY_RIPPLE_SHOW_DRAG_TRAIL[] = L"ripple_show_drag_trail";
    const wchar_t JSON_KEY_RIPPLE_SHOW_RELEASE_PULSE[] = L"ripple_show_release_pulse";
    const wchar_t JSON_KEY_SHOW_MOUSE[] = L"show_mouse";
    const wchar_t JSON_KEY_SHOW_KEYSTROKES[] = L"show_keystrokes";
    const wchar_t JSON_KEY_KEYSTROKE_DISPLAY_MODE[] = L"keystroke_display_mode";
    const wchar_t JSON_KEY_KEYSTROKE_POSITION[] = L"keystroke_position";
    const wchar_t JSON_KEY_KEYSTROKE_TIMEOUT_MS[] = L"keystroke_timeout_ms";
    const wchar_t JSON_KEY_KEYSTROKE_TEXT_SIZE[] = L"keystroke_text_size";
    const wchar_t JSON_KEY_KEYSTROKE_TEXT_COLOR[] = L"keystroke_text_color";
    const wchar_t JSON_KEY_KEYSTROKE_BACKGROUND_COLOR[] = L"keystroke_background_color";
    const wchar_t JSON_KEY_KEYSTROKE_STROKE_COLOR[] = L"keystroke_stroke_color";
    const wchar_t JSON_KEY_KEYSTROKE_STROKE_THICKNESS[] = L"keystroke_stroke_thickness";
    const wchar_t JSON_KEY_KEYSTROKE_SWITCH_MONITOR_HOTKEY[] = L"keystroke_switch_monitor_hotkey";
    const wchar_t JSON_KEY_KEYSTROKE_SWITCH_DISPLAY_MODE_HOTKEY[] = L"keystroke_switch_display_mode_hotkey";

    constexpr int MAX_KEYSTROKE_DURATION_MS = 60000;
    constexpr int MAX_KEYSTROKE_TEXT_SIZE = 200;
    constexpr int MAX_KEYSTROKE_STROKE_THICKNESS = 50;
}

extern "C" IMAGE_DOS_HEADER __ImageBase;

HMODULE m_hModule;

BOOL APIENTRY DllMain(HMODULE hModule, DWORD ul_reason_for_call, LPVOID lpReserved)
{
    m_hModule = hModule;
    switch (ul_reason_for_call)
    {
    case DLL_PROCESS_ATTACH:
        Trace::RegisterProvider();
        break;
    case DLL_THREAD_ATTACH:
    case DLL_THREAD_DETACH:
        break;
    case DLL_PROCESS_DETACH:
        Trace::UnregisterProvider();
        break;
    }
    return TRUE;
}

// The PowerToy name that will be shown in the settings.
const static wchar_t* MODULE_NAME = L"MouseHighlighter";
// Add a description that will we shown in the module settings page.
const static wchar_t* MODULE_DESC = L"<no description>";

// Implement the PowerToy Module Interface and all the required methods.
class MouseHighlighter : public PowertoyModuleIface
{
private:
    // The PowerToy state.
    bool m_enabled = false;

    // Index of each shortcut in get_hotkeys. Settings uses the same numbers to show conflicts.
    enum HotkeyId : size_t
    {
        ActivationHotkey = 0,
        SwitchMonitorHotkey = 1,
        SwitchDisplayModeHotkey = 2,
        HotkeyCount = 3,
    };

    std::array<Hotkey, HotkeyCount> m_hotkeys{
        Hotkey{},
        Hotkey{ .isShown = false },
        Hotkey{ .isShown = false },
    };

    // When the activation shortcut was last pressed or repeated.
    ULONGLONG m_lastActivationTick = 0;

    // Mouse Highlighter specific settings
    MouseHighlighterSettings m_highlightSettings;

    // Event-driven trigger support
    EventWaiter m_triggerEventWaiter;

public:
    // Constructor
    MouseHighlighter()
    {
        LoggerHelpers::init_logger(MODULE_NAME, L"ModuleInterface", LogSettings::mouseHighlighterLoggerName);
        init_settings();
    };

    // Destroy the powertoy and free memory
    virtual void destroy() override
    {
        // Tear down threads/handles before deletion to avoid abort() on joinable threads during shutdown
        disable();
        delete this;
    }

    // Return the localized display name of the powertoy
    virtual const wchar_t* get_name() override
    {
        return MODULE_NAME;
    }

    // Return the non localized key of the powertoy, this will be cached by the runner
    virtual const wchar_t* get_key() override
    {
        return MODULE_NAME;
    }

    // Return the configured status for the gpo policy for the module
    virtual powertoys_gpo::gpo_rule_configured_t gpo_policy_enabled_configuration() override
    {
        return powertoys_gpo::getConfiguredMouseHighlighterEnabledValue();
    }

    // Return JSON with the configuration options.
    virtual bool get_config(wchar_t* buffer, int* buffer_size) override
    {
        HINSTANCE hinstance = reinterpret_cast<HINSTANCE>(&__ImageBase);
        PowerToysSettings::Settings settings(hinstance, get_name());
        return settings.serialize_to_buffer(buffer, buffer_size);
    }

    // Signal from the Settings editor to call a custom action.
    // This can be used to spawn more complex editors.
    virtual void call_custom_action(const wchar_t* action) override
    {
    }

    // Called by the runner to pass the updated settings values as a serialized JSON.
    virtual void set_config(const wchar_t* config) override
    {
        try
        {
            // Parse the input JSON string.
            PowerToysSettings::PowerToyValues values =
                PowerToysSettings::PowerToyValues::from_json_string(config, get_key());

            parse_settings(values);

            MouseHighlighterApplySettings(m_highlightSettings);
        }
        catch (std::exception&)
        {
            Logger::error("Invalid json when trying to parse Mouse Highlighter settings json.");
        }
    }

    // Enable the powertoy
    virtual void enable()
    {
        m_enabled = true;
        Trace::EnableMouseHighlighter(true);
        std::thread([=]() { MouseHighlighterMain(m_hModule, m_highlightSettings); }).detach();

        // Start listening for external trigger event so we can invoke the same logic as the hotkey.
        m_triggerEventWaiter.start(CommonSharedConstants::MOUSE_HIGHLIGHTER_TRIGGER_EVENT, [](DWORD) {
            MouseHighlighterSwitch();
        });
    }

    // Disable the powertoy
    virtual void disable()
    {
        m_enabled = false;
        Trace::EnableMouseHighlighter(false);
        MouseHighlighterDisable();

        m_triggerEventWaiter.stop();
    }

    // Returns if the powertoys is enabled
    virtual bool is_enabled() override
    {
        return m_enabled;
    }

    virtual size_t get_hotkeys(Hotkey* buffer, size_t buffer_size) override
    {
        if (buffer && buffer_size >= m_hotkeys.size())
        {
            std::copy(m_hotkeys.begin(), m_hotkeys.end(), buffer);
        }

        return m_hotkeys.size();
    }

    virtual bool on_hotkey(size_t hotkeyId) override
    {
        if (!m_enabled)
        {
            return false;
        }

        switch (hotkeyId)
        {
        case ActivationHotkey:
            if (!is_activation_repeat())
            {
                MouseHighlighterSwitch();
            }
            MouseHighlighterHideCurrentKeystroke();
            return true;
        case SwitchMonitorHotkey:
            return hide_if_handled(MouseHighlighterSwitchKeystrokeMonitor());
        case SwitchDisplayModeHotkey:
            return hide_if_handled(MouseHighlighterSwitchKeystrokeDisplayMode());
        default:
            return false;
        }
    }

    static bool hide_if_handled(bool isHandled)
    {
        if (isHandled)
        {
            MouseHighlighterHideCurrentKeystroke();
        }
        return isHandled;
    }

    // The runner calls on_hotkey again for every auto-repeat of a held shortcut and doesn't
    // tell them apart, so holding the activation shortcut would make the highlighter flicker.
    bool is_activation_repeat()
    {
        int delaySetting = 1;
        SystemParametersInfoW(SPI_GETKEYBOARDDELAY, 0, &delaySetting, 0);

        // The setting is 0 to 3, for roughly 250 ms to 1 second.
        constexpr ULONGLONG margin = 50;
        const ULONGLONG repeatDelay = 250ull * (1ull + std::clamp(delaySetting, 0, 3)) + margin;

        const ULONGLONG now = GetTickCount64();
        const bool isRepeat = m_lastActivationTick != 0 && now - m_lastActivationTick < repeatDelay;
        m_lastActivationTick = now;
        return isRepeat;
    }

    // Load the settings file.
    void init_settings()
    {
        try
        {
            // Load and parse the settings file for this PowerToy.
            PowerToysSettings::PowerToyValues settings =
                PowerToysSettings::PowerToyValues::load_from_settings_file(MouseHighlighter::get_key());
            parse_settings(settings);
        }
        catch (std::exception&)
        {
            Logger::error("Invalid json when trying to load the Mouse Highlighter settings json from file.");
        }
    }

    static Hotkey to_hotkey(const PowerToysSettings::HotkeyObject& hotkey)
    {
        return Hotkey{
            .win = hotkey.win_pressed(),
            .ctrl = hotkey.ctrl_pressed(),
            .shift = hotkey.shift_pressed(),
            .alt = hotkey.alt_pressed(),
            .key = static_cast<unsigned char>(hotkey.get_code()),
        };
    }

    void parse_keystroke_settings(const winrt::Windows::Data::Json::JsonObject& settingsObject, MouseHighlighterSettings& highlightSettings)
    {
        // These shortcuts have no default. The runner skips those that aren't shown, which
        // keeps the indexes of the others the same.
        m_hotkeys[SwitchMonitorHotkey] = Hotkey{ .isShown = false };
        m_hotkeys[SwitchDisplayModeHotkey] = Hotkey{ .isShown = false };

        const auto properties = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES, nullptr);
        if (!properties)
        {
            return;
        }

        // Settings written by earlier versions don't have these values, so a missing one keeps
        // its default without a warning.
        const auto read = [&](const wchar_t* key, auto&& apply) {
            if (!properties.HasKey(key))
            {
                return;
            }

            try
            {
                apply(properties.GetNamedObject(key));
            }
            catch (...)
            {
                Logger::warn(L"Failed to read {} from settings. Will use default value", key);
            }
        };

        const auto readBool = [&](const wchar_t* key, bool& target) {
            read(key, [&](const auto& json) { target = json.GetNamedBoolean(JSON_KEY_VALUE); });
        };

        const auto readInt = [&](const wchar_t* key, int min, int max, int& target) {
            read(key, [&](const auto& json) {
                target = static_cast<int>(std::clamp(json.GetNamedNumber(JSON_KEY_VALUE), static_cast<double>(min), static_cast<double>(max)));
            });
        };

        const auto readChoice = [&](const wchar_t* key, auto last, auto& target) {
            read(key, [&](const auto& json) {
                const double value = json.GetNamedNumber(JSON_KEY_VALUE);
                if (!(value >= 0 && value <= static_cast<int>(last)))
                {
                    throw std::runtime_error("Unknown choice");
                }

                target = static_cast<decltype(last)>(static_cast<int>(value));
            });
        };

        const auto readColor = [&](const wchar_t* key, winrt::Windows::UI::Color& target) {
            read(key, [&](const auto& json) {
                const std::wstring color{ json.GetNamedString(JSON_KEY_VALUE) };
                uint8_t a, r, g, b;
                if (!checkValidARGB(color, &a, &r, &g, &b))
                {
                    throw std::runtime_error("Invalid color");
                }

                target = winrt::Windows::UI::ColorHelper::FromArgb(a, r, g, b);
            });
        };

        const auto readHotkey = [&](const wchar_t* key, HotkeyId id) {
            read(key, [&](const auto& json) {
                auto hotkey = to_hotkey(PowerToysSettings::HotkeyObject::from_json(json));
                hotkey.isShown = hotkey.key != 0;
                m_hotkeys[id] = hotkey;
            });
        };

        auto& style = highlightSettings.keystrokeStyle;
        readBool(JSON_KEY_SHOW_MOUSE, highlightSettings.showMouse);
        readBool(JSON_KEY_SHOW_KEYSTROKES, highlightSettings.showKeystrokes);
        readChoice(JSON_KEY_KEYSTROKE_DISPLAY_MODE, InputHighlighter::DisplayMode::TextStream, highlightSettings.keystrokeDisplayMode);
        readChoice(JSON_KEY_KEYSTROKE_POSITION, InputHighlighter::KeystrokePosition::BottomRight, style.position);
        readInt(JSON_KEY_KEYSTROKE_TIMEOUT_MS, 1, MAX_KEYSTROKE_DURATION_MS, highlightSettings.keystrokeDurationMs);
        readInt(JSON_KEY_KEYSTROKE_TEXT_SIZE, 1, MAX_KEYSTROKE_TEXT_SIZE, style.textSize);
        readInt(JSON_KEY_KEYSTROKE_STROKE_THICKNESS, 0, MAX_KEYSTROKE_STROKE_THICKNESS, style.strokeThickness);
        readColor(JSON_KEY_KEYSTROKE_TEXT_COLOR, style.textColor);
        readColor(JSON_KEY_KEYSTROKE_BACKGROUND_COLOR, style.backgroundColor);
        readColor(JSON_KEY_KEYSTROKE_STROKE_COLOR, style.strokeColor);
        readHotkey(JSON_KEY_KEYSTROKE_SWITCH_MONITOR_HOTKEY, SwitchMonitorHotkey);
        readHotkey(JSON_KEY_KEYSTROKE_SWITCH_DISPLAY_MODE_HOTKEY, SwitchDisplayModeHotkey);
    }

    void parse_settings(PowerToysSettings::PowerToyValues& settings)
    {
        // TODO: refactor to use common/utils/json.h instead
        auto settingsObject = settings.get_raw_json();
        MouseHighlighterSettings highlightSettings;
        if (settingsObject.GetView().Size())
        {
            try
            {
                // Parse HotKey
                auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_ACTIVATION_SHORTCUT);
                auto hotkey = PowerToysSettings::HotkeyObject::from_json(jsonPropertiesObject);
                m_hotkeys[ActivationHotkey] = to_hotkey(hotkey);
            }
            catch (...)
            {
                Logger::warn("Failed to initialize Mouse Highlighter activation shortcut");
            }
            // Migration from <=1.1
            auto version = (std::wstring)settingsObject.GetNamedString(L"version");
            auto migration = false;
            uint8_t opacity = 166;
            if (version == L"1.0" || version == L"1.1")
            {
                migration = true;
                try
                {
                    // Parse Opacity
                    auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_HIGHLIGHT_OPACITY);
                    int value = static_cast<int>(jsonPropertiesObject.GetNamedNumber(JSON_KEY_VALUE));
                    if (value >= 0)
                    {
                        if (version == L"1.0")
                        {
                            opacity = value;
                        }
                        else
                        {
                            // 1.1
                            opacity = value * 255 / 100;
                        }
                    }
                    else
                    {
                        throw std::runtime_error("Invalid Opacity value");
                    }
                }
                catch (...)
                {
                    Logger::warn("Failed to initialize Opacity from settings. Will use default value");
                }
            }
            try
            {
                // Parse left button click color
                auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_LEFT_BUTTON_CLICK_COLOR);
                auto leftColor = (std::wstring)jsonPropertiesObject.GetNamedString(JSON_KEY_VALUE);
                uint8_t a = opacity, r, g, b;
                if (!migration && !checkValidARGB(leftColor, &a, &r, &g, &b) || migration && !checkValidRGB(leftColor, &r, &g, &b))
                {
                    Logger::error("Left click color ARGB value is invalid. Will use default value");
                }
                else
                {
                    highlightSettings.leftButtonColor = winrt::Windows::UI::ColorHelper::FromArgb(a, r, g, b);
                }
            }
            catch (...)
            {
                Logger::warn("Failed to initialize left click color from settings. Will use default value");
            }
            try
            {
                // Parse right button click color
                auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_RIGHT_BUTTON_CLICK_COLOR);
                auto rightColor = (std::wstring)jsonPropertiesObject.GetNamedString(JSON_KEY_VALUE);
                uint8_t a = opacity, r, g, b;
                if (!migration && !checkValidARGB(rightColor, &a, &r, &g, &b) || migration && !checkValidRGB(rightColor, &r, &g, &b))
                {
                    Logger::error("Right click color ARGB value is invalid. Will use default value");
                }
                else
                {
                    highlightSettings.rightButtonColor = winrt::Windows::UI::ColorHelper::FromArgb(a, r, g, b);
                }
            }
            catch (...)
            {
                Logger::warn("Failed to initialize right click color from settings. Will use default value");
            }
            try
            {
                // Parse always color
                auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_ALWAYS_COLOR);
                auto alwaysColor = (std::wstring)jsonPropertiesObject.GetNamedString(JSON_KEY_VALUE);
                uint8_t a, r, g, b;
                if (!migration && !checkValidARGB(alwaysColor, &a, &r, &g, &b))
                {
                    Logger::error("Always color ARGB value is invalid. Will use default value");
                }
                else
                {
                    highlightSettings.alwaysColor = winrt::Windows::UI::ColorHelper::FromArgb(a, r, g, b);
                }
            }
            catch (...)
            {
                Logger::warn("Failed to initialize always color from settings. Will use default value");
            }
            try
            {
                // Parse Radius
                auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_HIGHLIGHT_RADIUS);
                int value = static_cast<int>(jsonPropertiesObject.GetNamedNumber(JSON_KEY_VALUE));
                if (value >= 0)
                {
                    highlightSettings.radius = value;
                }
                else
                {
                    throw std::runtime_error("Invalid Radius value");
                }
            }
            catch (...)
            {
                Logger::warn("Failed to initialize Radius from settings. Will use default value");
            }
            try
            {
                // Parse Fade Delay
                auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_HIGHLIGHT_FADE_DELAY_MS);
                int value = static_cast<int>(jsonPropertiesObject.GetNamedNumber(JSON_KEY_VALUE));
                if (value >= 0)
                {
                    highlightSettings.fadeDelayMs = value;
                }
                else
                {
                    throw std::runtime_error("Invalid Fade Delay value");
                }
            }
            catch (...)
            {
                Logger::warn("Failed to initialize Fade Delay from settings. Will use default value");
            }
            try
            {
                // Parse Fade Duration
                auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_HIGHLIGHT_FADE_DURATION_MS);
                int value = static_cast<int>(jsonPropertiesObject.GetNamedNumber(JSON_KEY_VALUE));
                if (value >= 0)
                {
                    highlightSettings.fadeDurationMs = value;
                }
                else
                {
                    throw std::runtime_error("Invalid Fade Duration value");
                }
            }
            catch (...)
            {
                Logger::warn("Failed to initialize Fade Duration from settings. Will use default value");
            }
            try
            {
                // Parse auto activate
                auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_AUTO_ACTIVATE);
                highlightSettings.autoActivate = jsonPropertiesObject.GetNamedBoolean(JSON_KEY_VALUE);
            }
            catch (...)
            {
                Logger::warn("Failed to initialize auto activate from settings. Will use default value");
            }
            try
            {
                // Parse spotlight mode
                auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_SPOTLIGHT_MODE);
                highlightSettings.spotlightMode = jsonPropertiesObject.GetNamedBoolean(JSON_KEY_VALUE);
            }
            catch (...)
            {
                Logger::warn("Failed to initialize spotlight mode settings. Will use default value");
            }
            try
            {
                // Parse ripple mode
                auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_RIPPLE_MODE);
                highlightSettings.rippleMode = jsonPropertiesObject.GetNamedBoolean(JSON_KEY_VALUE);
            }
            catch (...)
            {
                Logger::warn("Failed to initialize ripple mode settings. Will use default value");
            }
            try
            {
                // Parse ripple size
                auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_RIPPLE_SIZE);
                int value = static_cast<int>(jsonPropertiesObject.GetNamedNumber(JSON_KEY_VALUE));
                if (value > 0)
                {
                    highlightSettings.rippleSize = value;
                }
                else
                {
                    throw std::runtime_error("Invalid ripple size value");
                }
            }
            catch (...)
            {
                Logger::warn("Failed to initialize ripple size from settings. Will use default value");
            }
            try
            {
                // Parse ripple intensity
                auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_RIPPLE_INTENSITY);
                double value = jsonPropertiesObject.GetNamedNumber(JSON_KEY_VALUE);
                if (value > 0.0)
                {
                    highlightSettings.rippleIntensity = value;
                }
                else
                {
                    throw std::runtime_error("Invalid ripple intensity value");
                }
            }
            catch (...)
            {
                Logger::warn("Failed to initialize ripple intensity from settings. Will use default value");
            }
            try
            {
                // Parse ripple duration
                auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_RIPPLE_DURATION_MS);
                int value = static_cast<int>(jsonPropertiesObject.GetNamedNumber(JSON_KEY_VALUE));
                if (value > 0)
                {
                    highlightSettings.rippleDurationMs = value;
                }
                else
                {
                    throw std::runtime_error("Invalid ripple duration value");
                }
            }
            catch (...)
            {
                Logger::warn("Failed to initialize ripple duration from settings. Will use default value");
            }
            try
            {
                // Parse ripple show drag trail
                auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_RIPPLE_SHOW_DRAG_TRAIL);
                highlightSettings.rippleShowDragTrail = jsonPropertiesObject.GetNamedBoolean(JSON_KEY_VALUE);
            }
            catch (...)
            {
                Logger::warn("Failed to initialize ripple show drag trail from settings. Will use default value");
            }
            try
            {
                // Parse ripple show release pulse
                auto jsonPropertiesObject = settingsObject.GetNamedObject(JSON_KEY_PROPERTIES).GetNamedObject(JSON_KEY_RIPPLE_SHOW_RELEASE_PULSE);
                highlightSettings.rippleShowReleasePulse = jsonPropertiesObject.GetNamedBoolean(JSON_KEY_VALUE);
            }
            catch (...)
            {
                Logger::warn("Failed to initialize ripple show release pulse from settings. Will use default value");
            }
            parse_keystroke_settings(settingsObject, highlightSettings);
        }
        else
        {
            Logger::info("Mouse Highlighter settings are empty");
        }
        if (auto& activation = m_hotkeys[ActivationHotkey]; !activation.win && !activation.ctrl && !activation.shift && !activation.alt)
        {
            Logger::info("Mouse Highlighter is going to use default shortcut");
            activation = Hotkey{ .win = true, .ctrl = false, .shift = true, .alt = false, .key = 'H' };
        }
        m_highlightSettings = highlightSettings;
    }
};

extern "C" __declspec(dllexport) PowertoyModuleIface* __cdecl powertoy_create()
{
    return new MouseHighlighter();
}
