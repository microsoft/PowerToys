# Workspaces — module verification profile

## Module facts

| Bootstrap fact | Value |
|---|---|
| PT module | `Workspaces` — capture, edit, and relaunch groups of positioned application windows |
| Source | `src\modules\Workspaces\` (`WorkspacesEditor.WinUI`, `WorkspacesLauncherUI.WinUI`, `WorkspacesCLI`) |
| Settings | `%LOCALAPPDATA%\Microsoft\PowerToys\Workspaces\settings.json` |
| Workspace data | `%LOCALAPPDATA%\Microsoft\PowerToys\Workspaces\workspaces.json` |
| Editor | `WinUI3Apps\PowerToys.WorkspacesEditor.exe` · UIA app ID `PowerToys.WorkspacesEditor` · `WinUIDesktopWin32WindowClass` · dynamic titles `"Workspaces Editor"` (list), `"Edit Workspace"` (existing draft), `"Create Workspace"` (post-capture draft) |
| Launcher UI | `WinUI3Apps\PowerToys.WorkspacesLauncherUI.exe` · UIA app ID `PowerToys.WorkspacesLauncherUI` · `WinUIDesktopWin32WindowClass` |
| CLI | `PowerToys.WorkspacesCLI.exe` (`list`, `launch`) |
| Default hotkey | <kbd>Win</kbd> + <kbd>Ctrl</kbd> + <kbd>Backtick (&#96;)</kbd> · `properties.hotkey.value` |
| Named Events | `Workspaces.LaunchEditor` · `Workspaces.Hotkey` |
| Lifecycle | `OnDemand` editor/capture/launcher processes, activated by the runner |
| Last verified | `0.103.3431.0` · 2026-12-11 |

**Assertion inventory**: loaded directly from this module's [release checklist](../release-checklist/workspaces.md) via `Import-PtAssertionInventory`; do not regroup assertions per run.
Run through the common template with the [mandatory resource wiring](../guides/session-safety.md#mandatory-wiring-for-aligned-module-runs);
old report-local bootstraps are not the current run entry.

> **WinUI 3 & `workspaces.json` schema notes:** Starting with the WinUI 3 migration (`#49077`, verified on `0.103.3431.0`), `WorkspacesEditor` and `WorkspacesLauncherUI` ship under `WinUI3Apps\` and expose full UIA ControlView trees (no WPF `RawViewWalker` workaround required). `workspaces.json` stores application entries with keys `"application"` (display name), `"minimized"`, `"maximized"`, `"monitor"` (matching `monitor-configuration[].monitor-number`, not necessarily `1`), and DPI-unaware DIP rectangles (`physical GetWindowRect / (monitor-configuration.dpi / 96)`).

## Entry paths

Choose the entry path that exercises the requested behavior. These are alternatives,
not a fixed execution order.
Before creating fixtures or launching a workspace, establish the ownership and baseline
in [Fixtures and restoration](#fixtures-and-restoration).

### 1. Named Event

Use `Invoke-PtSharedEvent -Name 'Workspaces.LaunchEditor'` to open the editor without
foreground input. Use `Workspaces.Hotkey` only for the downstream hotkey action; use real
SendInput when the shortcut binding itself is under test.

### 2. Settings

Open Settings → Workspaces, dismiss any floating `DismissUpdateActivityButton` banner,
and invoke `WorkspacesLaunchEditorButtonControl`. The shipped button label is **Open editor**.
The enable switch is a `ToggleSwitch` named `Workspaces`. If the SettingsCard rejects
InvokePattern or returns without launching the editor right after navigation, scroll the
whole card into view and retry once with an exact-HWND guarded click on its center. A
partially clipped card can report nonzero bounds without exposing a usable action pattern.

### 3. Quick Access

Inspect the current Quick Access HWND first (show via `Local\PowerToysQuickAccess_<RunnerPid>_Show`
and `Wait-PtShortcutGuideQuickAccess -ModuleName @('Workspaces', '<localized>') -IncludeOffscreen`).
When it exposes a unique Button matching **Workspaces** (e.g., localized `工作区` in `zh-CN`),
invoke that real action (falling back to a guarded click if InvokePattern is rejected).
Otherwise use observed keyboard focus order; do not assume a fixed number of Tab presses,
since the enabled-module set changes the list.

### 4. Workspace card, desktop shortcut and CLI

Invoke a card's **Launch** button, invoke its generated `.lnk`, invoke the corresponding
Command Palette result, or run `PowerToys.WorkspacesCLI.exe launch (--id <GUID> | --name <NAME>)`.
Use the editor's Launch button when validating the **Last launched** timestamp.

## UI state-transition map

Read this as a state-to-actions index, not a fixed test sequence. Find the current state,
then choose a row whose trigger and condition apply. Each row has one destination;
the landmarks identify that surface, not whether the test passed. Editor and launcher
windows can coexist: these are surface-scoped states, not one global process state.
`Editor closed` and `Launcher closed` refer only to their respective tracked windows.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Editor closed | Select an authorized editor entry path from the section above | Workspace list | Editor HWND (`"Workspaces Editor"`) with `AppTitleBar` > `SearchBox`, `NewProjectButton`, `WorkspaceSortComboBox`, and `WorkspacesItemsControl` cards or `EmptyStateText` |
| Workspace list | `NewProjectButton` | Snapshot Creator (new workspace) | `"Snapshot Creator"` (`SnapshotButton` / `CancelButton`) plus four 6px `"WinUI Desktop"` edge-border windows per monitor; editor minimized |
| Workspace list | Click target `WorkspaceItem` card body (not **Launch**) or submit a `SearchBox` suggestion | Editing draft | Editor HWND (`"Edit Workspace"`) with `AppTitleBar` > `PART_BackButton`, `SaveButton`, `DeleteWorkspaceButton`, `EditNameTextBox`, `WorkspacePreviewImage`, and `CapturedAppList` |
| Workspace list | Target card's **Launch**; no launch already in progress | Launcher UI | Separate `PowerToys.WorkspacesLauncherUI` `StatusWindow` (`AppTitleBar` `"Your workspace is launching. Waiting on ..."`) with `LaunchProgress_<App>`/`LaunchState_<App>`, `DismissButton`, and `CancelButton` |
| Snapshot Creator (new workspace) | `SnapshotButton`; capture returns a draft | Editing draft | Editor restored with title `"Create Workspace"`, draft name (`EditNameTextBox`), `CapturedAppList`, and `WorkspacePreviewImage` |
| Snapshot Creator (new workspace) | Dialog `CancelButton` or close | Workspace list | Capture dialog and edge-border windows gone; originating list page visible again |
| Editing draft | `SaveButton`, when enabled | Workspace list | Editor HWND (`"Workspaces Editor"`) with list/search/create controls |
| Editing draft | `AppTitleBar` > `PART_BackButton` | Workspace list | Discards unsaved edits and returns to `"Workspaces Editor"`; reaching the list alone does not distinguish Save from Back |
| Editing draft | `DeleteWorkspaceButton` → confirm `PrimaryButton` (`"Remove"`) in `"Are you sure?"` `ContentDialog` | Workspace list | Workspace removed from list and `workspaces.json`; `CloseButton` (`"Cancel"`) keeps the editing draft open |
| Editing draft | `LaunchEditButton` | Launch & edit pending | Tracked native launcher operation; do not assume the capture dialog is ready yet |
| Editing draft | `RevertButton`, when enabled after recapture | Editing draft | Editor/preview stay open; availability of Revert is read from the current draft |
| Launch & edit pending | Native launcher process finishes | Snapshot Creator (recapture) | `"Snapshot Creator"` dialog and edge-border overlays; editor minimized with its draft retained |
| Snapshot Creator (recapture) | `SnapshotButton`; capture returns a draft | Editing draft | Editor's `CapturedAppList` and `WorkspacePreviewImage`; enabled `RevertButton` |
| Snapshot Creator (recapture) | Dialog `CancelButton` or close | Editing draft | Capture surfaces gone; originating editing page visible again |
| Launcher closed | Owned workspace `.lnk`, CLI `launch`, or actual Command Palette workspace command | Launcher UI | Tracked `StatusWindow`; the editor need not be open |
| Launcher UI | Its `CancelButton` (sends IPC `"cancel"`) | Launcher closed | Tracked status window gone; inspect application/launch results separately |
| Launcher UI | Its `DismissButton` (closes the status window only) | Launcher closed | Same absent status window; this is not proof that pending launch work stopped |
| Launcher UI | Native launch operation completes and cleans up its UI | Launcher closed | Tracked status window gone; disappearance is not proof of a successful layout |

`Editing draft` includes new (`"Create Workspace"`), existing (`"Edit Workspace"`) and recaptured
projects; the available controls determine the applicable branch. Snapshot cancellation restores
the originating page, so cancelling recapture must not be treated as a return to the workspace
list. For Launch & edit, wait for the native launch operation, not merely dismissal of its status
window. Capture/launch failures do not authorize forcing the listed destination.

Use the [interaction index](#control-locator-and-interaction-index) for exact scoped
operations and the checklist and [How to observe the results](#how-to-observe-the-results)
for saved data, discarded changes, shortcuts and actual application layout. Restoration
verification belongs to [Fixtures and restoration](#fixtures-and-restoration), not the
product UI map.

## Control locator and interaction index

The first column identifies the control for a human; English names are examples, not
locale-independent selectors. Use the state-transition map to reach the required page, then
scope each lookup to the current window and page. The AutomationIds below are control
identifiers, not input values; match them with the stated control type in a fresh UIA tree
and match names in the active UI language. `>` describes a scoped search, not executable CSS
or a guaranteed direct-child relationship. Application expanders use the app name as their
name/ID, which can repeat: disambiguate the intended instance using the exposed repeat label
and the owned fixture, not the first matching row. Re-discover after navigation, removal or
reordering. Test inputs and expected results come from the checklist.

**Workspaces Editor — Workspace list.** Resolve controls in the exact editor HWND
(`"Workspaces Editor"`) on the main workspace list view.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Search workspaces (`AutoSuggestBox`) | Editor HWND > `AppTitleBar` > `Group` `AutomationId=SearchBox` > `ControlType=Edit`, `AutomationId=TextBox` (Name `"Search workspaces"`). | Use `winapp ui set-value TextBox "<query>" -w <EditorHwnd>` (avoid raw coordinate clicks + `SendKeys` inside the custom `AppTitleBar`, which easily misses focus). Matches workspace names or app names into a separate `PopupHost` (`Microsoft.UI.Content.PopupWindowSiteBridge`) > `Window` (`AutomationId=SuggestionsPopup`) > `List` (**`AutomationId=SuggestionsList`**, UIA `Name` is empty `""`) > `ListItem`; does **not** filter `WorkspacesItemsControl` cards in-place. Query `PopupHost` HWND directly (querying `MainWindow` root duplicates `ListItem`s). Submitting a suggestion opens its Editing page. |
| Create Workspace | Editor HWND > `Button`, `AutomationId=NewProjectButton` (Name `"Create Workspace"`). | Supports `InvokePattern`; minimizes the editor and opens `"Snapshot Creator"`. |
| Sort by | Editor HWND > `Button`, `AutomationId=WorkspaceSortComboBox` (Name `"Sort by"`) → `PopupHost` > `Menu` > `MenuItem` (`RadioMenuFlyoutItem`: `"Last launched"`, `"Created"`, `"Name"`). | Invoke `WorkspaceSortComboBox` to open its `MenuFlyout`, then click the resolved `MenuItem`'s bounding rectangle (or use `TogglePattern`); do not rely solely on `InvokePattern` on `RadioMenuFlyoutItem`. |
| Workspace card (`SettingsCard`) | Editor HWND > `ItemsRepeater` `AutomationId=WorkspacesItemsControl` > `ControlType=Button`, `AutomationId=WorkspaceItem`, `Name="{WorkspaceName}"`. | `SettingsCard` does **not** expose `InvokePattern`. Scroll into view and click its header `Text` / left side of the card body (away from **Launch**) or use `focus + Enter` to open `"Edit Workspace"`. Card **More** overflow menu was removed in WinUI 3. |
| Launch workspace | Target `WorkspaceItem` > child `Button` named `"Launch"`. | Supports `InvokePattern`; starts native launcher and opens `WorkspacesLauncherUI`. |

**Workspaces Editor — Editing page.** Resolve controls in the exact editor HWND
(`"Edit Workspace"` or `"Create Workspace"`). An **application row** means the intended app
entry in `CapturedAppList`, not the first matching control anywhere in the window. Scroll
that row into view and expand it before editing its launch properties.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Back / Discard edits | Editor HWND > `AppTitleBar` > `Button`, `AutomationId=PART_BackButton` (Name `"Back"`). | Supports `InvokePattern`; replaces the removed WPF `CancelButton` and **Workspaces** breadcrumb, discarding unsaved edits and returning to `"Workspaces Editor"`. |
| Save workspace | Editor HWND > `Button`, `AutomationId=SaveButton` (Name `"Save"`). | Supports `InvokePattern` when enabled (`CanSaveDraft`); wait for `NewProjectButton` on the list view before closing the editor. |
| Delete workspace | Editor HWND > `Button`, `AutomationId=DeleteWorkspaceButton` (Name `"Delete workspace"`) → `Window "Are you sure?"` > `Button` `PrimaryButton` (`"Remove"`) / `CloseButton` (`"Cancel"`). | Replaces legacy card More → Remove. Invoking `DeleteWorkspaceButton` opens a confirmation `ContentDialog`; invoke `PrimaryButton` to delete and return to the list. |
| Launch & edit / Revert / Missing-monitor recapture | Editor HWND > `Button`: `LaunchEditButton`, `RevertButton`, `RecaptureCurrentLayoutButton`. | `LaunchEditButton` runs the saved workspace then opens Snapshot Creator; `RevertButton` enables after recapture; `RecaptureCurrentLayoutButton` appears inside the unresolved-monitor `InfoBar`. |
| Workspace name & preview | Editor HWND > `Edit`, `AutomationId=EditNameTextBox`; `Image`, `AutomationId=WorkspacePreviewImage`. | Set workspace name through `ValuePattern`; Save commits the rename and updates any desktop `.lnk`. |
| Create desktop shortcut | Editor HWND > `CheckBox`, `AutomationId=CreateShortcutCheckBox` (Name `"Create desktop shortcut"`). | Check `ToggleState` and toggle only when different; Save applies the draft. |
| Move existing windows | Editor HWND > `CheckBox`, `AutomationId=MoveExistingWindowsCheckBox` (Name `"Move existing windows"`). | Check `ToggleState`, set desired state, and Save before launching. |
| Application row expander | `ItemsRepeater` `AutomationId=CapturedAppList` > `Group` (`AutomationId="<AppName>"`, `Name="<AppName>"`) > child `Button` (`Name="<AppName>"`). | Supports `ExpandCollapsePattern` directly in UIA ControlView. Expand the target row to expose all launch properties below. |
| Remove / Add back application | Editing page > sibling `Button`, `AutomationId=ToggleApplicationInclusionButton`, `Name="Remove <AppName>"` or `"Add back <AppName>"`. | Located beside the row's `SettingsExpander` (not nested inside it). Accessible Name reflects current inclusion state (`"Remove ..."` vs `"Add back ..."`). |
| Launch as Admin | Expanded target application row > `CheckBox`, `AutomationId=LaunchAsAdminCheckBox` (Name `"Launch as Admin"`). | Read `ToggleState` and toggle only when different. Respect `IsEnabled`; an actual elevated launch still requires applicable authorization. |
| Application CLI arguments | Expanded target application row > `ControlType=Edit`, `AutomationId=CommandLineTextBox`. | Set the requested argument string through `ValuePattern`. `TextChanged` updates the draft; use Save for persistence. |
| Application window state | Expanded target application row > `ComboBox`, `AutomationId=WindowPositionComboBox` (**Custom**, **Maximized**, **Minimized**). | Expand via `ExpandCollapsePattern` and select the realized `ListItem` via `SelectionItemPattern` (or click its bounds). Re-resolve the row if monitor/minimized grouping changes. |
| Custom window position and size | Expanded target application row with **Custom** selected > row-local `ControlType=Edit`: `LeftTextBox`, `TopTextBox`, `WidthTextBox`, `HeightTextBox`. | Set requested DIP values through `ValuePattern`. Fields collapse/hide (`EditPositionEnabled=false`) when **Maximized** or **Minimized** is selected. |

**Snapshot Creator & Launcher UI.** Resolve controls in their respective WinUI 3 windows.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Snapshot Capture / Cancel | `"Snapshot Creator"` HWND > `Button` `AutomationId=SnapshotButton` (`"Capture"`) / `AutomationId=CancelButton` (`"Cancel"`). | Supports `InvokePattern`. Four 6px `"WinUI Desktop"` edge-border windows frame each monitor while open. |
| Launcher per-app status | `PowerToys.WorkspacesLauncherUI` `StatusWindow` > `Group` `"<AppName>"` > `ProgressBar` `AutomationId="LaunchProgress_<AppName>"` (in progress) or `FontIcon`/`TextBlock` `AutomationId="LaunchState_<AppName>"` (final state, `Name` = state description). | Exposed directly in ControlView. Poll immediately after triggering launch; window closes automatically after completion. |
| Launcher Dismiss / Cancel | `PowerToys.WorkspacesLauncherUI` `StatusWindow` > `Button` `AutomationId=DismissButton` (`"Dismiss"`) / `AutomationId=CancelButton` (`"Cancel launch"`). | `DismissButton` closes only the status UI while launch continues; `CancelButton` sends IPC `"cancel"` and waits for `"cancel-accepted"` before closing. |

**External theme surfaces.** Track Windows theme fixtures separately from the Workspaces
Editor and Launcher HWNDs.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Windows app theme / high contrast | Authorized Windows app-theme/high-contrast fixture > external Windows theme controls (not a Workspaces-local selector). | Capture the original Windows setting, change it through the authorized fixture, and follow the checklist's live-update or reopen path. Restore afterward; do not substitute reopening for a live-update assertion. |

## How to observe the results

### Layered coverage and assertion migration

Use the smallest trustworthy layer, then observe the remaining desktop boundary.
`E` below means `WorkspacesEditor.UnitTests`, `L` means `WorkspacesLauncherUI.UnitTests`,
`N` means `WorkspacesLib.UnitTests`, `C` means `WorkspacesCsharpLibrary.UnitTests`, and
`S` means `Settings.UI.UnitTests` (`ViewModelTests.Workspaces`). Test names are exact
methods, not claims that a test has run. The routine release checklist holds **2 desktop
smoke scenarios / 5 assertions** (`WS-SMOKE-CAPTURE-RELAUNCH` and `WS-SMOKE-REUSE`);
targeted OS/hardware checks (elevated capture/launch, non-default browser-profile PWA,
mixed-DPI/multi-monitor topology, and Windows themes) remain tracked in the table below
where Windows is part of the claim.

| Scenario/assertion ID | Scenario | UIA path (window > parent > control) or native observable | Optional headless command/test | Expected observation / when live is required |
|---|---|---|---|---|
| WS01.settings-entry; WS02.quick-access | Editor entry | Settings > Workspaces > `WorkspacesLaunchEditorButtonControl`; runner Quick Access HWND > actual Workspaces button > Editor HWND | S: `Workspaces.LaunchEditorCommandSendsLaunchEditorActionIpc` | Settings ViewModel IPC is headless; Settings launch is exercised by `WS-SMOKE-CAPTURE-RELAUNCH`, while Quick Access entry remains a targeted live check. |
| WS03.default-binding; WS04.new-binding; WS04.old-binding | Physical shortcut registration | Settings > activation shortcut; actual chord > editor HWND | S: `Workspaces.HotkeyPersistsSendsIpcAndResetsNullToDefault` | Hotkey persistence/default reset/IPC are headless; Runner chord dispatch/gating is covered by enabled `DisabledModuleRejectsShortcutUntilReenabled`, while live chord rebinding remains a targeted live check. |
| WS05.disabled-settings; WS05.disabled-chord; WS05.disabled-quick-access; WS05.reenabled | Enable/disable lifecycle | Settings > Workspaces switch/launch action; Quick Access; real chord | S: `Workspaces.IsEnabledTogglesGeneralSettingsAndSendsIpc` | ViewModel enable/disable IPC is headless; runtime hotkey gating/recovery remains in `DisabledModuleRejectsShortcutUntilReenabled`. |
| WS07.capture-time; WS07.geometry; WS07.states; WS07.saved-card | Capture/save smoke, first half | Snapshot Creator > `SnapshotButton`; Editor > `CapturedAppList`, row-local geometry/state, `WorkspacePreviewImage`, `SaveButton`; list > `WorkspaceItem` | E: `WorkspaceEditSessionTests.LaunchAndEditUsesCurrentApplicationIdsAndArguments` covers draft/capture identity handoff only | Native enumeration includes the late fixture once, geometry/states match actual owned windows, preview/icons render, Save returns to one correct card. A fake capture is not enumeration proof. |
| WS08.nonelevated-capture; WS08.elevated-capture | Elevated capture visibility | Actual fixture token integrity and capture app list | — | Run both authorized integrity levels; a stored elevated flag alone is insufficient. |
| WS09.cancel-capture | Capture cancellation | Snapshot Creator > `CancelButton` > list; exact file bytes | E: `WorkspaceEditSessionTests.CancelSnapshot_ClosesSnapshotWindowBeforeRestoringMainWindowAndAllowsReentry`; `CancelledOrFailedNewCaptureRefreshesDeferredOverview` | Headless tests cover ordering/state cleanup. Real capture surfaces must close and storage remain unchanged. |
| WS10.mixed-dpi-overlays | Capture border scaling | Each actual monitor's physical bounds versus overlay HWND bounds/pixels | — | Two displays with different DPI; a synthetic monitor model cannot prove overlay alignment. |
| WS11.name-search; WS11.app-search; WS11.clear-search | Search suggestions, not in-place card filtering | Editor > `AppTitleBar` > `SearchBox` > `TextBox`; PopupHost > `SuggestionsPopup` > `SuggestionsList`; submit > editing page | E: `EditorViewModelSearchAndFilterTests.SearchWorkspaces_SuggestionsMatchOnceInNameOrderWithoutChangingCards`; `SearchWorkspaces_EmptyOrWhitespaceQuery_ReturnsEmpty`; `SearchWorkspaces_NullAppNameOrNullApplications_DoesNotThrowAndMatchesByOtherFields` | Tests prove case-insensitive name/app substring matching, unique alphabetical suggestions, no-match/empty and no card mutation. Live still proves popup population, submit-to-edit and dismissal; old `SearchTerm` card-filter tests alone are not replacements. |
| WS12.sort-launch; WS12.sort-created; WS12.sort-name; WS12.sort-reopen | Sorting and selected-mode persistence | Editor > `WorkspaceSortComboBox` > menu choices; list cards; module JSON `properties.sortby` | E: `EditorViewModelSortTests.Sort_ByLastViewed_ReturnsMostRecentFirst`, `Sort_ByCreated_ReturnsNewestFirst`, `Sort_ByName_ReturnsAlphabeticalOrder`; `WorkspaceEditorStorageTests.SortSelectionRoundTripsThroughSettingsAndANewViewModel` (all three rows) | Algorithms and serialized choice/new-view-model order are headless. Keep the actual menu selection and process-reopen binding check live; the test's settings callback is an isolated file sink, not the production settings path or a real editor restart. |
| WS13.remove-ui; WS13.remove-data | Delete only the selected workspace | Editor > `DeleteWorkspaceButton` > Are you sure? > `PrimaryButton`; saved record IDs | E: `WorkspaceEditorStorageTests.DeleteProjectRemovesOnlyTheSelectedWorkspaceAndPreservesPeers`; C: `WorkspaceWriteTests.StaleUpdatesAndDeletesNeverOverwriteAnotherEditorsChanges` | Exact target deletion and peer byte preservation are headless; confirmation dialog UI wiring remains targeted live troubleshooting. |
| WS15.card-edit (scenario WS14) | Card navigation | Editor > `WorkspacesItemsControl` > target `WorkspaceItem` body, not Launch | — | Correct workspace name and apps on the editing page; retain the historical assertion ID. |
| WS16.resizing; WS16.scrolling | List layout | Editor bounds > cards, Launch actions and scroll viewport | — | Observe wide/narrow rendered layouts with enough cards to scroll. XAML shape alone is not clipping proof. |
| WS17.remove-app; WS18.add-back | Inclusion/restore | Editor > target app > `ToggleApplicationInclusionButton`; monitor group and preview | E: `ApplicationModelTests.SwitchDeletion_DoubleToggle_ReturnsToOriginal`; `WorkspaceDraftModelRegressionTests.Recapture_AlreadyExcludedWindowStaysOutOfTheSavedWorkspace` | Model inclusion is headless; visible preview, original grouping/property restoration and unchanged peer still require live observation. |
| WS19.minimized; WS19.maximized; WS19.reopen (migrated) | Window state and hidden dimensions | Editor > target row > `WindowPositionComboBox`, position fields, preview; stored flags | E: `WorkspaceDraftModelRegressionTests.CanBeSaved_AllowsHiddenNonPositiveDimensionsWhenMaximizedOrMinimized`, `CanBeSaved_StorageLoadedMaximizedAndMinimizedZeroPositionAppsAreValidUnlessMonitorMissing`, `MainViewModel_CanSaveDraftAndCanLaunchAndEditTrackHiddenZeroPositionToggle`; `WorkspaceEditorStorageTests.SaveOrBackThenReopenUsesOnlyCommittedDraftProperties` | Existing tests already cover Custom invalid dimensions versus hidden max/min dimensions and validity notifications; do not duplicate them. Six file-roundtrip rows cover Save/Back and all three states, including simultaneous min/max apps. Live retains actual fields and rendered preview. |
| WS20.admin-on; WS20.admin-off | Real elevation/arrangement | Editor > `LaunchAsAdminCheckBox`; actual process token and HWND placement | — | UAC-approved elevated launch and later non-elevated launch both require an authorized desktop; JSON booleans are not token evidence. |
| WS21.arguments-saved (migrated); WS21.arguments-applied | Win32 arguments | Editor > row > `CommandLineTextBox` > Save; actual process and unique owned target file/folder | E: `WorkspaceEditorStorageTests.SaveOrBackThenReopenUsesOnlyCommittedDraftProperties` | Quoted-argument persistence/discard is headless. The real application must receive/apply the target argument live. CLI parser success is not application activation. |
| WS22.preview; WS22.reopen (migrated); WS22.launch-rectangle | Custom geometry, capture/save smoke second half | Editor > row-local Left/Top/Width/Height > preview > Save > card Launch; saved DIP values versus observed HWND rectangle/DPI | E: `WorkspaceEditorStorageTests.SaveOrBackThenReopenUsesOnlyCommittedDraftProperties` | File test proves non-zero/negative coordinate roundtrip, not pixels or real placement. Continue WS07's same saved capture through launch, record frame tolerance and monitor identity, and measure actual windows. |
| WS23.save (migrated); WS24.cancel-edit | Commit versus discard | Editor > `SaveButton` or `AppTitleBar` > `PART_BackButton`; reloaded file | E: `WorkspaceEditorStorageTests.SaveOrBackThenReopenUsesOnlyCommittedDraftProperties`; `ReadRetryPreservesDraftAndExplicitDiscardReopensTheLatestVersion` | Save persists rename/properties/history and preserves peer; Back writes no bytes, for all states. WS07 retains Save-to-list; WS24 retains actual Back-to-list/reopen wiring. Conflict read retry must not silently discard a draft. |
| Draft/conflict desktop methods (no original checklist ID) | Failed load/save, draft validity, and explicit reload | Editor > `ReloadWorkspacesAction`, `DiscardAndReloadWorkspaceAction`, Save/Delete/LaunchEdit affordances | E: `WorkspaceEditorStorageTests.StartupReadFailureOnLockedFileCanBeRetriedWithoutChangingBytes`, `FailedInitialAndSubsequentLoadsCanBeRetriedWithoutAnEmptyWorkspaceMessage`, `ReadRetryPreservesDraftAndExplicitDiscardReopensTheLatestVersion` (save/delete × malformed/exclusively locked file), `DiscardAfterExternalDeletionReturnsToTheUpdatedOverview`, `DiscardAfterAnAddCollisionLoadsTheExistingWorkspace`, `DraftValidityTracksEmptyNameAndMissingMonitorForSaveAndLaunchAndEdit`; `WorkspaceDraftModelRegressionTests.MissingMonitorBlocksSavingUntilTheUnresolvedRowIsExcludedOrRecaptured`; `WorkspaceEditSessionTests.FailedSaveAddAndDeleteRetainTheDraftAndCanBeRetried` | Full locked-file read retry, conflict/discard state chain, empty-name/missing-monitor command eligibility, and byte invariance are proven headlessly with real files; the redundant desktop UITest methods (`WorkspaceEditorDraftActionsTests`, `WorkspaceEditorStorageRecoveryTests`) were removed. |
| WS26.create-shortcut; WS23.rename-shortcut; WS26.invoke-shortcut; WS26.delete-shortcut | Shell shortcut lifecycle | Editor > `CreateShortcutCheckBox`, `EditNameTextBox` > Save; actual `.lnk`, card, Shell activation | E: `WorkspaceShortcutRegressionTests.ShortcutLifecycle_CreateRenameExternalDeleteAndUncheckRoundTrip`, `Rename_PreservesShortcutOwnedBySameNameWorkspace`, `Remove_PreservesForeignShortcutAndIcon` | Real temp-folder `.lnk` creation, rename/obsolete removal, external-delete detection, and uncheck removal are headless; live Shell `.lnk` launch remains targeted troubleshooting. |
| WS27.recapture; WS27.edit-layout | Launch/edit/recapture | Editor > `LaunchEditButton` > actual launcher completion > Snapshot Creator > Capture > draft/Revert; scroll viewport | E: `WorkspaceEditSessionTests.LaunchAndEditUsesCurrentApplicationIdsAndArguments`, `EditsDuringCaptureSurviveAcceptanceAndRevert`, `UnsuccessfulLaunchDoesNotEnterCaptureMode` | Headless identity/retained-edit/outcome tests do not prove real launch/capture enumeration or rendered layout. |
| WS28.reuse-on; WS28.reuse-off | Existing-window smoke | Editor > `MoveExistingWindowsCheckBox` > Save > Launch; exact fixture PID/HWND set and before/after bounds | N: `CliContractTests.FinalArrangerResultRetainsLaunchedAndExistingOutcomes`, `PlacementCalculation_DistanceScorePrefersMatchingStateAndClosestBounds`, `PlacementCalculation_ExistingWindowMatchingRequiresMatchingPwaAppId` | Matching/distance math and result decoding are headless. Live reuse (`WS-SMOKE-REUSE`) starts at measured wrong coordinates: enabled moves the exact original PID/HWND without replacement; disabled leaves the original in place. Retain `MoveExistingWindowsReusesTheOriginalProcessAndWindow` (currently `[Ignore(WinUiMigrationIgnoreReason)]` pending WinUI validation) and `WorkspaceExistingWindowTests.FailedMoveCanRecaptureOnlyItsLiveExistingWindow`. |
| WS29.unpacked; WS29.packaged | Actual app identities and placement | Same saved WS07 capture > card Launch; actual executable/package identity, PID/HWND count, state and monitor | — | Close only owned captured fixtures, launch that saved capture, verify each identity once and actual placement. Seeded JSON launch tests alone do not link capture to relaunch. |
| WS30.launcher-rows; WS30.launcher-states | Per-app outcomes | Launcher StatusWindow > app group > `LaunchProgress_<App>` / `LaunchState_<App>` | L: `UserWorkflowIntegrationTests.UserLaunchesWorkspace_ThreeApps_AllProgressFromWaitingToSuccess`, `UserLaunchesWorkspace_OneAppMissing_FailedShowsRedOthersShowGreen`, `UserCancelsLaunch_MidProgress_PartialAppsShowCanceledState`; N: `CliContractTests.AggregateResultDistinguishesLaunchProgressFromNoProgress`, `TerminalFailureIsNotSuccessfulArrangement`, `RecaptureRequiresAConfirmedLaunchOrPlacement` | IPC/model mapping and aggregate status/exit codes are headless. Live proves native outcomes reach every rendered row; terminal failure/closed status window does not mean placement succeeded. |
| WS31.cancel-launch; WS32.dismiss-launch | Cancel versus dismiss | Launcher > `CancelButton` / `DismissButton`; exact owned process starts after action | — | Cancel stops pending work but preserves started apps; Dismiss only closes UI and work continues. Mock IPC/status tests cannot replace the process boundary. |
| WS33.pwa-profile | Non-default browser profile | Actual PWA executable/identity/profile after capture/relaunch | N: `PwaHelperTests.ChromeQualifiedAndDefaultWindowsResolveTheirOwnInstallations` covers fixture path resolution only | Keep actual non-default-profile PWA activation live; a preserved ID or resolved path is not a launched profile. |
| WS34.packaged-admin; WS35.packaged-arguments | Packaged activation variants | Actual package identity/token and observable argument result | — | Targeted elevation-capable and argument-capable packages; require trusted fixture deployment and real OS activation. |
| WS36.monitor-added; WS37.monitor-removed | Display topology changes | Actual physical display topology and measured window rectangles | N: `CliContractTests.PlacementCalculation_MissingMonitorFallsBackMinimizedToPrimaryWorkArea`, `PlacementCalculation_ConnectedMonitorScalesDpiAndExpandsZeroMaximizedRect` (`WorkspacesLib/PlacementCalculation.h`) | Disconnected-monitor primary fallback, DPI scaling, and zero-rect maximized expansion are headless; physical two-display hotplug remains targeted hardware troubleshooting. |
| WS40.light; WS40.dark; WS40.high-contrast | Theme/rendering | Editor and Launcher HWNDs under each Windows theme | — | Pixels/readability/backdrop require real rendered surfaces; model/XAML tests are not visual sign-off. |

Build each project first with `tools\build\build.ps1 -Platform x64 -Configuration Debug -Path
src\modules\Workspaces\<project>` (restore missing assets with the same script plus
`/t:Restore /p:RestorePackagesConfig=true`). Run the actual produced runners:

```powershell
# From the repository root, after successful builds; each command runs the full indicated suite.
& .\x64\Debug\tests\WorkspacesEditor.Tests\PowerToys.WorkspacesEditor.Tests.exe --report-trx --results-directory <owned-results>
& .\x64\Debug\tests\WorkspacesLauncherUI.Tests\PowerToys.WorkspacesLauncherUI.Tests.exe --report-trx --results-directory <owned-results>
& .\x64\Debug\tests\WorkspacesCsharpLibrary.UnitTests\WorkspacesCsharpLibrary.UnitTests.exe --report-trx --results-directory <owned-results>
& .\Debug\x64\tests\SettingsTests\net11.0-windows10.0.26100.0\Settings.UI.UnitTests.exe --filter "FullyQualifiedName~ViewModelTests.Workspaces" --report-trx --results-directory <owned-results>
& '<VS>\Common7\IDE\CommonExtensions\Microsoft\TestWindow\vstest.console.exe' .\x64\Debug\tests\Workspaces\Workspaces.Lib.UnitTests.dll /Platform:x64 /Logger:trx /ResultsDirectory:<owned-results>
```

The managed projects are Microsoft.Testing.Platform executables; the native project is a
VSTest DLL. Do not substitute `dotnet test`. Leave `WorkspacesCliLiveTests` off for the native
headless run: its opt-in runtime/worker/handoff cases include real desktop operations.
The default native result/argument tests above do not open and arrange Windows applications.

**Desktop execution policy.** The routine release checklist is reduced to **2 standard-user
desktop smoke scenarios / 5 assertions**: capture/save/relaunch (`WS-SMOKE-CAPTURE-RELAUNCH`)
and exact PID/HWND reuse (`WS-SMOKE-REUSE`). In `Workspaces.UITests`, `WorkspacesTests`
(`UITestBase`) is reduced from **34 methods / 47 rows to 4 non-overlapping OS-boundary
tests / 4 rows** — **2 currently active/enabled**
(`DisabledModuleRejectsShortcutUntilReenabled` for Runner keyboard hook + Settings enable/disable IPC,
and `CancelLaunchStopsPendingAppsAndPreservesOpenedWindows` for multi-process Launcher ↔ UI Cancel IPC)
and **2 currently `[Ignore(WinUiMigrationIgnoreReason)]`** pending live WinUI validation
(`CaptureIncludesPackagedUnpackagedAndMinimizedWindows` for capture/save/relaunch + packaged identity,
and `MoveExistingWindowsReusesTheOriginalProcessAndWindow` for exact PID/HWND reuse) —
plus 1 active native fixture (`WorkspaceExistingWindowTests`) and 15 active non-UI harness tests (19 rows). Launcher CLI argument, tagged-draft, and busy/canceled/policy/recapture exit-code mapping (`WorkspacesLib/LauncherContract.h`),
disconnected-monitor/DPI placement math (`WorkspacesLib/PlacementCalculation.h`),
real temp-folder `.lnk` shortcut lifecycle (`WorkspaceShortcutRegressionTests`),
window-placement storage (`MainWindowConstraintTests`), Settings ViewModel IPC/hotkey
(`Settings.UI.UnitTests`), and full editor/launcher logic are verified headlessly in CI.
Targeted OS/hardware checks (elevated capture/launch, non-default browser-profile PWA,
mixed-DPI/multi-monitor topology, and Windows themes) remain tracked in the table above
where Windows is part of the claim. Run live witnesses only in an owned isolated VM or an
explicitly approved isolated session; report blocked matrix/hardware prerequisites without
using the shared user's desktop.

- Reading a changed input confirms the current draft, not persistence or launch behavior.
  Use Save and reopen for persistence checks; launch and observe the application when the
  checklist requires a startup effect.
- Wait for Save to return to `"Workspaces Editor"` (`NewProjectButton`) before closing the
  editor. Before a close-then-hotkey check, also wait for the old editor process to exit. UIA
  Invoke returning is not completion of the queued action; an immediate close can cancel Save,
  and an immediate reopen can race the single-instance check.
- `SearchBox` (`AutoSuggestBox`) matches workspace names or contained application names into
  `PopupHost` > `AutomationId=SuggestionsList` when driven via `winapp ui set-value TextBox`.
  Sorting is saved separately in Workspaces settings (`properties.sortby`); restore the
  original sort choice as well as edited workspace data.
- Persisted values are read from `workspaces.json` (key names: `application`, `minimized`,
  `maximized`, `monitor`, DIP `position`); always restore the original file or delete only
  disposable cards through the UI.
- `temp-workspaces.json` can be consumed/deleted as the editor loads a recapture. If it is
  already gone, save only the uniquely identified run-owned draft and inspect that persisted
  record before reopening it for filtering. Never launch the intermediate capture.
- Native snapshot application IDs can be empty until the editor saves them. Do not use empty
  IDs as an inclusion allowlist. An executable path also identifies every captured instance
  of that app, including user instances. Use unique saved application IDs and independently
  established fixture identity/state when retaining only one instance.
- Screenshots of `WorkspacePreviewImage` provide the most reliable visual read-out for custom,
  maximized, and minimized states.
- `WorkspacesLauncherUI` exposes per-app `LaunchProgress_<AppName>` and `LaunchState_<AppName>`
  nodes directly in UIA ControlView; poll immediately after invoking launch, then inspect again
  after completion.

## Troubleshooting

Preserve the original action and observations. Recovery must be authorized, preserve the
assertion's entry path and have a restoration plan; diagnostic recovery cannot erase an
earlier failure. These rows are diagnostic branches, not automatic verdicts. Apply the
[shared taxonomy](../../SKILL.md#step-3--classification-taxonomy) to the actual prerequisite,
observation or behavior failure, and continue independent eligible checks.

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| `WorkspaceItem` (`SettingsCard`) rejects `InvokePattern` | Expected on WinUI 3 `CommunityToolkit.WinUI.Controls.SettingsCard`. Scroll the card into view and click its header `Text` / left side (away from the `Launch` button) or use `focus + Enter`. | Unsupported `InvokePattern` on `SettingsCard` is a framework control characteristic, not a product defect. |
| `SearchBox` (`AutoSuggestBox`) suggestions appear empty or duplicated | Drive via `winapp ui set-value TextBox "<query>" -w <EditorHwnd>` rather than raw `ClickAt` + `SendKeys` inside the custom `AppTitleBar`. Resolve the separate `PopupHost` HWND and match `AutomationIdProperty = 'SuggestionsList'` (its UIA `NameProperty` is empty `""`); querying `MainWindow` root returns duplicate `ListItem`s. | Empty results from `NameProperty = 'SuggestionsList'` or missed TitleBar clicks are driver/locator errors, not broken search. |
| Post-capture editor window is not matched by title lookup | After Snapshot Capture of a new workspace, `MainWindow` sets its title to `"Create Workspace"` (vs `"Workspaces Editor"` on the list and `"Edit Workspace"` for existing drafts). Include all three titles when matching `PowerToys.WorkspacesEditor` main windows. | Missing a `"Create Workspace"` title is a window-filter bug, not a failed capture. |
| `WorkspaceSortComboBox` `MenuFlyout` item does not activate via `InvokePattern` | `WorkspaceSortComboBox` is a `Button` opening a `PopupHost` `MenuFlyout` of `RadioMenuFlyoutItem` (`MenuItem`) items. Resolve the `PopupHost` HWND directly and invoke/toggle/click the resolved `MenuItem`, then verify the resulting card order. | Separate `PopupHost` or unsupported pattern is a locator/driver issue, not proof that sorting failed. |
| Launched window opens minimized (`IsIconic=true`, `(-32000,-32000)`) despite `minimized: false` | `WindowArranger::moveWindow` compares `app.monitor` against live `MonitorUtils::IdentifyMonitors()` (`\\.\DISPLAY<N>`). On RDP sessions, the live display number is dynamic (e.g., `\\.\DISPLAY49` → `49`), not `1` and not a stale number copied from pre-existing user workspaces (`593`). Any mismatch triggers `launchMinimized = true`. Always take `monitor-configuration` from a freshly captured snapshot on the current session (or parse the trailing integer from `PrimaryScreen.DeviceName`). | Forced minimize from a mismatched synthetic `monitor-number` is a fixture-schema bug, not a placement regression. |
| Seeded `workspaces.json` rows show empty `AppName` or missing-monitor warning | Verify the seeded JSON uses exact WinUI 3 schema keys: `"application"` (not `"name"`), `"minimized"`/`"maximized"` (not `"is-minimized"`/`"is-maximized"`), and `"monitor"` matching the live host's `monitor-configuration[].monitor-number`. | Schema typos in synthetic fixtures cause blank UIA IDs and missing-monitor banners; validate against a real captured record. |
| Recaptured app row appears missing from `CapturedAppList` UIA | Two common causes: (1) `CapturedAppList` is a virtualized `ItemsRepeater` inside a `ScrollViewer` — scroll `0%..100%` to realize offscreen rows (or verify persisted `workspaces.json`), and (2) `WorkspacesSnapshotTool` records packaged AppX apps under their **localized Shell DisplayName** (e.g., `Microsoft.Paint` captures as `画图` on `zh-CN` hosts, not `'Paint'`). Match by `package-full-name`/`application-path` or localized `shell:AppsFolder` name. | Missing UIA match on an offscreen or localized packaged app row is a locator/virtualization issue, not a missed capture. |
| Coordinate fallback clicks at the wrong location | Record current bounds/DPI and the input API's coordinate space. Prefer scoped UIA/selector operations or the [physical-coordinate helpers](../guides/helper-workflow.md#discover-wait-and-invalidate); do not rescale their already-physical coordinates. | DIP sizing and screen-coordinate conversion are different operations. A DPI-unaware fallback needs its own verified conversion; blanket division by the window scale can misroute input. |
| An elevated fixture window is missing from capture | Compare the actual snapshot process and target integrity, window eligibility and snapshot logs. Use elevated capture only for an authorized inclusion variant, then restore original runner integrity. | `SnapshotUtils.GetApps` skips unreadable process paths and warns for an elevated target from a non-elevated snapshotter. Missing rows can have other filter causes; do not elevate to change the context of a non-elevated visibility assertion. |
| Launch & edit captures additional or apparently duplicate apps | Compare exact owned windows and instances with the desktop present at recapture. Close only disposable duplicates when setup permits; use repeat labels/identities to distinguish instances. | Recapture enumerates eligible desktop windows, not only apps belonging to the saved workspace. Do not close user windows or call every additional row a product duplicate. |

## Fixtures and restoration

Use the [shared session contract](../guides/session-safety.md) before mutation: borrow existing
Editor/Settings windows, record owned creations and declare cleanup dependencies. A close/reopen
assertion requires a genuinely owned launch, not replacement of the user's Editor. Preserve
unsupported UI state and unresolved cleanup resources explicitly in this run's report.

Prepare only resources required by the selected assertions. Before mutation, record ownership,
original existence/values and lifetime: **case-owned** or explicitly shared **run-owned**.
Keep the original run baseline across retries. Declare semantic or byte-exact file restoration
up front; restoring defaults or choosing a weaker comparison afterward is not restoration.

### Resource inventory

| Fixture / resource | When needed | Ownership & baseline | Cleanup / restore | Verification |
|---|---|---|---|---|
| Isolated application windows and temp files | Capture, launch, CLI arguments and layout | Owned Notepad/Calculator/Paint/Terminal fixtures with unique titles/arguments; record PID/start time/HWND and exact new paths | Use the fixture tracker below for owned processes/new files; never register a user window or existing file for deletion | Owned windows/processes and new files gone; pre-existing windows retained |
| Disposable PWA profile | Eligible PWA cases | Unique user-data directory and individually attributed process identities; no user's browser profile | Stop the proven owned processes, then remove only the declared disposable data; no process-name or implicit descendant cleanup | Owned profile artifacts gone; unrelated browser processes/data unchanged |
| Workspace cards and `workspaces.json` | Create/edit/remove/launch/recapture | Track workspace IDs, original records and whether each is new; retain the original file and known test-written state | Prefer deleting owned cards through the UI; restore changed pre-existing records/file only within the declared ownership and writer contract | New IDs absent; original workspace data matches the declared baseline |
| Desktop `.lnk` and `WorkspacesIcons\<workspace-id>.ico` | Shortcut creation, rename and removal | Track both paths, original bytes/existence, icon-folder existence and original shortcut choice; reject unplanned name collisions | UI removal deletes both files; reconcile owned rename artifacts and an explicitly owned new empty icon directory afterward | New artifacts absent; pre-existing files/directory restored, including the icon sidecar |
| Settings, enablement and runner state | Settings/sort or authorized lifecycle/elevation cases | Original Workspaces settings, touched general-settings fields, enabled state and runner integrity | Restore touched values and original lifecycle/integrity; do not roll back unrelated general settings | Original values/enablement/integrity observed after the last lifecycle change |
| Windows theme and touched UI state | Theme, positioning or navigation cases | Original theme/high contrast, window identity/page/placement, foreground and pointer | Restore only changed properties; close only owned editor/launcher windows, preserving pre-existing ones | Compare recorded UI/desktop state, not just settings-file hashes |

### Helper boundaries

`scripts/pt-workspaces-fixtures.ps1` tracks disposable processes/files, not the whole module:
`New-PtWorkspacesFixtureSession` starts a tracker; `Start-PtWorkspacesNotepadFixture -Session $fixtures -Workspace $workspace`
uses the [owned Notepad tab](../guides/owned-fixtures.md) and its receipt, never process termination.
`Add-PtWorkspacesFixtureProcess` records PID/start time for other dedicated processes;
`Add-PtWorkspacesFixtureFile` registers an exact **new disposable** path.
The session rejects pre-existing PIDs, and Notepad setup refuses an already-running Notepad.
Resolve packaged-app HWNDs from the actual fixture, not a short-lived launcher PID.

`Stop-PtWorkspacesFixtureSession` closes registered processes, force-terminates matching
survivors and deletes registered files. Check continued ownership before calling it; it is
not safe for a process that has acquired unowned user content. It does not discover a process
tree, restore settings/workspace records or prove full cleanup from its returned counts.
Use a fresh tracker for each declared fixture lifetime.

The [paired snapshot helpers](../guides/helper-workflow.md#pair-snapshots-with-restoration-before-changing-state)
capture files/existence and selected desktop state. `Restore-PtFileSnapshot` itself has no
expected-post-state conflict guard when called without `-ExpectedState`. For existing files,
use the guarded `Restore-PtFileSnapshot -Snapshot $before -ExpectedState $knownPostState`
path after quiescing writers; do not accept an unexplained latest state as owned.
The [directory helper](../guides/directory-snapshots.md) supports conflict-checked
rollback for suitable bounded local roots with explicit owned paths; a snapshot never grants
ownership of the entire Desktop or module directory.

### Restoration order

1. In `finally`, finish/cancel owned capture and launch work before releasing its resources.
   Dismissing Launcher UI alone does not stop the native launch operation. Close owned popups
   and keep any fixture needed to restore foreground/placement alive until that restoration.
2. Reverse UI edits and remove owned workspace cards while the required UI is available.
   Preserve the original shortcut choice for existing workspaces. Include old/new `.lnk`
   names and the `.ico` sidecar when a test renamed or removed a workspace. Shortcut helpers
   can create the icon directory even while removing a link; reconcile its original existence
   after the last such UI operation, not before it.
3. Quiesce the relevant writers before raw file rollback. Check original versus known
   test-written state and restore only declared resources. Stop on unknown changes; do not
   overwrite them with the backup or replace the original baseline with the latest file.
4. Restore original enablement, runner integrity, theme and touched UI state. Account for any
   necessary startup writes, then perform final verification after the last write/restart.
   Release case-owned fixtures after each case; release shared run-owned fixtures at final
   wrap-up, preserving their original baseline throughout.

### Restoration verification

- Owned workspace IDs, temp files, `.lnk` files, `.ico` sidecars and fixture processes are
  gone; original resources retain their recorded existence and required contents/state.
- For a retained workspace, **Create desktop shortcut** matches its original choice, whether
  on or off. For a deleted disposable workspace, verify the card/artifacts are absent rather
  than reopening a nonexistent card or requiring an unconditional off state.
- Settings/workspace data meet the declared semantic or byte-level comparison; original
  runner integrity, enablement, theme and user UI state are restored.
- Record conflicts, retained unowned changes or partial cleanup explicitly. Cleanup counts
  alone do not establish **Baseline restored**.

### Execution notes

Use the window mix required by the case: unpackaged/packaged apps at distinct rectangles,
minimized/maximized windows, or an elevated Win32 fixture only for eligible integrity checks.
Choose resizable Win32 fixtures: `SnapshotUtils.GetApps` excludes non-Steam windows without
a thick frame, so fixed-size dialogs such as Character Map are unsuitable capture fixtures.
For a UWP fixture such as Calculator, resolve the owned CoreWindow's actual top-level
`ApplicationFrameWindow` before maximizing or reading placement. Changing the child
CoreWindow's `showCmd` does not maximize the visible app frame. A frame hosted by a shared
ApplicationFrameHost process requires new-window evidence and window-only ownership; never
adopt or terminate the shared host process.
For classic console fixtures, resolve the client process's actual `ConsoleWindowClass` HWND
rather than assuming the `conhost.exe` launcher owns it. A later workspace launch can delegate
that client to Windows Terminal; inspect the real visible host and saved window state, not a
zero-sized `PseudoConsoleWindow`.
Use unique CLI file paths and enough owned cards/rows for scrolling checks. Do not use the
user's VS Code/browser profile, ODBC dialogs or Control Panel as general fixtures; process
reuse and detached windows make ownership ambiguous. Shared setup is allowed only with an
explicit lifetime and per-case reset; observations and outcomes are never reused.

## References

### Source citations

- `Workspaces.ModuleServices\WorkspaceService.cs` — `LaunchEditorAsync` signals the launch event.
- `WorkspacesEditor.WinUI\Views\MainWindow.xaml` and `.xaml.cs` — `AppTitleBar`, `PART_BackButton`
  (`AppTitleBar_BackRequested`), `SearchBox` (`AutoSuggestBox`, `SearchBox_TextChanged`), dynamic
  titles (`"Workspaces Editor"`, `"Edit Workspace"`, `"Create Workspace"`), and `MicaBackdrop`.
- `WorkspacesEditor.WinUI\Views\MainPage.xaml` and `.xaml.cs` — `NewProjectButton`,
  `WorkspaceSortComboBox` (`Button` + `MenuFlyout` `RadioMenuFlyoutItem`), `WorkspacesItemsControl`,
  `WorkspaceItem` (`SettingsCard`, click body to edit, child `Launch` button), and `EmptyStateText`.
- `WorkspacesEditor.WinUI\Views\SnapshotWindow.xaml` and `OverlayBorder.cs` — `SnapshotButton`,
  `CancelButton`, and four 6px `"WinUI Desktop"` edge-border windows per monitor.
- `WorkspacesEditor.WinUI\Views\WorkspacesEditorPage.xaml` and `.xaml.cs` — `SaveButton`,
  `DeleteWorkspaceButton` (`DeleteWorkspaceButtonClicked` confirmation `ContentDialog`),
  `RevertButton`, `LaunchEditButton`, `RecaptureCurrentLayoutButton`, `WorkspacePreviewImage`,
  `EditNameTextBox`, `CreateShortcutCheckBox`, `MoveExistingWindowsCheckBox`, `CapturedAppList`,
  `appTemplate` (`SettingsExpander` + sibling `ToggleApplicationInclusionButton`,
  `LaunchAsAdminCheckBox`, `CommandLineTextBox`, `WindowPositionComboBox`,
  `LeftTextBox`/`TopTextBox`/`WidthTextBox`/`HeightTextBox`).
- `WorkspacesEditor.WinUI\ViewModels\MainViewModel.cs` — `SearchWorkspaces`, `OrderByIndex`,
  `EnterSnapshotMode`, `CancelSnapshot`, `SnapWorkspaceAsync`, `LaunchAndEdit`, `RevertLaunch`,
  `DeleteProjectById`, `SwitchToMainView`, and save/shortcut lifecycle.
- `WorkspacesLauncherUI.WinUI\Views\StatusWindow.xaml`, `StatusPage.xaml`, `SignatureWarningWindow.xaml`,
  and `Models\AppLaunching.cs` — `LaunchProgress_<Name>`, `LaunchState_<Name>`, `DismissButton`,
  `CancelButton` IPC cancellation, and unverified elevated EXE warning;
  `WorkspacesLauncher\LauncherUIHelper.cpp` — launcher-owned status-window cleanup.
- `WorkspacesCLI\main.cpp` — `PowerToys.WorkspacesCLI.exe` `list` and `launch` commands.
- `WorkspacesSnapshotTool\Resource.resx` `System_Foreground_Elevated` — elevated-app warning;
  `WorkspacesSnapshotTool\SnapshotUtils.cpp` — `GetApps`, window/path filtering and conditional
  elevation warning.
- `WorkspacesCsharpLibrary\Data\WorkspacesStorage.cs` — persisted `workspaces.json` schema.
- `scripts\pt-desktop.ps1` — physical coordinate contracts in `Get-PtNativeWindow` and
  `PtDesktop.SetCursorPos`.
