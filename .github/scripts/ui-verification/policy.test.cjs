// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license.
'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const { API, evaluate, reviewGate, cleanSummary, changedPaths, parseClaims, digest } = require('./gate.cjs');
const {
  admitEvent, priorSuccess, validateReceipt, reviewContext, dispatchInputs, assertPreflight, loadSelectionSource,
} = require('./trigger-inputs.cjs');
const bot = { id: 99, login: 'copilot-pull-request-reviewer[bot]', type: 'Bot' };
const head = 'a'.repeat(40);
const clean = { id: 10, user: bot, commit_id: head, state: 'COMMENTED',
  submitted_at: '2026-12-01T10:00:00Z', body: 'Copilot reviewed all changed files and generated no comments.' };
const oldComment = { user: bot, created_at: '2026-12-01T09:00:00Z', updated_at: '2026-12-01T09:00:00Z' };
const input = overrides => ({ head, reviews: [clean], reviewComments: [], threads: [], issueComments: [], ...overrides });
test('clean completed current-head review permits normal summary prose', () => assert.equal(reviewGate(input()).eligible, true));
for (const state of ['PENDING', 'DISMISSED', 'CHANGES_REQUESTED']) {
  test(`latest ${state} review blocks`, () => assert.equal(reviewGate(input({ reviews: [{ ...clean, state }] })).eligible, false));
}
test('no review and stale head block', () => {
  assert.equal(reviewGate(input({ reviews: [] })).eligible, false);
  assert.equal(reviewGate(input({ reviews: [{ ...clean, commit_id: 'b'.repeat(40) }] })).eligible, false);
});
test('resolving every finding without new clean review is insufficient', () => {
  const data = input({ reviewComments: [{ ...oldComment, pull_request_review_id: 10 }],
    threads: [{ isResolved: true, comments: [{ reviewId: 10 }] }] });
  assert.equal(reviewGate(data).eligible, false);
  assert.equal(reviewGate({ ...data, reviews: [clean, { ...clean, id: 11 }] }).eligible, true);
});
test('all unresolved threads block, even human or outdated', () => {
  assert.equal(reviewGate(input({ threads: [{ isResolved: false, comments: [] }] })).eligible, false);
});
test('latest review per identity, never an old clean review or clean alias', () => {
  assert.equal(reviewGate(input({ reviews: [{ ...clean, id: 12, state: 'DISMISSED' }, clean] })).eligible, false);
  assert.equal(reviewGate(input({ reviews: [clean, { ...clean, id: 11,
    user: { id: 100, login: 'copilot-pull-request-reviewer', type: 'Bot' }, commit_id: 'old' }] })).eligible, false);
});
test('latest submitted review takes precedence even when opened earlier', () => {
  const approval = { ...clean, id: 11 };
  const laterFinding = { ...clean, id: 9, state: 'CHANGES_REQUESTED', submitted_at: '2026-12-01T10:01:00Z' };
  assert.equal(reviewGate(input({ reviews: [laterFinding, approval] })).eligible, false);
  assert.equal(reviewGate(input({ reviews: [approval, laterFinding] })).eligible, false);
});
test('summary recognizes explicit zero findings but fails closed on unknown or contradictory summaries', () => {
  for (const body of ['## Pull request overview\nCopilot reviewed 2 out of 2 changed files and generated no comments.',
    'Copilot reviewed 2 out of 2 changed files in this pull request and generated no comments.',
    'Copilot generated no new comments.', '**Findings:** None', '- **Comments generated:** 0 new']) {
    assert.equal(cleanSummary({ ...clean, body }), true, body);
  }
  for (const body of ['', 'Review skipped', '**Findings:** 1\nCopilot generated no new comments.',
    '> **Findings:** None', 'Example: 0 open findings', '```\nFindings: None\n```',
    '**Findings:** None\nPreviously missed (1)', '~~~markdown\nFindings: None\n~~~',
    'Copilot quotes an example that generated no comments.']) {
    assert.equal(cleanSummary({ ...clean, body }), false, body);
  }
});
test('failed, skipped and incomplete review cannot be rescued by a zero count or approval', () => {
  for (const body of ['Review skipped', 'Review failed', 'Review was incomplete',
    "Copilot couldn't review these files.", 'Copilot was unable to review this pull request.',
    'One or more issues must be addressed before approval',
    'Copilot reviewed 0 out of 2 changed files in this pull request and generated no comments.',
    'Copilot reviewed 1 out of 2 changed files in this pull request and generated no comments.']) {
    for (const state of ['COMMENTED', 'APPROVED']) {
      assert.equal(cleanSummary({ ...clean, state, body: `${body}\nFindings: None` }), false, body);
    }
  }
});
test('observed v2 closer-look summary with zero issues is not a clean review, including approval', () => {
  // Public microsoft/PowerToys#53036, review 6462759323.
  const body = '<!-- ccr-overview-v2 -->\n\n### 🔵 Needs a closer look\n\n' +
    'Human assessment is needed because archive-reuse, PR-selection, and baseline-comparison edge cases ' +
    'could produce misleading verification results or leave unverified scope unreported.\n\n**No open issues** 🎉';
  for (const state of ['COMMENTED', 'APPROVED']) {
    assert.equal(cleanSummary({ ...clean, state, body }), false);
    assert.equal(cleanSummary({ ...clean, state, body: '<!-- ccr-overview-v2 -->\n\n### 🟡 Changes recommended\n' +
      '<summary><strong>3 open issues</strong></summary>\nFindings: None' }), false);
  }
});
test('captured v2 Approval recommended disposition is clean; unknown, quoted or contradictory dispositions block', () => {
  // Captured fixture in mfittko/dev-loops#2291, linked from issue #2290.
  const body = '<!-- ccr-overview-v2 -->\n## Copilot review overview\n\n### 🟢 Approval recommended\n\n' +
    'Reviewed the changes and everything looks good. No blocking concerns were found.';
  assert.equal(cleanSummary({ ...clean, body }), true);
  assert.equal(cleanSummary({ ...clean, body: body.replace('🟢 ', '') }), true);
  for (const invalid of [body.replace('Approval recommended', 'New disposition'),
    body.replace('### 🟢 Approval recommended', '> ### 🟢 Approval recommended'),
    body.replace('### 🟢 Approval recommended', '```\n### 🟢 Approval recommended\n```'),
    body + '\n<summary><strong>1 open issue</strong></summary>',
    body + "\nCopilot couldn't review these files.", body + '\n### 🔵 Needs a closer look']) {
    assert.equal(cleanSummary({ ...clean, body: invalid }), false);
    assert.equal(cleanSummary({ ...clean, state: 'APPROVED', body: invalid }), false);
  }
  assert.equal(reviewGate(input({ reviews: [{ ...clean, body }],
    reviewComments: [{ pull_request_review_id: clean.id }] })).eligible, false);
});
test('pending human review and outstanding Copilot request block', () => {
  assert.equal(reviewGate(input({ reviews: [clean, { id: 11, state: 'PENDING', user: { id: 2 } }] })).eligible, false);
  assert.equal(reviewGate(input({ requestedReviewers: [bot] })).eligible, false);
});
test('new Copilot conversation comment blocks; human comment does not', () => {
  const comment = { user: bot, created_at: '2026-12-01T10:01:00Z', updated_at: '2026-12-01T10:01:00Z' };
  assert.equal(reviewGate(input({ issueComments: [comment] })).eligible, false);
  assert.equal(reviewGate(input({ issueComments: [{ ...comment, user: { id: 2, type: 'User', login: 'human' } }] })).eligible, true);
});
test('new finding attached to an older review after the clean review blocks', () => {
  assert.equal(reviewGate(input({ reviewComments: [{ pull_request_review_id: 1, user: bot,
    created_at: '2026-12-01T10:01:00Z', updated_at: '2026-12-01T10:01:00Z' }] })).eligible, false);
});
test('edits to old Copilot issue and inline comments invalidate a later clean review', () => {
  for (const field of ['issueComments', 'reviewComments']) {
    const edited = { ...oldComment, pull_request_review_id: 1, updated_at: '2026-12-01T10:01:00Z' };
    assert.equal(reviewGate(input({ [field]: [oldComment] })).eligible, true);
    assert.equal(reviewGate(input({ [field]: [edited] })).reason, 'new-copilot-conversation-comment');
    assert.equal(reviewGate(input({ [field]: [{ ...edited, updated_at: clean.submitted_at }] })).eligible, false);
  }
});
test('unknown comment authors or Copilot timestamps fail closed, not silently clean', () => {
  for (const field of ['issueComments', 'reviewComments']) {
    for (const comment of [{ pull_request_review_id: 1 }, { ...oldComment, user: null },
      { ...oldComment, created_at: undefined }, { ...oldComment, updated_at: undefined },
      { ...oldComment, updated_at: 'invalid' }, { ...oldComment, updated_at: '2020' },
      { ...oldComment, updated_at: '2026-12-01T08:00:00Z' }]) {
      assert.equal(reviewGate(input({ [field]: [comment] })).eligible, false);
    }
  }
});
test('a human using a recognized bot login cannot supply a clean review or Bot request', () => {
  const human = { ...bot, type: 'User' };
  assert.equal(reviewGate(input({ reviews: [{ ...clean, user: human }] })).reason, 'no-copilot-review');
  assert.equal(reviewGate(input({ requestedReviewers: [human] })).reason, 'review-requested');
});
test('REST pagination reads every page; blocks foreign next links', async () => {
  const responses = [
    { data: [{ id: 1 }], link: '<https://api.github.com/repos/a/b/reviews?page=2>; rel="next"' },
    { data: [{ id: 2 }], link: null },
  ];
  const api = new API({ repository: 'a/b', token: 'test', fetcher: async () => {
    const response = responses.shift();
    return { ok: true, json: async () => response.data, headers: { get: () => response.link } };
  } });
  assert.deepEqual(await api.pages('repos/a/b/reviews'), [{ id: 1 }, { id: 2 }]);
  await assert.rejects(() => api.request('https://evil.example/steal'), /Foreign/);
});
test('paged review findings cannot be hidden on a later page', async () => {
  const api = new API({ repository: 'a/b', token: 'test' });
  let page = 0;
  api.request = async () => ++page === 1 ?
    { data: [], link: '<https://api.github.com/repos/a/b/comments?page=2>; rel="next"' } :
    { data: [{ pull_request_review_id: 10 }], link: null };
  assert.equal(reviewGate(input({ reviewComments: await api.pages('repos/a/b/comments') })).eligible, false);
});
test('GraphQL paginates review threads and never silently truncates comments', async () => {
  const api = new API({ repository: 'a/b', token: 'test' });
  let page = 0;
  api.request = async () => ({ data: { data: { repository: { pullRequest: { reviewThreads: {
    nodes: [{ isResolved: ++page === 1, comments: { nodes: [], pageInfo: { hasNextPage: false } } }],
    pageInfo: { hasNextPage: page === 1, endCursor: 'next' },
  } } } } } });
  const threads = await api.threads(1);
  assert.equal(threads.length, 2);
  assert.equal(reviewGate(input({ threads })).eligible, false);
});
test('the sole GraphQL reviewer source paginates late Bot requests and preserves human type', async () => {
  const api = new API({ repository: 'a/b', token: 'test' });
  let page = 0;
  api.request = async () => ({ data: { data: { repository: { pullRequest: { reviewRequests: {
    nodes: ++page === 1 ? [{ requestedReviewer: { __typename: 'User', login: bot.login } }] :
      [{ requestedReviewer: { __typename: 'Bot', login: 'copilot-pull-request-reviewer' } }],
    pageInfo: { hasNextPage: page === 1, endCursor: 'next' },
  } } } } } });
  assert.equal(reviewGate(input({ requestedReviewers: await api.reviewRequests(1) })).eligible, false);
});
test('GraphQL thread and request pagination rejects nonconsecutive cursor cycles', async () => {
  for (const method of ['threads', 'reviewRequests']) {
    const field = method === 'threads' ? 'reviewThreads' : 'reviewRequests';
    const api = new API({ repository: 'a/b', token: 'test' });
    const cursors = ['a', 'b', 'a'];
    api.request = async () => ({ data: { data: { repository: { pullRequest: { [field]: {
      nodes: [], pageInfo: { hasNextPage: true, endCursor: cursors.shift() },
    } } } } } });
    await assert.rejects(() => api[method](1), /Invalid review-(?:thread|request) cursor/);
    assert.equal(cursors.length, 0);
  }
});
test('GraphQL errors, unknown requested reviewers and incomplete pagination metadata fail closed', async () => {
  for (const method of ['threads', 'reviewRequests']) {
    const field = method === 'threads' ? 'reviewThreads' : 'reviewRequests';
    for (const payload of [{ errors: [{ message: 'unavailable' }] }, { data: { repository: { pullRequest: {
      [field]: { nodes: [], pageInfo: {} },
    } } } }]) {
      const api = new API({ repository: 'a/b', token: 'test' });
      api.request = async () => ({ data: payload });
      await assert.rejects(() => api[method](1), /query failed|Missing or invalid/);
    }
  }
  for (const reviewer of [null, { __typename: 'Bot' }, { __typename: 'Unknown' }]) {
    const api = new API({ repository: 'a/b', token: 'test' });
    api.request = async () => ({ data: { data: { repository: { pullRequest: { reviewRequests: {
      nodes: [{ requestedReviewer: reviewer }], pageInfo: { hasNextPage: false },
    } } } } } });
    await assert.rejects(() => api.reviewRequests(1), /Unknown requested reviewer/);
  }
});
test('an oversized review thread is blocked instead of truncating inline findings', async () => {
  const api = new API({ repository: 'a/b', token: 'test' });
  api.request = async () => ({ data: { data: { repository: { pullRequest: { reviewThreads: {
    nodes: [{ isResolved: true, comments: { nodes: [], pageInfo: { hasNextPage: true } } }],
    pageInfo: { hasNextPage: false },
  } } } } } });
  await assert.rejects(() => api.threads(1), /exceeds 100 comments/);
});
test('readiness query rejects partial/error responses instead of assuming checks passed', async () => {
  for (const payload of [{ errors: [{ message: 'unavailable' }] }, { data: { repository: { pullRequest: {
    headRefOid: head, baseRefOid: 'base',
  } } } }, { data: { repository: { pullRequest: null } } }]) {
    const api = new API({ repository: 'a/b', token: 'test' });
    api.request = async () => ({ data: payload });
    await assert.rejects(() => api.readiness(1), /Missing or failed PR readiness/);
  }
});
const base = 'b'.repeat(40);
const merge = 'c'.repeat(40);
const repository = { full_name: 'a/b', default_branch: 'main' };
const pull = { number: 1, state: 'open', draft: false, head: { sha: head, repo: repository }, merge_commit_sha: merge,
  base: { sha: base, ref: 'main', repo: repository }, changed_files: 1, title: 'untrusted', body: 'also untrusted' };
const old = 'src/common/UI/Old.xaml';
const next = 'src/modules/NewPlus/ViewModels/NewName.cs';
const file = { filename: next, previous_filename: old, status: 'renamed' };
test('selection reads only the admitted PR inputs and rejects edits after admission', async () => {
  let current = pull;
  const route = 'repos/a/b/pulls/1';
  const api = {
    repository: 'a/b',
    request: async url => {
      assert.equal(url, route);
      return { data: current };
    },
    pages: async url => {
      assert.equal(url, `${route}/files`);
      return [file];
    },
  };
  const pinned = { pr: '1', merge, contextHash: digest([head, base, merge, pull.title, pull.body, [old, next]]) };
  assert.deepEqual((await loadSelectionSource(api, pinned)).paths, [old, next]);
  current = { ...pull, body: 'Edited description' };
  await assert.rejects(loadSelectionSource(api, pinned), /inputs changed/);
});
const buildUrl = 'https://dev.azure.com/shine-oss/62769a65-d989-45e3-803c-9ad21fcf2ea2/_build/results?buildId=396739';
const check = { id: 12, name: 'PowerToys CI', head_sha: head, status: 'completed', conclusion: 'success', details_url: buildUrl,
  app: { id: 9426, slug: 'azure-pipelines' } };
const status = { id: 13, context: 'PowerToys CI', state: 'success', target_url: buildUrl,
  creator: { id: 36771401, login: 'azure-pipelines[bot]', type: 'Bot' } };
const build = { id: 396739, status: 'completed', result: 'succeeded', definition: { id: 3 },
  sourceBranch: 'refs/pull/1/merge', sourceVersion: merge, triggerInfo: { 'pr.sourceSha': head, 'pr.number': '1' } };
const options = { githubRef: 'refs/heads/main' };
function mockApi({ pr = () => pull, reviews = () => [clean], checks = () => [check],
  statuses = [], azure = build, mergeParents = [{ sha: base }, { sha: head }] } = {}) {
  return {
    repository: 'a/b',
    request: async route => {
      if (/\/pulls\/[12]$/.test(route)) return { data: { ...pr(), number: Number(route.at(-1)) } };
      if (route.endsWith(`/git/commits/${merge}`)) return { data: { sha: merge, parents: mergeParents } };
      assert.equal(route, 'repos/a/b');
      return { data: repository };
    },
    pages: async route => route.endsWith('/reviews') ? reviews() :
      route.endsWith('/files') ? [file] :
        route.endsWith('/statuses') ? statuses :
          route.includes('/check-runs?') ? checks() : [],
    threads: async () => [], reviewRequests: async () => [],
    readiness: async () => ({ headRefOid: head, baseRefOid: base, mergeStateStatus: 'CLEAN' }),
    azureBuild: async id => typeof azure === 'function' ? azure(id) : azure,
  };
}
const evaluateCurrent = api => evaluate(api, 1);
test('latest exact status cannot be forged, stale, or point outside the pinned build URL', async () => {
  for (const override of [{ state: 'pending' }, { creator: { ...status.creator, id: 9 } },
    { target_url: `${buildUrl}&view=logs` }, { target_url: 'https://example.com?buildId=396739' }]) {
    const api = mockApi({ statuses: [{ ...status, ...override }, status], azure: () => assert.fail('Unexpected Azure call') });
    assert.equal((await evaluateCurrent(api)).reason, 'official-pr-ci-not-green');
  }
});
test('exact official Azure Check Run must be current, complete, and green', async () => {
  for (const checks of [[{ ...check, app: { ...check.app, id: 33 } }],
    [{ ...check, name: `${check.name} (job)` }], [{ ...check, head_sha: merge }],
    [check, { ...check, id: check.id + 1, status: 'in_progress', conclusion: null }]]) {
    assert.equal((await evaluateCurrent(mockApi({ checks: () => checks }))).reason, 'official-pr-ci-not-green');
  }
  assert.equal((await evaluateCurrent(mockApi({ statuses: [status],
    checks: () => [{ ...check, details_url: buildUrl.replace('396739', '396740') }] }))).reason, 'official-pr-ci-not-green');
});
test('build metadata must match the pinned successful definition, PR, head and test merge', async () => {
  for (const override of [{ id: 6 }, { status: 'inProgress' }, { result: 'partiallySucceeded' },
    { definition: { id: 4 } }, { sourceBranch: 'refs/pull/2/merge' }, { sourceVersion: head },
    { triggerInfo: { ...build.triggerInfo, 'pr.sourceSha': merge } },
    { triggerInfo: { ...build.triggerInfo, 'pr.number': '2' } }]) {
    assert.equal((await evaluateCurrent(mockApi({ azure: { ...build, ...override } }))).reason, 'official-ci-build-mismatch');
  }
  assert.equal((await evaluateCurrent(mockApi({ pr: () => ({ ...pull, merge_commit_sha: null }) }))).reason, 'missing-current-commit');
  assert.equal((await evaluateCurrent(mockApi({ pr: () => ({ ...pull, base: { ...pull.base, ref: 'stacked' } }) }))).reason,
    'not-default-base');
  assert.equal((await evaluateCurrent(mockApi({ mergeParents: [{ sha: 'd'.repeat(40) }, { sha: head }] }))).reason,
    'test-merge-parents-mismatch');
});
test('Azure API uses the fixed endpoint without forwarding the GitHub token', async () => {
  const api = new API({ repository: 'a/b', token: 'private', fetcher: async (url, init) => {
    assert.equal(url, 'https://dev.azure.com/shine-oss/62769a65-d989-45e3-803c-9ad21fcf2ea2/_apis/build/builds/396739?api-version=7.1');
    assert.deepEqual(init, { redirect: 'error' });
    return { ok: true, json: async () => build };
  } });
  assert.deepEqual(await api.azureBuild(396739), build);
});
test('a fork PR stops before querying reviews or accepting its green CI build', async () => {
  const fork = { ...pull, head: { ...pull.head, repo: { full_name: 'fork/b' } } };
  const result = await evaluateCurrent(mockApi({ pr: () => fork, reviews: () => assert.fail('Unexpected review lookup') }));
  assert.deepEqual(result, { eligible: false, reason: 'not-same-repository-head' });
});
test('head, base and merge races fail closed even after all gates pass', async () => {
  for (const override of [{ head: { sha: 'd'.repeat(40) } }, { base: { ...pull.base, sha: 'd'.repeat(40) } },
    { merge_commit_sha: 'd'.repeat(40) }, { head: { ...pull.head, repo: { full_name: 'fork/b' } } }]) {
    let reads = 0;
    const api = mockApi({ pr: () => ++reads === 3 ? { ...pull, ...override } : pull });
    assert.equal((await evaluateCurrent(api)).reason, 'head-base-or-merge-moved');
  }
});
test('new pending review or newer CI check during admission blocks', async () => {
  let reviewReads = 0, checkReads = 0;
  assert.equal((await evaluateCurrent(mockApi({ reviews: () =>
    ++reviewReads === 1 ? [clean] : [clean, { id: 11, state: 'PENDING' }] }))).reason, 'review-state-moved');
  assert.equal((await evaluateCurrent(mockApi({ checks: () =>
    ++checkReads === 1 ? [check] : [{ ...check, id: 22, conclusion: 'cancelled' }] }))).reason, 'official-pr-ci-moved');
});
const event = { repository, action: 'completed', check_run: check };
const admit = (api, payload = event, kind = 'check_run', opts = options) => admitEvent(api, payload, kind, opts);
test('only the exact green Azure check in the trusted repo wakes admission', async () => {
  const noNetwork = { repository: 'a/b', azureBuild: () => assert.fail('Unexpected Azure call') };
  for (const kind of ['push', 'status', 'pull_request_review', 'workflow_dispatch', 'workflow_run', 'schedule']) {
    assert.equal((await admit(noNetwork, event, kind)).eligible, false);
  }
  for (const override of [{ conclusion: 'failure' }, { status: 'in_progress' }, { name: 'Other CI' },
    { app: { ...check.app, id: 1 } }, { details_url: `${buildUrl}&view=logs` }]) {
    assert.equal((await admit(noNetwork, { ...event, check_run: { ...check, ...override } })).eligible, false);
  }
  assert.equal((await admit(noNetwork, { ...event, action: 'rerequested' })).eligible, false);
  assert.equal((await admit(noNetwork, { ...event, repository: { ...repository, full_name: 'fork/b' } })).eligible, false);
  assert.equal((await admit(noNetwork, event, 'check_run', { githubRef: 'refs/heads/topic' })).eligible, false);
});
test('the event ID and build must still match the latest official green check', async () => {
  for (const override of [{ id: check.id + 1 }, { details_url: buildUrl.replace('396739', '396740') }]) {
    assert.equal((await admit(mockApi({ checks: () => [{ ...check, ...override }] }))).reason,
      'event-not-latest-official-green-check');
  }
  assert.equal((await admit(mockApi({ checks: () => [], statuses: [status] }))).reason,
    'event-not-latest-official-green-check');
});
test('the Azure build selects one PR and preserves full changed scope including either side of renames', async () => {
  const result = await admit(mockApi(), { ...event, check_run: { ...check, pull_requests: [{ number: 2 }] } });
  assert.equal(result.eligible, true);
  assert.equal(result.pr, 1);
  assert.deepEqual(result.paths, [old, next]);
  assert.deepEqual(changedPaths([{ filename: 'README.md' }, file]), ['README.md', old, next]);
});
test('resolving comments cannot wake admission or rescue a non-clean current-head Copilot review', async () => {
  const api = mockApi();
  api.threads = async () => [{ isResolved: false, comments: [{ reviewId: clean.id }] }];
  assert.equal((await admit(api)).reason, 'unresolved-review-thread');
  api.threads = async () => [{ isResolved: true, comments: [{ reviewId: clean.id }] }];
  assert.equal((await admit(api, event, 'pull_request_review_thread')).reason, 'not-official-green-ci-event');
  assert.equal((await admit(api)).reason, 'latest-copilot-review-has-findings');
});
const claim = { behavior: 'Open the menu', paths: [old, next], expected: 'New entry is visible' };
test('handoff accepts only bounded changed-path claims and hashes all exact wire strings', async () => {
  const result = await admit(mockApi());
  const env = { GITHUB_RUN_ID: '23', GITHUB_RUN_ATTEMPT: '2' };
  const { inputs, hash } = dispatchInputs(result, JSON.stringify([claim]), env);
  assert.equal(hash, digest(['1', head, base, merge, '396739', '23', '2', inputs.claims]));
  assert.notEqual(hash, dispatchInputs(result, JSON.stringify([{ ...claim, expected: 'Different result' }]), env).hash);
  for (const invalid of [[], [{ ...claim, paths: ['src/unrelated.cs'] }], [{ ...claim, paths: ['../src/a'] }],
    [{ ...claim, behavior: ' ' }], [{ ...claim, pr: 2 }], [{ ...claim, expected: 'x'.repeat(501) }]]) {
    assert.throws(() => dispatchInputs(result, JSON.stringify(invalid), env), /claim/i);
  }
});
test('dispatch snapshot must match successful preflight step from this exact attempt', async () => {
  const env = { GITHUB_RUN_ID: '23', GITHUB_RUN_ATTEMPT: '2' };
  const expected = 'a'.repeat(64);
  const api = { repository: 'a/b', pages: async (route, key) => {
    assert.equal(route, 'repos/a/b/actions/runs/23/attempts/2/jobs');
    assert.equal(key, 'jobs');
    return [{ name: 'preflight', conclusion: 'success',
      steps: [{ name: `Admit UI snapshot ${expected}`, conclusion: 'success' }] }];
  } };
  await assertPreflight(api, env, expected);
  await assert.rejects(() => assertPreflight(api, env, 'b'.repeat(64)), /does not match/);
});
test('find the latest PR receipt without scanning global runs or using a later attempt', async () => {
  const goodRun = { id: 8, run_attempt: 2, workflow_id: 7, display_title: 'UI verification for PR 1',
    event: 'workflow_dispatch', head_branch: 'main', repository, head_repository: repository,
    path: '.github/workflows/ui-verification.lock.yml', status: 'completed', conclusion: 'success' };
  const runs = new Map([[12, { ...goodRun, id: 12, conclusion: 'failure' }],
    [11, { ...goodRun, id: 11, head_branch: 'other' }], [8, goodRun]]);
  let artifacts = [];
  const api = { repository: 'a/b', request: async route => {
    if (route.endsWith('/ui-verification.lock.yml')) return { data: { id: 7, path: goodRun.path } };
    const id = /\/runs\/(\d+)$/.exec(route)?.[1];
    if (id) return { data: runs.get(Number(id)) };
    assert.match(route, /\/actions\/artifacts\?name=ui-success-pr1/);
    return { data: { artifacts } };
  }, pages: async (route, key) => {
    assert.equal(key, 'jobs');
    assert.match(route, /\/attempts\/1\/jobs$/);
    return [{ name: 'windows', conclusion: /\/runs\/(?:12|8)\//.test(route) ? 'success' : 'failure' }];
  } };
  const scope = { pr: 1, defaultBranch: 'main' };
  assert.match((await priorSuccess(api, scope)).reason, /no completed verifier attempt/i);
  const receipt = (id, run, date) => ({ name: 'ui-success-pr1', id, size_in_bytes: 300, expired: false,
    created_at: `2026-12-${date}T00:00:00Z`, workflow_run: { id: run } });
  artifacts = [receipt(58, 8, 24), receipt(59, 12, 25), receipt(60, 11, 26)];
  const prior = await priorSuccess(api, scope);
  assert.equal(prior.run, 12);
  assert.equal(prior.attempt, 1);
  assert.equal(prior.artifact, 59);
});
test('incremental context keeps the full diff and needs proof from the selected run attempt', async () => {
  const result = await admit(mockApi());
  const receipt = { pr: 1, runAttempt: 2, head, base, merge, buildId: 396739, claims: [claim] };
  assert.throws(() => validateReceipt(receipt, 1, 3), /Invalid prior/);
  const context = reviewContext({ result, prior: { run: '1' }, receipt: validateReceipt(receipt, 1, 2),
    diffSince: 'ui-context/incremental.diff' });
  assert.deepEqual(context.previousVerification.claims, [claim]);
  assert.deepEqual(context.changedPaths, [old, next]);
  assert.equal(context.fullDiff, 'ui-context/full.diff');
  assert.equal(context.previousVerification.incrementalDiff, 'ui-context/incremental.diff');
  assert.equal(parseClaims(JSON.stringify([claim]), context.changedPaths).length, 1);
});
