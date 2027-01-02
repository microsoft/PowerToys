# Hosts File Editor - module verification profile

## Module facts

Discovery-stage / needs-review, not signoff. Build identities and results stay in archives.

| Field | Value |
|---|---|
| Module / stack | `Hosts` / Hosts File Editor; WinUI 3 |
| Executable / window | Installed `WinUI3Apps\PowerToys.Hosts.exe`; `WinUIDesktopWin32WindowClass` |
| Preferences | `%LOCALAPPDATA%\Microsoft\PowerToys\Hosts\settings.json`; general `enabled.Hosts` |
| File | Product targets `%WinDir%\System32\drivers\etc\hosts`; compare with expanded TCP/IP `DataBasePath` |
| Events | `Hosts.Show`, `Hosts.ShowAdmin`; downstream activation only |
| Backups | Configured `BackupPath`; `hosts_PowerToysBackup_<timestamp>`; elevated startup applies retention |
| Lifetime | On-demand; reusing an editor does not establish a new privilege transition |

## Entry paths

Preserve [originals](#fixtures-and-restoration) before startup pruning and borrowed
drafts before entry. Check controller, Runner, Settings and editor tokens.
Never automate UAC or change accounts; missing consent blocks only dependent routes.

| Intent | Entry |
|---|---|
| Settings | Preserved main window: `HostsNavItem`, then `HostsLaunchButtonControl`. |
| Warning | Set the real preference; launch a fresh owned editor. |
| Tray | Actual localized Quick Access launcher; its Apps toggle is a different control. |
| Downstream action | `Invoke-PtSharedEvent -Name 'Hosts.Show'` or `'Hosts.ShowAdmin'`; declared ownership. |
| Writer mechanics | Owned direct elevated launch; not Settings/UAC evidence. |
| Command Palette | PowerToys extension; same-kind history undo required before invocation (see restoration). |

## UI state-transition map

Settings, external editors and Hosts can coexist. Observe arrival before continuing.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| No editor | Launch, warning on | Startup warning | Accept / Quit |
| No editor | Launch, warning off | Entries | `Entries` List; New entry |
| Startup warning | Accept | Entries | Warning gone; toolbar ready |
| Startup warning | Quit | No editor | Process exits |
| Entries | New entry; no modal | Entry draft | Popup field Edits |
| Entry draft | Valid Add | Entries | Modal closes |
| Entry draft | Cancel | Entries | Draft dismissed |
| Entries | Filters | Filter flyout | Filter Edits; Clear filters |
| Filter flyout | Dismiss | Entries | Popup closed; query retained |
| Entries | Additional content | Content draft | `AdditionalLines`; Save / Cancel |
| Content draft | Save | Entries | Modal closes |
| Content draft | Cancel | Entries | Draft dismissed |
| Entries | External change | Reload available | Notice; Reload |
| Reload available | Reload | Entries | List realized |
| Entries | Normal owned close | No editor | Tracked process exits |
| Hosts Settings | Browse; no borrowed modal | Folder picker | Owned `#32770` |
| Folder picker | Select and OK | Hosts Settings | Picker closes; Location card |
| Folder picker | Cancel | Hosts Settings | Picker closes without selection |
| Quick Access launcher | Localized More | Apps | Back; module toggles |
| Apps | Localized Back | Quick Access launcher | Launchers; `DocsBtn` |

Never invoke underlying New entry while another ContentDialog is open.

## Control locator and interaction index

The first column identifies the control for a human; English labels are discovery hints,
not locale-independent selectors. Inspect the exact HWND with `Invoke-PtWinApp` and shared
identity/UIA helpers, matching current UIA type, Name, AutomationId and supported pattern.
`>` describes a scoped search, not executable CSS or a guaranteed direct-child relationship.
Require a unique match and re-resolve after transitions.

**Settings window.** Except for the navigation item, start on the Hosts File Editor
Settings page. Dependent controls require enablement; expand the Backups section and
scroll cards into view before locating child controls. Read toggle state before changing it.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Hosts File Editor navigation item | Settings rail > `AutomationId=HostsNavItem`. | Reveal and Select; await the launch card before operating page controls. |
| Hosts File Editor - enable switch | Hosts page > card `HostsEnableToggleControlHeaderText` > `Class=ToggleSwitch`. | Toggle only Hosts; observe each dependent surface separately. |
| Launch Hosts File Editor | Enabled Hosts page > `AutomationId=HostsLaunchButtonControl`. | Invoke or use a guarded click; attest the resulting process and token. |
| Launch as administrator / Show warning on startup | Hosts page > cards `HostsToggleLaunchAdministrator` / `HostsToggleShowStartupWarning` > `Class=ToggleSwitch`. | Toggle and read persistence; verify effect on a fresh launch. |
| Additional lines position | Hosts page > card `HostsAdditionalLinesPosition` > `ComboBox`. | Select and read Top/Bottom; verify editor commit separately. |
| Backup hosts / Automatically delete backups | Backups expander > Backup `ToggleSwitch`; Automatically delete backups `ComboBox`. | Toggle/Select; verify persistence before startup pruning. |
| Backup retention count / days | Active count/age/Days card > `Spinner`, `Class=Microsoft.UI.Xaml.Controls.NumberBox`. | Set via `RangeValuePattern.SetValue`; verify value and persistence. |
| Backup location - Browse | Backups expander > Location SettingsCard > `Button` (spawns a new `#32770` with matching PID and native Settings owner). | Use a nonblocking real click (synchronous modal Invoke blocks). Prove Cancel first. |
| Folder picker - select / cancel | Owned `#32770` picker > `Tree`/`TreeItems`; Button-class OK (`1`) / Cancel (`2`). | Expand/select fresh parent-scoped items via native CLI and click. Do not assume an address Edit. |

**Hosts File Editor window.** Resolve controls within the tracked editor HWND and its
owned popups/modals. Never invoke New entry while another ContentDialog is open.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Startup warning - Accept / Quit | Startup warning dialog > Accept / Quit `Buttons`. | Invoke; await warning dismissal or process exit. |
| New entry | Entries toolbar (no modal open) > New entry `Button`. | Invoke; await the actual Entry popup. |
| Entry draft - Address / Hosts / Comment | Entry popup > Address / Hosts / Comment `Edits`. | Set via `ValuePattern.SetValue` and read back; do not use clipboard. |
| Entry draft - Add / Cancel | Entry popup > Add / Cancel `Buttons` (`PrimaryButton` / `CloseButton` if exposed). | Unique Invoke; observe modal closure and file changes separately. |
| Entry row - Active toggle | Owned `Entries` row > tagged hostname `TextBlock` > `ListItem` ancestor > Active `ToggleSwitch`. | Deduplicate identities; toggle and read UI and file separately. |
| Filters flyout - fields & Clear filters | Filters flyout popup > Address / Hosts / Comment `Edits`; Clear filters `Button`. | Scope to the popup; set/read, clear or dismiss. |
| External change notice - Reload | Change notice > Reload `Button`. | Invoke; await realized entries. |
| Additional content modal | Content modal > `AdditionalLines` `Edit`; Save / Cancel `Buttons`. | Preserve original text; append an owned comment; commit or cancel. |
| Open hosts file | Entries toolbar > Open hosts file `Button`. | Identify the owned document/tab; opening is not auto-refresh. |
| Close editor | Owned creation / sibling windows > tracked PID/start/path and HWND. | Normal tracked close; verify process exit. |

**Quick Access & Windows Settings.** Operate these surfaces only for tray-integration or
live-theme checks, preserving original Windows mode and borrowed window state.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Quick Access - Launch Hosts | Launcher page > localized Hosts Name, `ControlType`/`Class=Button`. | Unique Invoke; attest the launched editor. |
| Quick Access - Enable toggle | Apps page > localized Hosts Name, `ControlType=Button`, `Class=ToggleSwitch`. | Use TogglePattern; More/Back changes scope. |
| Quick Access - Dismiss | Current Quick Access surface > attested HWND. | Foreground the preserved window and await cloak, then dismiss owned overflow. Do not assume Escape. |
| Windows app mode | Windows Colors page > `ComboBox` `SystemSettings_Personalize_Color_AppsTheme_ComboBox`. | Select Light/Dark on the same live Hosts PID; restore modes and UI afterward. |

## How to observe the results

- EntryDialog's XAML name may be absent; inspect the main-tree popup, not its empty
  bridge. Deduplicate with `Select-PtUniqueUiElement`.
- Count cards expose `BackupsCountInputSettingsCard` or `BackupsCountInputAgeSettingsCard`;
  scope Days separately. Combined hostname/comment text still identifies one row.
- `.value` booleans: `ShowStartupWarning`, `LaunchAdministrator`,
  `LoopbackDuplicates`, `NoLeadingSpaces`, `BackupHosts`. Unwrapped fields:
  `AdditionalLinesPosition`, `Encoding`, `DeleteBackupsMode`, `DeleteBackupsDays`,
  `DeleteBackupsCount`, `BackupPath`. These are not selectors.
- Use private `Read-PtSharedFileBytes/Text`. Fixed-Notepad builds ignore editor association.
- Observe Quick Access, storage and open Settings before re-navigation. CmdPal availability
  needs the matching selected-action caption; enabled actions do not prove disabled launch.
- Use passive, physically bounded synthetic/caption captures; refocusing dismisses popups.

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| Lookup fails | Inspect owner/tree/patterns. | Failed observers do not prove absence. |
| Picker exposes Panes | Use native CLI Tree/TreeItem/Button discovery. | Not a browse failure. |
| Browse point covered | Preserve, dismiss/reopen update activity. | Never click Install now. |
| Save/guard error | Check token, ACL, attributes, attribution. | No weakened permissions or conflicting rollback. |
| Retention ineffective | Check folder, creation times, policy, fresh startup. | Reuse does not rerun pruning. |
| Windows Settings empty | Restore outer ApplicationFrameHost frame; await inner CoreWindow. | Cloak is not missing theme support. |
| File/cache mismatch | Restore live state; check writeback. | Bytes alone are insufficient. |
| Borrowed state unsupported | Identify draft/navigation/cache gap. | Nonempty alone is not a blocker. |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Live hosts | Writes | Bytes/existence, encoding/newlines, ACL, attributes/times | Quiesce owned writers; guarded rollback | Exact originals; preserve conflicts |
| Preferences | UI/startup | Private module/general originals and post-states | Restore UI/cache and guarded bytes | Live values and writeback |
| Original backups | Before startup | Unowned names/bytes/metadata | Remove only attributed new files | Original set/content/metadata |
| Retention folder | Policies | Owned folder, creation-time fixtures, sentinel | Restore path/policy; remove owned files | Original folder and sentinel intact |
| Editor/popups | Editing | Exact creation/siblings; borrowed drafts untouched | Cancel owned drafts; normal close | Original absence/state |
| Settings windows | UI/theme | Page/back stack, expansion/scroll, modes, placement | Logical state, then native placement | Fresh UI/mode/placement |
| External document | Auto-refresh | Owned document; borrowed tabs/drafts | Normal close; restore selection | Original tabs/process |
| CmdPal/provider | Extension | History, pins, preferences, query/page/selection/scroll, identities | Same-kind undo; approved lifecycle only | Live/cache/files; unrelated history |
| Desktop/clipboard | Input | Foreground/pointer; [clipboard policy](../guides/clipboard-guard.md) if used | Pointer before focus; complete clipboard policy separately | Compare privately |

### Helper boundaries

Use the [shared resource plan](../guides/session-safety.md). Snapshots omit ACLs/caches.
Guarded `Restore-PtFileSnapshot -ExpectedState` handles existing regular files, not
absence. Never bypass system-root guards.

Keep single-host collections as arrays. Attribute normalization; use collision-checked owned
`.invalid`/`.test` names and loopback/documentation addresses. Never alter real mappings
or substitute a canned hosts file.
Notepad's fixture receipt cannot own an arbitrary document.

### Restoration order

1. Stop input and cancel owned drafts. Restore Settings values, path and policy.
2. Normally close owned writers/documents; register siblings, never borrow process ownership.
3. Guardedly restore files/metadata; remove only owned backups and fixtures.
4. Restore navigation/placement, pointer and foreground; verify after the last writer/startup.

### Restoration verification

Compare files/metadata, backups, cache, UI and desktop separately. Retain private originals
until all obligations are verified; never erase historical unresolved ownership.

### Execution notes

- **Backups:** select an owned folder through Settings before startup pruning. Compare
  first content with pre-edit bytes and second-edit file sets within one PID; backup-off
  needs a fresh editor. Isolate retention by creation times and a non-backup sentinel,
  including protected-expired/recent-beyond-count conditions. Never seed the original folder.
- **Settings cache:** picker casing can change. After guarded bytes, allow the repository
  watcher and actual General-to-Hosts navigation. Verify live path/preferences and a
  reversible warning-toggle writeback; restore navigation. Never re-navigate before
  judging synchronization.
- **CmdPal:** pins/generic Recent removal do not prove fallback-history undo. Without
  same-kind live undo, obtain specific normal shutdown/reopen approval. Quiesce writers;
  remove only the unchanged attributed record from current state, preserving newer activity.
  No clearing history, force-killing or old whole-state replay. Close saves
  `LastWindowPosition`; account for it before cold reopening. Verify cache/files, UI/providers
  and any later writeback. This is not a generic recycling policy.
- **Theme:** capture same-PID caption legibility; preserve both Windows modes, back stack,
  expansion/scroll and minimized frame. Use the shared WinUI float-readback rule.
- **Conditional:** external auto-refresh remains unverified; it needs an isolated real editor and normal close.
  Notepad opening, disk reads/manual reload are not substitutes. Consent, full-Runner/
  borrowed-state lifecycle, CmdPal routes/pins, locale, clean install, faults and
  diagnostics retain their prerequisites/preservation gaps.

## References

[Checklist](../release-checklist/hosts-file-editor.md) |
[Recorder](../guides/recording-workflow.md) |
[UI observations](../guides/ui-observations.md) |
[Owned fixtures](../guides/owned-fixtures.md) |
[File boundaries](../guides/directory-snapshots.md).
