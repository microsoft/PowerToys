#include "pch.h"

#include "notifications.h"
#include "utils/com_object_factory.h"
#include "utils/window.h"

#include <Unknwn.h>
#include <winrt/base.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Data.Xml.Dom.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.UI.Notifications.h>
#include <winrt/Windows.UI.Notifications.Management.h>
#include <winrt/Windows.ApplicationModel.Background.h>
#include <winrt/Windows.System.h>
#include <winrt/Windows.System.UserProfile.h>
#include <wil/com.h>
#include <propvarutil.h>
#include <propkey.h>
#include <Shobjidl.h>
#include <algorithm>
#include <filesystem>

#include <winerror.h>
#include <NotificationActivationCallback.h>

#include "BackgroundActivator/handler_functions.h"

using namespace winrt::Windows::ApplicationModel::Background;
using winrt::Windows::Data::Xml::Dom::XmlDocument;
using winrt::Windows::UI::Notifications::NotificationData;
using winrt::Windows::UI::Notifications::NotificationUpdateResult;
using winrt::Windows::UI::Notifications::ScheduledToastNotification;
using winrt::Windows::UI::Notifications::ToastNotification;
using winrt::Windows::UI::Notifications::ToastNotificationManager;

namespace fs = std::filesystem;

template<class... Ts>
struct overloaded : Ts...
{
    using Ts::operator()...;
};

template<class... Ts>
overloaded(Ts...) -> overloaded<Ts...>;

namespace // Strings in this namespace should not be localized
{
    constexpr std::wstring_view TASK_NAME = L"PowerToysBackgroundNotificationsHandler";
    constexpr std::wstring_view TASK_ENTRYPOINT = L"BackgroundActivator.BackgroundHandler";
    constexpr std::wstring_view PACKAGED_APPLICATION_ID = L"PowerToys";

    std::wstring APPLICATION_ID = L"Microsoft.PowerToysWin32";
    constexpr std::wstring_view DEFAULT_TOAST_GROUP = L"PowerToysToastTag";
}

static DWORD loop_thread_id()
{
    static const DWORD thread_id = GetCurrentThreadId();
    return thread_id;
}

class DECLSPEC_UUID("DD5CACDA-7C2E-4997-A62A-04A597B58F76") NotificationActivator : public INotificationActivationCallback
{
public:
    HRESULT __stdcall QueryInterface(_In_ REFIID iid, _Outptr_ void** resultInterface) override
    {
        static const QITAB qit[] = {
            QITABENT(NotificationActivator, INotificationActivationCallback),
            { 0 }
        };
        return QISearch(this, qit, iid, resultInterface);
    }

    ULONG __stdcall AddRef() override
    {
        return ++_refCount;
    }

    ULONG __stdcall Release() override
    {
        LONG refCount = --_refCount;
        if (refCount == 0)
        {
            PostThreadMessage(loop_thread_id(), WM_QUIT, 0, 0);
            delete this;
        }
        return refCount;
    }

    virtual HRESULT STDMETHODCALLTYPE Activate(
        LPCWSTR /*appUserModelId*/,
        LPCWSTR invokedArgs,
        const NOTIFICATION_USER_INPUT_DATA*,
        ULONG) override
    {
        auto lib = LoadLibraryW(L"PowerToys.BackgroundActivatorDLL.dll");
        if (!lib)
        {
            return 1;
        }
        auto dispatcher = reinterpret_cast<decltype(dispatch_to_background_handler)*>(GetProcAddress(lib, "dispatch_to_background_handler"));
        if (!dispatcher)
        {
            return 1;
        }

        dispatcher(invokedArgs);

        return 0;
    }

private:
    std::atomic<long> _refCount;
};

void notifications::run_desktop_app_activator_loop()
{
    com_object_factory<NotificationActivator> factory;

    (void)loop_thread_id();

    DWORD token;
    auto res = CoRegisterClassObject(__uuidof(NotificationActivator), &factory, CLSCTX_LOCAL_SERVER, REGCLS_MULTIPLEUSE, &token);
    if (!SUCCEEDED(res))
    {
        return;
    }

    run_message_loop();
    CoRevokeClassObject(token);
}

void notifications::override_application_id(const std::wstring_view appID)
{
    APPLICATION_ID = appID;
    SetCurrentProcessExplicitAppUserModelID(APPLICATION_ID.c_str());
}

void notifications::show_toast(std::wstring message, std::wstring title, toast_params params)
{
    // The toast won't be actually activated in the background, since it doesn't have any buttons
    show_toast_with_activations(std::move(message), std::move(title), {}, {}, std::move(params));
}

static std::wstring xml_escape(std::wstring_view data)
{
    std::wstring buffer;
    buffer.reserve(data.size());
    for (const wchar_t c : data)
    {
        switch (c)
        {
        case L'&':
            buffer.append(L"&amp;");
            break;
        case L'\"':
            buffer.append(L"&quot;");
            break;
        case L'\'':
            buffer.append(L"&apos;");
            break;
        case L'<':
            buffer.append(L"&lt;");
            break;
        case L'>':
            buffer.append(L"&gt;");
            break;
        default:
            buffer.push_back(c);
            break;
        }
    }
    return buffer;
}

static std::wstring file_uri_if_exists(const std::wstring& path)
{
    std::error_code ec;
    if (path.empty() || !fs::exists(path, ec))
    {
        return {};
    }

    std::wstring uri = L"file:///";
    for (const wchar_t c : path)
    {
        switch (c)
        {
        case L'\\':
            uri.push_back(L'/');
            break;
        case L' ':
            uri.append(L"%20");
            break;
        case L'%':
            uri.append(L"%25");
            break;
        case L'#':
            uri.append(L"%23");
            break;
        default:
            uri.push_back(c);
            break;
        }
    }
    return uri;
}

static std::wstring_view button_style_attribute(notifications::button_style style)
{
    switch (style)
    {
    case notifications::button_style::success:
        return LR"(hint-buttonStyle="Success" )";
    case notifications::button_style::critical:
        return LR"(hint-buttonStyle="Critical" )";
    default:
        return {};
    }
}

// Settings assets live in <install root>\WinUI3Apps\Assets\Settings. Toasts can be sent from the root
// folder or from a module subfolder, so also look one level up.
static std::wstring find_settings_asset(std::wstring_view relative_path)
{
    wchar_t buffer[MAX_PATH];
    const DWORD length = GetModuleFileNameW(nullptr, buffer, MAX_PATH);
    if (length == 0 || length == MAX_PATH)
    {
        return {};
    }

    fs::path folder = fs::path{ buffer }.parent_path();
    for (int i = 0; i < 2 && folder.has_relative_path(); ++i)
    {
        auto candidate = folder / L"WinUI3Apps" / L"Assets" / L"Settings" / relative_path;
        std::error_code ec;
        if (fs::exists(candidate, ec))
        {
            return candidate.wstring();
        }
        folder = folder.parent_path();
    }
    return {};
}

static bool system_uses_light_theme()
{
    DWORD value = 1;
    DWORD size = sizeof(value);
    RegGetValueW(HKEY_CURRENT_USER,
                 L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize",
                 L"SystemUsesLightTheme",
                 RRF_RT_REG_DWORD,
                 nullptr,
                 &value,
                 &size);
    return value != 0;
}

std::wstring notifications::powertoys_hero_image_path()
{
    return find_settings_asset(system_uses_light_theme() ? L"Modules\\PT.toast.light.png" : L"Modules\\PT.toast.dark.png");
}

std::wstring notifications::module_icon_path(std::wstring_view module_name)
{
    std::wstring relative_path = L"Modules\\OOBE\\Welcome\\";
    relative_path += module_name;
    relative_path += L".png";
    return find_settings_asset(relative_path);
}

notifications::toast_header notifications::module_header(std::wstring_view id, std::wstring title, std::wstring_view settings_page)
{
    std::wstring arguments = L"powertoys://open_settings/";
    arguments += settings_page;
    arguments += L"/";
    return toast_header{ .id = std::wstring{ id }, .title = std::move(title), .arguments = std::move(arguments) };
}

void notifications::show_toast_with_activations(std::wstring message,
                                                std::wstring title,
                                                std::wstring_view background_handler_id,
                                                std::vector<action_t> actions,
                                                toast_params params,
                                                std::wstring launch_uri)
{
    // DO NOT LOCALIZE any string in this function, because they're XML tags and a subject to
    // https://learn.microsoft.com/windows/uwp/design/shell/tiles-and-notifications/toast-xml-schema

    std::wstring toast_xml;
    toast_xml.reserve(2048);

    const bool has_styled_buttons = std::any_of(actions.begin(), actions.end(), [](const action_t& action) {
        return std::visit(overloaded{
                              [](const link_button& b) { return b.style != button_style::normal; },
                              [](const background_activated_button& b) { return b.style != button_style::normal; },
                              [](const snooze_button&) { return false; } },
                          action);
    });

    // We must set toast's title and contents immediately, because some of the toasts we send could be snoozed.
    // Windows instantiates the snoozed toast from scratch before showing it again, so all bindings that were set
    // using NotificationData would be empty.
    // Add the launch attribute if launch_uri is provided; otherwise, omit it
    toast_xml += LR"(<?xml version="1.0"?><toast)";
    if (!launch_uri.empty())
    {
        toast_xml += LR"( launch=")" + xml_escape(launch_uri) + LR"(" activationType="protocol")";
    }
    if (has_styled_buttons)
    {
        toast_xml += LR"( useButtonStyle="true")";
    }
    toast_xml += L">";

    if (params.header && !params.header->id.empty() && !params.header->title.empty() && !params.header->arguments.empty())
    {
        toast_xml += LR"(<header id=")" + xml_escape(params.header->id) + LR"(" title=")" + xml_escape(params.header->title) +
                     LR"(" arguments=")" + xml_escape(params.header->arguments) + LR"(" activationType="protocol"/>)";
    }

    toast_xml += LR"(<visual><binding template="ToastGeneric">)";
    if (const auto hero_uri = file_uri_if_exists(params.hero_image); !hero_uri.empty())
    {
        toast_xml += LR"(<image placement="hero" src=")" + xml_escape(hero_uri) + LR"("/>)";
    }
    if (const auto logo_uri = file_uri_if_exists(params.app_logo); !logo_uri.empty())
    {
        toast_xml += LR"(<image placement="appLogoOverride" src=")" + xml_escape(logo_uri) + LR"("/>)";
    }
    if (!title.empty())
    {
        toast_xml += LR"(<text id="1">)";
        toast_xml += xml_escape(title);
        toast_xml += LR"(</text>)";
    }
    toast_xml += LR"(<text id="2">)";
    toast_xml += xml_escape(message);
    toast_xml += LR"(</text>)";
    if (!params.attribution.empty())
    {
        toast_xml += LR"(<text placement="attribution">)" + xml_escape(params.attribution) + LR"(</text>)";
    }

    if (params.progress_bar.has_value())
    {
        toast_xml += LR"(<progress title="{progressTitle}" value="{progressValue}" valueStringOverride="{progressValueString}" status="" />)";
    }
    toast_xml += L"</binding></visual><actions>";
    for (size_t i = 0; i < size(actions); ++i)
    {
        std::visit(overloaded{
                       [&](const snooze_button& b) {
                           const bool has_durations = !b.durations.empty() && size(b.durations) <= 5;
                           std::wstring selection_id = L"snoozeTime";
                           selection_id += static_cast<wchar_t>(L'0' + i);
                           if (has_durations)
                           {
                               toast_xml += LR"(<input id=")";
                               toast_xml += selection_id;
                               toast_xml += LR"(" type="selection" defaultInput=")";
                               toast_xml += std::to_wstring(b.durations[0].minutes);
                               toast_xml += L'"';
                               if (!b.snooze_title.empty())
                               {
                                   toast_xml += LR"( title=")";
                                   toast_xml += xml_escape(b.snooze_title);
                                   toast_xml += L'"';
                               }
                               toast_xml += L'>';
                               for (const auto& duration : b.durations)
                               {
                                   toast_xml += LR"(<selection id=")";
                                   toast_xml += std::to_wstring(duration.minutes);
                                   toast_xml += LR"(" content=")";
                                   toast_xml += xml_escape(duration.label);
                                   toast_xml += LR"("/>)";
                               }
                               toast_xml += LR"(</input>)";
                           }
                       },
                       [](const auto&) {} },
                   actions[i]);
    }

    for (size_t i = 0; i < size(actions); ++i)
    {
        std::visit(overloaded{
                       [&](const link_button& b) {
                           toast_xml += LR"(<action activationType="protocol" )";
                           toast_xml += button_style_attribute(b.style);
                           if (b.context_menu)
                           {
                               toast_xml += LR"(placement="contextMenu" )";
                           }
                           toast_xml += LR"(arguments=")";
                           toast_xml += xml_escape(b.url);
                           toast_xml += LR"(" content=")";
                           toast_xml += xml_escape(b.label);
                           toast_xml += LR"(" />)";
                       },
                       [&](const background_activated_button& b) {
                           toast_xml += LR"(<action activationType="background" )";
                           toast_xml += button_style_attribute(b.style);
                           if (b.context_menu)
                           {
                               toast_xml += LR"(placement="contextMenu" )";
                           }
                           toast_xml += LR"(arguments=")";
                           toast_xml += L"button_id=" + std::to_wstring(i); // pass the button ID
                           toast_xml += L"&amp;handler=";
                           toast_xml += xml_escape(background_handler_id);
                           toast_xml += LR"(" content=")";
                           toast_xml += xml_escape(b.label);
                           toast_xml += LR"(" />)";
                       },
                       [&](const snooze_button& b) {
                           const bool has_durations = !b.durations.empty() && size(b.durations) <= 5;
                           std::wstring selection_id = L"snoozeTime";
                           selection_id += static_cast<wchar_t>(L'0' + i);
                           toast_xml += LR"(<action activationType="system" arguments="snooze" )";
                           if (has_durations)
                           {
                               toast_xml += LR"(hint-inputId=")";
                               toast_xml += selection_id;
                               toast_xml += '"';
                           }
                           toast_xml += LR"( content=")";
                           toast_xml += xml_escape(b.snooze_button_title);
                           toast_xml += LR"(" />)";
                       } },
                   actions[i]);
    }
    toast_xml += L"</actions></toast>";

    XmlDocument toast_xml_doc;
    toast_xml_doc.LoadXml(toast_xml);
    ToastNotification notification{ toast_xml_doc };
    notification.Group(DEFAULT_TOAST_GROUP);

    winrt::Windows::Foundation::Collections::StringMap map;
    if (params.progress_bar.has_value())
    {
        float progress = std::clamp(params.progress_bar->progress, 0.0f, 1.0f);
        map.Insert(L"progressValue", std::to_wstring(progress));
        map.Insert(L"progressValueString", std::to_wstring(static_cast<int>(progress * 100)) + std::wstring(L"%"));
        map.Insert(L"progressTitle", params.progress_bar->progress_title);
    }
    NotificationData data{ map };
    notification.Data(std::move(data));

    const auto notifier =
        ToastNotificationManager::ToastNotificationManager::CreateToastNotifier(APPLICATION_ID);

    // Set a tag-related params if it has a valid length
    if (params.tag.has_value() && params.tag->length() < 64)
    {
        notification.Tag(*params.tag);
        if (!params.resend_if_scheduled)
        {
            for (const auto& scheduled_toast : notifier.GetScheduledToastNotifications())
            {
                if (scheduled_toast.Tag() == *params.tag)
                {
                    return;
                }
            }
        }
    }
    try
    {
        notifier.Show(notification);
    }
    catch (...)
    {
    }
}

void notifications::update_toast_progress_bar(std::wstring_view tag, progress_bar_params params)
{
    const auto notifier =
        ToastNotificationManager::ToastNotificationManager::CreateToastNotifier(APPLICATION_ID);

    float progress = std::clamp(params.progress, 0.0f, 1.0f);
    winrt::Windows::Foundation::Collections::StringMap map;
    map.Insert(L"progressValue", std::to_wstring(progress));
    map.Insert(L"progressValueString", std::to_wstring(static_cast<int>(progress * 100)) + std::wstring(L"%"));
    map.Insert(L"progressTitle", params.progress_title);

    NotificationData data(map);
    notifier.Update(data, tag, DEFAULT_TOAST_GROUP);
}

void notifications::remove_toasts_by_tag(std::wstring_view tag)
{
    using namespace winrt::Windows::System;
    try
    {
        User currentUser{ *User::FindAllAsync(UserType::LocalUser, UserAuthenticationStatus::LocallyAuthenticated).get().First() };
        if (!currentUser)
        {
            return;
        }
        currentUser.GetPropertyAsync(KnownUserProperties::AccountName());
        auto toastHistory = ToastNotificationManager::GetForUser(currentUser).History();

        toastHistory.Remove(tag, DEFAULT_TOAST_GROUP, APPLICATION_ID);
    }
    catch (...)
    {
        // Couldn't get the current user or problem removing the toast => nothing we can do
    }
}

void notifications::remove_all_scheduled_toasts()
{
    const auto notifier = ToastNotificationManager::ToastNotificationManager::CreateToastNotifier(APPLICATION_ID);

    try
    {
        for (const auto& scheduled_toast : notifier.GetScheduledToastNotifications())
        {
            notifier.RemoveFromSchedule(scheduled_toast);
        }
    }
    catch (...)
    {
    }
}
