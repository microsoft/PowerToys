---
description: DSC configuration reference for PowerToys Dimmer module
ms.date:     12/31/2026
ms.topic:    reference
title:       Dimmer Module
---

# Dimmer Module

## Synopsis

Manages configuration for the Dimmer utility, which darkens everything except the window being used.

## Description

The `Dimmer` module configures PowerToys Dimmer, a utility that keeps a semi-transparent black
overlay beneath the active window, so that the window you are using stands out.

## Properties

The Dimmer module supports the following configurable properties:

### activation_shortcut

Sets the keyboard shortcut that turns dimming on or off.

**Type:** object  
**Properties:**

- `win` (boolean) - Windows key modifier.
- `ctrl` (boolean) - Ctrl key modifier.
- `alt` (boolean) - Alt key modifier.
- `shift` (boolean) - Shift key modifier.
- `code` (integer) - Virtual key code.
- `key` (string) - Key name.

**Default:** `Win+Shift+D`

### doNotActivateOnGameMode

Controls whether dimming stays off while Game Mode is on.

**Type:** object with a boolean `value`  
**Default:** `true`

### strength

Sets how dark the windows that aren't being used become, as a percentage.

**Type:** object with an integer `value`  
**Range:** `0` to `100`  
**Default:** `50`

### taskbarDimming

Controls when the taskbar is dimmed.

**Type:** object with an integer `value`  
**Values:**

- `0` - Always, also while the taskbar, Start, Search, the tray flyouts or Task View is in use.
- `1` - When inactive: the taskbar isn't dimmed while it, Start, Search, the tray flyouts or Task View
  is in use.
- `2` - Never.

**Default:** `0`

### extraTaskbarDimming

Darkens the taskbar more than the windows. The result looks like a second layer with this opacity on
top of `strength`. It has no effect when `taskbarDimming` is `2`.

**Type:** object with an integer `value`  
**Range:** `0` to `100`  
**Default:** `0`

### alwaysDimDesktop

Keeps the desktop dimmed even while it is focused. When enabled, the last used window remains
highlighted. When disabled, focusing the desktop removes the dimming.

**Type:** object with a boolean `value`  
**Default:** `true`

### extraDesktopDimming

Sets the opacity of an additional dimming layer above the desktop, independently of `strength`.
When `0`, there is no additional layer.

**Type:** object with an integer `value`  
**Range:** `0` to `100`  
**Default:** `0`

## Examples

### Example 1 - Configure basic settings with direct execution

This example sets the dimming strength and never dims the taskbar.

```powershell
$config = @{
    settings = @{
        properties = @{
            strength = @{ value = 70 }
            taskbarDimming = @{ value = 2 }
        }
        name = "Dimmer"
        version = "1.0"
    }
} | ConvertTo-Json -Depth 10 -Compress

PowerToys.DSC.exe set --resource 'settings' --module Dimmer --input $config
```

### Example 2 - Configure the activation shortcut with DSC

```bash
dsc config set --file dimmer-shortcut.dsc.yaml
```

```yaml
# dimmer-shortcut.dsc.yaml
$schema: https://aka.ms/dsc/schemas/v3/bundled/config/document.json
resources:
  - name: Configure Dimmer shortcut
    type: Microsoft.PowerToys/DimmerSettings
    properties:
      settings:
        properties:
          activation_shortcut:
            win: true
            ctrl: true
            shift: true
            alt: false
            code: 75
            key: K
        name: Dimmer
        version: 1.0
```

### Example 3 - Install and configure with WinGet

This example installs PowerToys and configures Dimmer.

```bash
winget configure winget-dimmer.yaml
```

```yaml
# winget-dimmer.yaml
$schema: https://raw.githubusercontent.com/PowerShell/DSC/main/schemas/2023/08/config/document.json
metadata:
  winget:
    processor: dscv3
resources:
  - name: Install PowerToys
    type: Microsoft.WinGet.DSC/WinGetPackage
    properties:
      id: Microsoft.PowerToys
      source: winget

  - name: Configure Dimmer
    type: Microsoft.PowerToys/DimmerSettings
    properties:
      settings:
        properties:
          strength:
            value: 60
          extraDesktopDimming:
            value: 20
        name: Dimmer
        version: 1.0
```

## See also

- [Settings Resource][01]
- [PowerToys DSC Overview][02]

<!-- Link reference definitions -->
[01]: ../settings-resource.md
[02]: ../overview.md
