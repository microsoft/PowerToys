#pragma once

#include <functional>
#include <optional>
#include <string>
#include <thread>
#include <vector>

class VirtualDesktop
{
public:
    static VirtualDesktop& instance();

    // IVirtualDesktopManager
    bool IsWindowOnCurrentDesktop(HWND window) const;
    std::vector<HWND> GetWindowsFromCurrentDesktop() const;

    // registry
    GUID GetCurrentVirtualDesktopIdFromRegistry() const;
    std::optional<std::vector<GUID>> GetVirtualDesktopIdsFromRegistry() const;
    static std::optional<GUID> ReadCurrentDesktopIdFromKey(HKEY key, LSTATUS* status = nullptr) noexcept;
    static std::optional<std::vector<GUID>> GetVirtualDesktopIdsFromRegistry(HKEY hKey);

private:
    VirtualDesktop();
    ~VirtualDesktop();

    IVirtualDesktopManager* m_vdManager{ nullptr };
};

class VirtualDesktopWatcher
{
public:
    ~VirtualDesktopWatcher();

    void Start(HWND window) noexcept;
    void Start(HKEY rootKey, std::wstring parentKeyPath, std::wstring subKeyName, std::function<void()> onDesktopChanged) noexcept;
    void Stop() noexcept;

private:
    wil::unique_event m_stopEvent;
    std::thread m_thread;
};
