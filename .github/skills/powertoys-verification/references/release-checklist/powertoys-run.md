# PowerToys Run - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage, subject to the stated fixtures.
- `[ADMIN: YES]` - requires authorized elevation; record as `SKIPPED` (`SKIP-ADMIN`) in a non-elevated session.
- `[ID: ...]` - stable case identifier used by the report.

## Fixtures & conventions

- Use disposable, collision-checked files, folders, windows, and plugin keywords; never delete or close pre-existing user windows or data.
- Verify each target plugin's live enablement and `Direct activation command` from `PowerToys Run\settings.json` before running plugin cases (using the configured keyword where the assertion permits, or temporarily enabling/setting through Settings UI and restoring originals).
- Preserve and verify restoration of PowerToys `settings.json` (module enabled state), `PowerToys Run\settings.json`, the full `<RuntimeDataDir>\Settings\` store tree (all launcher/plugin JSON stores and `*_version.txt` companions), `HKCU\Software\Microsoft\Windows\CurrentVersion\Applets\Regedit\LastKey` (when touched), `%LOCALAPPDATA%\Microsoft\PowerToys\language.json` (when changed), and the user clipboard via the shared `Preserve` clipboard guard (`scripts/pt-clipboard.ps1`).
- Track every launched application, browser tab/window, or Explorer window by owned identity and close only owned test targets.
- Follow the module profile (`../modules/powertoys-run.md`) and shared guides (`../guides/pre-flight.md`, `../guides/session-safety.md`) for control locators, interaction patterns, and cleanup ordering.

## PowerToys Run (27 items)

### Activation and module lifecycle

- [ ] **Enable PowerToys Run and invoke via hotkey (unelevated)** [ID: PTR-LAUNCH-UNELEVATED] [ADMIN: NO]
  With PowerToys running unelevated and PowerToys Run enabled in Settings, press the configured activation hotkey (default `Alt+Space`) from a non-elevated owned foreground window and verify the PowerToys Run search window opens and receives keyboard focus, then dismiss it with `Escape`.

- [ ] **Invoke PowerToys Run via hotkey when PowerToys starts as admin** [ID: PTR-LAUNCH-ADMIN-STARTUP] [ADMIN: YES]
  With PowerToys launched elevated on start-up and PowerToys Run enabled in Settings, press the configured activation hotkey and verify PowerToys Run opens and accepts input, then dismiss it with `Escape`.

- [ ] **Invoke PowerToys Run after restarting PowerToys as admin from Settings** [ID: PTR-LAUNCH-RESTART-ADMIN] [ADMIN: YES]
  Click the "Restart PowerToys as administrator" button in General Settings, wait for the elevated PowerToys Runner to initialize, press the configured activation hotkey, and verify PowerToys Run opens and accepts input.

- [ ] **Disable PowerToys Run and verify hotkey stops activating** [ID: PTR-DISABLE] [ADMIN: NO]
  Disable PowerToys Run in Settings, verify `PowerToys.PowerLauncher.exe` exits and pressing the configured activation hotkey does not open PowerToys Run, then re-enable PowerToys Run and confirm `PowerToys.PowerLauncher.exe` relaunches and responds to the hotkey again.

### Navigation and query interaction

- [ ] **Tab navigation across results and context buttons** [ID: PTR-TAB-NAV] [ADMIN: NO]
  Open PowerToys Run and enter a multi-result query whose results carry context-action buttons without rewriting the query text (such as `. cmd` on the Program plugin).
  - **PTR-TAB-NAV.context-buttons**: With `TabSelectsContextButtons` enabled, pressing `Tab` steps through the selected result's context-action buttons before advancing to the next result row, and `Shift+Tab` reverses back through them.
  - **PTR-TAB-NAV.results-only**: With `TabSelectsContextButtons` disabled, pressing `Tab` and `Shift+Tab` moves selection directly between result rows without selecting context-action buttons.

### Built-in plugins

- [ ] **Program plugin launches a Win32 application** [ID: PTR-PLUGIN-PROGRAM-WIN32] [ADMIN: NO]
  Open PowerToys Run, query a disposable Win32 application (such as `charmap` / Character Map) via the Program plugin, press Enter, verify a new instance of that Win32 process launches, and close only the newly launched process.

- [ ] **Program plugin launches a Win32 application as admin** [ID: PTR-PLUGIN-PROGRAM-ADMIN] [ADMIN: YES]
  Open PowerToys Run, query a disposable Win32 application via the Program plugin, invoke its "Run as administrator" context action, verify the launched process runs elevated, and close only the newly launched process.

- [ ] **Program plugin launches a packaged application** [ID: PTR-PLUGIN-PROGRAM-PACKAGED] [ADMIN: NO]
  Open PowerToys Run, query a disposable packaged application (such as Windows Calculator) via the Program plugin, press Enter, verify a new instance launches, and close only the newly launched instance.

- [ ] **Calculator plugin evaluation, clipboard copy, and edge cases** [ID: PTR-PLUGIN-CALC] [ADMIN: NO]
  Use the Calculator plugin (`=`) with clipboard preservation active.
  - **PTR-PLUGIN-CALC.evaluate-copy**: Querying `= 2+3*4` displays `14`; pressing Enter copies `14` to the clipboard without an OLE clipboard error dialog and hides PowerToys Run.
  - **PTR-PLUGIN-CALC.spaced-log**: Querying `= log (100)` (with a space between `log` and `(`) evaluates and displays `2`.
  - **PTR-PLUGIN-CALC.complex-error**: Querying `= sqrt(-1)` displays a friendly localized error result without crashing or hanging PowerToys Run.

- [ ] **Windows Search plugin file actions** [ID: PTR-PLUGIN-SEARCH] [ADMIN: NO]
  With an owned disposable file in a Windows Search indexed location (requiring an active Windows Search index), query it using the Windows Search action keyword `?` and verify each action.
  - **PTR-PLUGIN-SEARCH.copy-path**: Invoking the "Copy path" context action places the exact owned file path on the clipboard.
  - **PTR-PLUGIN-SEARCH.open-folder**: Invoking the "Open containing folder" context action opens File Explorer to the owned file's directory (close only the newly opened Explorer window).
  - **PTR-PLUGIN-SEARCH.open-file**: Executing the file result opens the owned disposable file in its default viewer (close only the newly opened viewer instance).

- [ ] **Shell plugin command execution and quote escaping** [ID: PTR-PLUGIN-SHELL] [ADMIN: NO]
  Use the Shell plugin (`>`) with disposable non-destructive commands that write owned marker files under `%TEMP%`.
  - **PTR-PLUGIN-SHELL.with-space**: Entering `> <command>` (with a space after `>`) surfaces the Shell result and executes the command, producing the owned marker output.
  - **PTR-PLUGIN-SHELL.without-space**: Entering `><command>` (without a space after `>`) surfaces the Shell result and executes the command, producing the owned marker output.
  - **PTR-PLUGIN-SHELL.quote-escape**: With a quoting-sensitive Shell execution mode that invokes the quote-escaping helpers (such as `Run command in PowerShell` or `Run command in PowerShell 7`), entering a command containing embedded double quotes and a shell separator inside a quoted argument writes the expected quoted text to the owned marker file without executing an unquoted breakout command or creating a secondary breakout marker.

- [ ] **Folder plugin navigates and opens a sub-folder** [ID: PTR-PLUGIN-FOLDER] [ADMIN: NO]
  Create a disposable owned directory containing a uniquely named child sub-folder under `%TEMP%`, enter the parent path in PowerToys Run, select the matching child sub-folder result, press Enter, verify File Explorer opens to that exact sub-folder, and close only the newly opened Explorer window.

- [ ] **URI Handler plugin launches a web page** [ID: PTR-PLUGIN-URI] [ADMIN: NO]
  Open PowerToys Run, enter a safe URI (such as `//https://example.com` or an owned local `http://127.0.0.1` URL), confirm the URI Handler result appears, execute it, verify the default browser navigates to that URL, and close only the newly opened browser tab or window.

- [ ] **Window Walker plugin switches focus to a running window** [ID: PTR-PLUGIN-WINDOWWALKER] [ADMIN: NO]
  Launch an owned background fixture window with a unique title, move foreground focus elsewhere, open PowerToys Run, query `< <unique-title>`, press Enter on the matching Window Walker result, and verify foreground focus switches to that exact owned HWND.

- [ ] **Service plugin lists Windows services** [ID: PTR-PLUGIN-SERVICE-LIST] [ADMIN: NO]
  Open PowerToys Run, enter the Service plugin action keyword `!` (and filter by a known service name), and verify Windows services are listed with their running/stopped status.

- [ ] **Service plugin starts, stops, and restarts a Windows service** [ID: PTR-PLUGIN-SERVICE-CONTROL] [ADMIN: YES]
  With elevated privileges, enter `!` followed by a safe reversible Windows service name, exercise stop, start, and restart actions from PowerToys Run, verify each transition via service status readback, and restore the service's original state.

- [ ] **Registry plugin tree navigation and copy key path** [ID: PTR-PLUGIN-REGISTRY] [ADMIN: NO]
  Use the Registry plugin (`:`) with clipboard preservation active.
  - **PTR-PLUGIN-REGISTRY.navigate**: Entering `:` lists the root registry hives (`HKEY_CURRENT_USER`, `HKEY_LOCAL_MACHINE`, etc.), and extending the query to `:HKCU\Software\Microsoft\` (with trailing backslash) lists its child subkeys.
  - **PTR-PLUGIN-REGISTRY.copy-path**: Invoking the "Copy key name" context action on a navigated registry key places the exact full key path on the clipboard.

- [ ] **Registry plugin opens Registry Editor at selected key** [ID: PTR-PLUGIN-REGISTRY-OPEN] [ADMIN: YES]
  With elevated privileges, navigate to a registry key via `:` in PowerToys Run, execute the result to launch `regedit.exe`, verify Registry Editor opens and `HKCU\Software\Microsoft\Windows\CurrentVersion\Applets\Regedit\LastKey` reflects the selected key, then close the launched `regedit.exe` instance and restore `LastKey`.

- [ ] **System Commands plugin (lock, empty recycle bin, shutdown)** [ID: PTR-PLUGIN-SYSTEM] [ADMIN: NO]
  Query each System Commands action in PowerToys Run; live execution of session- or machine-terminating commands requires explicit isolation (`lock` requires an isolated throwaway session; `shutdown` runs `shutdown /s /hybrid /t 0` and requires an explicitly authorized disposable VM or dedicated test machine).
  - **PTR-PLUGIN-SYSTEM.lock**: Querying `lock` surfaces the Lock command and executing it locks the workstation (requires an isolated throwaway session).
  - **PTR-PLUGIN-SYSTEM.empty-recycle-bin**: Querying `recycle bin` (or `empty recycle bin` when the System plugin's `SeparateResultEmptyRB` option is enabled) surfaces the Empty Recycle Bin action (as a context action on the `Recycle Bin` result by default, or as a standalone result when separated); executing it empties a confirmed-disposable Recycle Bin without deleting unowned user items.
  - **PTR-PLUGIN-SYSTEM.shutdown**: Querying `shutdown` surfaces the Shutdown command and executing it shuts down the machine (requires an explicitly authorized disposable VM or dedicated test machine).

- [ ] **Unit Converter plugin shorthand square miles and uppercase temperature tokens** [ID: PTR-PLUGIN-UNITCONVERTER] [ADMIN: NO]
  Use the Unit Converter plugin (`%%`) in PowerToys Run.
  - **PTR-PLUGIN-UNITCONVERTER.sqmi**: Querying `%% 1 sqmi to sqkm` resolves `sqmi` and returns the converted value (`~2.59 km²`).
  - **PTR-PLUGIN-UNITCONVERTER.temp-case**: Querying `%% 100 CELSIUS to FAHRENHEIT` resolves uppercase temperature tokens and returns `212 °F`.

### Plugin Manager

- [ ] **Plugin Manager enables and disables a plugin live** [ID: PTR-PM-TOGGLE] [ADMIN: NO]
  In Settings > PowerToys Run > Plugins, toggle an enabled plugin (such as Calculator) off and back on while PowerToys Run remains running.
  - **PTR-PM-TOGGLE.disable**: Toggling the plugin off persists `Disabled: true` in `PowerToys Run\settings.json` and suppresses its results in PowerToys Run (`= 2+2` no longer returns Calculator output).
  - **PTR-PM-TOGGLE.enable**: Toggling the plugin back on persists `Disabled: false` and immediately restores Calculator results in PowerToys Run.

- [ ] **Plugin Manager changes Direct activation command live** [ID: PTR-PM-KEYWORD] [ADMIN: NO]
  In Settings > PowerToys Run > Plugins, expand a plugin (such as Calculator), change its `Direct activation command` from `=` to a disposable non-conflicting keyword (such as `==`), verify PowerToys Run accepts the new keyword (`== 2+3` returns `5`) and ignores the old one when not global, then restore `=`.

- [ ] **Plugin Manager changes Include in global result live** [ID: PTR-PM-GLOBAL] [ADMIN: NO]
  In Settings > PowerToys Run > Plugins, expand a global plugin (such as Calculator), uncheck `Include in global result`, verify unprefixed queries (`2+3`) no longer return Calculator results while prefixed queries (`= 2+3`) still work, then re-check `Include in global result` and verify unprefixed queries return results again.

- [ ] **Plugin Manager warns when a plugin is not accessible** [ID: PTR-PM-NOT-ACCESSIBLE-WARN] [ADMIN: NO]
  In Settings > PowerToys Run > Plugins, expand an enabled plugin, clear its `Direct activation command` and uncheck `Include in global result`, verify the plugin's "not accessible" error InfoBar warning appears in Settings, then restore the original keyword and global setting.

- [ ] **Plugin Manager warns when all plugins are disabled** [ID: PTR-PM-ALL-DISABLED-WARN] [ADMIN: NO]
  In Settings > PowerToys Run > Plugins, disable all currently enabled plugins, verify the page-level `"PowerToys Run can't provide any results without plugins"` error InfoBar appears, then re-enable the exact set of originally enabled plugins and verify the warning disappears.

- [ ] **Plugin Manager global score modifier accepts expanded range** [ID: PTR-PM-WEIGHT-BOOST] [ADMIN: NO]
  In Settings > PowerToys Run > Plugins, expand an enabled global plugin and set its `Global sort order score modifier` (`WeightBoost`) NumberBox to a value outside the legacy `[-1000, 1000]` range (such as `15000`), verify Settings accepts it and persists `WeightBoost: 15000` in `PowerToys Run\settings.json`, then restore the original value.

### Localization

- [ ] **PowerToys Run localizes UI strings under a non-English display language** [ID: PTR-LOCALIZATION] [ADMIN: NO]
  Requires a non-English Windows display language with PowerToys' application language (`language.json` in General Settings) set to system default (or set directly to a non-English language), followed by restarting PowerToys Run. Open PowerToys Run and verify user-facing strings (such as the `"Start typing..."` search placeholder) are localized; if `language.json` was changed during the test, restore its original bytes/absence and restart PowerToys Run afterward.
