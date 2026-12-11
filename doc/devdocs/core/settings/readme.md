# PowerToys Settings System

PowerToys provides a comprehensive settings system that allows users to configure various aspects of the application and its modules. This document provides an overview of the settings system architecture and links to more detailed documentation.

# Table of Contents
1. [Settings overview](/doc/devdocs/core/settings/project-overview.md)
2. [UI Architecture](/doc/devdocs/core/settings/ui-architecture.md)
3. [ViewModels](/doc/devdocs/core/settings/viewmodels.md)
4. [Settings Implementation](/doc/devdocs/core/settings/settings-implementation.md)
5. [Group Policy Integration](/doc/devdocs/core/settings/gpo-integration.md)
6. Data flow
    - [Inter-Process Communication with runner](/doc/devdocs/core/settings/runner-ipc.md)
    - [Communication with modules](/doc/devdocs/core/settings/communication-with-modules.md)
7. [Settings Utilities](/doc/devdocs/core/settings/settings-utilities.md)
8. [Custom Hotkey control and keyboard hook handling](hotkeycontrol.md)
9. [Compatibility with legacy settings and runner](/doc/devdocs/core/settings/compatibility-legacy-settings.md)
10. [XAML Island tweaks](/doc/devdocs/core/settings/xaml-island-tweaks.md)
11. [Telemetry](/doc/devdocs/core/settings/telemetry.md)
12. [DSC Configuration](/doc/devdocs/core/settings/dsc-configure.md)

## Settings CLI module toggles

Run `WinUI3Apps\PowerToys.Settings.Cli.exe enable FancyZones` or
`WinUI3Apps\PowerToys.Settings.Cli.exe disable FancyZones`. Module names are
case-insensitive CLR names reported by `list` (for example, `ImageResizer`).
Runner resolves saved preference names to its runtime catalog: `PowerPreview`
controls `File Explorer`, while its saved key remains `File Explorer Preview`.

PowerToys from the same installation must be running. Other installations and
sessions are ignored during discovery. The CLI sends a single-module request to its
PID-scoped, local named pipe. The Runner authenticates the CLI's installation,
version and Microsoft signature (unsigned local Debug builds are supported),
checks Group Policy, applies the toggle on its main thread, and persists only
the affected enabled setting before acknowledging success. CLI saves stage a
checked, flushed UTF-8 file next to settings.json with matching security, then
atomically replace it; write/replacement failures retain the previous file.
If an elevated run left an owner that the current token cannot assign, staging
retains the destination ACL and integrity label with the current token's default owner.
The CLI authenticates
the Runner's user, session, executable, installation, version and signing policy.
The pipe allows medium-integrity clients to contact an elevated Runner without
granting impersonation or permission to create additional pipe instances.

Success means the requested state was applied and persisted. Enabling a registered,
deferred module loads it on demand; disabling an already unloaded module does
not load it. Stopped PowerToys, an unavailable module, or a failed module load
returns an error without writing settings; the CLI no longer supports offline
configuration-only toggles. An open Settings UI receives a
refresh notification and watches the saved file, including atomic replacements.
Reloads run on the UI dispatcher and read the latest saved data there instead
of applying stale queued snapshots; runtime-only fields and callbacks are retained.
Local edits are merged per setting and module until matching persistence or a
correlated Runner acknowledgement is observed. Acknowledgements release completed
edits even when a later CLI save supersedes them before any watcher reload;
newer unsent edits remain pending. External-refresh notifications do not send settings back to Runner,
and UI messages include only edited module states rather than replaying the
cached enabled-module list. Quick Access sort messages contain only the new sort order.
Aggregate File Explorer disables are rejected when any handler is forced enabled
by policy; startup also keeps required handlers loaded despite an aggregate preference.
UI notification failure does not change a successful apply/save acknowledgement.
Startup, shutdown, incompatible
instances, persistence failures and missing acknowledgements are also errors.
If the CLI endpoint cannot start or stops unexpectedly, PowerToys continues
running and logs the failure; restart it before retrying CLI module toggles.
On a timeout, check `status` before retrying: the request might have applied
before its acknowledgement was lost. `list` and `status` remain read-only,
and `status --json` retains `ModuleName`, `Enabled`, and `GroupPolicy`.