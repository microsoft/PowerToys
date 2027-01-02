# WinUI UI-testing mechanics (winapp ui)

> **Provenance:** Adapted from the `winui-ui-testing` skill in [microsoft/win-dev-skills](https://github.com/microsoft/win-dev-skills) (MIT, © Microsoft Corporation and Contributors), with PowerToys-specific edits. This is a **reference doc** for the `powertoys-verification` skill — it is intentionally not a standalone skill (no frontmatter), so it is not separately discovered.

Automated UI testing for WinUI 3 apps — generate a batch test script, run all tests in one pass, read results. Covers element assertions, interactions, value checking (TextBox, ComboBox, ToggleSwitch), file pickers, flyouts, dialogs, persistence, and accessibility audits.

### Documentation freshness

Use [the toolchain policy](winapp-toolchain.md) before a new run: resolve the latest official
stable tool unless explicitly pinned, then read the matching release-tag UI documentation
and installed command help/schema. This local reference retains PT-specific safety and
integration guidance; it is not an automatically updated upstream manual. Do not assume
that examples from upstream `main` work with an older installed executable.

### Approach

The goal of this skill is to validate UI and app functionality automatically, without manual interaction, by exercising the app's UI elements, verifying their state, and asserting that the app behaves as expected under test conditions.

There are two main approaches:
1. Interactive exploration — manually run the app, use `winapp ui <command>` to explore the UI tree, find AutomationIds, verify element properties, and test functionality interactively. This is useful for discovery, but slow and expensive if repeated for every test iteration.
2. Scripted batch testing — generate a `ui-tests.ps1` script that exercises all UI elements and asserts expected behavior in one pass. This allows you to run the tests automatically, capture results, and iterate quickly without manually interacting with the app each time.

Unless the user asked for interactive exploration, or you are unfamiliar with the code/app or need to explore the UI tree to discover AutomationIds for hidden or dynamically generated elements (flyouts, dialogs, lazy-loaded content), **prefer scripted batch testing** — it is faster, repeatable, and produces a record of pass/fail results that can be reviewed and acted on.

### `winapp ui` Verbs

`status`, `inspect`, `search`, `get-property`, `get-value`, `screenshot`, `invoke`, `click`, `set-value`, `focus`, `scroll`, `scroll-into-view`, `wait-for`, `list-windows`, `get-focused`. Run `winapp ui --cli-schema` for the complete command structure as JSON, or `winapp ui <verb> --help` for any single verb.

### Scoped and typed queries

Official [v0.7.1 query documentation](https://github.com/microsoft/winappCli/blob/v0.7.1/docs/ui-automation.md#scoped-and-typed-queries)
introduces `--root`, `--type` and `--class-name` for `search`, `get-property`, `get-value`
and `wait-for`. Treat this as the example's capability floor, not a hardcoded latest version;
check the selected executable's help and matching docs.

Keep module-specific query text, parent scope, type and class in the profile's interaction
table. The generic response handling belongs here, not in a separate driver section for
each card. For a row declaring all these filters, use the table's values in a recorded step:

```powershell
$arguments = @('search',$queryText,'-w',"$hwnd",'--root',$rootSelector,
    '--type',$controlType,'--class-name',$className,'--json')
$result = ConvertFrom-PtReportJson (Invoke-PtWinApp -Arguments $arguments -SkipRecording)
if ($result.matchCount -ne 1 -or @($result.matches).Count -ne 1 -or $result.hasMore -ne $false) {
    throw 'Expected one current scoped control; no action issued.'
}
$selector = $result.matches[0].selector
```

Include only the filters declared by the locator; not every control requires a root or class.
Keep sensitive query results private and output only approved metadata to the outer recorder.

All supplied filters apply to the same element. `--root` searches descendants of one unique
root, excluding the root itself; `--type` is the UIA control type, and `--class-name` is a
literal complete provider ClassName, not a CSS class or regex. Filtered queries use Control
View. Do not mix a result with a separate managed/raw-view tree and assume identical nodes.
Name-based query text follows the actual UI language; prefer stable AutomationIds when available.

Require exactly one returned match and `hasMore=false` before a single-target action.
Use its newly returned selector; do not freeze a runtime slug or HWND in the profile.
In v0.7.1 these query options do **not** attach directly to `invoke`: query first, then pass
the resolved selector. That version supports `invoke --action expand` (and other explicit
actions), without automatic pattern/ancestor fallback. This is an action contract, not proof
that every provider supports the requested pattern. Re-observe the actual result.

Increasing `inspect --depth` does not expand an app's card. Conversely, reading the state
of a visible header button does not require opening its card. For example:

```powershell
Invoke-PtWinApp -Arguments @('get-property',$buttonAutomationId,
    '-w',"$hwnd",'--property','IsEnabled','--json')
```

Record independent header-button properties before any row-expansion work. A failed expansion
cannot erase an already observed button state. Sensitive module reads still require
their documented private outer-recorded-step boundary; do not publish a full environment tree.

### Selecting a ComboBox / dropdown item

Use `Select-PtComboBoxItem` in `scripts/pt-uia.ps1` (see `references/guides/helper-workflow.md`). It validates
visibility/minimization, resolves the exact ComboBox by `-AutomationId` or `-ControlName`, scopes
options to that ComboBox, reads SelectionPattern or ValuePattern, and collapses only the popup it
opened. Do not use a window-wide `winapp ui search <optionText>` + `invoke`.

### Key Gotchas

- **`set-value` does NOT commit default TextBox bindings** — WinUI 3 `x:Bind TwoWay` on `TextBox.Text` updates on `LostFocus` by default. Invoke/focus another element after `set-value` if the binding doesn't use `UpdateSourceTrigger=PropertyChanged`.
- **Verify persistence via the settings file, not UI relaunch** — read persisted JSON with `Read-PtSharedFileText` (`scripts/pt-file-io.ps1`).
- **Use `$AppPid`, not `$Pid`** — `$Pid` is a read-only automatic variable in PowerShell.
- **Pass `-w <HWND>` (not `-a $AppPid`) when parsing `--json`** — avoids `PopupHost` window interference. File pickers run in a separate `PickerHost` process; discover their HWND via `Get-PtNativeWindow` or `winapp ui list-windows --json`.
- **Flyouts and dialogs populate asynchronously** — poll with `Wait-PtCondition` instead of assuming immediate tree realization.
### Large text fixtures and the Windows command-line limit

A near-32767-character test value plus the executable path and CLI arguments can exceed
Windows' process command-line limit before `winapp` starts. This is a driver limitation,
not application validation. For an explicitly owned synthetic draft, use a scoped
in-process UIA `ValuePattern.SetValue` call inside the recorded step, then independently
read the actual field value and enabled state. Preserve the requested boundary rather
than reducing the test value. Keep private values out of recorded arguments and output.

### Accessibility checks

AutomationId is a test hook; screen readers never announce it. Audit what users hear with
`Get-PtA11yAudit` (`scripts/pt-a11y-probe.ps1`), once per UI state. It flags empty names,
.NET type names (`ToString()` fallback), names that are AutomationIds, and windows with no headings:

```powershell
$audit = Get-PtA11yAudit -ProcessName (Get-Process -Id $AppPid).ProcessName -OutFile "a11y-probe.json"
$audit.Findings | ForEach-Object { "$($_.Rule): $($_.Type) '$($_.Name)' [$($_.AutomationId)]" }
```

A name audit cannot tell whether a screen reader is told about results. Record the UIA events it
reacts to with `scripts/pt-a11y-events.ps1`: `Focus` is where focus went, `Notification` is what the
app asked to be spoken. Notifications need no input desktop; focus events and the Tab walk need an
unlocked, foreground window (else `BLK-ENV`).

```powershell
$trace = Start-PtA11yEventTrace -ProcessName (Get-Process -Id $AppPid).ProcessName
# ... drive the scenario (ValuePattern.SetValue on the search box, InvokePattern on Save/Delete) ...
$events = Stop-PtA11yEventTrace -Trace $trace -OutFile "events.json"
```

A notification raised from a Page/UserControl/Panel peer is dropped silently, because those elements
have no automation peer. Raise it from a control or TextBlock that is in the tree.

`Export-PtA11yAnnotatedScreenshot -ProbeJson -Screenshot -OutFile` (`scripts/pt-a11y-annotate.ps1`)
overlays what a screen reader hears onto a screenshot of the same state. Finish with a short
screen-reader pass.

### Restart actions can invalidate their own UIA target

A restart or close action may take effect while `winapp ui invoke` is still
inspecting its target. The command can then report a missing element or unsupported
pattern even though the application has exited. Preserve the command error and
check the recorded PID/start-time transition before retrying; do not conclude that
the button is inert from that error alone.

For language changes, resolve the replacement Settings window and inspect the
actual language after restart. Rollback must also handle a disappeared original
Settings process. Keep this recovery separate from the Normal-path verdict.

### CRITICAL — `invoke` vs `click`: choose the right verb

Use the selected CLI's supported action syntax and inspect the target's actual patterns.
UIA invocation dispatches a provider action rather than a physical click; it does not prove
mouse hit-testing, nor does a Button/ListItem type guarantee that the needed pattern is exposed.
Provider access and effects on focus must be observed, not inferred from WinUI/AppX identity.

Physical input needs an attached input desktop, a guarded target and compatible integrity.
SendInput can inject into equal- or lower-integrity applications; an elevated injector is not
categorically blocked from a non-elevated AppX. Foreground/hit-target changes can still dismiss
popups or send input elsewhere. See the [SendInput contract](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-sendinput).

Prefer the appropriate UIA action when the claim permits it. Use a physical click when that route
is under test or when a safely established alternative is necessary, then observe the actual outcome.

### CRITICAL — DataTemplate AutomationId vs ListItem InvokePattern

When XAML binds `AutomationProperties.AutomationId="{x:Bind <DataProperty>}"` inside a `ListView.ItemTemplate`'s `<DataTemplate>`, the AutomationId lives on the **inner Grid (Group)** the template produces — NOT on the outer ListItem the ListView wraps around it. The outer ListItem is what carries `InvokePattern`.

Concrete example (CmdPal PR #48033 binds Command.Id this way):

```powershell
# This FAILS with "does not support any invoke pattern":
winapp ui invoke 'com.microsoft.cmdpal.calculator' -w $hwnd
#   Element grp-commicrosoftcmd-XXXX (Group) does not support any invoke pattern.
#   No invokable ancestor was found.

# This WORKS — find by Name (matches all 3 siblings), pick the ListItem child:
$r = winapp ui search 'Calculator' -w $hwnd --json | ConvertFrom-Json
$li = $r.matches | Where-Object type -eq 'ListItem' | Select-Object -First 1
winapp ui invoke $li.selector -w $hwnd    # selector like 'itm-calculator-7e3f'
```

If you encounter "does not support any invoke pattern" while trying to use a data-bound AutomationId, this is almost always the cause. The fix is to search by Name and invoke the sibling ListItem.

### CRITICAL — Message-based input (PostMessage)

Check the selected CLI's actual input capabilities before introducing a native fallback.
`PostMessage WM_KEYDOWN/WM_KEYUP` targets a window's message queue, not the physical input
stream, and is subject to [UIPI restrictions](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-postmessagew).
It is not a way to bypass an integrity failure.

Use it only for an explicitly scoped target known to handle those messages, when the assertion
does not require a hook/raw-input/physical-key path. Check submission errors and independently
observe the handled effect; a fixed sleep is not delivery evidence. Escape handling depends on
the current control, focus and input mechanism. Invoking Back may navigate, but cannot prove Escape.

### CRITICAL — Global hotkeys / PowerToys activation chords (SendInput)

`PostMessage` targets a specific window's queue. To fire a **global hotkey** (e.g. `Win+Shift+C`),
inject into the **system input stream** via `Send-PtChord` / `Invoke-PtHeldKeys` in
`scripts/pt-sendinput-chord.ps1` (which uses the properly padded 40-byte x64/ARM64 `INPUT` struct
and releases keys in `finally`). Do not copy a second `Add-Type` `SendInput` block into drivers.

**Caveats**:
- The injector must run at the **same or higher integrity level** as the hook owner (PowerToys runner). Default per-user installs run the runner at Medium IL, so a normal shell works; if the runner is elevated, run the injector elevated too (otherwise UIPI silently drops the injection).
- For physical-input tests implemented by a PowerToys low-level hook, the Runner must also be at the **same or higher integrity level than the foreground app**. A `RegisterHotKey` chord may still work when this condition is violated while a modifier-hold gesture produces no hook callback. Check both processes with `Test-PtRunnerAdmin` and `Test-ProcessElevated` before reporting an app-specific regression.
- Must run in the interactive desktop session.
- OS-reserved chords (Win+L, Win+Tab) are consumed by Windows before any hook and cannot be injected this way.
- Verify the result via the runner trace log line `… hotkey is invoked from Centralized keyboard hook` (`%LOCALAPPDATA%\Microsoft\PowerToys\RunnerLogs\runner-log_<date>.log`) and/or the module's observable side-effect (overlay window, spawned editor process).

### CRITICAL — Verify foreground BEFORE every SendInput targeting a specific window

`SendInput` injects into the **session-wide** input stream — it goes to whatever IS foreground at the moment. If your target window has lost foreground (very common with AppX windows), the keys silently land in another window (often your own terminal) with no error returned.

Use the shared `pt-foreground-guard.ps1` and `pt-sendinput-chord.ps1` helpers with the exact
window identity/HWND after its preservation plan is established. An AppId or a text match for
`foreground` cannot distinguish multiple windows of one process. Do not copy a second
AttachThreadInput/force-foreground implementation or assume a once-per-session reliability rule.
If the target cannot be established, stop input; UIA is an alternative only when it still tests
the claimed route.

### CRITICAL — Value setting and typed input are different paths

UIA ValuePattern sets a programmatic value. Whether that raises TextChanged, commits input or
activates a provider depends on the current control and application. Do not assume it always
bypasses TextChanged, or that a successful set-value proves the query was processed.

For CmdPal, discover the current query control and observe text and results independently.
When testing alias typing, use guarded physical input; directly opening a provider is not an
alias test. Earlier alias/event observations are version-specific troubleshooting clues, not
universal WinUI behavior or permission to replay input until results appear.

### CRITICAL — Diagnose sparse UIA trees without automatic recovery

A sparse tree may reflect a hidden/cloaked window, virtualization, a different provider or
an observation failure. Neither a fixed node-count threshold nor the number of earlier
queries establishes process degradation. Retain the original error/tree, confirm the target,
visibility and current tool capability, and use scoped pixels when needed.

Do not kill/relaunch an AppX, reset its query/navigation or repeatedly reissue the action as
an implicit probe. Recovery requires a separate authorized, identity-checked preservation and
lifecycle operation. Keep its effects separate from the original product verdict.

### Settings.json mutation safety contract

Use the real Settings UI when that route is under test; a file edit cannot rescue a failed
control, binding or IPC assertion. For an explicitly allowed configuration fixture, follow
the [paired snapshot and rollback contract](pre-flight.md#state-hygiene-critical--always-restore)
and the module's actual consumption boundary. Preserve original existence/bytes and attribute
the expected post-state before rollback. Do not assume all settings hot-reload, force-stop a
borrowed app to write its store, or claim cached-state restoration from disk equality alone.
