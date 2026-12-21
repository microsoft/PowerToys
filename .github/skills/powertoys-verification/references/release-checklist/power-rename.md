# PowerRename - release verification

Compose relevant passing UI-decision, business and data/API tests for the
product revision under test. They need not execute in one process or repeat
the behavior through the desktop. This replaces the former 17-item manual
script; it does not delete its requirements or make missing evidence pass.

## Layered behavior coverage

| Original behavior | Complementary witnesses; do not repeat desktop permutations |
|---|---|
| Enable/disable menu availability (L393) | Settings ViewModel enabled/schema transitions + real modern `GetState` and classic `Initialize`/`QueryContextMenu` adapter decisions |
| Hide-icon polarity and menu placement (L394) | Executed converter/ViewModel polarity and schema transitions; inspected checkbox/expander bindings + real `GetIcon`/classic menu bitmap and extended-verb API contracts |
| Autocomplete on/off (L396) | Real MRU store + actual launch gate; **popup filtering remains the targeted UI check below**, not a backing-vector assertion |
| Restore previous text/flags (L397) | Actual constructor/save/ordinary-close UI-component decisions + real last-run text/flags storage + managed setting transition |
| Case conversion and option exclusivity (L399) | Actual registered flag/control transitions + `PlanningTests::ScopeCaseAndNoMatchTuples`, `MetadataAndCaseTests::CaseModesDistinguishSmallWordsAndPreserveExtension`, manager case tests |
| Files/folders/subfolder selection (L400) | Actual Include-control/flag decisions + `PlanningTests::IncludeCombinationsClearStaleCandidatesWithoutConsumingIndex`, `RealItemTests::RealItemFileExclusionAndDepthFilters`, `RealShellExclusions` |
| Filename/extension scope (L401) | Actual `renameParts` selection/flag/Reset trace + planning and manager scope tests |
| Enumeration (L402) | Actual enumeration toggle/flag/Reset trace + `EnumeratingTests::FormatsFiveValuesUsingConfiguredStartIncrementAndPadding`, planning no-match/index and shared counter tests |
| Case-sensitive / first-versus-all matching (L403/L404) | Actual option/count state decisions + `PlanningTests::ScopeCaseAndNoMatchTuples`, shared `VerifyCaseSensitiveSearch`, `VerifyReplaceFirstOnly`, `VerifyReplaceAll` |
| Regex on/off, captures and literal dollar (L406/L407) | Actual registered Regex-control transition + shared `VerifyChecklistCapturesAndLiteralDollar`, `PlanningTests::RegexDisabledLiteralDollarReplacesStaleCandidate` |
| Creation-time tokens (L408) | Real creation-time acquisition + actual planner/formatter literal results; `GetDatedFileNameTests`, shared supplied-time/reset cases. Do not invent a date-selector requirement in the original creation-time assertions. |
| Saved standard/Boost choice (L409) | Managed saved-setting transition + real native storage + fresh settings-dependent factory/caller + both regex suites and Boost lookbehind planning |
| Checked rows, header and filters (L411-L413) | Actual captured-row/header/filter/count/command decisions + `SelectionCommandsTests`, real item projection/visibility/eligibility and exact manager operation arguments/cardinality |

This is composed owned-contract assurance, not a claim that every witness
is an isolated unit or that Windows rendering/filesystem implementation was
retested. Real-shell, manager, persistence and WIC tests include dependencies.
Source-inspected transparent bindings are not executed UI assertions.
Require relevant source equivalence or refreshed tests before reusing prior
evidence. Missing, failed or skipped required witnesses remain gaps.

The original **90 atomic assertions remain the denominator**. L396.01/.02
require actual popup proof beyond the historical backing-list witness.
L399.02 retains the original title-case identity expectation as an unresolved
checklist erratum: an unchanged name currently has an empty renamed preview.
Do not silently rewrite that oracle or claim 99%/99.9% from test counts.

## Remaining desktop boundary checks

The suite also retains upstream's Sentence Case and invalid-regex UI regressions, which were added after the original checklist.

Two automated UI cases cover the original checklist's boundaries: one launch smoke and one known popup
coverage gap. Neither adds a parallel mandatory human pass when automation
already supplies the required evidence.

- [ ] **[ADMIN: NO]** (PR-UI-LAUNCH) Invoke the real Explorer context menu on an owned two-file selection; verify the PowerRename window receives both rows. Test: `InvokingTheContextMenuOpensPowerRenameWithTheSelection`. Direct CLI launch is not selection-pipe proof.
- [ ] **[ADMIN: NO]** (PR-UI-MRU; L396.01/.02) With owned recorded history, type a prefix as real user input and verify the actual suggestion appears with autocomplete enabled and is absent when disabled. Test: `AutoCompleteOffersPreviousTermsOnlyWhileEnabled`. A backing-vector getter is insufficient.

Keep all 17 [human scenario -> control/UIA recipes](../modules/power-rename.md)
as on-demand knowledge, not another execution checklist. A PR changing an
actual visual/interaction boundary selects its relevant recipe, rather than
reinstating every former desktop check. Use owned fixtures and restore state.
