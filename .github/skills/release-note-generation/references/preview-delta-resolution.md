# Preview delta resolution

Preview notes describe the target candidate relative to the previous published release that predates the candidate queue time:

1. Prefer published releases on the **same `Major.Minor` release train** as the candidate tag (for example `0.104.*` for `v0.104.3631`, or `0.103.*` for a `0.103` hotfix).
2. If no published release exists on the candidate's `Major.Minor` train yet (for example the first `0.105` preview), select the **highest preceding `Major.Minor` train** (for example `0.104.*` rather than a later-published `0.103.*` hotfix), falling back to all eligible releases only when no lower `Major.Minor` train exists.
3. Within the selected train, when `-SourceBranch` is provided, skip only prereleases positively identified as belonging to the opposite branch track (so a `main` Dev preview skips a `stable` `Release preview` and a `stable` `Release preview` skips a `main` `Dev preview`), while **never** silently skipping past a newer non-prerelease (GA or promoted preview) or a newer unclassifiable prerelease. Fall back to the newest release on that train if every release belongs to the opposite prerelease track (for example the first `stable` `Release preview` after branching from `main`).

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
