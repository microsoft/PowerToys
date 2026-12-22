# Environment Variables - release verification

Use this checklist to verify Environment Variables: check backend test
evidence, exercise the live UI boundaries, and report results with evidence.
Record any elevated/System-variable observations that need human action.

## Automated coverage

Require passing unit tests and host-safe adapter tests for the product
revision under test. Missing, skipped or failed required tests leave sign-off
incomplete; passing UI checks alone are insufficient.

| Layer | Coverage | Test classes |
|---|---|---|
| Domain rules and models | Name/value validation, comparison, cloning, profile apply/unapply and backup restoration | `EnvironmentVariablesHelperValidationTests`, `EnvironmentVariableComparisonHelperTests`, `VariableTests`, `ProfileVariablesSetTests` |
| View-model orchestration | Profile lifecycle, active/disabled state, task/refresh ordering and Applied PATH projection | `MainViewModelTests` |
| UI command and editor logic | Dialog drafts, selection, Save/Cancel, validation gates, PATH row operations and LostFocus read order | `EnvironmentVariablesPageActionsTests`, `VariableEditorStateTests` |
| Presentation | Warning resource keys, visibility and scope glyphs | `EnvironmentStateConverterTests` |
| Registry and persistence contracts | Scope, raw values/kinds, missing keys, errors, JSON round trips and recovery | `EnvironmentVariablesHelperContractTests`, `EnvironmentVariablesServiceTests` |
| Settings view model | Enablement, policy, persisted settings, IPC and standard/admin launch choice | Settings `ViewModelTests.EnvironmentVariables` |
| Real file/registry adapters | Mixed-profile reconstruction/removal, physical JSON, owned registry-key operations and access failures | `ProfileFileAdapterTests`, host-safe `RegistryEnvironmentAdapterFunctionalTests` |

Unit tests exercise application decisions and commands; adapter tests exercise
real storage boundaries. They do not establish native UI wiring or every
end-to-end workflow. Expected-failure characterizations are not evidence of
successful requirement outcomes.

## Live UI verification

Use unique owned fixtures and restore the initial files/settings/environment.
Do not apply the PATH profile or replace the host's PATH. Read the
[checked-in UI suite](../../../../../src/modules/EnvironmentVariables/EnvironmentVariables.UITests/EnvironmentVariablesTests.cs)
for the current scenarios and fixture data. Verify each scenario using the
skill's permitted workflow and record its outcome and evidence.

- [ ] **[ADMIN: NO]** (EV-UI-01) Launch through Settings with administrator mode OFF from a non-elevated Runner. Confirm the editor token is non-elevated, User Add is enabled, and System Add/Edit are disabled. Test: `StandardUserCannotEditSystemVariables`.
- [ ] **[ADMIN: NO]** (EV-UI-02) Add, edit and remove one uniquely named User variable through the real dialogs. After each action verify the persistent registry value and visible Applied row. Test: `UserVariableCrudUpdatesAppliedVariables`.
- [ ] **[ADMIN: NO]** (EV-UI-03) Create a disabled profile containing ordered PATH rows. Insert and edit a row through its menu and LostFocus path, Save, close/reopen the editor, and verify persisted raw text and separate rows. Remove the profile and verify its disappearance. Test: `ProfilePathRowEditPersistsAcrossReopen`.

These checks cover real Settings launch, permissions, dialogs, bindings,
native writes/Applied refresh and process reopen. Backend tests cover the
logic and data permutations in the table above.

## Elevated and System-variable observations

Record these observations for the same product build before complete release
sign-off. UAC approval requires a human; never automate consent.

| Observation | Expected result |
|---|---|
| Launch from a non-elevated Runner with administrator mode ON | After human UAC approval, the editor is elevated and System Add/Edit controls are enabled |
| Add a unique System variable | Its value appears in the Windows Environment Variables dialog and the editor's Applied list |
| Edit the System fixture | Both views show the changed value |
| Remove the System fixture | Both views omit it; initial settings are restored |

Use a unique name absent from both scopes. Do not edit existing TMP or PATH.
Restore settings and remove the fixture on failure as well as success.
Missing required observations leave release sign-off incomplete.
