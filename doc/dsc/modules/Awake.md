---
description: DSC configuration reference for PowerToys Awake module
ms.date:     10/18/2025
ms.topic:    reference
title:       Awake Module
---

# Awake Module

## Synopsis

Manages configuration for the Awake utility, which keeps your computer awake, so that you don't have to change its power settings.

## Description

The `Awake` module configures PowerToys Awake, a utility that prevents your
computer from going to sleep or turning off the display. This is useful
during installations, presentations, or any scenario where you need to
temporarily override power settings without permanently changing them.

Awake supports multiple modes including indefinite keep-awake, timed
intervals, and scheduled expiration. The display can be kept on or allowed
to turn off independently of the system sleep state.

## Properties

The Awake module supports the following configurable properties:

### keepDisplayOn

Controls whether the display remains on while Awake is active.

**Type:** boolean  
**Default:** `true`  
**Description:** When `true`, prevents the display from turning off. When
`false`, only prevents system sleep while allowing the display to turn off
according to power settings.

### mode

Specifies the Awake operating mode.

**Type:** integer  
**Allowed values:**

- `0` - Off (Awake is disabled).
- `1` - Keep awake indefinitely.
- `2` - Keep awake for a timed interval.
- `3` - Keep awake until a specific date/time.
- `4` - Keep awake while an app runs. Awake sets this itself when users choose an
  app at its tray icon or when one of `apps` runs. It does not keep the app, so a
  start with this value is like one with `0`.

**Default:** `0`

### endAction

Specifies what the computer does when Awake stops at the end of an interval
(`mode` is `2`), at the end date and time (`mode` is `3`), or after the app that
users have chosen has closed. A notification one minute before lets users cancel
it.

**Type:** integer  
**Allowed values:**

- `0` - Use the selected power plan.
- `1` - Sign out.
- `2` - Sleep.
- `3` - Shut down.
- `4` - Restart.

**Default:** `0`

### allowSleepOnBattery

Controls whether Awake lets the computer sleep while it runs on battery power.

**Type:** boolean  
**Default:** `false`  
**Description:** When `true`, Awake goes on with its `mode` as soon as the
computer is plugged in again.

### keepAwakeWithLidClosed

Controls whether a laptop stays awake when its lid is closed.

**Type:** boolean  
**Default:** `false`  
**Description:** When `true`, closing the lid neither puts the computer to sleep
nor locks it while Awake keeps it awake. Afterwards it does what the power plan
says. With `allowSleepOnBattery`, it also does that on battery power.

### turnOffAtRestart

Controls whether Awake is off after you restart Windows or sign out.

**Type:** boolean  
**Default:** `false`  
**Description:** When `false`, Awake goes on with the last `mode`.

### intervalHours

Number of hours to keep the system awake (used when mode is `2`).

**Type:** integer  
**Range:** `0` to `999`  
**Default:** `0`

### intervalMinutes

Number of minutes to keep the system awake (used when mode is `2`).

**Type:** integer  
**Range:** `0` to `59`  
**Default:** `1`

### intervalStartDateTime

The date and time when the interval began (used when mode is `2`). Awake adds it
when it is missing, so leave it out to begin now.

**Type:** string (ISO 8601 datetime format)

### expirationDateTime

The date and time when Awake should automatically disable (used when mode is `3`).

**Type:** string (ISO 8601 datetime format)  
**Format:** `"YYYY-MM-DDTHH:mm:ss.fffffffzzz"`  
**Example:** `"2025-12-31T23:59:59.0000000-08:00"`

### useSchedule

Controls whether Awake turns itself on at the times below. What users choose
themselves counts more, until the scheduled time is over. So does the `mode` of
a document that is applied during that time, also if it is the default.

**Type:** boolean  
**Default:** `false`

### scheduleStart

When the schedule begins, in minutes after midnight.

**Type:** integer  
**Range:** `0` to `1439`  
**Default:** `540` (9:00)

### scheduleEnd

When the schedule ends, in minutes after midnight. That is on the next day unless
it is later than `scheduleStart`.

**Type:** integer  
**Range:** `0` to `1439`  
**Default:** `1020` (17:00)

### scheduleDays

The days on which the schedule begins, as the sum of these values.

**Type:** integer  
**Allowed values:**

- `1` - Sunday.
- `2` - Monday.
- `4` - Tuesday.
- `8` - Wednesday.
- `16` - Thursday.
- `32` - Friday.
- `64` - Saturday.

**Default:** `62` (Monday to Friday)

### scheduleSkippedUntil

The end of the scheduled time in which users have chosen something else. Awake
sets it itself, so leave it out.

**Type:** string (ISO 8601 datetime format)

### apps

The apps that turn Awake on while they run, by the names of their files. What
users choose themselves counts more, until the app is started again.

**Type:** array of strings  
**Default:** `[]`  
**Example:** `["blender.exe", "robocopy.exe"]`

### showTrayIcon

Controls whether Awake has an icon in the system tray.

**Type:** boolean  
**Default:** `true`

### toggleOnLeftClick

Controls what a left-click on the system tray icon and the activation shortcut
do.

**Type:** boolean  
**Default:** `false`  
**Description:** When `true`, they switch between the modes `1` and `0`. When
`false`, they open the flyout. Without an icon, the shortcut always opens the
flyout.

### activationShortcut

Sets the keyboard shortcut that opens the flyout. With `0` as its `code`, there
is none. PowerToys reads it when it starts.

**Type:** object  
**Properties:**

- `win` (boolean) - Windows key modifier.
- `ctrl` (boolean) - Ctrl key modifier.
- `alt` (boolean) - Alt key modifier.
- `shift` (boolean) - Shift key modifier.
- `code` (integer) - Virtual key code.
- `key` (string) - Key name.

**Default:** `Win+Ctrl+Shift+A`

### customTrayTimes

Custom time intervals offered at the system tray icon for quick activation.

**Type:** object  
**Description:** A dictionary of custom time presets for quick access. Keys
are display names, values are time specifications.

## Examples

### Example 1 - Keep awake indefinitely with display on

This example configures Awake to keep the system and display awake
indefinitely using direct execution.

```powershell
$config = @{
    settings = @{
        properties = @{
            keepDisplayOn = $true
            mode = 1
        }
        name = "Awake"
        version = "0.0.1"
    }
} | ConvertTo-Json -Depth 10 -Compress

PowerToys.DSC.exe set --resource 'settings' --module Awake --input $config
```

### Example 2 - Keep awake for 2 hours with DSC

This example configures a timed keep-awake period.

```bash
dsc config set --file awake-timed.dsc.yaml
```

```yaml
# awake-timed.dsc.yaml
$schema: https://aka.ms/dsc/schemas/v3/bundled/config/document.json
resources:
  - name: Configure Awake for 2 hours
    type: Microsoft.PowerToys/AwakeSettings
    properties:
      settings:
        properties:
          keepDisplayOn: true
          mode: 2
          intervalHours: 2
          intervalMinutes: 0
        name: Awake
        version: 0.0.1
```

### Example 3 - Keep awake until specific time with WinGet

This example configures Awake to stay active until a specific date and time.

```bash
winget configure winget-awake-scheduled.yaml
```

```yaml
# winget-awake-scheduled.yaml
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
  
  - name: Keep awake until end of workday
    type: Microsoft.PowerToys/AwakeSettings
    properties:
      settings:
        properties:
          keepDisplayOn: true
          mode: 3
          expirationDateTime: "2025-10-18T17:00:00.0000000-07:00"
        name: Awake
        version: 0.0.1
```

### Example 4 - Disable Awake

This example disables Awake using direct execution.

```powershell
$config = @{
    settings = @{
        properties = @{
            mode = 0
        }
        name = "Awake"
        version = "0.0.1"
    }
} | ConvertTo-Json -Depth 10 -Compress

PowerToys.DSC.exe set --resource 'settings' --module Awake --input $config
```

### Example 5 - Keep system awake but allow display to sleep

This example keeps the system awake while allowing the display to turn off.

```bash
dsc config set --file awake-system-only.dsc.yaml
```

```yaml
# awake-system-only.dsc.yaml
$schema: https://aka.ms/dsc/schemas/v3/bundled/config/document.json
resources:
  - name: Keep system awake only
    type: Microsoft.PowerToys/AwakeSettings
    properties:
      settings:
        properties:
          keepDisplayOn: false
          mode: 1
        name: Awake
        version: 0.0.1
```

### Example 6 - Configure for presentation (4 hours)

This example configures Awake for a presentation scenario using WinGet.

```bash
winget configure presentation-mode.yaml
```

```yaml
# presentation-mode.yaml
$schema: https://raw.githubusercontent.com/PowerShell/DSC/main/schemas/2023/08/config/document.json
metadata:
  winget:
    processor: dscv3
resources:
  - name: Enable Awake for presentation
    type: Microsoft.PowerToys/AwakeSettings
    properties:
      settings:
        properties:
          keepDisplayOn: true
          mode: 2
          intervalHours: 4
          intervalMinutes: 0
        name: Awake
        version: 0.0.1
```

### Example 7 - Test current configuration

This example tests whether Awake is configured for indefinite keep-awake.

```powershell
$desired = @{
    settings = @{
        properties = @{
            keepDisplayOn = $true
            mode = 1
        }
        name = "Awake"
        version = "0.0.1"
    }
} | ConvertTo-Json -Depth 10 -Compress

$result = PowerToys.DSC.exe test --resource 'settings' --module Awake --input $desired | ConvertFrom-Json

if ($result._inDesiredState) {
    Write-Host "Awake is configured for indefinite keep-awake"
} else {
    Write-Host "Awake configuration differs from desired state"
}
```

### Example 8 - Get current Awake configuration

This example retrieves the current Awake settings.

```powershell
PowerToys.DSC.exe get --resource 'settings' --module Awake | ConvertFrom-Json | ConvertTo-Json -Depth 10
```

### Example 9 - Get Awake schema

This example retrieves the JSON schema for Awake module properties.

```powershell
PowerToys.DSC.exe schema --resource 'settings' --module Awake | ConvertFrom-Json | ConvertTo-Json -Depth 10
```

## Use cases

### Development and builds

Keep the system awake during long-running builds or installations:

```yaml
resources:
  - name: Keep awake during build
    type: Microsoft.PowerToys/AwakeSettings
    properties:
      settings:
        properties:
          mode: 2
          intervalHours: 8
          intervalMinutes: 0
          keepDisplayOn: false
        name: Awake
        version: 0.0.1
```

### Presentations and demos

Ensure the system stays awake during presentations:

```yaml
resources:
  - name: Presentation mode
    type: Microsoft.PowerToys/AwakeSettings
    properties:
      settings:
        properties:
          mode: 1
          keepDisplayOn: true
        name: Awake
        version: 0.0.1
```

### Scheduled maintenance

Keep the system awake until a specific time for scheduled tasks:

```yaml
resources:
  - name: Maintenance window
    type: Microsoft.PowerToys/AwakeSettings
    properties:
      settings:
        properties:
          mode: 3
          expirationDateTime: "2025-10-19T02:00:00.0000000-07:00"
          keepDisplayOn: false
        name: Awake
        version: 0.0.1
```

## See also

- [Settings Resource][01]
- [PowerToys DSC Overview][02]
- [PowerRename][03]
- [PowerToys Awake Documentation][04]

<!-- Link reference definitions -->
[01]: ../settings-resource.md
[02]: ../overview.md
[03]: ./PowerRename.md
[04]: https://learn.microsoft.com/windows/powertoys/awake
