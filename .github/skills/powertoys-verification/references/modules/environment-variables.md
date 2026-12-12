# Environment Variables - module verification profile

**PT module**: `EnvironmentVariables`
**Source**: `src\modules\EnvironmentVariables\`
**Editor process**: `PowerToys.EnvironmentVariables`
**Module files**: `%LOCALAPPDATA%\Microsoft\PowerToys\EnvironmentVariables\settings.json` and `profiles.json`

## Entry-paths

1. In PowerToys Settings, open `AdvancedNavItem` if needed, then
   `EnvironmentVariablesNavItem`. The enable switch is inside
   `EnvironmentVariablesEnableToggleControlHeaderText`. The administrator
   launch switch is inside `EnvironmentVariablesToggleLaunchAdministrator`.
   Activate `EnvironmentVariablesLaunchButtonControl` to launch the editor.
   Scope each switch to its card; they do not have distinct explicit IDs.
2. To continue an existing flow, enumerate `PowerToys.EnvironmentVariables`
   windows and attach to the owned editor PID/HWND. This does not establish
   that the Settings launch path works.

Use the shared UIA drive-stack. Resolve IDs/XAML names below in the current
window, not cached winapp slugs. Executable examples:
[`EditorUi`](../../../../../src/modules/EnvironmentVariables/EnvironmentVariables.UITests/EditorUi.cs)
and
[`LaunchEditor`](../../../../../src/modules/EnvironmentVariables/EnvironmentVariables.UITests/EnvironmentVariablesTests.cs).

## Recipes - human scenario to UI controls

This is an on-demand cheat sheet, **not an execution checklist**. The
[release checklist](../release-checklist/environment-variables.md) or PR
requirement selects the scenarios, inputs and expected outcomes. Keep UI
instructions even for backend-covered scenarios; do not run every recipe.

| Human scenario | UI controls / interaction path |
|---|---|
| Choose standard or administrator launch | Settings entry-path above; set the administrator switch before launching. In an existing editor, `RestartAsAdministratorButton` is available only when its host permits requesting elevation. Human UAC consent is required. |
| Browse User or System variables | Expand `UserVariablesExpander` or `SystemVariablesExpander`; use the nested Expander's expand/collapse operation. Within that subtree, find the variable's SettingsCard by its name text. |
| Add a User or System variable | `AddDefaultVariableUserBtn` or `AddDefaultVariableSystemBtn` -> `DefaultVariableNameTextBox` and `DefaultVariableValueTextBox` -> active dialog `PrimaryButton`. |
| Edit a variable | Target variable card -> `VariableOptionsButton` -> `EditVariableMenuItem` -> `EditVariableDialogNameTxtBox` / `EditVariableDialogValueTxtBox` -> dialog `PrimaryButton`. |
| Remove a variable | Target variable card -> `VariableOptionsButton` -> `RemoveVariableMenuItem` -> confirmation dialog `PrimaryButton`. |
| Create an empty or populated profile | `NewProfileButton` -> `ProfileNameTextBox`; add variables through the following rows if needed; choose `ProfileEnabledToggle` -> dialog `PrimaryButton`. |
| Edit or rename a profile | Find the profile SettingsExpander by its name -> `ProfileOptionsButton` -> `EditProfileMenuItem`. The profile dialog reuses `ProfileNameTextBox`, `ProfileEnabledToggle` and `PrimaryButton`. |
| Add new variables to a profile | In the profile dialog, `AddProfileVariableButton` -> `AddNewVariableSegmentedItem` -> `AddNewVariableName` / `AddNewVariableValue` -> `ConfirmAddVariableBtn`; repeat as needed, then commit the profile dialog. |
| Include an existing variable in a profile | `AddProfileVariableButton` -> `AddExistingVariableSegmentedItem` -> select owned rows in `ExistingVariablesListView` -> `ConfirmAddVariableBtn` -> commit the profile dialog. Then edit its profile value through the variable-edit row above. |
| Apply, switch or unapply profiles | Scope the ToggleSwitch to the named profile SettingsExpander, not the profile-dialog `ProfileEnabledToggle`. Enable the target profile to apply/switch; disable the active profile to unapply. |
| Override a User variable and inspect its backup/restoration | Include an existing owned User variable, edit its profile copy, then use the profile apply/unapply controls above. Read the original name and backup through the read-out notes. |
| Inspect Applied variables and effective PATH | `AppliedVariablesScrollViewer` contains the name/value rows. This is separate from the User/System/profile expanders. |
| Inspect PATH as separate ordered entries | Expand the named profile -> its PATH variable card -> `VariableValuesList` text children. |
| Edit PATH as raw text or individual entries | Open the PATH variable's edit dialog. Raw text uses `EditVariableDialogValueTxtBox`; individual rows use repeated `VariableListEntryValueTextBox` controls. Move focus to `EditVariableDialogNameTxtBox` after a row edit to commit LostFocus before reading the draft or saving. |
| Move, delete or insert a PATH entry | Target row's `PathEntryOptionsButton` -> `MoveUpPathEntryMenuItem`, `MoveDownPathEntryMenuItem`, `DeletePathEntryMenuItem`, `InsertBeforePathEntryMenuItem` or `InsertAfterPathEntryMenuItem`. Re-resolve rows after a structural change. |
| Remove duplicate PATH entries | In the PATH edit dialog, invoke `RemoveDuplicatePathEntriesButton`; use the dialog's Save or Cancel action for the selected scenario. |
| Save or cancel a draft; inspect validation gates | Profile and variable dialogs expose `PrimaryButton` for commit. Discover their secondary Cancel button in the current dialog. Check `IsEnabled` on the commit control; the profile-variable flyout uses `ConfirmAddVariableBtn` instead. |
| Close and reopen without losing profile state | Close only the owned editor window; relaunch through Settings. Re-find profile expanders and read `profiles.json`; do not recreate the fixture before observing it. |
| Remove a disabled or active profile | Named profile -> `ProfileOptionsButton` -> `RemoveProfileMenuItem` -> confirmation `PrimaryButton`. The same entry-path handles either state. |

### Read-out notes

- **Applied rows:** scope to `AppliedVariablesScrollViewer`; rows expose name
  then value text. Identically named profile/default rows are not this pane.
- **Persistent environment:** read `HKCU\Environment` for User values and
  `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment` for
  System values. Read raw text with `DoNotExpandEnvironmentNames` and
  `GetValueKind` when value kind/expansion matters. The agent's existing
  process environment is not a fresh registry observation. For a required
  human OS-dialog comparison, open Windows' Environment Variables dialog
  from System Properties; registry evidence alone does not prove that UI.
- **Backups:** the name is `<variable>_PowerToys_<profile>`, generated by
  `EnvironmentVariablesHelper.GetBackupVariableName`. Observe the original,
  backup and Applied row separately across the chosen lifecycle.
- **PATH:** the edit dialog has raw text and ordered row representations;
  the Applied pane is an effective projection, not the raw User registry
  value. Read System and User/profile segments separately.
- **Profiles:** `profiles.json` stores `Name`, `IsEnabled` and `Variables`
  entries with `Name` / `Values`. Read it after commits/removal/relaunch.
  Readers of live files must allow `FileShare.ReadWrite | FileShare.Delete`.
  Poll for persistence after asynchronous Save.

## BLOCKED traps

- **Repeated controls:** variable options, profile toggles and PATH row
  editors repeat. Inspect the owning expander/card/dialog subtree and
  resolve its current selector. Global first matches can target the wrong
  scope. Off-screen bounds may be empty; expand/scroll before using geometry.
- **Two commit boundaries:** `ConfirmAddVariableBtn` closes the add-variable
  flyout; the surrounding profile dialog still needs its own commit.
- **Elevation:** an elevated Runner disables the Settings administrator
  switch; switching it OFF is not a way to de-elevate that Runner. Establish
  an authorized non-elevated Runner when standard-user launch is the subject.
  Probe the editor token, not just the Settings switch. Never automate UAC.
- **Real environment mutation:** applying a profile, switching profiles,
  unapplying, and removing an active profile can write registry values.
  Use unique owned User fixtures for override/backup flows, not existing TMP.
  Keep PATH profiles disabled on the host. A live PATH-application scenario
  needs an explicitly authorized disposable environment; the recipe is not
  authorization to replace host PATH. Follow shared backup/restore hygiene.
- **Read-only or hidden controls:** check the relevant token and
  `DisabledByPolicyInfoBar` before concluding that a missing/disabled action
  is a UIA failure. Do not change policy to make a scenario runnable.

## Source citations

- [`EnvironmentVariablesMainPage.xaml`](../../../../../src/modules/EnvironmentVariables/EnvironmentVariablesUILib/EnvironmentVariablesMainPage.xaml):
  `VariableTemplate`, profile/default expanders, `AppliedVariablesScrollViewer`,
  `AddProfileDialog` and `EditVariableDialog`.
- [`EnvironmentVariablesMainPage.xaml.cs`](../../../../../src/modules/EnvironmentVariables/EnvironmentVariablesUILib/EnvironmentVariablesMainPage.xaml.cs):
  `EditProfileBtn_Click`, `UpdateConfirmAddVariableButtonState`,
  `EditVariableValuesListTextBox_LostFocus`, dialog button setup.
- [`EnvironmentVariablesPage.xaml`](../../../../../src/settings-ui/Settings.UI/SettingsXAML/Views/EnvironmentVariablesPage.xaml):
  Settings cards and nested switches;
  [`EnvironmentVariablesViewModel`](../../../../../src/settings-ui/Settings.UI/ViewModels/EnvironmentVariablesViewModel.cs):
  `LaunchAdministratorEnabled` and `Launch`.
- [`EnvironmentVariablesService`](../../../../../src/modules/EnvironmentVariables/EnvironmentVariablesUILib/Helpers/EnvironmentVariablesService.cs):
  `ProfilesJsonFilePath`;
  [`ProfileVariablesSet`](../../../../../src/modules/EnvironmentVariables/EnvironmentVariablesUILib/Models/ProfileVariablesSet.cs):
  `Apply` / `UnApply`;
  [`EnvironmentVariablesHelper`](../../../../../src/modules/EnvironmentVariables/EnvironmentVariablesUILib/Helpers/EnvironmentVariablesHelper.cs):
  `GetBackupVariableName`.
