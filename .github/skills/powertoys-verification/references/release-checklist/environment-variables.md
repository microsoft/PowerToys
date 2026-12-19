# Environment Variables - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - runnable without elevation, subject to the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated session.
- `[ID: ...]` - stable case identifier used in the report.

## Fixtures & conventions

- Use collision-checked `PT_EV_<run-token>` names for owned variables and profiles. Do not
  apply the PATH profile or replace the host's PATH; do not edit existing TMP or PATH.
- Preserve raw User/System Path and TMP, affected files (`settings.json`, `profiles.json`),
  original profile enablement and window state before mutations. Restore and verify the
  original state afterward, and never close a user's pre-existing editor or Settings window.
- Keep private environment values out of reports and full-window captures. Compare them
  in memory, use synthetic-only crops and do not use the clipboard for input.
- **Scope:** This checklist covers the 3 non-admin live UI smoke scenarios below (`EV-UI-01`–`EV-UI-03`);
  passing this checklist attests only those live UI boundaries, not full release sign-off on its own.
  Backend domain, ViewModel, dialog/PATH logic, and file/registry adapter permutations are covered
  separately by CI's unit and adapter suites (added in PR #52365:
  `EnvironmentVariablesHelperValidationTests`, `MainViewModelTests`,
  `EnvironmentVariablesPageActionsTests`, `VariableEditorStateTests`,
  `EnvironmentStateConverterTests`, `EnvironmentVariablesHelperContractTests`,
  `EnvironmentVariablesServiceTests`, `ProfileFileAdapterTests`, and
  `RegistryEnvironmentAdapterFunctionalTests`), and human-consented elevated/System-variable checks
  (administrator launch + System variable add/edit/remove) are tracked separately outside this
  non-admin checklist.
- Detailed setup, UI adapters and exact cleanup are in the [module profile](../modules/environment-variables.md)
  and [fixture guide](../environment-variables-fixtures.md). Read the checked-in UI suite
  (`src\modules\EnvironmentVariables\EnvironmentVariables.UITests\EnvironmentVariablesTests.cs`)
  for matching scenario fixture data.

## Environment Variables (3 items)

### Live UI verification

- [ ] **Standard-user Settings launch and permissions** [ID: EV-UI-01] [ADMIN: NO]
  Launch through Settings with administrator mode OFF from a non-elevated Runner. Confirm the editor token is non-elevated, User Add is enabled, and System Add/Edit are disabled. Test: `StandardUserCannotEditSystemVariables`.
  - **EV-UI-01.launch**: Launch through Settings with administrator mode OFF from a non-elevated Runner and verify the editor opens with a non-elevated token.
  - **EV-UI-01.permissions**: Confirm User Add is enabled while System Add and System Edit controls are disabled.

- [ ] **User variable CRUD updates Applied variables** [ID: EV-UI-02] [ADMIN: NO]
  Add, edit and remove one uniquely named User variable through the real dialogs. After each action verify the persistent registry value and visible Applied row. Test: `UserVariableCrudUpdatesAppliedVariables`.
  - **EV-UI-02.add**: Add one uniquely named owned User variable through the real dialog and verify both the persistent HKCU registry value and visible Applied row.
  - **EV-UI-02.edit**: Edit that owned User variable through the real dialog and verify both the persistent HKCU registry value and visible Applied row.
  - **EV-UI-02.remove**: Remove that owned User variable through the real dialog and verify it is absent from both HKCU registry storage and the visible Applied list.

- [ ] **Profile PATH row edit persists across reopen** [ID: EV-UI-03] [ADMIN: NO]
  Create a disabled profile containing ordered PATH rows. Insert and edit a row through its menu and LostFocus path, Save, close/reopen the editor, and verify persisted raw text and separate rows. Remove the profile and verify its disappearance. Test: `ProfilePathRowEditPersistsAcrossReopen`.
  - **EV-UI-03.path-edit**: Create a disabled profile containing ordered PATH rows, insert and edit a row through its menu and LostFocus path, and save without applying the profile or replacing host PATH.
  - **EV-UI-03.reopen**: Close and reopen the owned editor and verify persisted raw PATH text and separate ordered PATH rows in profiles.json and the UI.
  - **EV-UI-03.remove**: Remove the disposable profile and verify its disappearance from the UI and profiles.json.
