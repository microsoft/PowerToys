---
description: DSC configuration reference for PowerToys FileLocksmith module
ms.date:     10/18/2025
ms.topic:    reference
title:       FileLocksmith Module
---

# FileLocksmith Module

## Synopsis

Manages configuration for the File Locksmith utility, which identifies
processes that are locking files or folders.

## Description

The `FileLocksmith` module configures PowerToys File Locksmith, a Windows
shell extension that helps identify which processes are using (locking)
specific files or folders. It integrates with the Windows Explorer context
menu for easy access.

File Locksmith keeps its settings in
`%LOCALAPPDATA%\Microsoft\PowerToys\File Locksmith\file-locksmith-settings.json`.
The resource reads and writes that file, the same file File Locksmith and
the PowerToys Settings app use.

The desired state is the whole settings object: a property you leave out is
set to its default (`false`). Declare both properties to keep their values.
The file doesn't store `name` and `version`, so you can leave both out. If
you include `version`, write it as a string, such as `"1"`.

If the resource can't write the file, for example because it is read-only,
`set` fails with a non-zero exit code.

`get`, `test`, and `export` never write the file. If the file doesn't exist,
the resource reports the defaults. If the file can't be read, for example
because it isn't valid JSON, `get`, `test`, `export`, and `set` fail with a
non-zero exit code and leave the file unchanged. To start again from the
defaults, delete the file, then sign out and back in.

## Properties

The FileLocksmith module supports the following configurable properties.
Each property is set by its JSON key, and its value is wrapped in an object
with a single `value` field (for example,
`bool_show_extended_menu: { value: true }`).

### bool_show_extended_menu

Controls whether File Locksmith appears only in the extended context menu.

**Type:** boolean  
**Default:** `false`  
**Description:** When `true`, File Locksmith only appears in the context menu
when you hold Shift while right-clicking. When `false`, it appears in the
standard context menu.

### bool_confirm_only_for_others

Controls when File Locksmith asks for confirmation before it ends a task.

**Type:** boolean  
**Default:** `false`  
**Description:** When `true`, File Locksmith ends processes you own without
asking. It still asks before it ends a process owned by the system, by
another user, or by an owner it can't identify. When `false`, it always asks.

## Examples

### Example 1 - Show in standard context menu with direct execution

This example configures File Locksmith to appear in the standard context menu
and to always ask before it ends a task.

```powershell
$config = @{
    settings = @{
        properties = @{
            bool_show_extended_menu = @{ value = $false }
            bool_confirm_only_for_others = @{ value = $false }
        }
        name = "File Locksmith"
        version = "1"
    }
} | ConvertTo-Json -Depth 10 -Compress

PowerToys.DSC.exe set --resource 'settings' --module FileLocksmith `
    --input $config
```

### Example 2 - Extended menu only with DSC

This example configures File Locksmith to appear only in the extended
context menu and to always ask before it ends a task.

```bash
dsc config set --file filelocksmith-extended.dsc.yaml
```

```yaml
# filelocksmith-extended.dsc.yaml
$schema: https://aka.ms/dsc/schemas/v3/bundled/config/document.json
resources:
  - name: Configure File Locksmith for extended menu
    type: Microsoft.PowerToys/FileLocksmithSettings
    properties:
      settings:
        properties:
          bool_show_extended_menu:
            value: true
          bool_confirm_only_for_others:
            value: false
        name: File Locksmith
        version: "1"
```

### Example 3 - Install and configure with WinGet

This example installs PowerToys and configures File Locksmith for standard
menu access, asking before it ends any task.

```bash
winget configure winget-filelocksmith.yaml
```

```yaml
# winget-filelocksmith.yaml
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
  
  - name: Configure File Locksmith
    type: Microsoft.PowerToys/FileLocksmithSettings
    properties:
      settings:
        properties:
          bool_show_extended_menu:
            value: false
          bool_confirm_only_for_others:
            value: false
        name: File Locksmith
        version: "1"
```

### Example 4 - Skip confirmation for your own processes

This example keeps File Locksmith in the standard context menu and ends
processes you own without asking.

```bash
dsc config set --file filelocksmith-own-processes.dsc.yaml
```

```yaml
# filelocksmith-own-processes.dsc.yaml
$schema: https://aka.ms/dsc/schemas/v3/bundled/config/document.json
resources:
  - name: Skip confirmation for own processes
    type: Microsoft.PowerToys/FileLocksmithSettings
    properties:
      settings:
        properties:
          bool_show_extended_menu:
            value: false
          bool_confirm_only_for_others:
            value: true
        name: File Locksmith
        version: "1"
```

## Use cases

### System administration

Quick access for troubleshooting file locks, with a confirmation before
every End task:

```yaml
resources:
  - name: Admin quick access
    type: Microsoft.PowerToys/FileLocksmithSettings
    properties:
      settings:
        properties:
          bool_show_extended_menu:
            value: false
          bool_confirm_only_for_others:
            value: false
        name: File Locksmith
        version: "1"
```

### Clean context menu

Reduce menu clutter for casual users:

```yaml
resources:
  - name: Clean menu
    type: Microsoft.PowerToys/FileLocksmithSettings
    properties:
      settings:
        properties:
          bool_show_extended_menu:
            value: true
          bool_confirm_only_for_others:
            value: false
        name: File Locksmith
        version: "1"
```

## See also

- [Settings Resource][01]
- [PowerToys DSC Overview][02]
- [RegistryPreview][03]
- [PowerToys File Locksmith Documentation][04]

<!-- Link reference definitions -->
[01]: ../settings-resource.md
[02]: ../overview.md
[03]: ./RegistryPreview.md
[04]: https://learn.microsoft.com/windows/powertoys/file-locksmith
