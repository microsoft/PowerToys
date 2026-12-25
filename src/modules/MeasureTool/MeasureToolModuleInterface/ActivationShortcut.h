#pragma once

#include <optional>

#include <modules/interface/powertoy_module_interface.h>

namespace MeasureToolHotkey
{
    struct ResolvedHotkey
    {
        PowertoyModuleIface::Hotkey hotkey{};
        bool usedDefault = false;
    };

    constexpr PowertoyModuleIface::Hotkey DefaultActivationShortcut() noexcept
    {
        PowertoyModuleIface::Hotkey hotkey{};
        hotkey.win = true;
        hotkey.ctrl = true;
        hotkey.alt = false;
        hotkey.shift = true;
        hotkey.key = 'M';
        return hotkey;
    }

    constexpr bool TryParseKeyCode(const double rawCode, unsigned char& keyCode) noexcept
    {
        if (!(rawCode >= 0.0 && rawCode <= 255.0))
        {
            return false;
        }

        const auto candidate = static_cast<unsigned char>(rawCode);
        if (static_cast<double>(candidate) != rawCode)
        {
            return false;
        }

        keyCode = candidate;
        return true;
    }

    constexpr bool IsExplicitlyCleared(const PowertoyModuleIface::Hotkey& hotkey) noexcept
    {
        return !hotkey.key && !hotkey.win && !hotkey.alt && !hotkey.shift && !hotkey.ctrl;
    }

    constexpr bool ShouldPreserveParsedHotkey(const PowertoyModuleIface::Hotkey& hotkey) noexcept
    {
        return hotkey.key != 0 || IsExplicitlyCleared(hotkey);
    }

    constexpr ResolvedHotkey ResolveActivationShortcut(const std::optional<PowertoyModuleIface::Hotkey>& parsedHotkey) noexcept
    {
        if (parsedHotkey.has_value() && ShouldPreserveParsedHotkey(*parsedHotkey))
        {
            return ResolvedHotkey{ *parsedHotkey, false };
        }

        return ResolvedHotkey{ DefaultActivationShortcut(), true };
    }
}
