#include "pch.h"
#include "VirtualDesktop.h"

#include "FancyZonesWinHookEventIDs.h"
#include "util.h"

#include <common/logger/logger.h>
#include <cstring>
#include <exception>
#include <iterator>
#include <utility>

// Non-Localizable strings
namespace NonLocalizable
{
    const wchar_t RegCurrentVirtualDesktop[] = L"CurrentVirtualDesktop";
    const wchar_t RegVirtualDesktopIds[] = L"VirtualDesktopIDs";
    const wchar_t RegKeyExplorer[] = L"Software\\Microsoft\\Windows\\CurrentVersion\\Explorer";
    const wchar_t RegSubKeyVirtualDesktops[] = L"VirtualDesktops";
    const wchar_t RegKeyVirtualDesktops[] = L"Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\VirtualDesktops";
    const wchar_t RegKeyVirtualDesktopsFromSession[] = L"Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\SessionInfo\\%d\\VirtualDesktops";
}

namespace
{
    std::optional<GUID> NewGetCurrentDesktopId()
    {
        wil::unique_hkey key{};
        if (RegOpenKeyExW(HKEY_CURRENT_USER, NonLocalizable::RegKeyVirtualDesktops, 0, KEY_QUERY_VALUE, &key) == ERROR_SUCCESS)
        {
            return VirtualDesktop::ReadCurrentDesktopIdFromKey(key.get());
        }

        return std::nullopt;
    }

    std::optional<GUID> GetDesktopIdFromCurrentSession()
    {
        DWORD sessionId{};
        if (!ProcessIdToSessionId(GetCurrentProcessId(), &sessionId))
        {
            return std::nullopt;
        }

        wchar_t sessionKeyPath[256]{};
        if (FAILED(StringCchPrintfW(sessionKeyPath, ARRAYSIZE(sessionKeyPath), NonLocalizable::RegKeyVirtualDesktopsFromSession, sessionId)))
        {
            return std::nullopt;
        }

        wil::unique_hkey key{};
        if (RegOpenKeyExW(HKEY_CURRENT_USER, sessionKeyPath, 0, KEY_QUERY_VALUE, &key) == ERROR_SUCCESS)
        {
            return VirtualDesktop::ReadCurrentDesktopIdFromKey(key.get());
        }

        return std::nullopt;
    }
}

VirtualDesktop::VirtualDesktop()
{
    auto res = CoCreateInstance(CLSID_VirtualDesktopManager, nullptr, CLSCTX_ALL, IID_PPV_ARGS(&m_vdManager));
    if (FAILED(res))
    {
        Logger::error("Failed to create VirtualDesktopManager instance");
    }
}

VirtualDesktop::~VirtualDesktop()
{
    if (m_vdManager)
    {
        m_vdManager->Release();
    }
}

VirtualDesktop& VirtualDesktop::instance()
{
    static VirtualDesktop self;
    return self;
}

std::optional<GUID> VirtualDesktop::ReadCurrentDesktopIdFromKey(HKEY key, LSTATUS* status) noexcept
{
    if (!key)
    {
        if (status)
        {
            *status = ERROR_INVALID_HANDLE;
        }
        return std::nullopt;
    }

    GUID value{};
    DWORD size = sizeof(value);
    const LSTATUS result = RegGetValueW(key, nullptr, NonLocalizable::RegCurrentVirtualDesktop, RRF_RT_REG_BINARY, nullptr, &value, &size);
    if (status)
    {
        *status = result;
    }

    if (result == ERROR_SUCCESS && size == sizeof(value))
    {
        return value;
    }

    return std::nullopt;
}

GUID VirtualDesktop::GetCurrentVirtualDesktopIdFromRegistry() const
{
    // On newer Windows builds, the current virtual desktop is persisted to
    // a totally different reg key. Look there first.
    std::optional<GUID> desktopId = NewGetCurrentDesktopId();
    if (desktopId.has_value())
    {
        return desktopId.value();
    }

    // Explorer persists current virtual desktop identifier to registry on a per session basis, but only
    // after first virtual desktop switch happens. If the user hasn't switched virtual desktops in this
    // session, value in registry will be empty.
    desktopId = GetDesktopIdFromCurrentSession();
    if (desktopId.has_value())
    {
        return desktopId.value();
    }

    // Fallback scenario is to get array of virtual desktops stored in registry, but not kept per session.
    // Note that we are taking first element from virtual desktop array, which is primary desktop.
    // If user has more than one virtual desktop, previous function should return correct value, as desktop
    // switch occurred in current session.
    else
    {
        auto ids = GetVirtualDesktopIdsFromRegistry();
        if (ids.has_value() && ids->size() > 0)
        {
            return ids->at(0);
        }
    }

    return GUID_NULL;
}

std::optional<std::vector<GUID>> VirtualDesktop::GetVirtualDesktopIdsFromRegistry(HKEY hKey)
{
    if (!hKey)
    {
        return std::nullopt;
    }

    DWORD bufferCapacity{};
    // request regkey binary buffer capacity only
    if (RegGetValueW(hKey, nullptr, NonLocalizable::RegVirtualDesktopIds, RRF_RT_REG_BINARY, nullptr, nullptr, &bufferCapacity) != ERROR_SUCCESS)
    {
        return std::nullopt;
    }

    if (bufferCapacity == 0)
    {
        return std::vector<GUID>{};
    }

    std::unique_ptr<BYTE[]> buffer = std::make_unique<BYTE[]>(bufferCapacity);
    // request regkey binary content
    if (RegGetValueW(hKey, nullptr, NonLocalizable::RegVirtualDesktopIds, RRF_RT_REG_BINARY, nullptr, buffer.get(), &bufferCapacity) != ERROR_SUCCESS)
    {
        return std::nullopt;
    }

    const size_t guidSize = sizeof(GUID);
    std::vector<GUID> temp;
    temp.reserve(bufferCapacity / guidSize);
    for (size_t i = 0; i + guidSize <= bufferCapacity; i += guidSize)
    {
        GUID guid{};
        std::memcpy(&guid, buffer.get() + i, guidSize);
        temp.push_back(guid);
    }

    return temp;
}

std::optional<std::vector<GUID>> VirtualDesktop::GetVirtualDesktopIdsFromRegistry() const
{
    wil::unique_hkey key{};
    if (RegOpenKeyExW(HKEY_CURRENT_USER, NonLocalizable::RegKeyVirtualDesktops, 0, KEY_QUERY_VALUE, &key) == ERROR_SUCCESS)
    {
        return GetVirtualDesktopIdsFromRegistry(key.get());
    }

    return std::nullopt;
}

bool VirtualDesktop::IsWindowOnCurrentDesktop(HWND window) const
{
    BOOL isWindowOnCurrentDesktop = false;
    if (m_vdManager)
    {
        m_vdManager->IsWindowOnCurrentVirtualDesktop(window, &isWindowOnCurrentDesktop);
    }

    return isWindowOnCurrentDesktop;
}

std::vector<HWND> VirtualDesktop::GetWindowsFromCurrentDesktop() const
{
    using result_t = std::vector<HWND>;
    result_t windows;

    auto callback = [](HWND window, LPARAM data) -> BOOL {
        result_t& result = *reinterpret_cast<result_t*>(data);
        result.push_back(window);
        return TRUE;
    };
    EnumWindows(callback, reinterpret_cast<LPARAM>(&windows));

    std::vector<HWND> result;
    for (auto window : windows)
    {
        BOOL isOnCurrentVD{};
        if (m_vdManager->IsWindowOnCurrentVirtualDesktop(window, &isOnCurrentVD) == S_OK && isOnCurrentVD)
        {
            result.push_back(window);
        }
    }

    return result;
}

VirtualDesktopWatcher::~VirtualDesktopWatcher()
{
    Stop();
}

void VirtualDesktopWatcher::Start(HWND window) noexcept
{
    Start(
        HKEY_CURRENT_USER,
        NonLocalizable::RegKeyExplorer,
        NonLocalizable::RegSubKeyVirtualDesktops,
        [window]() noexcept {
            PostMessageW(window, WM_PRIV_VD_SWITCH, 0, 0);
        });
}

void VirtualDesktopWatcher::Start(HKEY rootKey, std::wstring parentKeyPath, std::wstring subKeyName, std::function<void()> onDesktopChanged) noexcept
{
    if (m_thread.joinable() || !onDesktopChanged || parentKeyPath.empty() || subKeyName.empty())
    {
        return;
    }

    try
    {
        std::wstring fullKeyPath = parentKeyPath + L"\\" + subKeyName;
        wil::unique_hkey initialKey;
        wil::unique_hkey initialParentKey;
        std::optional<GUID> initialDesktopId;

        const auto openResult = RegOpenKeyExW(rootKey, fullKeyPath.c_str(), 0, KEY_NOTIFY | KEY_QUERY_VALUE, &initialKey);
        if (openResult == ERROR_SUCCESS)
        {
            // Take the baseline before FancyZones synchronizes its initial desktop.
            initialDesktopId = VirtualDesktop::ReadCurrentDesktopIdFromKey(initialKey.get());
        }
        else if (openResult == ERROR_FILE_NOT_FOUND)
        {
            // Fresh profiles may not have Explorer\VirtualDesktops until the first virtual desktop is created.
            // Watch the parent key for subkey creation so switching starts working without a restart.
            const auto parentOpenResult = RegOpenKeyExW(rootKey, parentKeyPath.c_str(), 0, KEY_NOTIFY, &initialParentKey);
            if (parentOpenResult != ERROR_SUCCESS)
            {
                Logger::warn(L"Failed to open parent registry key for virtual desktop notifications. Error: {}", parentOpenResult);
                return;
            }
        }
        else
        {
            Logger::warn(L"Failed to open the virtual desktop registry key for notifications. Error: {}", openResult);
            return;
        }

        m_stopEvent.reset(CreateEventW(nullptr, TRUE, FALSE, nullptr));
        if (!m_stopEvent)
        {
            Logger::warn(L"Failed to create the virtual desktop watcher stop event. Error: {}", GetLastError());
            return;
        }

        m_thread = std::thread(
            [rootKey,
             parentKeyPath = std::move(parentKeyPath),
             fullKeyPath = std::move(fullKeyPath),
             stopEvent = m_stopEvent.get(),
             capturedWatchedKey = std::move(initialKey),
             capturedParentKey = std::move(initialParentKey),
             lastDesktopId = initialDesktopId,
             onDesktopChanged = std::move(onDesktopChanged)]() mutable noexcept {
                // Declare changeEvent before watched registry handles so handles close first,
                // canceling any pending RegNotifyChangeKeyValue registration before the event closes.
                wil::unique_event changeEvent;
                changeEvent.reset(CreateEventW(nullptr, FALSE, FALSE, nullptr));
                if (!changeEvent)
                {
                    Logger::warn(L"Failed to create the virtual desktop registry change event. Error: {}", GetLastError());
                    return;
                }

                wil::unique_hkey watchedKey = std::move(capturedWatchedKey);
                wil::unique_hkey parentKey = std::move(capturedParentKey);
                const HANDLE events[] = { stopEvent, changeEvent.get() };

                auto invokeCallback = [&onDesktopChanged]() noexcept {
                    try
                    {
                        onDesktopChanged();
                    }
                    catch (const std::exception& error)
                    {
                        Logger::error("Virtual desktop change callback failed. {}", error.what());
                    }
                    catch (...)
                    {
                        Logger::error(L"Virtual desktop change callback failed with an unknown exception");
                    }
                };

                for (;;)
                {
                    if (WaitForSingleObject(stopEvent, 0) == WAIT_OBJECT_0)
                    {
                        return;
                    }

                    if (!watchedKey)
                    {
                        if (!parentKey)
                        {
                            const auto parentOpenResult = RegOpenKeyExW(rootKey, parentKeyPath.c_str(), 0, KEY_NOTIFY, &parentKey);
                            if (parentOpenResult != ERROR_SUCCESS)
                            {
                                Logger::warn(L"Failed to open parent registry key while waiting for virtual desktops key. Error: {}", parentOpenResult);
                                return;
                            }
                        }

                        // Arm before trying to open so key creation during the check signals changeEvent.
                        const auto parentNotifyResult = RegNotifyChangeKeyValue(parentKey.get(), FALSE, REG_NOTIFY_CHANGE_NAME, changeEvent.get(), TRUE);
                        if (parentNotifyResult != ERROR_SUCCESS)
                        {
                            Logger::warn(L"Failed to watch parent registry key for virtual desktops key creation. Error: {}", parentNotifyResult);
                            return;
                        }

                        const auto reopenResult = RegOpenKeyExW(rootKey, fullKeyPath.c_str(), 0, KEY_NOTIFY | KEY_QUERY_VALUE, &watchedKey);
                        if (reopenResult == ERROR_SUCCESS)
                        {
                            parentKey.reset();
                            ResetEvent(changeEvent.get());
                            continue;
                        }

                        if (reopenResult != ERROR_FILE_NOT_FOUND)
                        {
                            Logger::warn(L"Failed to open the virtual desktop registry key for notifications. Error: {}", reopenResult);
                            return;
                        }

                        const auto waitResult = WaitForMultipleObjects(static_cast<DWORD>(std::size(events)), events, FALSE, INFINITE);
                        if (waitResult != WAIT_OBJECT_0 + 1)
                        {
                            if (waitResult == WAIT_FAILED)
                            {
                                Logger::warn(L"Failed to wait for virtual desktop registry key creation. Error: {}", GetLastError());
                            }
                            return;
                        }

                        continue;
                    }

                    // Arm before reading so writes during the read are signaled on the next wait.
                    const auto notifyResult = RegNotifyChangeKeyValue(watchedKey.get(), FALSE, REG_NOTIFY_CHANGE_LAST_SET, changeEvent.get(), TRUE);
                    if (notifyResult == ERROR_KEY_DELETED)
                    {
                        watchedKey.reset();
                        ResetEvent(changeEvent.get());
                        continue;
                    }

                    if (notifyResult != ERROR_SUCCESS)
                    {
                        Logger::warn(L"Failed to watch the virtual desktop registry key. Error: {}", notifyResult);
                        return;
                    }

                    LSTATUS readStatus = ERROR_SUCCESS;
                    const auto desktopId = VirtualDesktop::ReadCurrentDesktopIdFromKey(watchedKey.get(), &readStatus);
                    if (readStatus == ERROR_KEY_DELETED)
                    {
                        watchedKey.reset();
                        ResetEvent(changeEvent.get());
                        continue;
                    }

                    if (desktopId.has_value() && desktopId != lastDesktopId)
                    {
                        lastDesktopId = desktopId;
                        Logger::info(L"Virtual desktop switch detected in the registry: {}", FancyZonesUtils::GuidToString(*desktopId).value_or(L"<unknown>"));
                        invokeCallback();
                    }
                    else if (readStatus == ERROR_FILE_NOT_FOUND && lastDesktopId.has_value())
                    {
                        lastDesktopId.reset();
                        Logger::info(L"Current virtual desktop registry value removed");
                        invokeCallback();
                    }

                    const auto waitResult = WaitForMultipleObjects(static_cast<DWORD>(std::size(events)), events, FALSE, INFINITE);
                    if (waitResult != WAIT_OBJECT_0 + 1)
                    {
                        if (waitResult == WAIT_FAILED)
                        {
                            Logger::warn(L"Failed to wait for virtual desktop registry changes. Error: {}", GetLastError());
                        }
                        return;
                    }
                }
            });
    }
    catch (const std::exception& error)
    {
        Logger::warn("Failed to start the virtual desktop registry watcher. {}", error.what());
        m_stopEvent.reset();
    }
}

void VirtualDesktopWatcher::Stop() noexcept
{
    if (m_thread.joinable())
    {
        m_stopEvent.SetEvent();
        m_thread.join();
    }
    m_stopEvent.reset();
}