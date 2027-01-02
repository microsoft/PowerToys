# Pull request intake

The workflow in `.github/workflows/pr-intake.yml` applies deterministic product
labels to all pull requests and runs intake checks on non-draft pull requests.
It does not call any AI model and does not execute any code from the pull
request head; the Node script reads all pull request data through the GitHub
API.

## Flow

1. Read the current PR and changed files through the GitHub API.
2. Add recognized `Product-*` labels from the historical path mapping. The
   longest path prefix wins, generic Settings/General labels are suppressed
   when a more specific product matches, and existing product labels are never
   removed.
3. Re-fetch mergeability a few
   times when GitHub still reports it as unknown so a conflicting PR is never
   treated as ready by default.
4. Deterministically validate closing issue references, merge conflicts,
   whether visual evidence is present, and whether the author wrote the
   **What and why** and **How I verified it** sections.
5. Require visual evidence only when the changed paths touch product UI files.
6. Keep a single canonical comment in sync and manage the `Ready for review`
   and `Needs-Author-Feedback` lifecycle labels.

Product labeling is additive. Intake never removes an existing product label,
and a pull request that touches multiple mapped roots receives each matching
label. Draft pull requests receive product labels but skip readiness checks.

## Comment behavior

- If there is anything for the author to act on or consider, a single canonical
  comment is posted or updated.
- If the PR is clean and a previous intake comment exists, it is replaced with a
  short all-clear note.
- If the PR is clean and no intake comment exists, nothing is posted.

Missing issue references and empty author sections are advisory.
Explicitly invalid references, merge
conflicts, unknown mergeability, and missing required visual evidence block
readiness. Draft PR events run deterministic path labeling, remove intake
lifecycle labels, delete trusted canonical intake comments, and then stop.
Marking a draft ready triggers full intake.

The existing resource-management policy closes PRs that retain
`Needs-Author-Feedback` for seven inactive days. PR synchronization is handled
by this workflow rather than the legacy policy responder.

## Author sections reminder

The PR template asks the author to write **What and why** and **How I verified
it** in their own words. An AI tool may fill only **What's new**,
**Screenshots**, **Linked issues**, and the **PR checklist**. Intake recommends
writing each author section that has no visible text. The template's
`_Author: replace this line ..._` placeholder, HTML comments, and collapsed
`<details>` blocks don't count. A section whose heading is missing (an older
template or a free-form body) is not checked. The reminder never blocks
readiness, and intake does not check the **Ownership** checkbox.

## Robustness limits

- Section headings longer than `MAX_SECTION_TITLE_LENGTH` are ignored, and
  `<details>` tags are scanned in one pass, so a crafted body cannot cause slow
  matching.
- Closing references parsed from the untrusted PR body are capped
  (`MAX_CLOSING_REFERENCES`) and verified with bounded concurrency
  (`CLOSING_VERIFY_CONCURRENCY`) so a crafted body cannot exhaust the API rate
  limit.

Run the focused tests with:

```console
node --test .github\scripts\pr-intake\tests\pr-intake.test.mjs
```
