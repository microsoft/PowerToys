<!--
"What and why" and "How I verified it" must be written by you, the author, in your own words.
The other sections may be filled by you or by an AI tool.
Put long or generated content (test lists, test output, notes per file) in the collapsed section at the end.
See https://github.com/microsoft/PowerToys/blob/main/CONTRIBUTING.md#pull-request-descriptions-must-be-written-by-a-human
-->

## What and why
_Author: replace this line with a few sentences in your own words: what this PR changes and why._

## How I verified it
_Author: replace this line with what you tested yourself: steps, scenarios, hardware. If you didn't test it yourself, say so, why, and what is still unverified._

---

## What's new
<!-- You or an AI tool. A short, high-level list of what changed: new or changed behavior, UI, settings, APIs. Not a list of files or tests; those go in More details. -->

## Screenshots
<!-- Needed for UI changes: before and after screenshots, or a short video. Keep them visible, not in the collapsed section. Remove this section if there is no UI change. -->
| Before | After |
|--------|-------|
|        |       |

## Linked issues
<!-- "Closes:" for issues this PR fixes, "Relates to:" for others. One issue per line. -->
- Closes: #xxx

---

## PR checklist
- [ ] **Ownership:** I reviewed these changes and take responsibility for this contribution
- [ ] **Communication:** I've discussed this with core contributors already. If the work hasn't been agreed, this work might be rejected
- [ ] **Tests:** Added/updated and all pass
- [ ] **Localization:** All end-user-facing strings can be localized
- [ ] **Dev docs:** Added/updated
- [ ] **New binaries:** Added on the required places
   - [ ] [JSON for signing](https://github.com/microsoft/PowerToys/blob/main/.pipelines/ESRPSigning_core.json) for new binaries
   - [ ] [WXS for installer](https://github.com/microsoft/PowerToys/blob/main/installer/PowerToysSetup/Product.wxs) for new binaries and localization folder
   - [ ] [YML for CI pipeline](https://github.com/microsoft/PowerToys/blob/main/.pipelines/ci/templates/build-powertoys-steps.yml) for new test projects
   - [ ] [YML for signed pipeline](https://github.com/microsoft/PowerToys/blob/main/.pipelines/release.yml)
- [ ] **Documentation updated:** If checked, please file a pull request on [our docs repo](https://github.com/MicrosoftDocs/windows-uwp/tree/docs/hub/powertoys) and link it here: #xxx

---

<details>
<summary>More details (tests, notes per file)</summary>

<!-- Optional. Long or generated content: test lists, test output, notes per file. Remove this block if you don't need it. -->

</details>
