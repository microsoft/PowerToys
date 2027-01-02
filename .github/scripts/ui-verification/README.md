# Post-CI UI verification

`ui-verification-trigger` admits only a successful official PowerToys
Azure CI check completion for a same-repository PR targeting the default
branch. Fork-sourced PRs stop before AI or Windows; ordinary CI is unchanged.
Its preflight verifies the current PR head and
matching build, then stops if Copilot has not finished cleanly on that head
or if review requests, pending reviews, or unresolved threads remain.
GitHub must also report the PR ready at that moment; a later passing check
other than PowerToys CI, push, review, or thread resolution cannot wake it.

The trigger's AI step selects checks from the changes since the last successful
UI verification for this PR, or from the full PR diff when no verified prior
comparison is available. After a successful run, the full diff still provides
context; older, unchanged UI does not cause a retest just because its claims
are absent from the latest receipt. Only concrete, directly new or changed
user-visible behavior warrants a Windows run.

`trigger-inputs.cjs` does not run AI or classify changes. It finds previous
evidence, prepares the diff for the trigger's AI step, and checks its handoff
before dispatch. `gate.cjs` supplies the eligibility and input checks shared
with the Windows workflow.

`ui-verification` validates the handoff's origin and freshness, installs the
matching CI artifact without rebuilding, and tests the selected behavior
using PowerToys' verification skill on Windows. It verifies the evidence for
each passing check before writing the result used by the Linux reporting step.
Mixed outcomes retain the individual verdicts and cannot produce a success
checkpoint. The reporting step posts the outcome through a native gh-aw
review. Each check can link directly to its before screenshot, annotated
after screenshot, and video as individual files. The combined evidence
artifact retains the original screenshots, result manifest, and logs.
Actions publishes both kinds of downloads without a separate credential.
If `UI_MEDIA_UPLOAD_TOKEN` is configured, the reporting job embeds available
screenshots and video for PASS and FAIL. Use an OAuth or personal access token
with permission to attach assets to the target repository; the default Actions
token cannot upload inline attachments. A missing token or failed upload
leaves the direct downloads and combined artifact link in the review.
Neither workflow pushes product code.

The Windows job waits for gh-aw activation and skips runs blocked by the
daily AI quota. Check the activation job for the quota decision.

Before enabling Windows execution, configure the `trusted-ui-verification`
environment to require approval from maintainers and prevent self-review.
Disable admin bypass and restrict it to the protected workflow branch. The
preflight refuses an environment with no required reviewers. Approve only
trusted candidate builds: the installer and verifier share the Windows runner.
Tests that require authenticated IPC or shell package registration must report
BLOCKED when those prerequisites are unavailable on the unsigned CI build.

GitHub delivers the `check_run: completed` event for both passing and failing
checks. The trigger's preflight job condition skips nonmatching deliveries;
they never start a classifier or a Windows run.

GitHub artifacts are the only retained state. Verify both authored workflows
with `gh aw compile ui-verification-trigger ui-verification`, and run
`node --test .github/scripts/ui-verification/*.test.cjs` for helper regressions.

The workflows own admission, AI selection, input preparation, dispatch, and
reporting. `ui-verifier` is the only custom agent. Select it directly in
Copilot for local testing and supply the exact installed build, your claims,
and any output requirements. It uses `powertoys-verification`
without depending on workflow scripts.

If you ran the verifier locally, put a **Local UI verification** note inside
the PR's collapsed **AI-generated summary**. Include the tested revision or
build, behaviors, verdict, and an accessible evidence link. Do not edit the
human-authored sections. The trigger reads the note as context; it does not
count it as a verified run or skip Windows because of that note alone.
