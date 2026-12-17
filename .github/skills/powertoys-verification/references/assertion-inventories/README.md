# Frozen module assertion inventories

Every supplied module checklist has a reviewed, versioned Scenario A inventory:

| Module | Revision | Scenarios | Required children |
|---|---|---|---|
| Advanced Paste | 2 | 29 | 32 |
| Always On Top | 5 | 16 | 56 |
| Awake | 6 | 15 | 43 |
| Color Picker | 5 | 13 | 20 |
| Crop And Lock | 4 | 9 | 10 |
| Environment Variables | 11 | 3 | 8 |
| FancyZones | 9 | 31 | 138 |
| File Locksmith | 7 | 10 | 10 |
| Hosts File Editor | 7 | 18 | 45 |
| Image Resizer | 2 | 12 | 18 |
| Keyboard Manager | 7 | 24 | 123 |
| New+ | 2 | 9 | 9 |
| Peek | 2 | 18 | 18 |
| Power Display | 4 | 34 | 137 |
| PowerRename | 3 | 16 | 17 |
| PowerToys Settings | 5 | 25 | 50 |
| Quick Accent | 5 | 18 | 56 |
| Registry Preview | 8 | 13 | 28 |
| Shortcut Guide | 6 | 17 | 90 |
| Text Extractor | 4 | 15 | 41 |
| Workspaces | 7 | 34 | 65 |
| ZoomIt | 4 | 36 | 36 |

`Import-PtAssertionInventory` validates schema, revision, source SHA256 (UTF-8 checklist text
with CRLF normalized to LF), scenario coverage, unique IDs, nonempty descriptions, and
retention of named source assertions. The loader never creates IDs based on a driver's grouping.
The full source block remains each scenario's description, including parameter matrices, setup,
and restoration requirements.

All current definitions are explicit `{Id, Description}` objects. A child covering several
required inputs passes only after **all** those inputs are observed; keep individual parameter
observations even when they share one child. `Sources` retains provenance aliases where
supplied, not a substitute for observing the described behavior. Each conditional prerequisite
is part of that child's `Description`, not an optional flag.

```powershell
$inventory = Import-PtAssertionInventory `
    -InventoryPath "$skill\references\assertion-inventories\workspaces.json" `
    -ChecklistPath "$skill\references\release-checklist\workspaces.md"
$items = $inventory.Items
# Pass Items to the existing run/template; record both input files.
```

The thin template rejects different run-local `Items` for all 22 Scenario A modules and
snapshots both source files; direct recorder callers must record both as inputs too.
Change an inventory only through review: increment `Revision`, retain stable IDs where
meaning is unchanged, record splits/merges in `PreviousScenarioIds`, and update `SourceSha256`
when the checklist changes. Never retrofit or rescore historical sealed archives.

`color-picker-cielab-fixture.json` supplies the independent near-gray input `RGB(128,128,127)`
for Color Picker's CIELAB rounding check. Run `scripts\tests\Test-PtAssertionInventory.ps1`
to validate all 22 inventories, deterministic IDs, hashes, and the CIELAB fixture offline.
