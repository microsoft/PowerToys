# Keyboard Manager layered coverage

The editor scope is WinUI 3 only. Native remapping, storage, lifecycle, foreground,
integrity, text and launch behavior remain in scope. No legacy editor needs to run.

## Architecture and proof boundaries

- The engine's remapping dispatcher is shared with the native mocked-input tests.
  The real hook retains ownership of registration, synchronization, editor capture,
  low-level message adaptation and forwarding to Windows.
- Editor draft validation/build, query projection/filtering, selection planning and
  transaction decisions are shared production domain code. WinUI handlers adapt
  controls to that code; tests do not instantiate controls or copy their rules.
- Native validation remains authoritative for native key/chord rules. A deterministic
  validation adapter tests orchestration and precedence, not those underlying rules.
- Editor metadata uses an immutable-path store with real file operations. Production
  selects the existing LocalAppData directory; tests select disposable directories.
- Configuration file tests use explicit native paths and unique event names. Tests must
  never select the user's default profile or signal the production reload event.
- Instance tests use real kernel objects and owned child processes. They do not prove
  that a visible editor window receives foreground activation.

The editor unit-test executable references the production editor assembly. It exercises
domain types without creating XAML controls. Its initialization switch prevents default
native/settings initialization; it is not a WinUI rendering or dispatcher harness.

## Acceptance ledger

The stable baseline has **24 scenarios and 115 required assertion IDs**. Its exact original
descriptions are retained in commit `e37bb56854d634d575d29448ded5c2cd0d93a2a8`:

```powershell
git show e37bb56854d634d575d29448ded5c2cd0d93a2a8:.github/skills/powertoys-verification/references/release-checklist/keyboard-manager.md
```

The following ledger enumerates every original child ID. A lower-layer owner covers only
its stated part of a mixed assertion. The OS/adapter column is not replaced by a mock,
compile result, differently named application, or unexecuted recipe.

All source paths in the owner column are relative to `src/modules/keyboardmanager`.

| Prefix | Exact child suffixes | IDs | Lower-layer owner | OS/adapter remainder |
|---|---|---:|---|---|
| `KM-ENTRY` | `settings`, `shortcut`, `dashboard`, `clear-restore`, `instance`, `service-down` | 6 | Availability/command guards; `SingleInstanceHelperTests`, `SingleInstanceProcessTests`; Settings event tests | Real entry/binding/Dashboard, window activation and unavailable-engine UI recovery |
| `KM-EDITOR-MODES` | `preference` | 1 | Existing settings serialization | Settings preference UI and actual chosen editor process |
| `KM-DRAFT` | `new-save`, `new-reopen`, `new-cancel`, `new-invalid` | 4 | `EditorDraftSessionTests`, `MappingTransactionTests`, `EditorSettingsStoreTests`, native configuration file tests | Actual dialog wiring; canonical save/reopen is a retained boundary witness |
| `KM-RECORDING` | `new-fields`, `order`, `foreground`, `tab`, `shift-tab`, `empty-stop` | 6 | Existing modifier sorting; shared capture/stop decisions | Real recording callback, foreign foreground exclusion, Tab/Shift+Tab focus movement |
| `KM-DROPDOWNS` | `key-key`, `key-shortcut`, `shortcut-key`, `shortcut-shortcut`, `empty-slots`, `search`, `revert` | 7 | Draft completeness/build; `KeyInputPolicyTests`; `KeyPickerListPolicyTests` cover native zero-key exclusion, trimmed case-insensitive filtering and authoritative submitted-query first-match selection | Popup realization, mouse/keyboard selection, focus and UI updates; the retained save workflow constructs its target through both picker paths |
| `KM-VALIDATION` | `add-duplicate`, `edit-conflict`, `conditions`, `modifier-sides`, `disable`, `win-l` | 6 | Existing `RemappingHelperTests`; shared draft validation and native key/chord rules | Error/disabled-Save presentation and dropdown adapter wiring; never physically send lock chords |
| `KM-KEY-KEY` | `a-b-tap`, `a-b-hold`, `ctrl-a-tap`, `ctrl-a-hold`, `a-ctrl-tap`, `a-ctrl-hold`, `win-b-tap`, `win-b-hold`, `b-win-tap`, `b-win-hold`, `a-disable-tap`, `a-disable-hold`, `win-disable-tap`, `win-disable-hold` | 14 | `SingleKeyRemappingTests`, `RemappingSequenceTests`, shared-dispatch tests | Actual input delivery and Windows-key/Start effects |
| `KM-KEY-SHORTCUT` | `a-paste-tap`, `a-paste-hold`, `b-win-a-tap`, `b-win-a-hold` | 4 | Exact native tap/repeated-down streams for both targets; each repeated down emits a complete modifier/action pair, followed by exactly one final release pair and all-key-state cleanup | Real paste boundary; actual Quick Settings activation and source suppression |
| `KM-SHORTCUT-SHORTCUT` | `ctrl-a-paste-tap`, `ctrl-a-paste-hold`, `win-a-paste-tap`, `win-a-paste-hold`, `ctrl-v-win-a-tap`, `ctrl-v-win-a-hold`, `win-a-win-f-tap`, `win-a-win-f-hold` | 8 | Native exact chord and release-order sequences | Real paste/Shell/Feedback Hub; Win+F12 is not Feedback Hub proof |
| `KM-SHORTCUT-KEY` | `ctrl-a-b-tap`, `ctrl-a-b-hold`, `ctrl-a-win-tap`, `ctrl-a-win-hold`, `win-a-b-tap`, `win-a-b-hold` | 6 | Native exact target/state/release sequences | Actual target-Win behavior and source Shell suppression |
| `KM-APP-SCOPE` | `edge`, `terminal-user`, `terminal-admin`, `alt-tab`, `alt-f4` | 5 | Native matching, active-app state, priority/fallback and release sequences | Real executable/host lookup, all seven actions per named app, integrity/UIPI, foreground and closure |
| `KM-MODIFIER-CHAIN` | `ctrl`, `win` | 2 | Native held-modifier/repeat/complete-release tests | Actual select/paste and source Windows action suppression |
| `KM-ENABLEMENT` | `module`, `remap`, `text`, `program`, `url`, `delete-key` | 6 | Real-file per-category active/inactive/edit/delete; native persistence/reload; shared transactions | Real Settings IPC and immediate running-engine changes, including actual action stop/resume |
| `KM-TEXT` | `key`, `shortcut`, `multiline`, `whitespace`, `consecutive`, `alt`, `win`, `ctrl`, `shift` | 9 | Emitted Unicode/newline/modifier sequences and exact persisted action payloads | Real text/chat receipt, no submission, no menu/Start effects |
| `KM-PROGRAM` | `normal`, `shell-targets`, `directories`, `hidden`, `normal-from-admin`, `browse-admin`, `elevated`, `different-user` | 8 | Existing `ProgramLauncherTests` dispatch/path policy; draft fields and real-file round trips | Actual handlers, process receipt/lifetime/visibility, picker behavior and separately authorized tokens/accounts |
| `KM-URI` | `launch`, `invalid` | 2 | Shared blank-URL draft/inline guards, build and real-file payload preservation | Actual configured URL handler/tab receipt; rejection of nonempty syntactically invalid URLs is not established by the current nonempty guard |
| `KM-ALONE` | `persistence`, `solo`, `keyboard`, `mouse-button`, `wheel`, `mouse-move`, `gating` | 7 | Existing native Alone state machine and mouse classification; `MappingEditorPolicyTests` cover trigger/action/slot eligibility without clearing hidden Alone selection, plus dirty action-specific inline errors | Actual mouse-hook/keyboard delivery and WinUI condition/badge wiring |
| `KM-FILTER` | `text`, `modifiers`, `apps`, `combined`, `empty-clear`, `nonpersistent` | 6 | `MappingSearchTests`: shared category projection and query over source rows | XAML search/filter binding and visible no-match affordance |
| `KM-BULK` | `selection-cancel`, `confirmation-cancel`, `delete`, `reopen` | 4 | Shared selected-ID plan; transaction and real-file UUID/index/survivor invariants | WinUI selection collection and confirmation-button wiring |
| `KM-MODIFIER-OUTPUT` | `tap`, `hold` | 2 | Native modifier-reset/generated-input sequence | Real normal-key versus system-key messages and visible deletion/menu effects |
| `KM-APPEARANCE` | `theme` | 1 | None substitutes for pixels | Windows app-mode propagation, client rendering and caption glyph contrast |
| `KM-DSC` | `read` | 1 | Existing converter/resource tests, within their actual isolation limits | Installed binary/schema/manifest identity and read-only agreement without changing either store |
| **Total** | | **115** | | |

### Execution accounting

Count independently:

1. Discovered native methods/cases.
2. Explicit managed data rows and their parameterized methods.
3. Internal loop iterations (never additional discovered cases).
4. Routine automated desktop cases.
5. Routine manual scenarios/assertions.
6. Additional required OS/adapter qualifications and their actual executed outcomes.

Do not add assertion counts to test-method counts. Do not equate mocked application names
with actual process/host discovery, callback dispatch with successful launch, or an elevated
boolean with the target's actual integrity label.

### Desktop retirement mapping

The starting partial candidate had 15 desktop methods / 27 explicit rows / 35 expanded
cases; the original upstream base had 14 / 27 / 34. These are source inventories, not
claims that either desktop candidate executed.

| Retired file | Methods / expanded cases | Shared replacement | Real remainder |
|---|---:|---|---|
| `KeyboardManagerRemappingTests.cs` | 9 / 29 | Native `RemappingSequenceTests`, `DispatchBoundaryTests` and existing key/shortcut/Alone tests execute production dispatch, generated events, repeat/release state, priority and synthetic scope | Actual target-chord delivery/source suppression and foreground lifetime are the two retained witnesses; actual paste, Shell, named-host and other integrity effects remain explicit qualifications |
| `KeyboardManagerEditorTests.cs` | 4 / 4 | `EditorDraftSessionTests`, `KeyInputPolicyTests`, `MappingTransactionTests`, `EditorSettingsStoreTests`, `SingleInstanceProcessTests` | Actual record/Save/reopen is retained; individual view bindings, focus, errors and service UI remain qualifications |
| `KeyboardManagerSearchFilterTests.cs` | 2 / 2 | `MappingSearchTests`, shared selected-ID/confirmation orchestration, real-file UUID/index/survivor round trips | Actual ListView selection, filter bindings and confirmation wiring remain qualifications |

The retired files are deleted, not disabled, ignored or copied into another desktop
category. Their equivalent decision/permutation work belongs below desktop. The remaining
OS/view observations are not silently retired or assigned PASS by that deletion.

## Retained desktop boundaries

`KeyboardManagerBoundaryTests` contains two nonparameterized integration cases:

1. `EditorSaveReloadReachesRealHook`: Settings launch, real source recording and mouse/
   keyboard target picker construction, Save, both-store readback and editor close/reopen.
   Real Settings disable must stop the engine and allow ordinary source input; enable
   must start the engine and restore the same saved remap. Actual Ctrl+B target delivery,
   complete release, source suppression and ordinary C text then cross the installed hook
   without clipboard access. Actual paste remains a separate qualification. Release CI uses the existing
   authenticated Settings IPC companion-signing path, not a settings-file fallback.
2. `ScopedShortcutSurvivesActualForegroundChangeAndClosure`: real matching versus unrelated
   foreground processes, global fallback, release after a remapped task switch, and release/
   subsequent routing after the owned target closes. Global fallback is probed immediately
   after actual Alt+Tab, without refocusing the destination. Each owned fixture's actual
   HWND/PID/start/image identity and foreground token are checked, including the Calculator
   foreground host. Engine and source-driver integrity/UIAccess are checked separately;
   this is not Calculator action receipt or an elevated Terminal matrix.

These are not a container for the old matrices. They do not cycle every modifier,
validation input, query, action category or release order.

## Qualification is not a replacement

The OS/adapter remainder column remains an explicit acceptance obligation. In particular,
retaining two routine boundaries does not certify theme pixels, Feedback Hub, Edge/Terminal
hosting, different-user/elevated program launches, installed URL handlers or every new
WinUI binding. An unexecuted qualification is unproved; moving it out of the routine
checklist does not make it pass. The [qualification inventory](desktop-qualifications.md)
counts **20 mixed outstanding qualification groups**. Several retain original routine UI
assertions and newly refactored adapter wiring; they are not20 inherently irreducible OS
boundaries. Moving them out of the routine inventory is not accepted equivalent coverage.
Report each group's partial/unproved status alongside the two routine witnesses and the historical
audit in that document. Parser completeness proves ID accounting, not same-or-more coverage.
Keep exact fixture ownership and applicable authorization.

Explicitly authorized host execution uses opt-in owned-window lifecycle and reversible
settings/binary staging, not the default desktop-wide hygiene. A private coherent editor
payload can be activated through the real Settings single-instance launch path when the
installed shared runtime differs; this does not prove fresh installed candidate launch.
Live host evidence proves both complete routine witnesses, including editor recording,
mouse/keyboard target selection, Save/reopen, module disable/enable, target chord release,
source suppression and ordinary input. Actual paste and full qualification sign-off remain open.

See the module [verification profile](../../../../.github/skills/powertoys-verification/references/modules/keyboard-manager.md)
for current UIA routes, observers and restoration. Candidate-specific build/test/mutation
results belong in delivery evidence, not this architecture document.
