# Registry Preview - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage with the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated session.
- `[ID: ...]` - stable case identifier.

## Fixtures & conventions

- Use collision-checked, disposable `.reg` files containing one owned HKCU key, one
  string value and one binary value. HKLM is an additional authorized environment,
  not a reason to import into an unrelated existing key. Never import user files.
- Preserve module enablement, default-app registration, affected Settings UI,
  placement, editor/cache state and every owned file/window. Preserve original
  registry value kinds and absence; restore the baseline, not presumed defaults.
- Record the actual default `.reg` handler before changing its setting. Do not
  edit Windows UserChoice or accept an import prompt merely to test association.
- Retain editor text, tree and value-grid observations separately. Saved bytes,
  a window title or a parser tree alone do not establish visible editor content.
- Use the shared [session](../guides/session-safety.md), [owned fixtures](../guides/owned-fixtures.md),
  [Explorer flow](../guides/explorer-context-menu-flow.md) and
  [directory preservation](../guides/directory-snapshots.md) contracts. Registry Preview
  uses the classic `Preview` verb; a modern packaged-menu recipe is not equivalent.
- Locale, clean-install, fault-injection and diagnostic-data conditions need their
  stated environment. Missing conditions remain required, independently reported
  coverage; do not change the shared desktop's language or diagnostic consent silently.

## Registry Preview (13 items)

### Registry fixtures and files

- [ ] **Create and export an owned key** [ID: RP-FIXTURE] [ADMIN: YES]
  In Registry Editor, create a unique disposable HKCU key with `SampleString`
  (`REG_SZ`, `sample-value`) and `SampleBinary` (`REG_BINARY`, bytes `01 02 03 04`).
  Export that selected key through its context menu. Independently check both
  registry values and that the exported file contains only the intended key/data.
  Registry Editor must run under the same user; any required UAC consent is conditional.
  - **RP-FIXTURE.key**: Create a collision-checked owned HKCU key through Registry Editor; independently observe SampleString as REG_SZ sample-value and SampleBinary as REG_BINARY bytes 01 02 03 04. Required same-user elevation/consent remains conditional.
  - **RP-FIXTURE.export**: Export that selected owned key through Registry Editor's context menu and verify the resulting .reg file contains only the intended key and both exact values.

- [ ] **Edit, save and save a copy** [ID: RP-EDIT] [ADMIN: NO]
  Open the owned file. Type a change to its leaf key and string value, and observe
  the visual tree update before saving. Press Save file and verify exact saved
  content. Press Edit file and verify the configured external editor (normally
  Notepad) displays that saved file/content. Use Save file as to a new owned path;
  verify its content and that Registry Preview switches to that destination.
  - **RP-EDIT.live-tree**: Typing a changed leaf key and string value in the visible Monaco editor repopulates the visual tree before Save.
  - **RP-EDIT.save**: Save file persists the edited document at the original owned path with exact intended content.
  - **RP-EDIT.external-editor**: Edit file opens the saved owned file in its configured external editor, normally Notepad, whose displayed content matches the saved document.
  - **RP-EDIT.save-as**: Save file as creates a distinct owned destination with the edited content and switches Registry Preview to that destination.

- [ ] **Reload external changes** [ID: RP-RELOAD] [ADMIN: NO]
  Edit and save the owned file externally, changing its leaf key and string data.
  Press Reload from file. Both the visible editor and visual tree must show the
  new content, not stale data. A programmatically prepared external file change
  may exercise reload mechanics but does not replace the external-editor action.
  - **RP-RELOAD.editor**: After editing and saving the owned file externally, Reload from file updates the visible editor to the changed leaf key and string data. File preparation alone does not replace the external-editor action.
  - **RP-RELOAD.tree**: The same external edit/save and Reload from file operation replaces the visual tree with the externally saved key/data rather than stale content.

- [ ] **Inspect string and binary values** [ID: RP-VALUES] [ADMIN: NO]
  Select the owned leaf key in the visual tree. In the bottom-right value grid,
  verify each value's name, type and data: `SampleString`, `REG_SZ`, `sample-value`;
  `SampleBinary`, `REG_BINARY`, `01 02 03 04`. Finding text only in Monaco is insufficient.
  - **RP-VALUES.string**: Selecting the owned leaf key shows SampleString, REG_SZ and sample-value in the bottom-right data grid, not merely in the editor.
  - **RP-VALUES.binary**: Selecting the owned leaf key shows SampleBinary, REG_BINARY and 01 02 03 04 in the bottom-right data grid.

- [ ] **Open another file** [ID: RP-OPEN] [ADMIN: NO]
  Press Open file and select a different owned `.reg` file with a distinct key
  and string value. Verify the active filename, visible editor and tree all
  switch to the selected file.
  - **RP-OPEN.content**: Open file selects a different owned .reg file; the active filename, visible editor and visual tree all change to its distinct key and string data.

- [ ] **Write the saved fixture to the registry** [ID: RP-WRITE] [ADMIN: YES]
  Manually delete the exported owned key in Registry Editor and independently
  establish its absence. With the reviewed saved fixture open, press Write to
  Registry and confirm only its specific import, when authorized. Verify the
  recreated string and binary values, including kinds and exact data. Delete
  only the test-created key afterward. An unsaved editor draft is not the import file.
  - **RP-WRITE.remove**: Delete the exported owned key manually in Registry Editor and independently verify absence before importing.
  - **RP-WRITE.string**: An authorized Write to Registry import of the reviewed saved fixture recreates SampleString with its exact REG_SZ data under only the owned same-user key.
  - **RP-WRITE.binary**: The same authorized import recreates SampleBinary with REG_BINARY kind and exact bytes 01 02 03 04; remove the test-created key afterward.

### Settings and Explorer entry points

- [ ] **Disable the module** [ID: RP-DISABLE] [ADMIN: NO]
  Disable Registry Preview in Settings. Open the real classic context menu on an
  owned `.reg` file and verify Preview is absent from a correctly populated file
  menu. Attempt launch from the module's Welcome/OOBE page while disabled and
  verify no Registry Preview editor starts.
  - **RP-DISABLE.menu**: After disabling Registry Preview through Settings, Preview is absent from the real correctly populated classic .reg file context menu.
  - **RP-DISABLE.welcome**: Attempting launch from the module Welcome/OOBE page while disabled does not start Registry Preview.

- [ ] **Enable and launch from Explorer** [ID: RP-ENABLE] [ADMIN: NO]
  Enable Registry Preview in Settings. On a fresh owned Explorer window, open the
  `.reg` file's classic menu, verify Preview is present and invoke it. Verify the
  resulting Registry Preview window displays that file's key/content.
  - **RP-ENABLE.menu**: After enabling Registry Preview through Settings, Preview is present in a fresh owned Explorer window's real classic .reg file context menu.
  - **RP-ENABLE.launch**: Invoking that Preview menu item opens Registry Preview with the selected owned file's key/content.

- [ ] **Launch from Settings and Welcome** [ID: RP-LAUNCH] [ADMIN: NO]
  With the module enabled, independently launch it from its Settings page and
  its Welcome/OOBE page. Each route must produce a usable Registry Preview
  editor. Close only editors owned by that launch between the two observations.
  - **RP-LAUNCH.settings**: The enabled module's Settings launch control starts a usable Registry Preview editor.
  - **RP-LAUNCH.welcome**: The enabled module's Welcome/OOBE launch control independently starts a usable Registry Preview editor.

- [ ] **Default .reg application** [ID: RP-DEFAULT] [ADMIN: NO]
  Enable the Default app setting and verify that opening an owned `.reg` file
  by its default action opens Registry Preview. Disable the setting and verify
  Registry Editor becomes the default handler. Preserve the original association
  and distinguish OpenWith registration from the effective Windows default.
  If Windows UserChoice conflicts with this expectation, retain the discrepancy
  for specification review rather than counting registration alone as success.
  - **RP-DEFAULT.enabled**: Enabling Default app makes the owned .reg file's effective default open action launch Registry Preview. OpenWith registration alone is insufficient; retain any Windows UserChoice/specification conflict.
  - **RP-DEFAULT.disabled**: Disabling Default app restores Registry Editor as the effective .reg default. Preserve the original association; do not accept an import prompt or edit UserChoice to force the result.

### Window lifecycle and appearance

- [ ] **Start with a usable title** [ID: RP-STARTUP] [ADMIN: NO]
  On builds containing the nonempty-title fixes, open a blank editor and an owned
  file separately. Verify each remains usable, has a nonempty native title and
  the module icon, and shows the filename when applicable.
  - **RP-STARTUP.blank**: On a build containing the title fixes, blank-editor startup remains usable with a nonempty native title and visible module icon.
  - **RP-STARTUP.file**: Owned-file startup remains usable with a nonempty native title containing the filename and a visible module icon.

- [ ] **Close without a teardown failure** [ID: RP-CLOSE] [ADMIN: NO]
  Close a clean owned editor normally and verify its window/process exit without
  a crash. On an authorized fault-injection build containing the closing-handler
  guard, also exercise missing placement state or a teardown exception and verify
  no WinRT fail-fast escapes. Do not corrupt installed state to manufacture that condition.
  - **RP-CLOSE.normal**: Normal closure of a clean owned editor exits its window/process without a crash.
  - **RP-CLOSE.fault**: On an authorized fault-injection build, missing placement state or a teardown exception does not escape the guarded closing handler as a WinRT fail-fast. Do not modify installed bits/state to induce it.

- [ ] **Caption buttons follow the theme** [ID: RP-THEME] [ADMIN: NO]
  On a supported Windows version and build containing the preferred-title-bar-theme
  change, change Windows default app mode to Light and then Dark while an owned Registry
  Preview window is live. Observe visible, legible caption-button glyphs in each
  resulting theme; a reopened window alone does not prove the live change. Restore
  the original Windows app mode and verify the borrowed Windows Settings state.
  PowerToys Settings' own theme is not a substitute.
  - **RP-THEME.light**: On supported Windows with the preferred-theme change, switching to Light while Registry Preview is live leaves its caption-button glyphs visible and legible in the light theme.
  - **RP-THEME.dark**: Switching to Dark while that Registry Preview window is live leaves caption-button glyphs visible and legible in the dark theme; restore the original theme.
