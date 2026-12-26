# PowerToys contributor's guide

Below is our guidance for reporting issues, proposing new features, and submitting contributions via Pull Requests (PRs). Our philosophy is to understand the problem and scenarios first, which is why we follow this pattern before work starts.

1. There is an issue.
2. There has been a conversation.
3. There is agreement on the problem, the fit for PowerToys, and the solution to the problem (implementation).

## Filing an issue

**Importance of Filing an Issue First**

Please follow this rule to help eliminate wasted effort and frustration, and to ensure an efficient and effective use of everyone's time:

> 👉 If you have a question, think you've discovered an issue, or would like to propose a new feature, please find/file an issue **BEFORE** starting work to fix/implement it.

When requesting new features or enhancements, providing additional evidence, data, tweets, blog posts, or research is extremely helpful. This information gives context to the scenario that may otherwise be lost.

- Unsure whether it's an issue or feature request? File an issue.
- Have a question that isn't answered in the docs, videos, etc.? File an issue.
- Want to know if we're planning a particular feature? File an issue.
- Got a great idea for a new utility or feature? File an issue/request/idea.
- Don't understand how to do something? File an issue/Community Guidance Request.
- Found an existing issue that describes yours? Great! Upvote and add additional commentary, info, or repro steps.

A quick search before filing an issue could be helpful. It's likely someone else has found the same problem, and they may even be working on or have already contributed a fix!

### Indicating interest in issues

To let the team know which issues are important, upvote by clicking the [+😊] button and the 👍 icon on the original issue post. Avoid comments like "+1" or "me too" as they clutter the discussion and make it harder to prioritize requests.

---

## Contributing fixes or features

Please comment on our [Would you like to contribute to PowerToys?](https://github.com/microsoft/PowerToys/issues/28769) thread to let us know you're interested in working on something before you start. This helps avoid multiple people unexpectedly working on the same thing and ensures everyone is clear on what should be done. It's less work for everyone to establish this up front.

### Localization issues

For localization issues, please file an issue to notify our internal localization team, as community PRs for localization aren't accepted. Localization is handled exclusively by the internal Microsoft team.

### To spec or not to spec

A key point is for everyone to understand the approach that will be taken. We want to be sure that any work done will be accepted. Larger-scope items will require a spec to outline the approach and allow for discussion. Specs help collaborators consider different solutions, describe feature behavior, and plan for errors. Achieving agreement in a spec before writing code often results in simpler code and less wasted effort.

Once a team member has agreed with your approach, proceed to the "Development" section below. Team members are happy to help review specs and guide them to completion.

### Help wanted

Once the team has approved an issue/spec approach, development can proceed. If no developers are immediately available, the spec may be parked and labeled "Help Wanted," ready for a developer to get started. For development opportunities, visit [Issues labeled Help Wanted](https://github.com/microsoft/PowerToys/labels/Help%20Wanted).

---

## Development

Follow the [development guidelines](https://github.com/microsoft/PowerToys/blob/main/doc/devdocs/readme.md).

### Pull request descriptions must be written by a human

A PR does more than change code. It also passes what you learned to the maintainers. To do that, you must explain the change in your own words. If you cannot explain a change, you do not understand what it does to the code base. If you do not understand it, a maintainer cannot be expected to understand it either.

Follow the [PR template](https://github.com/microsoft/PowerToys/blob/main/.github/pull_request_template.md):

- **You must write "What and why" and "How I verified it" yourself.** Explain what the PR changes, why, and what you tried yourself. Do not let an AI tool, agent, or bot write these sections.
- **Be honest about testing.** If you didn't test the change yourself, write that in "How I verified it", with the reason and what is still unverified. That is better than claiming tests you didn't run.
- **The other sections may be filled by you or by an AI tool:** "What's new", "Screenshots", "Linked issues", and the PR checklist. "What's new" is a short, high-level list of what changed. You are still responsible for everything in your PR.
- **Only you can tick the "Ownership" checkbox.** It says you reviewed the changes and take responsibility for them. An AI tool must leave it unticked.
- **Show UI changes.** For UI changes, add before and after screenshots or a short video in the "Screenshots" section. Keep them visible, not in a collapsed section.
- **Put long or generated content in the collapsed "More details" section** at the end, for example test lists, test output, and notes per file.
- **If maintainers think "What and why" or "How I verified it" was not written by a human, they can close the PR without further review.**
- You may use an agent to translate your own text from your native language to English, but the original text must still be your own words.

### Naming features and functionality

Names should be descriptive and straightforward, clearly reflecting functionality and usefulness.

### Becoming a collaborator on the PowerToys team

Be an active community member! Make helpful contributions by filing bugs, offering suggestions, developing fixes and features, conducting code reviews, and updating documentation.

When the time comes, Microsoft will reach out to you about becoming a formal team member. Just make sure they have a way to contact you. 😊

---

## Thank you

Thank you in advance for your contribution! We appreciate your help in making PowerToys a better tool for everyone.
