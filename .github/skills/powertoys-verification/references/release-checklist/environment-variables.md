# Environment Variables - release verification

The recurring UI run has **three checks**, not the original twenty. Profile
logic, backup/restore and PATH permutations run in backend tests instead.
This is the module checklist consumed by the verification skill; the
separate human checklist remains on the `releaseChecklist` branch.

## Required backend evidence

Before using the reduced UI run, require passing tests from the same product
revision. The revision must include the positive regression coverage in
[#52365](https://github.com/microsoft/PowerToys/pull/52365). Missing, skipped or
failed required evidence cannot be replaced with a smoke PASS.

| Requirements removed from repeated UI execution | Checked-in coverage |
|---|---|
| Profile authoring, validation, selection, switching and unapply (L801-L805, L808) | `VariableEditorStateTests`, `EnvironmentVariablesPageActionsTests`, `MainViewModelTests`, `ProfileVariablesSetTests`, `VariableTests` |
| Overrides/backups, raw values/kinds and User-only profile effects (L809-L810, L816) | `EnvironmentVariablesHelperContractTests`, `ProfileVariablesSetTests`, `MainViewModelTests`, host-safe `RegistryEnvironmentAdapterFunctionalTests` |
| PATH projection, ordering, duplicates, empty segments and menu boundaries (L813-L815) | `MainViewModelTests.Projection_*`, `EnvironmentVariableComparisonHelperTests`, `VariableEditorStateTests` |
| Mixed active/disabled profile reconstruction and applied-profile deletion (L819, L821-L822) | Both `ProfileFileAdapterTests.PhysicalProfiles_FreshServiceReconstructsOwnershipAndEditability` rows; `ActiveRemoveAndSaveProfiles_RestoresEnvironmentAndUsesOnlyOwnedArtifact`; profile-removal row of `EnvironmentVariablesPageActionsTests.Confirmation_ActiveTargetSubmitsRealRestorationAndSerializesRemoval` |
| Settings persistence, IPC, policy and admin-route choice (L791-L792) | Settings `ViewModelTests.EnvironmentVariables` |

These are layered tests of production code and real adapters, not claims that
every native workflow ran end-to-end. Characterization of a known wrong result
does not satisfy the required successful outcome. Keep such defects visible.

## UI checks (3 items)

Use unique owned fixtures and restore the initial files/settings/environment.
Do not apply the PATH profile or replace the host's PATH. Retained checked-in
UI scenarios are in `src\modules\EnvironmentVariables\EnvironmentVariables.UITests`.

- [ ] **[ADMIN: NO]** (EV-UI-01; L792) Launch through Settings with administrator mode OFF from a non-elevated Runner. Confirm the editor token is non-elevated, User Add is enabled, and System Add/Edit are disabled. Automated scenario: `StandardUserCannotEditSystemVariables`.
- [ ] **[ADMIN: NO]** (EV-UI-02; L795-L797) Add, edit and remove one uniquely named User variable through the real dialogs. After each action verify the persistent registry value and visible Applied row. Automated scenario: `UserVariableCrudUpdatesAppliedVariables`.
- [ ] **[ADMIN: NO]** (EV-UI-03; L814-L815, L819, L822) Create one disabled profile containing PATH with three separate rows. Insert and edit one row through its real menu and LostFocus path, Save, close/reopen the editor, and verify persisted raw text and separate rows. Remove the profile and verify its disappearance. Automated scenario: `ProfilePathRowEditPersistsAcrossReopen`.

Do not expand these three smokes back into the old profile-switching,
backup/restore and PATH-menu permutation walkthroughs after the required
backend coverage passes. The retained checks exercise the actual launch,
dialogs, bindings, native-write/refresh and process-reopen boundaries.

## Human evidence required for complete release sign-off

Retain elevated Settings launch/UAC and System Add/Edit/Remove as four human
observations from the [existing human checklist](https://github.com/microsoft/PowerToys/blob/releaseChecklist/doc/releases/tests-checklist-template.md#environment-variables).
That branch's manual list is not changed by this automation reduction.
Record their results for the same candidate separately. Three passing smokes
do not establish full sign-off when these observations are missing.

If the candidate lacks the required backend or reduced-smoke coverage, use
the [original twenty-item requirements](https://github.com/microsoft/PowerToys/blob/0e2ca69947294409bbbaa29eb31f82582047468e/doc/releases/tests-checklist-template.md#environment-variables)
or report the missing coverage and block sign-off. Do not silently drop it.
