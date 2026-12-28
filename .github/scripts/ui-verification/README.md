# Post-CI live UI verification

1. **Native Actions admission** re-reads current PR metadata: open, ready,
   no unresolved threads or pending requests/reviews, clean current-head
   Copilot review, passing GitHub readiness, and a successful matching public
   PowerToys Azure CI build. Only direct UI changes qualify. A previous
   successful checkpoint for the same UI fingerprint and policy skips execution.
2. **Windows** downloads just the x64 machine installer and its checksum from
   the Azure artifact manifest. The build's PR source SHA is checked separately
   from its test-merge SHA. The hosted runner uses the repository's existing
   installer and WinApp CLI helpers and one Windows Copilot CLI session, using
   `powertoys-verification` Scenario B against the installed bits. No build,
   second planner, dependency collector, or per-operation bridge. Unsupported
   scenarios are BLOCKED; never substitute an official or older build.
3. **Linux gh-aw reporting** reads the native result and evidence metadata,
   publishes a PR report through a native safe output, and links the standard
   Actions artifact containing MP4s, annotated PNGs, originals and logs.
   The artifact link is not a GitHub inline upload. No attachment token is
   required or passed to Windows, and Windows has no PR write permission.
   If report publication fails, rerun the report workflow for the same
   worker attempt while its evidence is retained; do not rerun Windows.

The tiny read-only observer is only a wake-up for review changes on fork PRs.
CI completions and the manual `pr` input also wake the same trusted gate; the
trigger does not authorize a run. Resolving a thread alone has no Actions
event. Manually recheck if that was the last gate to clear. Do not configure
this post-CI workflow as a prerequisite of itself.

The disposable runner executes candidate binaries. The installation/agent is
not the authority for PR publication, and its result is evidence, not proof
against malicious candidate code. The run is scoped to the current PR head
but GitHub metadata rereads are not atomic.

Run `node --test .github/scripts/ui-verification/*.test.cjs` and regenerate
`ui-verification.lock.yml` with `gh aw compile ui-verification` after changes to
the reporting Markdown.
