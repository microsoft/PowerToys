# Post-CI UI verification

`ui-verification-trigger` admits only a successful official PowerToys
Azure CI check completion. Its preflight verifies the current PR head and
matching build, then stops if Copilot has not finished cleanly on that head
or if review requests, pending reviews, or unresolved threads remain. A push,
later review, or thread resolution cannot wake it.

The trigger's agent compares the PR intent and source with the last successful
UI verification for this PR, or with the full PR diff on the first run. It
dispatches only if it can identify a concrete, new or no longer verified
user-visible behavior. Unit tests alone are neither evidence of a UI change
nor a replacement for live proof. No qualifying behavior means no Windows run.

`ui-verification` validates the handoff's origin and freshness, installs the
matching CI artifact without rebuilding, and tests the selected behavior
using PowerToys' verification skill on Windows. Its Linux agent reports the
outcome through a native gh-aw review. Video, annotated PNGs, originals, and
logs are downloadable Actions artifacts. Neither agent pushes product code.

GitHub delivers the `check_run: completed` event for both passing and failing
checks. The trigger's preflight job condition skips nonmatching deliveries;
they never start a classifier or a Windows run.

GitHub artifacts are the only retained state. Verify both authored workflows
with `gh aw compile ui-verification-trigger ui-verification`, and run
`node --test .github/scripts/ui-verification/*.test.cjs` for helper regressions.
