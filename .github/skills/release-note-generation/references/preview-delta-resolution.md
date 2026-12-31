# Preview delta resolution

Preview notes describe the target candidate relative to the previous published release that predates the candidate queue time:

1. Prefer published releases on the **same `Major.Minor` release train** as the candidate tag (for example `0.104.*` for `v0.104.3631`, or `0.103.*` for a `0.103` hotfix).
2. Within that train, when `-SourceBranch` is provided:
   - `refs/heads/main` prefers the latest published `main` Dev preview on that minor train so a mid-cycle `stable` hotfix on an older minor (such as `v0.103.3622` published after `v0.104.3581`) does not re-list already-announced `0.104` PRs.
   - `refs/heads/stable` prefers the latest published `stable` release or `Release preview` on that minor train, falling back to the latest `main` Dev preview on that train for the first `stable` Release preview after branching.
3. If no published release exists on the candidate's `Major.Minor` train yet (the first preview of a new minor version), fall back to the latest published release overall.

## Same lineage

When previous commit `P` is an ancestor of target commit `T`, use `P..T`. All represented PRs are added and none are removed.

If `T` is an ancestor of `P`, stop: the candidate is an automatic rollback relative to an already published release.

## Branch transition

When `P` and `T` diverge:

```text
M = merge-base(P, T)
Previous side = M..P
Target side   = M..T
Added         = Target identities - Previous identities
Removed       = Previous identities - Target identities
```

Compare each side against the other commit's full reachable history, not only
the commits after the merge base. Stable cherry-picks can appear after the
merge base even when the same PR was merged into `main` earlier. Equal PR
identities or equivalent patches anywhere in the opposite history cancel.
Compare delta records against stable patch-ID sets built from each tip's full
reachable history, including root commits. Do not use `git cherry` for this:
it excludes shared history before the merge base from patch comparison.
Aggregate merge commits with no independent patch also cancel when all
merged-in parents (excluding the first parent) are ancestors of the opposite
tip; they are not independent release-note changes. A shared first parent
alone does not make a feature merge a promotion.

Resolve commit identity in this order:

1. Squash subject ending in `(#<number>)`.
2. Merge subject containing `Merge pull request #<number>`.
3. GitHub-associated PR for the commit.
4. `cherry picked from commit <sha>` and the source commit's PR.
5. Stable patch ID shared across the two sides.
6. Unattributed commit identity.

PR number is the semantic identity. Equal PR numbers cancel even when cherry-picking changed the SHA.

Do not invent attribution for aggregate promotion commits. If a promotion manifest is unavailable, preserve unresolved commits in `unattributed-commits.json` and surface them in the final review section.
