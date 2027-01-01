#include <string>

namespace AwakeConstants
{
    // Name of the powertoy module.
    inline const std::wstring ModuleKey = L"Awake";

    // The hidden window of Awake, and what it gets there: RunningAwake.Message with TrayCommands.TC_SHORTCUT.
    inline constexpr wchar_t WindowClass[] = L"Awake.MessageWindow";
    inline constexpr UINT Message = WM_USER + 1;
    inline constexpr WPARAM ShortcutCommand = WM_USER + 0xE;
}