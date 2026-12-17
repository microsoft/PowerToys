# Environment Variables - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - runnable without elevation, subject to the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated session.
- `[ID: ...]` - stable case identifier used in the report and [assertion inventory](../assertion-inventories/environment-variables.json).

## Fixtures & conventions

- Use collision-checked `PT_EV_<run-token>` names for owned variables and profiles. Do not
  apply the PATH profile or replace the host's PATH; do not edit existing TMP or PATH.
- Preserve raw User/System Path and TMP, affected files (`settings.json`, `profiles.json`),
  original profile enablement and window state before mutations. Restore and verify the
  original state afterward, and never close a user's pre-existing editor or Settings window.
- Keep private environment values out of reports and full-window captures. Compare them
  in memory, use synthetic-only crops and do not use the clipboard for input.
- Automated coverage (added in PR #52365) covers domain/model validation, profile apply/unapply
  and backup restoration, ViewModel orchestration, UI dialog/PATH logic, presentation converters,
  registry/persistence contracts, Settings ViewModel, and real file/registry adapters
  (`EnvironmentVariablesHelperValidationTests`, `MainViewModelTests`,
  `EnvironmentVariablesPageActionsTests`, `VariableEditorStateTests`,
  `EnvironmentStateConverterTests`, `EnvironmentVariablesHelperContractTests`,
  `EnvironmentVariablesServiceTests`, `ProfileFileAdapterTests`, and
  `RegistryEnvironmentAdapterFunctionalTests`). Require those passing unit/adapter tests alongside
  the 3 live UI checks below; record any separate human-consented elevated/System-variable
  observations (administrator launch + System variable add/edit/remove) when performing full
  release sign-off.
- Detailed setup, UI adapters and exact cleanup are in the [module profile](../modules/environment-variables.md)
  and [fixture guide](../environment-variables-fixtures.md). Read the checked-in UI suite
  (`src\modules\EnvironmentVariables\EnvironmentVariables.UITests\EnvironmentVariablesTests.cs`)
  for matching scenario fixture data, and use the existing frozen inventory without run-local
  regrouping.

## Environment Variables (3 items)

### Live UI verification

- [ ] **Standard-user Settings launch and permissions** [ID: EV-UI-01] [ADMIN: NO]
  Launch through Settings with administrator mode OFF from a non-elevated Runner. Confirm the editor token is non-elevated, User Add is enabled, and System Add/Edit are disabled. Test: `StandardUserCannotEditSystemVariables`.

- [ ] **User variable CRUD updates Applied variables** [ID: EV-UI-02] [ADMIN: NO]
  Add, edit and remove one uniquely named User variable through the real dialogs. After each action verify the persistent registry value and visible Applied row. Test: `UserVariableCrudUpdatesAppliedVariables`.

- [ ] **Profile PATH row edit persists across reopen** [ID: EV-UI-03] [ADMIN: NO]
  Create a disabled profile containing ordered PATH rows. Insert and edit a row through its menu and LostFocus path, Save, close/reopen the editor, and verify persisted raw text and separate rows. Remove the profile and verify its disappearance. Test: `ProfilePathRowEditPersistsAcrossReopen`.
