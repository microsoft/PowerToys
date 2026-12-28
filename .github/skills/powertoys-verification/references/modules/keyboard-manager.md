# Keyboard Manager - module verification profile

## Module facts

| Fact | Value |
|---|---|
| Module | `Keyboard Manager`; source: `src\modules\keyboardmanager`. |
| Processes | Resident `KeyboardManagerEngine\PowerToys.KeyboardManagerEngine.exe`; on-demand `WinUI3Apps\PowerToys.KeyboardManagerEditorUI.exe`. Resolve paths from the installed Runner. |
| UI | WinUI 3, class `WinUIDesktopWin32WindowClass`, unified list/dialog. Only legacy WPF editor coverage is excluded; all other Keyboard Manager layers remain in scope. |
| State root | `%LOCALAPPDATA%\Microsoft\PowerToys\Keyboard Manager`; module `settings.json`, active profile JSON, `editorSettings.json`, `editorTransaction.lock`. Startup can reconcile stores. |
| Applicability | Empty-field dropdowns and recording focus exit need a supporting build; current builds have no service-toggle shortcut. |

Use the [checklist](../release-checklist/keyboard-manager.md) for expectations and inline child assertions.
Rediscover HWNDs, PIDs, row UUIDs and runtime selectors after recreation.
The routine checklist has two coherent boundary witnesses. Report the
[20 additional OS/view qualifications](../../../../../doc/devdocs/modules/keyboardmanager/desktop-qualifications.md)
separately; two routine cases do not establish full module sign-off.

## Entry paths

Capture files and borrowed Settings state before entry: editor startup is not read-only.
Establish ownership and input readiness using [Fixtures and restoration](#fixtures-and-restoration).

| Intent | Entry / destination |
|---|---|
| Settings | Snapshot main HWND; select `KeyboardManagerNavItem`, then new-mode `KeyboardManagerLaunchEditorButton` -> **List**. |
| Physical binding | Read `properties.EditorShortcut`; inject against a compatible owned foreground fixture -> **List**. No event substitution. |
| Downstream activation | `Invoke-PtSharedEvent -Name 'NewKeyboardManager.Open'` -> observe **List**. Not proof of a binding/navigation route. |
| Dashboard | Exercise actual Settings Dashboard listing and launch action. Dashboard **Shortcuts** is an alphabetically virtualized list in the **left column** below Quick Launch — scroll the left pane downward directly (not the right-hand Utilities pane) to realize **Open Keyboard Manager**. |

## UI state-transition map

The engine is independent of the editor. **Closed** means editor absence, not module disablement.
Observe structural arrival; a successful Invoke is not evidence that the next surface is ready.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Closed | Eligible new-editor entry | List | New editor HWND; `NewRemappingBtn`, search/filter controls |
| List | New | Mapping draft | Trigger/action fields and dialog PrimaryButton |
| List | Invoke owned row outside Select mode | Mapping draft | Existing trigger/action fields in edit dialog |
| Mapping draft | Open a field's key dropdown | Key picker | Current popup with KeyListView and search |
| Key picker | Invoke a realized key option | Mapping draft | Picker dismissed; field controls visible |
| Mapping draft | Start recording a field | Recording | Corresponding recording toggle checked |
| Recording | Stop or supported Tab/Shift+Tab exit | Mapping draft | Toggle unchecked; dialog focus observable |
| Mapping draft | Save accepted | List | Draft dialog gone; list surface available |
| Mapping draft | Save rejected | Mapping draft | Dialog remains; validation or disabled Save |
| Mapping draft | Cancel | List | Draft dialog gone; list surface available |
| List | Owned row menu Delete | Delete confirmation | Confirmation Primary/Close buttons |
| Delete confirmation | Confirm | List | Confirmation gone; list surface available |
| Delete confirmation | Cancel | List | Confirmation gone; list surface available |
| List | Normal owned close | Closed | Owned editor HWND/process exit |
| List or draft | Owned engine becomes unavailable | Read-only list or unsaveable draft | ServiceDownBanner; disabled list/search; draft Cancel remains available |
| Read-only list | Restore engine through Settings | List | Banner gone; NewRemappingBtn and search enabled |

## Control locator and interaction index

The first column identifies the control for a human; English labels are localization hints,
not locale-independent selectors. Use [typed scoped resolution](../guides/helper-workflow.md#scoped-control-selection),
confirming patterns and target-local captions in a fresh UIA tree; resource keys are not
AutomationIds. `>` describes a scoped search, not executable CSS or a guaranteed direct-child
relationship. Require a unique match, re-resolve after transitions, and discover conditional
routes live.

**Settings window.** Start on the Keyboard Manager Settings page (expand `InputOutputNavItem`
first if collapsed) in new-editor mode with the module enabled.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Launch Keyboard Manager editor | Settings module page (new mode, enabled) > `Button` `AutomationId=KeyboardManagerLaunchEditorButton`. | Invoke and independently resolve the resulting editor process and window. |
| Enable / disable module | Settings module page > typed `ToggleSwitch` named `Keyboard Manager` (not the editor-preference toggle). | Toggle only if needed; observe actual engine exit/start and runtime source behavior. Release CI requires the existing authenticated Settings IPC companion-signing opt-in for `KeyboardManager.UITests`; never rescue with a settings-file/restart fallback. |
| Clear / edit editor shortcut | Settings module page (new mode) > `KBMEditorOpenShortcut` > `Button` `AutomationId=EditButton`. | `AllowDisable="True"` clears on **right-click** inside the shortcut dialog (`RightTapped` -> `ShortcutDialog_Disable`), not Backspace/Delete. Restore by recording the chord and invoking `PrimaryButton`. |

**Keyboard Manager editor — list view.** Resolve controls within the owned editor HWND while
no modal draft or confirmation dialog is open.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| New remapping | List > `Button` `AutomationId=NewRemappingBtn`. | Invoke once; wait for draft fields and dialog controls. |
| Search & filter bar | List > `SearchBox` > `Edit` `TextBox`; `FilterButton` `Button` > `WinFilterToggle`/`CtrlFilterToggle`/`AltFilterToggle`/`ShiftFilterToggle` buttons, `AppFilterCombo` `ComboBox`, `ClearFiltersBtn` `Button`. | SetValue for search. Invoke `FilterButton` once, wait for filter controls, toggle/select with readback, and re-resolve rows. Ensure fixtures include at least one mapping per modifier toggled (including `Win`) before asserting OR counts. |
| Edit mapping row | List (not Select mode) > `RemappingsListView` > owned `ListItem`. | Identify by trigger/target and store identity (Name may be a model type), then Invoke. |
| Enable / disable mapping row | Unique owned mapping row > descendant `MappingEnabledToggle` (`Button` with TogglePattern). | Read current state and Toggle only when needed. Compare editor `IsActive` and engine entry separately. |
| Delete single mapping row | Unique owned mapping row > descendant `MappingMenuButton` `Button` > current localized Delete `MenuItem`. | Invoke menu once, wait for its scoped Delete MenuItem, then Invoke and confirm `PrimaryButton`. Do not replay menu Invoke while waiting; cancel is independent. |
| Select mode & row selection | List > `SelectionModeButton` `Button`; owned `ListItem` under the appropriate category list. | Invoke Select mode, scroll the owned row into view, then call `SelectionItem.AddToSelection`. Read selected rows and `DeleteSelectedBtn` count; selection must not open an edit dialog. |
| Delete selected rows | Select mode > `DeleteSelectedBtn` `Button`; confirmation `PrimaryButton` and localized cancel `Button`. | Invoke once, wait for confirmation, then exercise cancel/confirm independently. Compare selected, hidden and unselected owned UUIDs in both stores; reentering mode is separate from canceling confirmation. |

**Mapping draft dialog & Key picker.** Operate while the mapping draft dialog is open;
scope repeated `KeyButton` controls to their parent toggle button (`TriggerKeyToggleBtn` or
`ActionKeyToggleBtn`).

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Action type | Mapping draft > `ComboBox` `ActionTypeComboBox`. | Use `Select-PtComboBoxItem` with the actual localized option; observe dependent fields. |
| Replacement text | Mapping draft (Text action) > `Edit` `TextContentBox`. | SetValue and read the complete value, preserving logical line breaks. Save/reopen and physical activation are separate observations. |
| Program path, arguments & Start in | Mapping draft (Run program action) > `Edits` `ProgramPathInput`, `ProgramArgsInput`, `StartInPathInput`. | SetValue separately, move focus before Save, then compare saved fields and the owned process's actual startup receipt. Blank Start in is intentional. |
| Browse program / Start in folder | Program draft > `Buttons` `ProgramPathSelectButton` / `StartInSelectButton`. | Invoke one picker, resolve its owned HWND and file/folder controls, select only an owned fixture or cancel, then read the originating field. Elevation is a separate prerequisite. |
| Program launch context | Program draft > `ComboBoxes` `ElevationComboBox`, `VisibilityComboBox`, `IfRunningComboBox`. | Enumerate target-local options and use `Select-PtComboBoxItem`; verify the selected option. Do not choose End task or affect an existing user process. |
| Target URL | Mapping draft (Open URL action) > `Edit` `UrlPathInput`. | SetValue, move focus, read back; distinguish accepted Save from validation. Activation needs an owned handler tab and exact URL observer, not merely Shell dispatch. |
| Trigger condition (Always / Alone) | Single-key trigger, key/shortcut action > `ComboBox` `ConditionComboBox`. | Select the localized Always/Alone option with readback. After changing action category, rediscover visibility/enabled state; an offscreen retained node is not usable. |
| Target application scope | Shortcut-trigger draft > `CheckBox` `AppSpecificCheckBox`; `Edit` `AppNameTextBox`. | Toggle On only if Off; SetValue to the actual process basename without `.exe`. Confirm `targetApp` in the saved entry before the named-host qualification. |
| Pick trigger key | Mapping draft (trigger field) > `TriggerKeyToggleBtn` > `Button` `KeyButton`. | Invoke the unique dropdown. Multiple shortcut slots require identifying the requested slot. |
| Pick target key | Mapping draft (key/shortcut action) > `ActionKeyToggleBtn` > `Button` `KeyButton`. | Invoke the unique dropdown; do not select a window-global repeated ID. |
| Search keys | Key picker > `KeySearchBox` > current `Edit`. | Discover inner ID, SetValue, observe filtering; keyboard selection needs guarded keys and readback. |
| Select key option | Key picker for known field/slot > `KeyListView` > `ListItem` with exact key name. | Wait for realization, use supported ScrollItem then Invoke. Do not reopen the picker. |
| Record trigger / action field | Mapping draft (one field) > `Buttons` `TriggerKeyToggleBtn` / `ActionKeyToggleBtn`. | Discover Toggle/Invoke, record physical keys, stop, and observe unchecked state. Not the Settings shortcut recorder. For `Tab`/`Shift+Tab` recording exit, parse the focused element's AutomationId/type line (e.g. `KeyButton`, `ActionTypeComboBox`) rather than `"Focused: Button (unnamed)"`. |
| Save mapping | Mapping draft > enabled `Button` `PrimaryButton`. | Invoke once; observe close versus validation and independently read both stores. |
| Cancel mapping | Mapping draft > dialog-scoped localized cancel/close `Button`. | Resolve from the current tree and Invoke; process closure does not simulate Cancel. |

**Input observer fixture & window closure.** Establish compatible integrity before driving
owned text targets, and close only creation-proven windows.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Owned text target | Owned foreground keyboard fixture (compatible integrity) > `Edit` `FixtureInput`. | Follow the [observer recipe](../guides/owned-fixtures.md#keyboard-input-observer): explicit installed layout, ordinary-key control first, then shared source-VK input. |
| Close / reopen editor | Owned main window and registered siblings > exact PID/start/path creation identity. | Normal tracked close, observe exit, then use a declared entry path. Never adopt borrowed windows. |

## How to observe the results

### Layer ownership and replacement map

The editor in this map is **WinUI 3 only**. Native tests use `MockedInput`, not injected host
input. Count test methods separately from parameter rows and loop permutations; a permutation
inside one native method is not another discovered test. Existing unit tests are reusable only
where their inputs and observable assertions match the claim. An editor helper unit test does
not prove its dialog, and a synthetic foreground process name does not prove foreground lookup.

| Scenario/assertion ID | Scenario | UIA path (window > parent > control) or native observable | Optional headless command/test | Expected observation / when live is required |
|---|---|---|---|---|
| KM-BOUNDARY-EDITOR.* | Routine editor-to-hook boundary | Settings launch > source recording + mouse/keyboard target pickers > Save > both stores > close/reopen > real Settings disable/enable + engine exit/start > owned text receipt and real tokens | `KeyboardManagerBoundaryTests.EditorSaveReloadReachesRealHook` (live); shared draft/transaction/store/native suites (headless) | Actual saved dialog wiring, lifecycle IPC, retained identity, generated chord, paste receipt and unmodified input need live evidence; no fake or compile-only substitute. |
| KM-BOUNDARY-SCOPE.* | Routine foreground-lifetime boundary | Owned foreground HWND/PID/tokens > matching/fallback input > actual Alt+Tab > exact owned Alt+F4 closure > subsequent routing | `KeyboardManagerBoundaryTests.ScopedShortcutSurvivesActualForegroundChangeAndClosure` (live); native scope/release matrices (headless) | Matching app and unrelated fallback remain correct through switching/closure, with released modifiers. A standard-user witness does not certify elevated contexts. |
| KM-ENTRY.settings, .shortcut, .dashboard, .clear-restore | Settings, binding and Dashboard entry | Settings > KeyboardManagerNavItem > KeyboardManagerLaunchEditorButton; editor > NewRemappingBtn; actual editor HWND/process | Settings `KeyboardManager` ViewModel tests cover event signaling only | Each real route must open the owned editor; Named Events cannot replace a physical binding. |
| KM-ENTRY.instance | Single editor across entry routes | Same editor PID/start identity and HWND after Settings and physical shortcut launches | `SingleInstanceHelperTests`; `SingleInstanceProcessTests` | Real cross-process mutex/event acquisition, activation and disposal are covered below desktop; cross-route visible-window activation and saved-state survival still require live proof. |
| KM-ENTRY.service-down | No editing while engine is down | Editor > ServiceDownBanner; MainContentControl > NewRemappingBtn; title bar > SearchBox; open draft > PrimaryButton / CloseButton | `MappingTransactionTests.MutationGuardRequiresLiveServiceAndUndisposedEditor`; `ModalDialogCoordinatorTests` | Shared command guards are distinct from the banner/bindings. Restore through the real Settings lifecycle and observe actual editing recovery. |
| KM-EDITOR-MODES.preference | WinUI 3 preference | Settings > KeyboardManagerNavItem; `properties.useNewEditor`; reopened editor process | No helper test substitutes for the Settings route | Preserve mappings/preference; restore original preference without opening a legacy editor. |
| KM-DRAFT.new-save, .new-reopen, .new-cancel, .new-invalid | Draft commit/cancel and two-store persistence | Editor > NewRemappingBtn > TriggerKeyToggleBtn / ActionKeyToggleBtn > PrimaryButton; both saved stores | `EditorDraftSessionTests`; `MappingTransactionTests`; `EditorSettingsStoreTests`; `KeyboardManagerBoundaryTests.EditorSaveReloadReachesRealHook` | Production draft/transaction/store behavior is tested below desktop; the retained real dialog save/reopen-to-hook witness checks integration. Actual Cancel/error control wiring remains an explicit adapter qualification, not a property of a fake validator. |
| KM-RECORDING.* | Recording, modifier display order, foreign foreground, focus exit | Editor > draft > TriggerKeyToggleBtn / ActionKeyToggleBtn; focused control and toggle state | `RemappingHelperTests.SortModifierKeys_ShouldSortInCanonicalOrder_WhenPressedInReverseOrder` | Sorting helper does not prove recording/focus exclusion; retain physical recording and owned foreign-foreground checks. |
| KM-DROPDOWNS.* | Key picker and keyboard selection | Editor > draft > field-scoped KeyButton > KeyListView / KeySearchBox | `KeyInputPolicyTests`; `KeyPickerListPolicyTests` in `KeyboardManagerEditorUI.UnitTests` | Shared policies prove zero-key exclusion, trimmed case-insensitive filtering and first result from submitted QueryText, even with deferred TextChanged. Actual popup realization/focus remains live; the retained save workflow uses both mouse and keyboard paths. Never inject forbidden workstation chords. |
| KM-VALIDATION.add-duplicate, .edit-conflict | Add/edit conflicts preserve originals | Editor > draft > ValidationInfoBar; disabled PrimaryButton; unchanged engine/editor stores | `RemappingHelperTests.DuplicateMapping_ShouldRejectMovingEditedMappingIntoOccupiedScope`; `EditorDraftSessionTests.DuplicateAddConflictingEditAndCancelledCorrectedDraftLeaveSavedRowsUntouched`; `EditorSettingsStoreTests.RejectedMetadataOperations_LeaveFileBytesAndLoadedRowsUnchanged` | Shared rules, independent drafts and unchanged bytes are covered below desktop; error presentation and actual dialog cancellation are separate adapter observations. |
| KM-VALIDATION.conditions, .modifier-sides, .disable, .win-l | Identity and forbidden combinations | Editor > draft > ConditionComboBox / field KeyButton > validation | `RemappingHelperTests`; `EditorDraftSessionTests`; native `EditorHelpersTests.IsShortcutIllegal_RejectsSerializedWinLAndWinCtrlLOnEitherEndpoint` | Shared identity/conflict/Disable decisions and the real native forbidden-endpoint rule run headlessly. Actual disabled-Save/error/dropdown presentation remains a view-adapter qualification. |
| KM-KEY-KEY.* | Key dispatch, repeats, disabled keys | MockedInput event stream, suppression result and key-down state; real fixture text and Start state for OS effects | `SingleKeyRemappingTests.RemappedKey_ShouldSetTargetKeyState_OnKeyEvent` (A to B); `RemappingSequenceTests.SingleKey_ModifierAndWindowsMappings_PreserveRepeatsAndRelease`; `.DisabledKeys_SuppressDownRepeatAndUp` | Native state cannot prove Start suppression, actual message delivery or absence of shell side effects; retain live witness. |
| KM-KEY-SHORTCUT.*, KM-SHORTCUT-SHORTCUT.*, KM-SHORTCUT-KEY.* | Complete target chords and release order | MockedInput generated events and key state after every release order; owned app text/shell observer | `RemappingSequenceTests.KeyToShortcut_EmitsModifierBeforeActionAndReleasesInReverse`; `.ShortcutToShortcut_EmitsCompleteChord_ForBothReleaseOrders`; `.ShortcutToKey_ReleasesTarget_ForBothReleaseOrders` | Dispatch equivalence is narrower than actual paste, Quick Settings and Feedback Hub behavior. Native Win+F12 is the desktop suite's benign chord, not checklist Win+F/Feedback Hub proof. |
| KM-APP-SCOPE.edge, .terminal-user | Matching/unrelated app routing | Mocked process-name input vs real foreground HWND/PID/host resolution; owned Edge page / Terminal command receipt | `RemappingSequenceTests.ScopedShortcuts_MatchPassThroughOrFallBack_ForBothReleaseOrders`; `.ExactManualAppMappings_MatchAndPassThrough_WithRepeatsAndBothReleaseOrders` | The native seven-action/two-name matrix establishes dispatch, repeats and both releases, not actual executable/host lookup, application action receipt or UIPI. Those remain explicit named-host qualifications, not additional routine native-equivalent desktop rows. |
| KM-APP-SCOPE.terminal-admin, KM-APP-SCOPE-ADMIN | Integrity scope | Actual foreground/engine token integrity plus owned elevated Terminal | No mock proves UIPI or authorized elevated input | Separate authorized elevated proof required; standard-user or synthetic app results cannot establish it. |
| KM-APP-SCOPE.alt-tab, .alt-f4 | Focus loss and owned-window closure | Actual foreground HWND changes / exact owned process exits; subsequent remap in the new foreground | `KeyboardManagerBoundaryTests.ScopedShortcutSurvivesActualForegroundChangeAndClosure` | The single foreground-lifetime witness observes real matching/fallback, task switching, owned closure and subsequent routing; native event permutations do not replace these observations. |
| KM-MODIFIER-CHAIN.* | Hold modifier across successive remaps | Native key state and ordered target events; owned text action | `RemappingSequenceTests.HeldModifier_SwitchesMappingsAndRepeatsWithoutReleasingTargetModifier` | Both exact desktop Ctrl and Win chains preserve native target sequence and release state; actual select/paste and live hook witness remain necessary. |
| KM-ENABLEMENT.* | Module and per-category lifecycle | Settings toggle > immediate runtime effect; editor row > MappingEnabledToggle / MappingMenuButton; both stores | `RemappingHelperTests.TryApplyShortcutKeyMappingActiveState_ShouldRejectForeignProfileAndClaimLegacyMetadata`; four-operation `EditorSettingsStoreTests` active/inactive/edit/delete round trips; shared transaction tests | Real metadata files and native config tests do not prove Settings IPC, actual launch action stop/resume or immediate running-engine changes. Preserve those qualifications. |
| KM-TEXT.* | Exact text and held modifiers | Owned text/chat fixture TextPattern/ValuePattern or message receipt; persisted Unicode text | `DispatchBoundaryTests.SendTextInput_EmitsExactUnicodePairsAndShiftEnterBatches`; `EditorDraftSessionTests`; `EditorSettingsStoreTests` | Exact persisted text and emitted Unicode/newline batches are lower-layer assertions. Real text/chat receipt, held-modifier menu/Shell effects and no submission remain independent qualifications. |
| KM-PROGRAM.*, KM-PROGRAM-ADMIN | Launch and actual process context | Owned process receipt: executable, arguments, working directory, token, visibility and lifetime; program/folder dialogs | Native `ProgramLauncherTests` / `CloseAndEndTaskTests` cover only their asserted dispatch policy | Real Shell handlers, alias/.lnk, hidden lifetime, de-elevation, elevation and different-user tokens require their own authorized witnesses. |
| KM-URI.launch, .invalid | URL persistence, validation and handler | Editor > draft > UrlPathInput; both stores; owned exact handler URL | `EditorDraftSessionTests.SpecialActionsKeepCanonicalTargetAndOnlyTheirOwnOperationFields`; `EditorSettingsStoreTests` | Persisted URL is not proof of actual handler navigation; retain owned handler evidence. |
| KM-ALONE.* | Tap condition, keyboard and mouse cancellation | Editor > draft > ConditionComboBox; saved condition/badge; real key/mouse observer | Existing Alone state-machine tests; `DispatchBoundaryTests.MouseClassification_PromotesButtonsAndWheelsButNotMoveOrRelease`; shared draft condition fields | Real hook delivery and condition/badge bindings remain qualifications. Classifying a mouse message does not establish hook installation; a tap and hold are not interchangeable. |
| KM-FILTER.* | Search/filter logic and nonpersistent UI state | Editor > SearchBox / FilterButton > modifier toggles / AppFilterCombo / ClearFiltersBtn; visible row identities; both stores | `MappingSearchTests`: shared category projection and query, all trigger modifiers OR, cross-category AND and unchanged source rows | Pure decisions run without UI. Actual XAML binding/no-result affordance remains an adapter qualification; filtering must never write the store. |
| KM-BULK.* | Cancel selection, cancel confirmation, delete only selected visible rows | Filtered list > SelectionModeButton > owned rows in RemappingsListView and TextListView > DeleteSelectedBtn > confirmation | `MappingSearchTests.BulkDeletePlanUsesOnlyCurrentSelectedItemsAcrossSectionsAndKeepsHiddenUnselectedIds`; `MappingTransactionTests`; `EditorSettingsStoreTests` | Production selection plans preserve the IDs actually supplied by WinUI; tests must not invent a hidden-selection policy. Real-file tests preserve inactive/shared-profile and unselected contents and indexes. ListView/confirmation wiring requires separate qualification. |
| KM-MODIFIER-OUTPUT.* | Alt emits normal Backspace, not system-key behavior | Owned message/text observer plus no residual Alt/menu state | `DispatchBoundaryTests.AltToBackspace_EmitsSuppressedModifierResetBeforeReplacement` | Native reset flags/order characterize only their mocked boundary; actual Windows normal/system-key delivery and repeated deletion remain qualifications. |
| KM-APPEARANCE.theme | Client theme and caption glyphs | Windows Settings > Personalization > Colors; same active editor HWND composed capture | None | Real visible pixels required; never substitute title-bar brightness for glyph contrast. |
| KM-DSC.read | Installed resource identity/schema/read/test | Installed PowerToys.DSC.exe profile resource and unchanged stores | Installed CLI get/export/schema/manifest/test, not the editor unit suite | Read-only CLI witness; preserve private entries and distinguish friendly-key round trips. |

**Retirement gate.** Prefer two coherent routine desktop witnesses once all exact lower-layer
replacements are green and mutation-sensitive: (1) save/reopen in WinUI 3, observe both stores,
then exercise the real hook in an owned compatible-integrity input fixture; (2) real foreground
switching/owned closure and app/integrity scope. Other independent OS boundaries above cannot
be dropped merely to hit that count. Retire a duplicate row only against its exact shared
production tests; retain every remaining OS/adapter claim in the acceptance ledger and
qualification inventory. A compiled but unexecuted boundary remains unproved. Neither moving
a recipe out of the routine checklist nor excluding legacy scope establishes coverage.

**Explicitly authorized host runs.** Only after human authorization, set
`KEYBOARD_MANAGER_HOST_RUN=1` for this module's two-test harness. This disables
desktop-wide hygiene/all-module seeding and borrows the existing same-session
Runner/Settings without terminating them. Require no borrowed editor/engine/Calculator,
owned fixture HWNDs and identity-bound cleanup, plus exact-byte settings and engine
restoration in an outer controller. `KEYBOARD_MANAGER_HOST_EDITOR` may point to a
private coherent candidate payload: the harness prelaunches/minimizes it and verifies
real Settings activation of that same singleton, not fresh installed launch. Never read
or clear an occupied clipboard; the editor witness uses Ctrl+B hook observations and
ordinary text instead, leaving actual paste in the qualification ledger.
These flags alone are not a safe deployment controller or authorization for other suites.
Report whole test outcomes separately from observed pre-gate assertions and retain all
unproved qualifications; one Windows 11 host run is not the multi-OS/resource matrix.

- General enablement is `enabled["Keyboard Manager"]`. Module `properties.useNewEditor`
  is a raw Boolean, not `.value`; `EditorShortcut` is a hotkey object.
  `activeConfiguration.value` names the profile; reject traversal/separators/non-leaf filenames.
- Engine arrays: `remapKeys.inProcess`, `remapKeysToText.inProcess`,
  `remapShortcuts.global/appSpecific`, `remapShortcutsToText.global/appSpecific`.
  Key identifiers are serialized VK strings. Single-key `remapKeys.inProcess` performs an exact
  `vkCode` lookup in `HandleSingleKeyRemapEvent` — use **side-specific modifier VKs** (`162` `VK_LCONTROL`,
  `91` `VK_LWIN`, `164` `VK_LMENU`, `160` `VK_LSHIFT`), not generic `17`/`260` (which only expand in
  `remapShortcuts`). Run-Program entries in `remapShortcuts` require `operationType: 1` (and blank
  Start-in tests must launch a real `.exe` in a temp folder, not a `.cmd` whose `cmd.exe` lives in
  `System32`). `PowerToys.KeyboardManagerEngine.exe` reloads the active profile JSON only when
  `PowerToys_KeyboardManager_Event_Settings` (`Invoke-PtSharedEvent -Name 'KeyboardManager.ReloadSettings'`) is signaled.
- Editor UUID-keyed `ShortcutSettingsDictionary` entries contain `Shortcut`, `Profiles`, `IsActive`.
  `ProfileDictionary`, `ShortcutsByOperationType` and `ActiveProfile` are companion state.
  Disabled editor rows can legitimately be absent from active engine mappings.
- Category lists are `RemappingsListView`, `TextListView`, `ProgramsListView`, `UrlsListView`
  and `DisabledListView`. Match owned trigger/action text and its saved UUID, not ListItem.Name
  (which can be a model type), row index or the first repeated menu button.
- Use `Read-PtSharedFileText`; preserve parse/schema failures. Export only owned synthetic rows.
  Draft, both saved stores and actual TextPattern/ValuePattern output are separate evidence.
  Labels, input return counts and stored VKs do not prove delivery.
- For modifier-first versus action-first release matrices, use `Invoke-PtHeldKeys -Keys`
  with an explicit `-ReleaseOrder` permutation; omitted order releases in reverse.
  The helper releases only accepted key-downs even after failure. Record each order separately.
- Distinguish actual Ctrl+V remaps from text replacement. Builds using `Helpers::SendTextInput`
  emit Unicode input and Shift+Enter directly; text-only cases need no clipboard read/write.
  Clipboard-based builds and actual paste actions still require a [clipboard guard](../guides/clipboard-guard.md).

### Observation rules

Fit owned windows to measured physical work-area geometry before capture. Clipped images
cannot establish full-layout correctness. Exclude private tabs/mappings without hiding the
property tested; images remain candidates until accepted.

For theme coverage, use Windows Settings' `ms-settings:colors` page, not the PowerToys
General theme selector. Target its UIA controls with `-a SystemSettings` (not the outer
`ApplicationFrameHost` HWND, which rejects cross-process UIA invoke) and scope Dark/Light
`ListItem` selection to the open default app mode `ComboBox`. Capture its initial page/window
and app/Windows mode first. If needed, choose Custom to expose the default app mode while
retaining Windows mode. Confirm the editor client surface changed theme before judging caption
glyphs. Capture the same active HWND with the pointer away from caption buttons; inspect glyph
foreground and background together, not just a whole-title-bar brightness statistic.

For direct DSC reads, resolve `PowerToys.DSC.exe` beside the installed Runner and inspect
its actual help. Invoke `get`, `export`, `schema` and `manifest` with
`--resource profile --module KeyboardManager`; supply the just-read JSON to `test` via
`--input`. Keep raw get/export/test data private; record operation exits, resource/schema
identity, content equality and desired-state Boolean. Compare both stores before/after.
The friendly-key round trip remains a separate requirement.

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| WinUI 3 route absent | Check raw mode, module enablement and current Settings page; preserve the original preference. | Different configuration is not missing installed functionality; do not substitute a legacy editor verdict. |
| Saved row but no runtime effect | Verify validation/service availability, `KeyboardManager.ReloadSettings` event signal, side-specific modifier VKs in `remapKeys.inProcess` (`162`/`91`, not generic `17`/`260`), and `operationType: 1` for Run Program entries. | Generic `17`/`260` in `remapKeys`, missing `operationType: 1`, or UI persistence without reload do not prove engine failure. |
| Neither mapped nor ordinary key yields text (or first char corrupted) | Establish ordinary delivery first in an owned foreground `Multiline=$true` observer (`Force-PtForeground`, explicit installed layout, non-printable shortcut trigger such as `Ctrl+F14`). For Windows Terminal (`WindowsTerminal`), verify remapped output via command/marker file rather than UIA ValuePattern. | Do not alter user IME state. Missing terminal ValuePattern or chord/focus races are observer limits, not missing remap support. |
| Fixture cleanup targets closed editor | Remove the fixture while its captured foreground owner lives, or create fixture before editor activation. | Original-run desktop restoration does not erase the failed fixture receipt. |
| Captions or launched app titles differ on non-English Windows | Discover target-local captions and prefer proven AutomationIds. Detect launched shell/UWP targets by process name (e.g. `FeedbackHub` / `PilotHub` for `Win+F`, whose zh-CN title is `反馈中心`) rather than English window titles. | English Settings or checklist titles do not imply English UIA names or UWP window titles. |
| Fixture restored its own layout but terminal changed | Compare the separately captured original foreground layout after final window activation; use the shared guarded layout restore. | A fixture-thread receipt is not a cross-application restoration guarantee. Unknown changes remain conflicts. |
| Held modifier-to-key remap (e.g. `LAlt -> Backspace`) only fires once | Windows `SendInput` does not synthesize hardware HID typematic auto-repeat from a single `KEY_DOWN + Sleep`. Send repeated `KEY_DOWN` events (e.g. 5× at 50–60ms intervals) followed by one `KEY_UP` to emulate a held physical key, then verify character count and zero stuck modifiers (`GetAsyncKeyState`). | A single deletion after one synthetic `KEY_DOWN` + sleep is an input-synthesis limitation, not missing repeat support. |
| Live Windows Dark/Light switch leaves New KBM Editor mid-transition (`avgLum ~135`) | Broadcast `WM_SETTINGCHANGE` (`"ImmersiveColorSet"`) via `SendMessageTimeout(HWND_BROADCAST, 0x001A, ...)` (or toggle through `ms-settings:colors` via `-a SystemSettings`) and allow `>= 1.5s` for the WinUI 3 backdrop/client transition to settle before capturing. | Mid-transition brightness without `ImmersiveColorSet` broadcast/settle is a driver timing error, not broken live theming. |
| Owned New KBM Editor close times out after dropdowns | `PowerToys.KeyboardManagerEditorUI` creates `PopupWindowSiteBridge` sibling HWNDs dynamically during dropdowns and may ignore `WM_CLOSE` alone; register siblings after dismissing popups (immediately before `Stop-PtOwnedProcess`) and fall back to invoking the visible Close button. | Orphaned popup sibling HWNDs or ignored `WM_CLOSE` are WinUI 3 cleanup quirks, not an unresponsive editor. |

## Fixtures and restoration

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Settings snapshot | Before Settings navigation | Run baseline; HWND borrowed | Template Settings adapter | Original identity/page/expansion/scroll/placement/visibility |
| `Get-PtFileSnapshot` stores | Before editor startup/mapping changes | Private original bytes/existence; exact case-owned rows | UI undo/delete, quiescent guarded rollback | Both stores and original settings byte/existence comparisons; runtime undo separately |
| Owned editor activation | Launch/reopen | Declare exact executable before `Invoke-PtOwnedProcessActivation`; register new PID/start/path and sibling HWNDs | `Stop-PtOwnedProcess` with normal tracked close | Owned processes/windows absent; existing editor untouched |
| [Keyboard input observer](../guides/owned-fixtures.md#keyboard-input-observer) | Ordinary key output | Run-owned process/windows; separately capture original foreground with `Get-PtKeyboardLayoutSnapshot` | Normal exit, then guarded `Restore-PtKeyboardLayoutSnapshot` after desktop restoration | Released keys, owned resources absent, original foreground layout freshly matches |
| `New-PtNotepadFixture` | App-specific/document cases | Owned document; borrowed tabs and captured foreground lifetime | Paired removal with explicit owned-edit discard before foreground owner exits | Original tabs/selection/placement; owned tab/file absent |
| Clipboard session | Paste matrix | Declared policy and owned synthetic writes | Keep dependent paste inputs intact until observed; complete the policy in cleanup | Verified disposition without disclosing data |
| App/browser/Shell fixture | Conditional actions | Exact owned tab/window/process and starting state | Scoped normal close and original-state restoration | No owned survivors; unrelated resources unchanged |
| Windows app theme | Theme assertion only | Original app/Windows mode, affected personalization values, Windows Settings page/window and editor mapping state | Restore through Colors UI before closing owned Settings; then restore borrowed windows | Original personalization values/kinds/existence, editor theme/mappings and Settings state; no Settings-only theme substitution |

### Helper boundaries

Use [session safety](../guides/session-safety.md) and the shared recorder/template; independent cleanup
steps have `DependsOn=@()`. Resume with the original persisted plan. IME composition is not preserved.

Declare console/browser companion executable scopes before their first indirect activation,
including hosts started by the keyboard observer. A late scope can otherwise capture an
already-created test helper as borrowed and incorrectly require its survival after cleanup.

File guards require existing originals/expected files. Absence needs bounded quiescent directory
rollback; the module root includes live logs. Preserve lock existence and attributable
`editorSettings.<token>.tmp` sidecars. Snapshots grant no ownership; no blanket overwrite/restart.

### Restoration order

1. Establish the keyboard observer before editor activation and prove ordinary-key delivery.
   At cleanup, release input, cancel drafts, delete owned mappings through UI and observe
   ordinary source-key behavior before claiming runtime restoration.
2. Remove an owned Notepad fixture before its captured foreground owner exits. Put this in
   Ui phase before editor Quiesce, or create the fixture before editor activation.
3. Capture final attributable store post-states, close owned editor writers normally, then
   guarded-restore declared files to the immutable original bytes/existence.
4. Restore explicitly changed enablement/mode through UI and account for startup writes.
   The bounded mapping flow does not require Runner restart.
5. After owned fixture exit, restore borrowed Settings/desktop and complete resource observations.
   Then restore the original foreground layout with `Restore-PtKeyboardLayoutSnapshot` against
   the declared owned post-layout and compare desktop/layout again before sealing the report.
   Use the supported generic recorder lifecycle if template ordering cannot put this last;
   never perform cleanup in the reporting-only callback or after final export.

### Restoration verification

After final writes, compare general/module settings, profile/editor/lock bytes and existence,
owned-resource absence, borrowed UI and input-layout baselines. Log growth is outside mapping-state
equality. Disk equality cannot replace runtime undo. Retain conflicts and private recovery.

## References

- [Editor domain tests](../../../../../src/modules/keyboardmanager/KeyboardManagerEditorUI.UnitTests/EditorDraftSessionTests.cs): shared draft validation, immutable snapshots and canonical accepted commands.
- [Query and selection tests](../../../../../src/modules/keyboardmanager/KeyboardManagerEditorUI.UnitTests/MappingSearchTests.cs): shared projection, modifier/app/text query and selected-ID planning.
- [Real metadata storage tests](../../../../../src/modules/keyboardmanager/KeyboardManagerEditorUI.UnitTests/EditorSettingsStoreTests.cs): isolated files, UUID/profile/index preservation, faults and locks.
- [Real hook and foreground witnesses](../../../../../src/modules/keyboardmanager/Tests/KeyboardManager.UITests/KeyboardManagerBoundaryTests.cs): two nonparameterized integration boundaries, not a container for the old matrices.
- [Complete stable acceptance ledger](../../../../../doc/devdocs/modules/keyboardmanager/layered-coverage.md): all 115 original assertion IDs and their lower-layer versus OS/adapter obligations.
- [Native remapping sequences](../../../../../src/modules/keyboardmanager/KeyboardManagerEngineTest/RemappingSequenceTests.cpp): `RemappingLogicTests::RemappingSequenceTests`, seven discovered methods with 52 internal iterations, not 52 discovered test rows.
- [Editor settings reconciliation tests](../../../../../src/modules/keyboardmanager/KeyboardManagerEditorUI.UnitTests/EditorSettingsReloadTests.cs): `DiffersFromLoadedSettings_ShouldIgnoreTheEditorsOwnEdit`; this is not a real dialog/persistence round trip.
- [Module hook and UIPI design](../../../../../doc/devdocs/modules/keyboardmanager/keyboardmanager.md).
- [Recorder and immutable evidence](../guides/recording-workflow.md)
- [Ownership, Settings and cleanup](../guides/session-safety.md)
- [Input, UIA, files and lifecycle](../guides/helper-workflow.md)
