#pragma once

#include <string>
#include <string_view>
#include <vector>
#include <variant>
#include <optional>

namespace notifications
{
    constexpr inline const wchar_t TOAST_ACTIVATED_LAUNCH_ARG[] = L"-ToastActivated";
    constexpr inline const wchar_t UPDATING_PROCESS_TOAST_TAG[] = L"PTUpdateNotifyTag";

    void override_application_id(const std::wstring_view appID);
    void run_desktop_app_activator_loop();

    struct snooze_duration
    {
        std::wstring label;
        int minutes;
    };

    struct snooze_button
    {
        std::wstring snooze_title;
        std::vector<snooze_duration> durations;
        std::wstring snooze_button_title;
    };

    // Windows 11 colors styled buttons; older versions show them as normal buttons.
    enum class button_style
    {
        normal,
        success,
        critical,
    };

    struct link_button
    {
        std::wstring label;
        std::wstring url;
        bool context_menu = false;
        button_style style = button_style::normal;
    };

    struct background_activated_button
    {
        std::wstring label;
        bool context_menu = false;
        button_style style = button_style::normal;
    };

    struct progress_bar_params
    {
        std::wstring progress_title;
        float progress = 0.f;
    };

    // Groups toasts in Notification Center. Clicking the header launches the arguments as a protocol URI.
    struct toast_header
    {
        std::wstring id;
        std::wstring title;
        std::wstring arguments;
    };

    struct toast_params
    {
        std::optional<std::wstring_view> tag;
        bool resend_if_scheduled = true;
        std::optional<progress_bar_params> progress_bar;
        // Absolute path to a local image shown as a banner. Skipped if the file is missing.
        std::wstring hero_image;
        // Absolute path to a local image that replaces the app icon. Skipped if the file is missing.
        std::wstring app_logo;
        std::optional<toast_header> header;
    };

    using action_t = std::variant<link_button, background_activated_button, snooze_button>;

    // Wide PowerToys banner for the toast hero image, matching the current Windows theme.
    std::wstring powertoys_hero_image_path();
    // Module icon from the Settings assets, e.g. L"FancyZones" or L"AlwaysOnTop".
    std::wstring module_icon_path(std::wstring_view module_name);
    // Header that groups a utility's toasts and opens its Settings page, e.g. L"KBM" or L"FancyZones".
    toast_header module_header(std::wstring_view id, std::wstring title, std::wstring_view settings_page);

    void show_toast(std::wstring plaintext_message, std::wstring title, toast_params params = {});
    void show_toast_with_activations(std::wstring plaintext_message, std::wstring title, std::wstring_view background_handler_id, std::vector<action_t> actions, toast_params params = {}, std::wstring launch_uri = L"");
    void update_toast_progress_bar(std::wstring_view tag, progress_bar_params params);
    void remove_toasts_by_tag(std::wstring_view tag);
    void remove_all_scheduled_toasts();
}
