# Hosts File Editor - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage with the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated writer or elevated session.
- `[ID: ...]` - stable case identifier.

## Fixtures & conventions

- Resolve the system hosts path and the product's actual target. Privately preserve
  original bytes, encoding/newlines, existence, attributes, permissions, module
  preferences and affected backups before launching a writer. Elevated startup
  can prune backups before any entry is edited.
- Use collision-checked, uniquely tagged names below `.invalid` or `.test`, with
  loopback or documentation addresses. Never replace the hosts file with a canned
  fixture, remove unrelated entries, weaken permissions or take ownership.
- Establish attributed post-states and conflict-aware restoration before mutation.
  Preserve borrowed windows/drafts, Settings navigation and desktop state. Follow the
  [clipboard policy](../guides/clipboard-guard.md) if used. Verify disk and live UI/cache restoration separately.
- Observe only synthetic content; keep original hosts contents and clipboard
  payloads private. An external editor must be a real, safely owned text editor.
- Use the shared [session](../guides/session-safety.md), [recording](../guides/recording-workflow.md),
  [paired-state](../guides/helper-workflow.md#pair-snapshots-with-restoration-before-changing-state)
  and [selected-file](../guides/directory-snapshots.md#selected-file-preservation) contracts.
  The run inputs supply the concrete preservation plan for profile-absent discovery.
- Missing elevation/consent blocks only dependent conditions. Locale, clean-install,
  failure-injection, full-Runner-restart and diagnostic-consent fixtures are
  conditional; do not manufacture them by damaging this shared installation.

## Hosts File Editor (18 items)

### Settings and entry points

- [ ] **Standard-user Settings launch** [ID: HFE-LAUNCH] [ADMIN: NO]
  With the module enabled and no borrowed editor to replace, turn Open as
  administrator off in Settings and use Open Hosts File Editor. Verify a usable
  standard-user editor; an attempted synthetic save reports the non-admin error
  and leaves the hosts file unchanged. Direct launch or a named event does not
  establish the Settings entry behavior.
  - **HFE-LAUNCH.standard**: With Open as administrator off and a medium-integrity Runner, the actual Settings launch opens a usable non-elevated editor; an owned synthetic save shows the non-admin error and leaves hosts bytes unchanged.

- [ ] **Elevated Settings launch** [ID: HFE-LAUNCH-ADMIN] [ADMIN: YES]
  With the module enabled, no borrowed editor to replace and authorized consent,
  turn Open as administrator on in Settings and use Open Hosts File Editor.
  Verify the new editor's elevated token and ability to save a synthetic entry.
  Direct elevated launch or a named event does not establish the Settings entry
  or consent behavior.
  - **HFE-LAUNCH.elevated**: With Open as administrator on, no borrowed editor and authorized secure-desktop consent where required, actual Settings launch creates an elevated editor that can save the synthetic entry. Event delivery or direct elevated launch is not this observation.

- [ ] **Startup warning and dismissal** [ID: HFE-WARNING] [ADMIN: NO]
  Enable Show a warning at startup through Settings. Launch and choose Quit;
  verify the owned editor exits. Relaunch and choose Accept; verify the warning
  closes but the editor stays usable. Turn the setting off, relaunch and verify
  the warning is absent. Restore the original preference.
  - **HFE-WARNING.quit**: After enabling the startup warning through Settings, the warning appears and Quit closes the owned editor/process.
  - **HFE-WARNING.accept**: On a fresh launch with the warning enabled, Accept dismisses the warning while leaving a usable editor open.
  - **HFE-WARNING.off**: After turning the warning off through Settings, a fresh launch is usable without that warning; the original preference is restored.

- [ ] **Enablement and restart persistence** [ID: HFE-ENABLE] [ADMIN: NO]
  Disable Hosts in Settings and verify its launch action is unavailable and no
  editor is activated. Enable it and verify launch works again. When a full
  PowerToys restart can preserve all affected borrowed state, independently
  verify disabled and enabled states survive restart and retain their behavior.
  Do not disable other modules or restart borrowed applications to simplify setup.
  - **HFE-ENABLE.off**: Disabling only Hosts through Settings persists the disabled state, disables its launch action and does not activate an editor.
  - **HFE-ENABLE.on**: Re-enabling Hosts through Settings persists the enabled state and its real launch action opens a usable editor.
  - **HFE-ENABLE.off-restart**: When all affected borrowed state can be preserved across an authorized full PowerToys restart, the disabled Hosts setting and inactive behavior survive that restart.
  - **HFE-ENABLE.on-restart**: When all affected borrowed state can be preserved across an authorized full PowerToys restart, the enabled Hosts setting and usable launch survive that restart.

- [ ] **Quick Access and Settings stay synchronized** [ID: HFE-QUICKACCESS] [ADMIN: NO]
  Open the real tray Quick Access surface and launch enabled Hosts from its
  launcher. Disable Hosts in its apps list; verify it disappears from the
  launcher and the open Hosts Settings page becomes disabled. Re-enable there;
  verify the launcher entry and Settings state both return. Preserve the
  flyout's original visibility/navigation and do not substitute a shared event.
  - **HFE-QUICKACCESS.launch**: Opening the real tray Quick Access surface and invoking its enabled Hosts launcher entry opens the intended editor.
  - **HFE-QUICKACCESS.off**: Disabling Hosts through Quick Access removes its launcher entry and updates the already-open Hosts Settings page to disabled.
  - **HFE-QUICKACCESS.on**: Re-enabling Hosts through Quick Access restores its launcher entry and updates the already-open Hosts Settings page to enabled; original flyout state is preserved.

### Entries, validation and file observation

- [ ] **Add an entry and observe the write** [ID: HFE-ADD] [ADMIN: YES]
  Open a safely owned auto-refreshing text editor on the actual hosts file.
  In Hosts File Editor, create one tagged entry with address, hosts and comment.
  Verify the new row, the independently read file and the external editor all
  show the same committed synthetic mapping without a manual reload. Retain
  each observation separately; a file read alone cannot prove editor refresh.
  - **HFE-ADD.row**: Creating a collision-checked tagged entry through the product dialog produces the correct address, hosts, comment and active state in its row without removing unrelated entries.
  - **HFE-ADD.file**: With an authorized elevated writer, the committed synthetic entry is independently observed in the actual hosts file with the requested mapping; unrelated mappings remain intact.
  - **HFE-ADD.external**: A safely owned real auto-refreshing text editor already open on the actual hosts file displays that synthetic committed mapping without manual reload. A private file read is insufficient.

- [ ] **Validate the host-count boundary** [ID: HFE-LIMIT] [ADMIN: NO]
  Open a new-entry draft with a valid loopback address. Nine unique synthetic
  hostnames must permit Add; ten must disable Add. Cancel the draft and verify
  it did not write the file. Do not copy the disposable UI suite's delete-all setup.
  - **HFE-LIMIT.nine**: A new-entry draft with a valid loopback address and exactly nine unique reserved-domain hostnames enables Add.
  - **HFE-LIMIT.ten**: Changing that draft to ten hostnames disables Add; Cancel leaves the hosts file unchanged.

- [ ] **Disable and re-enable an owned line** [ID: HFE-ACTIVE] [ADMIN: YES]
  Toggle only the synthetic row's Active control off and on. Independently
  verify the row state and the file's commented/uncommented mapping after each
  transition. Keep other entries and comments intact.
  - **HFE-ACTIVE.off**: With an elevated writer, toggling the owned row off shows it inactive and comments its mapping in the file without changing unrelated mappings.
  - **HFE-ACTIVE.on**: Toggling the owned row on shows it active and uncomments its mapping in the file without changing unrelated mappings.

- [ ] **Load an overlong externally authored line** [ID: HFE-SPLIT] [ADMIN: YES]
  Append one tagged line containing ten unique hosts to the preserved file,
  retaining all original bytes before that append. Use the product's Reload
  action after its external-change notification. Verify the line becomes a
  nine-host row plus a one-host row without loss, and the too-many-hosts
  teaching tip/info message is shown. Restore the append and refresh live state.
  - **HFE-SPLIT.rows**: After a guarded append of one tagged ten-host line and the product's external-change Reload, the UI contains exactly the nine-host and one-host split rows with every synthetic hostname retained.
  - **HFE-SPLIT.notice**: Loading that overlong line shows the too-many-hosts teaching tip/info message. Restoring the file is followed by separate live-cache reload verification.

- [ ] **Find and clear filtered entries** [ID: HFE-FILTER] [ADMIN: YES]
  With owned distinguishable entries present, open Filters and independently
  find the intended rows by address, hostname and comment. A collision-checked
  nonmatching query must show no matching entries. Clear filters and verify
  the original visible entry set returns. Preparing committed rows requires
  elevation; filtering itself does not. Do not expose unrelated row content.
  - **HFE-FILTER.address**: The address filter finds the intended owned row among distinguishable prepared entries, without claiming preparation as product filtering.
  - **HFE-FILTER.hosts**: The hostname filter finds the intended owned row among distinguishable prepared entries.
  - **HFE-FILTER.comment**: The comment filter finds the intended owned row among distinguishable prepared entries.
  - **HFE-FILTER.none**: A collision-checked nonmatching filter query yields the product's no-matching-entries state.
  - **HFE-FILTER.clear**: Clear filters returns the original visible entry set, retaining all unrelated entries.

- [ ] **Open the hosts document externally** [ID: HFE-OPEN] [ADMIN: NO]
  Click Open hosts file and verify the actual document opens in Windows Notepad
  on builds containing the fixed-Notepad change. For older builds, verify the
  configured default editor instead. Establish ownership of the new document
  or tab before closing it; do not kill or overwrite existing editor sessions.
  - **HFE-OPEN.document**: The actual Open hosts file control opens the actual hosts document in Windows Notepad on builds containing #46194; older builds use the configured default editor. The resulting document/tab and pre-existing editor sessions are preserved.

### Additional content and backups

- [ ] **Place additional content above and below entries** [ID: HFE-ADDITIONAL] [ADMIN: YES]
  Preserve all existing additional content and append one tagged comment in
  the product dialog. Select Top in Settings, commit through the editor, and
  verify the comment precedes the synthetic entry in the file. Repeat with
  Bottom and verify it follows the entry. Observe both persisted setting and
  resulting file order, then restore original content and preference.
  - **HFE-ADDITIONAL.top**: Selecting Top through Settings persists the choice, and committing preserved original additional content plus a tagged comment through the editor places that comment before the synthetic mapping in the file.
  - **HFE-ADDITIONAL.bottom**: Selecting Bottom through Settings persists the choice, and an actual editor commit places the tagged comment after the synthetic mapping; original content and preference are restored.

- [ ] **Create or suppress backups** [ID: HFE-BACKUP] [ADMIN: YES]
  Select a new owned backup folder through Settings. With backup enabled, make
  the first synthetic edit in a fresh owned editor and verify the backup has
  the pre-edit bytes. A second edit in that editor must not create another
  backup. With backup disabled, a fresh editor's edit must create none.
  Preserve the original backup location, enablement and existing files.
  - **HFE-BACKUP.first**: After selecting a fresh owned backup folder through Settings and enabling backup, the first edit in a fresh elevated editor creates a backup there containing the exact pre-edit hosts bytes.
  - **HFE-BACKUP.once**: A second edit in the same editor process creates no second backup.
  - **HFE-BACKUP.off**: With backup disabled through Settings, the first edit in a fresh elevated editor creates no backup; original backup preferences and files are preserved.

- [ ] **Apply backup retention settings** [ID: HFE-RETENTION] [ADMIN: YES]
  In the isolated selected backup folder, prepare harmless tagged backup files
  with distinct creation times plus a non-backup sentinel. Configure each
  policy through Settings and launch a fresh elevated editor to apply it:
  Never retains all; count-based retains the newest configured count;
  age-and-count removes only expired files beyond the protected newest count.
  Verify exact surviving names and unchanged sentinel. Do not age, delete or
  relocate unrelated backups to create this fixture.
  - **HFE-RETENTION.never**: With an isolated selected folder containing only owned synthetic backup fixtures and a sentinel, Never selected through Settings retains every fixture after elevated editor startup.
  - **HFE-RETENTION.count**: Count-based retention selected through Settings retains exactly the configured newest count of owned backups and leaves the non-backup sentinel unchanged after elevated startup.
  - **HFE-RETENTION.age**: Age-and-count retention selected through Settings removes only expired owned backups beyond the protected newest count; recent backups, protected newest backups and the non-backup sentinel survive elevated startup.

### Appearance

- [ ] **Start with a usable title (standard user)** [ID: HFE-TITLE] [ADMIN: NO]
  Verify an ordinary editor starts with a nonempty appropriate title and remains
  usable.
  - **HFE-TITLE.standard**: An ordinary editor starts with a nonempty appropriate title and remains usable without a title-bar startup crash.

- [ ] **Start with a usable title (elevated)** [ID: HFE-TITLE-ADMIN] [ADMIN: YES]
  Verify an elevated editor starts with the appropriate nonempty administrator
  title and remains usable.
  - **HFE-TITLE.elevated**: An elevated editor starts with the appropriate nonempty administrator title and remains usable without a title-bar startup crash.

- [ ] **Caption buttons follow live Windows app mode** [ID: HFE-THEME] [ADMIN: NO]
  On supported Windows and builds containing the preferred-title-bar-theme
  change, use Windows Settings to select Light and Dark default app mode while
  an owned Hosts editor remains open. Verify caption-button glyphs are visible
  and legible after each live transition. Restore Windows app mode and its
  Settings window state. PowerToys' own theme or reopening alone is not equivalent.
  - **HFE-THEME.light**: On supported Windows, selecting Light default app mode through Windows Settings while the editor is live produces visible, legible caption-button glyphs; a reopen or PowerToys-only theme change is not equivalent.
  - **HFE-THEME.dark**: Selecting Dark Windows default app mode while the same editor is live produces visible, legible caption-button glyphs, followed by verified original app-mode and Windows Settings restoration.

### Conditional release integration

- [ ] **Preserve Hosts settings through shared lifecycle actions** [ID: HFE-SETTINGS-SAFETY] [ADMIN: NO]
  On builds containing the relevant shared fixes, check for updates without
  installing and verify Hosts enablement is unchanged. With authorized diagnostic
  and backup-status fixtures, verify read-only status refreshes do not overwrite
  it. In a safely isolated lifecycle fixture, verify early Settings startup sees
  the fully initialized Hosts state; a temporary module-load failure preserves
  its explicit setting; changing an originally missing enabled key persists
  the requested state; and Windows shutdown/restart does not erase the settings.
  Keep these conditions independent. Do not rename installed binaries, corrupt
  settings, change ACLs or reboot this shared desktop to manufacture failures.
  - **HFE-SETTINGS-SAFETY.update**: Actual Check for updates, without installing, leaves the explicit Hosts enabled preference unchanged before cleanup.
  - **HFE-SETTINGS-SAFETY.status**: With authorized diagnostic/backup-status fixtures, read-only status refreshes leave Hosts enablement unchanged rather than submitting cached general settings.
  - **HFE-SETTINGS-SAFETY.startup**: In an isolated authorized lifecycle fixture, an early Settings request observes fully initialized Hosts enablement rather than persisting a partial startup state.
  - **HFE-SETTINGS-SAFETY.load-failure**: In an isolated authorized module-load-failure fixture, Hosts' explicit enabled setting survives the missing runtime module and is available when it loads again; installed binaries are not renamed in the shared run.
  - **HFE-SETTINGS-SAFETY.missing-key**: In an isolated authorized originally-missing-enabled-key fixture, changing Hosts enablement through real Settings persists the requested state; existing general settings are not damaged to manufacture absence.
  - **HFE-SETTINGS-SAFETY.shutdown**: In an authorized Windows shutdown/restart fixture, the Hosts preference and valid general settings survive without the exit-time wipe; do not reboot the shared desktop.
