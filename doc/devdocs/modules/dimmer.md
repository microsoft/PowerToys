# Dimmer

[Public overview - Microsoft Learn](https://aka.ms/PowerToysOverview_Dimmer)

## Quick Links

[All Issues](https://github.com/microsoft/PowerToys/issues?q=is%3Aopen%20label%3AProduct-Dimmer)<br>
[Bugs](https://github.com/microsoft/PowerToys/issues?q=is%3Aopen%20label%3AIssue-Bug%20label%3AProduct-Dimmer)<br>
[Pull Requests](https://github.com/microsoft/PowerToys/pulls?q=is%3Apr+is%3Aopen+label%3AProduct-Dimmer)

## Overview

Dimmer darkens everything except the window being used and the always-on-top windows. It keeps a
semi-transparent black overlay on each monitor, just beneath the active window in the z-order. The
overlays are click-through, so the dimmed windows can be used as usual, and they move in the z-order
when another window is activated.

Enabling the module turns dimming on right away, including when PowerToys starts with Dimmer enabled,
unless Game Mode keeps it off.
The activation shortcut (`Win+Shift+D` by default) turns dimming off and on again.

## Features

- Dims all monitors, leaving the active window and the always-on-top windows bright
- Click-through dimming that follows the active window
- Activation shortcut to turn dimming off and on
- Adjustable *Dimming strength*
- *Dim taskbar* options (*Always*, *When inactive*, *Never*) with *Extra taskbar dimming*
- *Always dim desktop* and *Extra desktop dimming*
- Optionally stays off while Game Mode is on

## Architecture

`PowerToys.Dimmer.dll` runs inside the PowerToys Runner; there is no separate executable. While the
module is enabled, a dedicated thread owns a hidden controller window and the overlays.

The module is purely event based. It uses no timers, delays or polling. WinEvent hooks are installed
only while dimming is on, and each relevant event calls `Dimmer::Update`, which brings the overlays in
line with the current state of the desktop. `Update` is idempotent: when everything is already in
place, the overlays are not moved.

### Overlays

Each monitor has up to three overlays:

| Overlay | Position | Shown |
| --- | --- | --- |
| Main | Directly beneath the active window, never among the always-on-top windows | Always, while dimming |
| Desktop | Directly above the desktop | When *Extra desktop dimming* is above 0 |
| Taskbar | Directly above the taskbar, which owns it | According to *Dim taskbar* |

The desktop overlay only exists when *Extra desktop dimming* is above 0, and that value is its
opacity.

### Taskbar

The taskbar is an always-on-top window, so it needs its own overlay. It only exists when *Dim taskbar*
is not *Never*.

| *Dim taskbar* | Taskbar overlay |
| --- | --- |
| Always | Shown |
| When inactive | Hidden while the taskbar, Start, Search, the tray flyouts or Task View have the focus, on the monitor where they are |
| Never | Not created |

It is also hidden while the highlighted window is full screen on that monitor, unless one of those
surfaces brings the taskbar up over it. *Extra taskbar dimming* does not add a second overlay:
`DimmerLogic::CombinedAlpha` gives the single overlay the opacity that two stacked ones would have.

While Start, Search or Task View is open, Windows raises the taskbar into a z-order band that other
processes' windows can't reach. The overlay is therefore *owned* by the taskbar
(`GWLP_HWNDPARENT`), so that Windows raises it together with its owner. Keep in mind:

- The owner is only set while the taskbar is in the regular band, because changing it while the
  taskbar is raised can leave the overlay behind the taskbar. Its z-order is left alone during that
  time too, because reordering it while Explorer moves the taskbar flickers.
- Windows raises the owned overlay together with the taskbar but leaves it raised afterwards, above the
  always-on-top windows. Once the taskbar is back, the overlay is therefore replaced with a new one;
  `DeferWindowPos` swaps them in one screen update to avoid flicker.
- Bands are read with `GetWindowBand`, an undocumented function of `user32.dll`. Without it the overlay
  is never replaced.
- An owner in another process attaches the input queues of the two threads. The overlay thread must
  therefore never block, or the taskbar stops responding with it.
- Windows doesn't document the band behavior, so it can change in new versions.

Task View and Alt+Tab use the same window class on Windows 11. They are told apart by the Alt key,
which is held during Alt+Tab.

### Which window stays bright

- The foreground window, together with its owners (for dialogs). A dialog owned by the desktop or the
  taskbar, like the one that empties the Recycle Bin, stays bright on its own.
- All always-on-top windows except the taskbar (see [Taskbar](#taskbar)), including windows pinned
  with Always On Top and their borders. When the active window is one of them, the overlay sits at the
  top of the regular windows.
- Shell surfaces such as the taskbar, Start and Alt+Tab don't move the highlight, and neither do
  hidden or zero-size windows that take the focus, as happens with tray menus.
- With *Always dim desktop* on, focusing the desktop keeps the last used window highlighted. With it
  off, focusing the desktop removes the dimming until another window is activated.
- When the highlighted window is minimized or closed and no other window takes the focus, the whole
  screen is dimmed.

## Code Structure

### Key Files

- **dllmain.cpp**: PowerToys module interface, settings and activation hotkey.
- **Dimmer.cpp**: Overlay windows, event hooks and z-order handling.
- **DimmerLogic.h**: Opacity and geometry calculations, covered by unit tests.

## Known Issues

- The dimming can rarely disappear for one frame (flicker). On the taskbar, this can happen when
  double-clicking items such as network and sound or the date, or when pressing the Win key quickly
  with *Dim taskbar* set to *Always*.
- The same one-frame flicker can occur on the desktop when pressing `Win+D` quickly.
- When the main overlay can't be placed beneath the active window, it is moved to the top of the
  regular windows if that leaves the active window clear, and hidden otherwise.

## Debugging

Set `runner` as the startup project, run it, and enable Dimmer in Settings. The module's code runs in
the `PowerToys.exe` process. Logs are written to
`%LOCALAPPDATA%\Microsoft\PowerToys\Dimmer\ModuleInterface\Logs`.

## Testing

The unit tests in `src\modules\Dimmer\UnitTests` cover the opacity and geometry calculations. Window
handling depends on an interactive desktop and is tested manually.
