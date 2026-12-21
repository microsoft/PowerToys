# Environment Variables - module verification profile

## Module facts

| Fact | Value |
|---|---|
| Module / source | `EnvironmentVariables`; `src\modules\EnvironmentVariables\` |
| Executable / UI | `<install>\WinUI3Apps\PowerToys.EnvironmentVariables.exe`; WinUI 3. Resolve install root from the attested Runner/artifact, HWND/PID afresh. |
| Data | `%LOCALAPPDATA%\Microsoft\PowerToys\EnvironmentVariables\settings.json` and `profiles.json`; general enablement in parent `settings.json` |
| Events | `EnvVars.Show` / `EnvVars.ShowAdmin` in `pt-shared-events.ps1`; enabled Runner module required |
| Lifecycle / scope | Single-instance editor; Runner-launched editor watches its Runner PID. Repeated Runner launch foregrounds an existing editor, not a differently elevated instance; a second standalone instance exits. Profiles write User scope; direct System editing is elevation-gated. |
| Version gates | PATH deduplication: #50585. Startup/title fixes: #50027/#50688. Drag/drop #40105 was reverted by #44705; menu ordering remains. |

The [live checklist](../release-checklist/environment-variables.md) covers three standard-user
flows, not the backend suites or elevated System edits. The disabled PATH profile must
stay disabled. Do not apply it, replace the host PATH or displace an active profile.

## Entry paths

Use the [resource plan](../session-safety.md) to preserve borrowed Settings before navigation.
Check the singleton editor's identity, token and existing UI. A second launch can reuse the
same HWND; it proves neither startup nor elevation. Reopen and writer shutdown require a
test-owned editor. Establish [private baselines](#private-baselines) before mutation.

| Flow | Entry | Destination / boundary |
|---|---|---|
| Launch and permissions | Non-elevated Runner, administrator mode off, actual Settings launch card. | Check editor token and User/System control availability. A named event does not test the card. |
| User variable | Expand User; add a unique disposable variable. | Observe the same name in HKCU and Applied after each add, edit and removal. |
| Disabled profile PATH | Create a uniquely named disabled profile and edit its ordered PATH rows. | Commit the outer draft, close/reopen the owned editor, inspect rows and saved text, then remove only that profile. |

## UI state-transition map

Settings and the editor can coexist. `Editor` means the main surface with no modal.
Closing the editor does not disable the module or unapply profiles.

| Current state | Trigger / condition | Next state | State landmarks |
|---|---|---|---|
| Module settings | Enable/disable | Module settings | Toggle and activation group |
| Module settings | Launch; enabled and token available | Editor | Titled editor, User/System groups |
| Editor closed | Supported launch; no existing instance | Editor | New owned process/window |
| Editor | Repeated launch; instance alive | Editor | Same window foreground |
| Editor | Expand User/System | Editor | Group child cards exposed |
| Editor | Permitted default-scope Add | Default draft | Name/Value, Save/Cancel |
| Default draft | Save valid input | Editor | Modal absent |
| Default draft | Cancel | Editor | Modal absent |
| Editor | Exact owned variable menu -> Edit | Variable draft | Edit name/value controls |
| Variable draft | PATH row options | PATH menu | Move/Delete/Insert items |
| PATH menu | Entry operation | Variable draft | List/text editor |
| PATH menu | Dismiss | Variable draft | Menu absent |
| Variable draft | Save valid input | Editor | Modal absent |
| Variable draft | Cancel | Editor | Modal absent |
| Editor | New profile / exact profile menu -> Edit | Profile draft | Name, enabled switch, Add variable |
| Profile draft | Add variable | Profile-variable flyout | New/Existing choices, Add/Cancel |
| Profile-variable flyout | Add eligible input/selection | Profile draft | Flyout closed; outer dialog open |
| Profile-variable flyout | Cancel | Profile draft | Flyout closed; outer dialog open |
| Profile-variable flyout | Dismiss | Profile draft | Flyout closed; outer dialog open |
| Profile draft | Outer Add/Save | Editor | Modal absent |
| Profile draft | Outer Cancel | Editor | Modal absent |
| Editor | Profile enabled switch | Editor | Main controls remain |
| Editor | Owned profile/variable Remove | Delete confirmation | Owned target title, Yes/No |
| Delete confirmation | Yes | Editor | Confirmation absent |
| Delete confirmation | No | Editor | Confirmation absent |
| Delete confirmation | Dismiss | Editor | Confirmation absent |
| Editor | Close owned window | Editor closed | Recorded window/process exits |

## Control locator and interaction index

Use fresh `Get-PtWindowIdentity` targets and [private UI reads](#private-observations).
Match localized names within the exact owner. Re-resolve after scrolling, navigation
or reopen; `x:Name` is a discovery hint and `x:Uid` is not an AutomationId.

**Settings window.** Start on the preserved Settings window. Dependent controls require
module enablement; read toggle state before changing it.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Navigate to Environment Variables | Settings > Search child `Edit`; module result matched by accessible Name/role. | SetValue on Search, then inspect the result and use its supported Invoke/Select pattern. |
| Environment Variables - enable switch | Module settings > card seed `EnvironmentVariablesEnableToggleControlHeaderText` > local `ToggleSwitch`. | Read state, Toggle/Invoke child, and re-observe. |
| Launch as administrator | Enabled Module settings (Settings unelevated) > card seed `EnvironmentVariablesToggleLaunchAdministrator` > local `ToggleSwitch`. | Toggle and read state; observe persistence separately. |
| Launch Environment Variables | Enabled Module settings > card seed `EnvironmentVariablesLaunchButtonControl`. | Try supported Invoke; retain an ineffective attempt before foreground-guarded Click on the current card. Observe editor arrival. In an existing editor, `RestartAsAdministratorButton` appears only when the host permits requesting elevation (human UAC required). |

**Environment Variables editor — main surface.** Resolve controls in the verified editor
HWND (no modal open). Profile and variable rows repeat control IDs, so always scope to the
exact owned SettingsCard or expander before acting.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| User / System group headers | Current editor (collapsed or expanded) > CLI queries `User --root UserVariablesExpander --type Button --class-name Microsoft.UI.Xaml.Controls.Expander` and `System --root SystemVariablesExpander --type Button --class-name Microsoft.UI.Xaml.Controls.Expander` (`User`/`System` are en-US text). | Run read-only `search` with `-w $hwnd --json`; require exactly one result with `hasMore=false`, then use its fresh selector. This identifies the header, not expansion; row inspection and expansion need their own observation. |
| Add default User / System variable | Editor group header (collapsed or expanded) > `type=Button`, `automationId=AddDefaultVariableUserBtn` / `AddDefaultVariableSystemBtn`. | Read `IsEnabled` independently without card expansion; Invoke only the permitted enabled scope and verify the resulting draft. |
| Owned User variable options menu | Expanded User group > exact SettingsCard containing registered owned-name `Text` > `VariableOptionsButton`. | `Open-PtEnvOwnedMenu` uses the journal and resource ID. Use `Invoke-PtEnvMenuAction` on the unique visible enabled item. Never take the first repeated button. |
| New / Edit profile entry | Editor > `NewProfileButton`; or exact profile expander > local `ProfileOptionsButton` > `EditProfileMenuItem`. | Invoke and inspect the intended profile/dialog before editing; discover provider patterns live. |
| Profile enabled switch | Editor > exact profile expander > local `ToggleSwitch`. | Read state, Toggle, and observe registry application separately. |
| Remove variable / Remove profile | Exact variable or profile menu > `RemoveVariableMenuItem` / `RemoveProfileMenuItem`; then confirmation popup > exact owned target title and local Primary/Close button. | Invoke Remove; verify the exact owned title before Yes. No/dismiss is not deletion. |
| Close owned editor | Tracked editor HWND > normal Close. | Wait for the owned identity to exit. Reacquire the new identity on reopen. |

**Default & Variable edit dialogs (including PATH).** Operate only while the matching
modal is open and its target variable has been verified as owned.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Default variable draft fields & actions | Default draft > `DefaultVariableNameTextBox`, `DefaultVariableValueTextBox`; local `PrimaryButton` / `SecondaryButton`. | SetValue, read both fields and commit state, then Save or Cancel. |
| Edit owned variable value | Variable menu > `EditVariableMenuItem` > Variable draft > `EditVariableDialogNameTxtBox` / `EditVariableDialogValueTxtBox`. | Invoke Edit, then call `Set-PtEnvOwnedVariableValue` with HWND/journal/resource ID/value (guards target before input and Save). |
| Rename owned variable | Variable draft > current name `Edit` (both source and destination names registered and collision-checked). | Verify original before input and destination before Save. The value-only helper does not implement rename. |
| PATH entry value & row options | Variable draft for verified PATH owner > row-local `VariableListEntryValueTextBox`, `PathEntryOptionsButton`. | SetValue then move focus for LostFocus commit; re-resolve after each change. |
| PATH entry menu actions | Selected row's PATH menu > `MoveUpPathEntryMenuItem`, `MoveDownPathEntryMenuItem`, `DeletePathEntryMenuItem`, `InsertBeforePathEntryMenuItem`, `InsertAfterPathEntryMenuItem`. | Invoke the intended item; outer Save commits. Do not assume drag/drop. |
| Remove duplicate PATH entries | Variable draft (included build, PATH owner) > `RemoveDuplicatePathEntriesButton`. | Discover availability, Invoke, then Save or Cancel separately. |

**Profile draft dialog & Profile-variable flyout.** Adding or canceling a variable inside
the flyout closes only the flyout; the outer profile dialog must still be committed or canceled.

| Control (English label / purpose) | Scoped UIA locator | Interaction / commit behavior |
|---|---|---|
| Profile draft fields & outer actions | Profile draft > `ProfileNameTextBox`, `ProfileEnabledToggle`; local Primary/Secondary buttons. | SetValue/Toggle; outer Add/Save commits, outer Cancel discards. |
| Add profile variable & mode switch | Profile draft > `AddProfileVariableButton` > flyout New/Existing segmented choices. | Invoke; inspect the current flyout and Select/Invoke the desired segment. |
| Profile-variable flyout fields & actions | Profile-variable flyout > source seeds `AddNewVariableName`, `AddNewVariableValue`, `ConfirmAddVariableBtn`, `CancelAddVariableBtn`; exact owned Existing-list row. | Discover current IDs/patterns; SetValue or Select owned entry, then Add/Cancel. Outer profile commit remains required. |

### Reusable UI adapters

Use `scripts\pt-environment-variables-ui.ps1` inside a recorded step. `Resolve-PtEnvUiRow`
requires a unique match under the correct scope. Match variable names case-insensitively,
but profile names exactly. For a profile menu use `Open-PtEnvOwnedMenu -OwnedProfileName`
only after establishing ownership of that profile.

Use `Read-PtEnvDraft` and `Set-PtEnvDraftField` with the current target, draft kind and
expected name. For Add start with an empty name; use the actual name read back thereafter.
Check ValuePattern text and commit availability after validation settles; an accessible
label is not an empty value. `Complete-PtEnvDraft` rechecks the target before Commit or
Cancel. Close the inner flyout before completing the outer draft. Cancel any mismatch.

## How to observe the results

- General `enabled.EnvironmentVariables` is boolean; module
  `properties.LaunchAdministrator.value` is serialized through `BoolPropertyJsonConverter`.
  Confirm shape on target; a missing/read-error field is not false. No JSON writes instead
  of Settings interaction.
- `profiles.json` is an array: `Id`, `Name`, `IsEnabled`, `Variables`, variable `Name`/`Values`.
  Async profile Save and registry application settle independently; poll boundedly rather
  than repeating Toggle.
- Read `HKCU\Environment` and
  `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment` with
  `DoNotExpandEnvironmentNames`, preserving kind. Inherited process environment is not
  fresh storage evidence or a raw rollback baseline.
- Use `Read-PtEnvAppliedVariable` for the adjacent name/value TextBlock pair in
  `AppliedVariablesScrollViewer`. `Compare-PtEnvUiValue` compares against an independent
  expectation. Missing siblings or ambiguous names are not absence. Applied may expand
  `%NAME%` while storage retains it; do not substitute registry data for visible rows.
- For disabled PATH edits, move focus off each row before Save. Compare the ordered
  rows and raw saved text in `profiles.json` again after reopening. Confirm the same
  profile ID disappears from both storage and UI after removal.

### Private observations

Keep `Read-PtEnvPrivateTree`, draft text, Applied values and raw errors in private memory.
`Invoke-PtWinApp -SkipRecording` is only for sensitive reads inside an outer recorded step
that records the operation and sanitized result or error. Use `ConvertTo-PtEnvSafeUiInventory`
with independently approved static labels, IDs and synthetic names, never the observed
environment as an allowlist. Output only safe comparisons, not raw PATH/TMP or journal data.

An automation dialog can cover the entire dimmed editor. Capture only verified synthetic
child bounds, never the full panel. For separately requested native comparisons use
`Read-PtEnvNativeVariable` on an owned `#32770` dialog and its dedicated creation receipt.
Read full values or ordered entries privately; a clipped name is not identity. Cancel
owned child dialogs before the parent. Native comparisons are not routine checklist steps.

## Troubleshooting

| Symptom / condition | Diagnose / recover | Interpretation boundary |
|---|---|---|
| Settings Invoke produces no editor | Inspect launch card/state/process; record foreground-guarded Click separately. | Event fallback cannot prove Settings launch. |
| Settings Click succeeds but no editor appears | Check for a Settings update notification covering the launch card; dismiss that notification through UI, then retry the unobstructed card. | A successful injected click does not prove the launch handler received it. |
| Enabled but activation controls stale | Preserve observation, navigate away/back, re-inspect. | UI refresh differs from persistence/Runner behavior. |
| Ambiguous row / mismatched edit name | Exact card ancestry plus pre-input/pre-save guard; Cancel mismatch. | Repeated ID is not unique; unowned write is a driver incident. |
| A persisted owned profile is missing from the scoped row resolver | Privately check whether its expander is offscreen. Reveal the left profile/default-variable viewport (the ScrollPattern containing `UserVariablesExpander`, not `AppliedVariablesScrollViewer`), then take a fresh tree before resolving the row/menu. | The profile resolver requires a visible owner; zero matches after scrolling elsewhere does not prove deletion. Never expand a hidden group merely to bypass the visibility guard. |
| Existing-variable segment has no Invoke/Selection pattern | Retain the failed Invoke, foreground-guard the exact editor HWND, click `AddExistingVariableSegmentedItem`, then independently observe `ExistingVariablesListView`. | A visible ListItem is not necessarily programmatically selectable. |
| A case ends with a profile dialog or variable flyout open | Cancel the owned inner flyout and outer draft, then verify the main `NewProfileButton` is available before another case starts. | Do not drive a background Add control or treat a subsequent modal-state error as an independent product failure. |
| Delete confirmation cannot be found by XAML class name | The live provider can expose it as a `Window` with class `Popup`, named by the exact owned target. Resolve Yes/No inside that popup and await its complete structure without repeating the gesture. | `ContentDialog` and an invented dialog AutomationId are not reliable live selectors. |
| A repeated Remove menu ID selects a hidden or stale item | After opening the exact owned row's menu, select the unique visible, enabled MenuItem by runtime identity before invoking it. | A flat AutomationId lookup can include cached menus from other rows. |
| PATH's named ItemsControl has no automation peer | Inspect the actual ScrollViewer children; pair each `VariableListEntryValueTextBox` with its adjacent `PathEntryOptionsButton`. Read empty entries through ValuePattern. | Do not require `EditVariableValuesList` to exist as an AutomationId or select a repeated row button globally. |
| Native list-row Invoke returns successfully but no Edit dialog opens | The native provider can implement Invoke as selection only. Use the reader's foreground-guarded double-click on the exact scoped row, then observe a new owned Edit dialog and Cancel it after reading. | A selected row or a successful Invoke is not proof that an editor opened. |
| Expected confirmation disappears or its tree is missing | Check the recorded editor PID/start time and HWND before another inspection. Correlate Application Error/Windows Error Reporting events, retaining timestamp, PID, faulting module and exception code. | A terminated editor is not merely a missing selector; recover explicitly as Diagnostic and preserve the originating Normal evidence. |
| Edited name lacks raw baseline | Stop mutations, retain journal; recover from known original raw value/type. | Inherited expanded-value equality cannot establish restoration. |
| Absent profiles file becomes `[]` | Confirm the editor created exactly that array during the owned edit and exclude intervening writers. Seal the owned change, then restore absence after exit. | `EditVariable` also saves profiles; `[]` is not the same as absence. |
| Launch choice seems ignored | Identify existing editor; interface foregrounds rather than changes token. | Do not kill user's instance or infer elevation from title. |
| Profile/UI/storage differ | Observe async settling, scope and external-change InfoBar before authorized reload. | Unobserved dependent actions have no independent product outcome. |
| System edit unavailable | Probe editor token/policy (check `DisabledByPolicyInfoBar` too); ordinary User mode is read-only for System. | No implicit elevation/policy-change authorization. |
| Startup fault / missing deduplication | Verify bits, PR inclusion, locale/ACP and process evidence. | New main source does not change old-build applicability. |
| Restore conflict | Preserve data/journal; privately check baseline and owned receipt. | Do not blindly seal current state or overwrite external changes. |

## Fixtures and restoration

### Private baselines

Before mutation, use `New-PtEnvJournal` from `scripts\pt-environment-variables-state.ps1`
in a unique local TEMP directory **outside the archive**. Keep this current-user DPAPI
journal private. Use `Add-PtEnvTrackedResource` once per resource and save the initial
ID, existence and fingerprint receipts. Resume with the original journal and resource plan.

- Register the unique User variable and **User Path and TMP** even for ordinary edits.
  Capture raw text, registry kind and absence. Never edit the real Path/TMP as setup.
  Read machine values privately for comparison only; the journal cannot restore HKLM.
- Register `settings.json`, `profiles.json` and affected general settings/sidecars,
  including files originally absent. Declare files and HKCU values in the cleanup plan
  as `File` and `Other` respectively. Preserve borrowed windows through the shared adapter.
- For authorized work beyond the checklist, pre-register rename destinations, generated
  backups and the complete footprint of any displaced active profile. Otherwise do not apply.

After each UI change or reversal, verify the complete diff before sealing the fingerprint
from `Get-PtEnvResourceReceipt` via `Set-PtEnvOwnedPostState` with action evidence.
A hash alone is not ownership. Do not seal unexplained changes or replace a missing baseline.

### Restoration order

1. Cancel owned drafts, remove the disposable variable and disabled profile through UI,
   and observe product undo separately. Wait for asynchronous writes. Restore Settings
   and close only owned editors. Do not roll back under an active writer.
2. Run `Restore-PtEnvJournal` against the original or verified owned state. It restores
   exact file bytes/absence and raw HKCU text/kind/absence. UI undo can change
   `String` to `ExpandString`; `setx`, expanded text and empty strings cannot recover
   missing type or absence. On partial failure keep the journal and report conflicts.
3. If raw registry rollback wrote values after the final UI notification, broadcast
   `WM_SETTINGCHANGE` with `SendMessageTimeoutW(HWND_BROADCAST, ..., 0, L"Environment", ...)`,
   `SMTO_ABORTIFHUNG` and a finite per-window timeout. The journal does not send this.
   Zero means failure even without a last error. Report notification separately.
4. Restore borrowed UI and desktop, then verify after the last writer. Do not restart
   user apps to refresh their inherited environment.

### Restoration verification

After the final writer, compare every registered resource's receipt with its saved baseline:
existence, case-sensitive raw text and kind for values; byte identity/absence for files.
Keep empty strings distinct from missing values and PATH text/order unchanged. Check
profile IDs/content/enablement, backup baselines, original process state and owned-process
exit separately. Helper counts or row disappearance are insufficient.

Report persistent-state restoration, notification result and any required consumer refresh
separately. A broadcast does not rewrite every running process's environment block; a new
child of an old shell can still inherit stale values. Use registry reads for the storage
oracle and a known refreshed parent or explicitly constructed environment for consumer
checks. With no trustworthy pre-change raw baseline, retain recovery evidence and report
exact restoration as unproven; defaults or expanded-path equality cannot repair that gap.
Delete the private journal only after the required verification succeeds.

## References

### Source citations

Repository-relative paths; symbols anchor behavior across line movement:

- `src\modules\EnvironmentVariables\EnvironmentVariables\Program.cs`:
  `Main`, `AppInstance.FindOrRegisterForKey("PowerToys_EnvironmentVariables_Instance")`;
  a second standalone instance exits instead of creating an independent editor.
- `src\modules\EnvironmentVariables\EnvironmentVariablesModuleInterface\dllmain.cpp`:
  `launch_process`, event waiters, `bring_process_to_front`.
- `src\settings-ui\Settings.UI\ViewModels\EnvironmentVariablesViewModel.cs`:
  `Launch`, `LaunchAdministratorEnabled`; page at `SettingsXAML\Views\EnvironmentVariablesPage.xaml`.
  `src\settings-ui\Settings.UI.Library\BoolPropertyJsonConverter.cs`: `Read`/`Write`.
- `src\modules\EnvironmentVariables\EnvironmentVariables\EnvironmentVariablesXAML\App.xaml.cs`:
  `OnLaunched`; sibling `MainWindow.xaml.cs`: constructor/`WndProc`.
- Under `src\modules\EnvironmentVariables\EnvironmentVariablesUILib\`:
  `EnvironmentVariablesMainPage.xaml`/`.xaml.cs` (dialogs, menus, commit handlers);
  `ViewModels\MainViewModel.cs` (`PopulateAppliedVariables`, `EditVariable`, `SaveAsync`);
  `Models\ProfileVariablesSet.cs` (`Apply`, `UnApply`);
  `Helpers\EnvironmentVariablesHelper.cs` (raw registry, validation, backups);
  `Helpers\EnvironmentVariablesService.cs` (profile array persistence).
- [Shared UI mechanics](../winapp-ui-testing.md) and [recording workflow](../recording-workflow.md).

### Windows restoration references

- [Raw reads without expanding references](https://learn.microsoft.com/en-us/dotnet/api/microsoft.win32.registryvalueoptions?view=net-10.0),
  [registry value kinds](https://learn.microsoft.com/en-us/dotnet/api/microsoft.win32.registrykey.getvaluekind?view=net-10.0),
  [explicitly typed writes](https://learn.microsoft.com/en-us/dotnet/api/microsoft.win32.registrykey.setvalue?view=net-10.0),
  [value deletion](https://learn.microsoft.com/en-us/dotnet/api/microsoft.win32.registrykey.deletevalue?view=net-10.0).
- [Process environment inheritance](https://learn.microsoft.com/en-us/windows/win32/procthread/environment-variables),
  [WM_SETTINGCHANGE](https://learn.microsoft.com/en-us/windows/win32/winmsg/wm-settingchange),
  [SendMessageTimeoutW](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendmessagetimeoutw).
- [Why setx is unsuitable for exact rollback](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/setx):
  reference expansion and documented value truncation.
