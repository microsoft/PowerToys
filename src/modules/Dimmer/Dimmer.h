#pragma once

// The values are stored in the settings file and match the order of the options on the settings page.
enum class TaskbarDimming
{
    Always = 0,
    WhenInactive = 1,
    Never = 2,
};

struct DimmerSettings
{
    int strength = 50;
    int extraTaskbarDimming = 0;
    int extraDesktopDimming = 0;
    TaskbarDimming taskbarDimming = TaskbarDimming::Always;
    bool alwaysDimDesktop = true;
    bool doNotActivateOnGameMode = true;
};

// Darkens everything except the window being used.
//
// A click-through black overlay per monitor is kept directly beneath the active window. All
// windows and event hooks live on a dedicated thread, which only wakes up for window events.
// The public methods post to that thread and are safe to call from any thread.
class Dimmer
{
public:
    Dimmer(HINSTANCE instance, const DimmerSettings& settings);
    ~Dimmer();

    Dimmer(const Dimmer&) = delete;
    Dimmer& operator=(const Dimmer&) = delete;

    void Toggle() const noexcept;
    void UpdateSettings(const DimmerSettings& settings) const;

private:
    struct Monitor
    {
        HMONITOR handle{};
        RECT rect{};
        HWND overlay{}; // beneath the active window
        HWND desktopOverlay{}; // above the desktop, only exists when there is extra desktop dimming
        HWND taskbarOverlay{}; // above the taskbar and owned by it, only exists when the taskbar is dimmed
    };

    static LRESULT CALLBACK WndProc(HWND window, UINT message, WPARAM wparam, LPARAM lparam) noexcept;
    static void CALLBACK WinEventProc(HWINEVENTHOOK hook, DWORD event, HWND window, LONG object, LONG child, DWORD thread, DWORD time) noexcept;

    void Run(std::promise<HWND> ready);
    LRESULT HandleMessage(HWND window, UINT message, WPARAM wparam, LPARAM lparam) noexcept;
    void HandleWinEvent(DWORD event, HWND window, LONG object, LONG child);

    void Activate();
    void Deactivate();
    bool IsSuppressedByGameMode() const;

    // Brings the overlays in line with the current state of the desktop. Safe to call at any time.
    void Update();

    void UpdateTaskbarOverlay(Monitor& monitor);
    void SyncMonitors();
    void ApplyOpacity() const;
    void HideOverlays() const;
    void DestroyOverlays();
    HWND CreateOverlay(const RECT& rect) const;

    HINSTANCE m_instance;
    DimmerSettings m_settings;

    std::thread m_thread;
    HWND m_window{};
    UINT m_taskbarCreatedMessage{};

    bool m_active = false;
    bool m_desktopInUse = false;
    HWND m_activeWindow{};
    HMONITOR m_fullscreenMonitor{};
    HMONITOR m_usedTaskbarMonitor{}; // where the taskbar, Start, Search or Task View is in use
    std::vector<HWINEVENTHOOK> m_hooks;
    std::vector<Monitor> m_monitors;
};
