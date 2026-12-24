# Preview release reporting

Write `final-review.md` and return the same key information to the user:

- Draft release URL, or explicit `Not created (dry run)` status for a local-only run.
- Exact branch-specific title: `Release preview <tag>` for `stable`, or `Development preview <tag>` for `main`.
- ADO build URL and build ID.
- Version, source branch, exact source commit, intent, and channel.
- Previous release tag and source commit.
- Delta mode and merge base when applicable.
- Added PR count and list.
- Removed PR count and list.
- Unattributed commit count and list.
- Uploaded asset inventory.
- Installer hash and signature results.
- Low-confidence note sections.
- Behavioral PR verification status (explicitly `Not requested (default off)` when omitted; never imply behavioral PASS).
- Final human publication checklist.

Use explicit PASS, WARNING, or FAILURE wording. A successful live run ends with a complete draft ready for human review. A successful dry run reports a complete local package without implying that a GitHub draft exists. A failed run identifies the terminal safety gate and must not imply that a usable draft exists.

## Behavioral PR verification (optional)

`verify-draft-preview-release.ps1` remains strictly packaging and draft-metadata verification. Do not conflate a packaging PASS with behavioral sign-off.

- **When not requested (default):** State `Behavioral PR verification: Not requested (default off)` in the user handoff (and in any appended review notes). Do not imply that runtime behavior was tested.
- **When requested:** Follow [preview PR verification](./preview-pr-verification.md). When at least one PR is verified and `Export-PtBatchReport` succeeds, link the Scenario B batch index (`pr-verification/index.html` or the caller's archive `index.html`); when zero PRs are eligible or the stage stops as `BLOCKED` before executing any PR, link `pr-verification/selection.json` instead of promising an `index.html`. Report these five outcomes independently:
  1. **Packaging & draft validation:** `verify-draft-preview-release.ps1` status (`PASS` / `FAILURE`).
  2. **Product behavior verdicts:** per-PR counts and links (`PASS`, `FAIL` with `product` vs `checklist` cause, `BLOCKED`, `SKIPPED`), or explicit `No eligible PRs` / stage-level `BLOCKED` reason.
  3. **Visual/video coverage:** `Produced`, `Exempt`, `Blocked`, and `Missing` counts. Missing required video withholds complete sign-off without relabeling an independently established product PASS as FAIL.
  4. **Remaining / unverified scope:** deferred PRs above `MAX_AUTO`, UI-exempt PRs (with the non-UI checks actually run), removed PRs, and unattributed commits.
  5. **Restoration & archive integrity:** baseline→target installation transition and final host disposition (`RestoreOriginal` / `KeepTarget` when two-phase comparison ran), machine/state restoration status, unresolved recovery obligations, and `Test-PtVerificationArchive` validation results.

Keep all `pr-verification/` files local in the run audit directory (or caller's archive). Never upload verification reports, media, or manifests as GitHub release assets, and never publish the release automatically.
