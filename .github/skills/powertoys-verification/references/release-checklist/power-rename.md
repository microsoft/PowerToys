# PowerRename - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user coverage, subject to the stated fixtures.
- `[ADMIN: YES]` - requires an authorized elevated session.
- `[ID: ...]` - stable scenario identifier; retain every required child/input observation.

## Fixtures & conventions

- Use disposable files in a temporary folder; record original names, contents, and timestamps.
- Preserve module settings (`power-rename-settings.json`, `power-rename-last-run-data.json`,
  `power-rename-ui-flags`, `search-mru.json`, `replace-mru.json`), Settings UI state, and Explorer/window
  state. Restore original values rather than defaults.
- Apply only to owned selections and verify resulting disk names and contents; remove only owned output
  fixtures during cleanup.
- See the [module profile](../modules/power-rename.md) for control locators, UIA read-out notes, and
  restoration mechanics.

### Layered behavior coverage (unit-test witnesses)

Deterministic engine, selection, persistence, and Settings ViewModel permutations were migrated to CI
regression suites in `#52885` (`PowerRenameLibUnitTests` and `Settings.UI.UnitTests`). Compose relevant
passing lower-layer witnesses for the revision under test rather than repeating desktop permutations:

| Original behavior | Complementary witnesses; do not repeat desktop permutations |
|---|---|
| Enable/disable menu availability (L393) | Settings ViewModel enabled/schema transitions + real modern `GetState` and classic `Initialize`/`QueryContextMenu` adapter decisions |
| Hide-icon polarity and menu placement (L394) | Executed converter/ViewModel polarity and schema transitions; inspected checkbox/expander bindings + real `GetIcon`/classic menu bitmap and extended-verb API contracts |
| Autocomplete on/off (L396) | Real MRU store + actual launch gate; **popup filtering remains `PR-UI-MRU` below**, not a backing-vector assertion |
| Restore previous text/flags (L397) | Actual constructor/save/ordinary-close UI-component decisions + real last-run text/flags storage + managed setting transition |
| Case conversion and option exclusivity (L399) | Actual registered flag/control transitions + `PlanningTests::ScopeCaseAndNoMatchTuples`, `MetadataAndCaseTests::CaseModesDistinguishSmallWordsAndPreserveExtension`, manager case tests |
| Files/folders/subfolder selection (L400) | Actual Include-control/flag decisions + `PlanningTests::IncludeCombinationsClearStaleCandidatesWithoutConsumingIndex`, `RealItemTests::RealItemFileExclusionAndDepthFilters`, `RealShellExclusions` |
| Filename/extension scope (L401) | Actual `renameParts` selection/flag/Reset trace + planning and manager scope tests |
| Enumeration (L402) | Actual enumeration toggle/flag/Reset trace + `EnumeratingTests::FormatsFiveValuesUsingConfiguredStartIncrementAndPadding`, planning no-match/index and shared counter tests |
| Case-sensitive / first-versus-all matching (L403/L404) | Actual option/count state decisions + `PlanningTests::ScopeCaseAndNoMatchTuples`, shared `VerifyCaseSensitiveSearch`, `VerifyReplaceFirstOnly`, `VerifyReplaceAll` |
| Regex on/off, captures and literal dollar (L406/L407) | Actual registered Regex-control transition + shared `VerifyChecklistCapturesAndLiteralDollar`, `PlanningTests::RegexDisabledLiteralDollarReplacesStaleCandidate` |
| Creation-time tokens (L408) | Real creation-time acquisition + actual planner/formatter literal results; `GetDatedFileNameTests`, shared supplied-time/reset cases (do not invent a date-selector requirement in the original creation-time assertions) |
| Saved standard/Boost choice (L409) | Managed saved-setting transition + real native storage + fresh settings-dependent factory/caller + both regex suites and Boost lookbehind planning |
| Checked rows, header and filters (L411-L413) | Actual captured-row/header/filter/count/command decisions + `SelectionCommandsTests`, real item projection/visibility/eligibility and exact manager operation arguments/cardinality |

The original **90 atomic assertions remain the denominator**: require relevant source equivalence or
refreshed tests before reusing prior witness runs, and treat missing, failed, or skipped witnesses as gaps.
`L399.02` retains the original title-case identity expectation as an unresolved checklist erratum (an
unchanged name currently produces an empty `Renamed` preview; do not silently rewrite that oracle).

## PowerRename (3 items)

### Layered witness gate

- [ ] **Layered unit-test witnesses and unresolved erratum** [ID: PR-LAYERED-WITNESSES] [ADMIN: NO]
  Before approving full PowerRename release sign-off, verify that passing lower-layer regression results exist
  for the exact product revision under test covering all 13 rows in the Layered behavior coverage table above,
  and explicitly account for the unresolved `L399.02` erratum. Passing the desktop checks alone does not
  approve the 90-assertion denominator.
  - **PR-LAYERED-WITNESSES-SUITES**: Passing `PowerRenameLibUnitTests` and `Settings.UI.UnitTests` evidence exists for the exact revision under test (or source-equivalent build) covering all 13 layered rows; missing, stale, or failed suites withhold sign-off.
  - **PR-LAYERED-WITNESSES-L399-02**: `L399.02` (title-case identity on an already title-cased name yields an empty `Renamed` preview) is explicitly tracked as an unresolved checklist erratum (`FAIL` checklist or explicit documented disposition) rather than silently omitted from sign-off.

### Desktop boundary checks

Two desktop scenarios verify the live Explorer/WinUI boundaries that lower-layer unit tests cannot prove
(the UI test suite also retains upstream Sentence Case and invalid-regex UI regressions):

- [ ] **Explorer launch and end-to-end rename** [ID: PR-UI-LAUNCH] [ADMIN: NO]
  Invoke the real Explorer context menu (`Rename with PowerRename`) on an owned two-file selection (for
  example `sample_a.txt` and `sample_b.txt` with known contents), verify PowerRename receives both rows via
  the selection pipe, then enter a matching Search and Replace, confirm the preview `Renamed` column updates,
  invoke **Apply**, and verify the files are renamed on disk with original contents preserved before closing
  and restoring owned state. (Companion UI test for selection launch: `InvokingTheContextMenuOpensPowerRenameWithTheSelection`.)
  - **PR-UI-LAUNCH-SELECTION**: Invoking `Rename with PowerRename` from the real Explorer context menu on an owned two-file selection launches `PowerToys.PowerRename.exe` with both rows populated via the selection pipe (direct CLI launch is not selection-pipe proof).
  - **PR-UI-LAUNCH-APPLY**: In the launched PowerRename window, entering a matching Search/Replace updates the preview `Renamed` column, invoking **Apply** renames both owned files on disk with original contents preserved, and closing leaves owned fixtures clean.

- [ ] **Search autocomplete popup** [ID: PR-UI-MRU] [ADMIN: NO]
  With owned recorded search history (`search-mru.json`), test both auto-complete states through Settings and
  relaunch PowerRename between checks; a backing-vector getter (`SearchMRU()`) is insufficient. (Companion UI
  test: `AutoCompleteOffersPreviousTermsOnlyWhileEnabled`.)
  - **PR-UI-MRU-ENABLED**: With auto-complete enabled through Settings and PowerRename launched with owned history, focusing `textBox_search` and typing a matching prefix as real user input displays the suggestions popup with matching prior terms (`L396.01`).
  - **PR-UI-MRU-DISABLED**: With auto-complete disabled through Settings and PowerRename relaunched, focusing `textBox_search` and typing the same prefix as real user input displays no suggestions popup (`L396.02`).
