// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license.
'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { reviewGate, cleanSummary, directUI, projection, digest, reusable } = require('./policy.cjs');
const { API, evaluate, policyDigest } = require('./gate.cjs');
const { candidates, runController } = require('./controller.cjs');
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
for (const filename of ['src/modules/peek/Peek.UI/Window.xaml',
  'src/modules/fancyzones/editor/MainWindow.xaml.cs', 'src/modules/NewPlus/res/Menu.rc',
  'src/modules/powerrename/PowerRenameUI.cpp', 'src/settings-ui/Settings.UI/Assets/icon.svg',
  'src/modules/Hosts/Hosts/Resources/en-US/Resources.resw']) {
  test(`direct UI: ${filename}`, () => assert.equal(directUI({ filename }), true));
}
for (const filename of ['src/common/utils/Foo.cpp', 'src/modules/Hosts/Hosts/Models/Host.cs',
  'src/modules/AdvancedPaste/AdvancedPaste/ViewModels/MainViewModel.cs',
  'src/modules/Hosts/Hosts.UnitTests/WindowTests.cs', 'tools/build/build.ps1', 'README.md']) {
  test(`not indirect UI: ${filename}`, () => assert.equal(directUI({ filename }), false));
}
test('native changed UI call counts but context-only UI call does not', () => {
  const filename = 'src/modules/widget/main.cpp';
  assert.equal(directUI({ filename, patch: '@@ -1 +1 @@\n-ShowWindow(a, SW_HIDE);\n+ShowWindow(a, SW_SHOW);' }), true);
  assert.equal(directUI({ filename, patch: '@@ -1 +1 @@\n ShowWindow(a, SW_HIDE);\n-int x=1;\n+int x=2;' }), false);
  assert.equal(directUI({ filename, patch: '@@ -1 +1 @@ LRESULT MainWndProc(HWND hwnd)\n-int x=1;\n+int x=2;' }), true);
  assert.equal(directUI({ filename: 'src/modules/ZoomIt/ZoomIt.cpp',
    patch: '@@ -1 +1 @@\n-case WM_LBUTTONDOWN:\n+case WM_RBUTTONDOWN:' }), true);
  assert.equal(directUI({ filename: 'src/modules/widget/Core/main.hpp',
    patch: '@@ -1 +1 @@\n-ShowWindow(a, SW_HIDE);\n+ShowWindow(a, SW_SHOW);' }), true);
  assert.equal(directUI({ filename: 'src/modules/widget/Core/main.hpp',
    patch: '@@ -1 +1 @@\n ShowWindow(a, SW_HIDE);\n-int x=1;\n+int x=2;' }), false);
});
test('rename out of UI still direct; delete resource still direct', () => {
  assert.equal(directUI({ filename: 'src/modules/a/Core/a.dat', previous_filename: 'src/modules/a/Views/a.xaml' }), true);
  assert.equal(directUI({ filename: 'src/modules/a/Views/a.xaml', status: 'removed' }), true);
});
const tree = [{ path: 'src/modules/a/App/MainWindow.xaml', sha: 'old' }];
test('UI fingerprint ignores non-UI-only commits but changes for UI additions/deletions/rename', () => {
  const file = { filename: 'src/modules/a/App/MainWindow.xaml', status: 'modified' };
  const next = tree.map(f => f.path === file.filename ? { ...f, sha: 'new' } : f);
  const hash = digest(projection([file], tree, next));
  assert.equal(hash, digest(projection([file, { filename: 'src/common/utils/Foo.cpp', status: 'modified' }], tree, next)));
  assert.notEqual(hash, digest(projection([{ ...file, status: 'removed' }], tree, [])));
  assert.notEqual(hash, digest(projection([{ ...file, status: 'added' }], [], next)));
  assert.notEqual(hash, digest(projection([{ ...file, status: 'renamed', previous_filename: 'src/modules/a/App/Old.xaml' }], tree, next)));
});
const cache = { pr: 1, fingerprint: 'f', policyDigest: 'p', workflowId: 7, defaultBranch: 'main', repository: 'a/b' };
const run = { conclusion: 'success', status: 'completed', workflow_id: 7, event: 'workflow_dispatch', head_branch: 'main',
  repository: { full_name: 'a/b' }, head_repository: { full_name: 'a/b' } };
const artifacts = [{ name: 'ui-success-v2-pr1-f-p', size_in_bytes: 10, expired: false }];
test('reuse requires successful completed trusted workflow and explicit success receipt', () => {
  assert.equal(reusable(run, artifacts, cache), true);
  for (const conclusion of ['failure', 'cancelled', 'skipped', null, 'timed_out']) {
    assert.equal(reusable({ ...run, conclusion }, artifacts, cache), false);
  }
  assert.equal(reusable({ ...run, status: 'in_progress' }, artifacts, cache), false);
  assert.equal(reusable({ ...run, workflow_id: 99 }, artifacts, cache), false);
  assert.equal(reusable({ ...run, event: 'workflow_run' }, artifacts, cache), true);
  assert.equal(reusable({ ...run, event: 'pull_request_target' }, artifacts, cache), false);
  assert.equal(reusable({ ...run, event: 'pull_request' }, artifacts, cache), false);
  assert.equal(reusable({ ...run, head_branch: 'other' }, artifacts, cache), false);
  assert.equal(reusable({ ...run, head_repository: { full_name: 'fork/b' } }, artifacts, cache), false);
  assert.equal(reusable(run, [{ ...artifacts[0], name: 'ui-success-v1-pr1-f-p' }], cache), false);
  assert.equal(reusable(run, [], cache), false);
  assert.equal(reusable(run, [{ ...artifacts[0], expired: true }], cache), false);
  assert.equal(reusable(run, artifacts, { ...cache, fingerprint: 'new-ui' }), false);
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
const pull = { number: 1, state: 'open', draft: false, head: { sha: head }, merge_commit_sha: merge,
  base: { sha: base, ref: 'main', repo: repository }, changed_files: 1, title: 'untrusted', body: 'also untrusted' };
const old = 'src/common/UI/Old.xaml';
const next = 'src/modules/NewPlus/View.xaml';
const file = { filename: next, previous_filename: old, status: 'renamed' };
const buildUrl = 'https://dev.azure.com/shine-oss/62769a65-d989-45e3-803c-9ad21fcf2ea2/_build/results?buildId=396739';
const check = { id: 12, name: 'PowerToys CI', head_sha: head, status: 'completed', conclusion: 'success', details_url: buildUrl,
  app: { id: 9426, slug: 'azure-pipelines' } };
const status = { id: 13, context: 'PowerToys CI', state: 'success', target_url: buildUrl,
  creator: { id: 36771401, login: 'azure-pipelines[bot]', type: 'Bot' } };
const build = { id: 396739, status: 'completed', result: 'succeeded', definition: { id: 3 },
  sourceBranch: 'refs/pull/1/merge', sourceVersion: merge, triggerInfo: { 'pr.sourceSha': head, 'pr.number': '1' } };
const options = { root: path.resolve(__dirname, '..', '..', '..'), githubRef: 'refs/heads/main' };
function mockApi({ pr = () => pull, reviews = () => [clean], checks = () => [check],
  statuses = [], azure = build, associated = [pull], mergeParents = [{ sha: base }, { sha: head }] } = {}) {
  return {
    repository: 'a/b',
    request: async route => {
      if (/\/pulls\/[12]$/.test(route)) return { data: { ...pr(), number: Number(route.at(-1)) } };
      if (route.includes('/git/trees/')) return { data: { tree: route.includes(base) ?
        [{ path: old, sha: 'before' }] : [{ path: next, sha: 'after' }] } };
      if (route.endsWith(`/git/commits/${merge}`)) return { data: { sha: merge, parents: mergeParents } };
      if (route.endsWith('/ui-verification-worker.yml')) return { data: { id: 7 } };
      assert.equal(route, 'repos/a/b');
      return { data: repository };
    },
    pages: async route => route.endsWith('/reviews') ? reviews() :
      route.endsWith('/files') ? [file] :
        route.endsWith('/statuses') ? statuses :
          route.includes('/check-runs?') ? checks() : route.endsWith(`/commits/${head}/pulls`) ? associated : [],
    threads: async () => [], reviewRequests: async () => [],
    readiness: async () => ({ headRefOid: head, baseRefOid: base, mergeStateStatus: 'CLEAN' }),
    azureBuild: async id => typeof azure === 'function' ? azure(id) : azure,
  };
}
const evaluateCurrent = api => evaluate(api, 1, { ...options, checkReuse: false });

test('policy digest ignores checkout line endings and changes with runtime dependencies', t => {
  const { root } = options;
  const expected = policyDigest(root);
  const readFile = fs.readFileSync;
  let modified;
  t.mock.method(fs, 'readFileSync', (file, encoding) => {
    const text = readFile(file, encoding).replace(/\r?\n/g, '\r\n');
    return file === modified ? `${text}\r\n# changed\r\n` : text;
  });
  assert.equal(policyDigest(root), expected);
  for (const file of ['.github/skills/powertoys-verification/SKILL.md',
    '.github/skills/powertoys-verification/scripts/pt-state.ps1', '.pipelines/InstallWinAppCli.ps1',
    '.pipelines/WinAppCli.Common.ps1', '.pipelines/winapp-cli/release.json', '.pipelines/installPowertoys.ps1']) {
    modified = path.join(root, file);
    assert.notEqual(policyDigest(root), expected, file);
  }
});

test('native admission exposes only pinned metadata and both rename paths, even without owning projects', async () => {
  for (const api of [mockApi(), mockApi({ statuses: [status], checks: () => [] })]) {
    const result = await runController(api, { inputs: { pr: '1' } }, 'workflow_dispatch', options);
    assert.deepEqual(result.scope, { pr: 1, head, base, merge, fingerprint: result.scope.fingerprint,
      policyDigest: result.scope.policyDigest, directPaths: [old, next], buildId: 396739 });
    assert.deepEqual(result.reasons, ['PR #1: verification-required']);
  }
});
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
test('head, base and merge races fail closed even after all gates pass', async () => {
  for (const override of [{ head: { sha: 'd'.repeat(40) } }, { base: { ...pull.base, sha: 'd'.repeat(40) } },
    { merge_commit_sha: 'd'.repeat(40) }]) {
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
const observer = { name: 'UI review state changed', path: '.github/workflows/ui-verification-observer.yml',
  status: 'completed', conclusion: 'success', repository, head_sha: merge };
test('observer fallback associates a fork test-merge SHA; own worker and forged observer cannot recurse', async () => {
  const api = mockApi({ associated: [pull, { ...pull, number: 2, state: 'closed' }] });
  const event = { repository, workflow_run: observer };
  assert.deepEqual(await candidates(api, event, 'workflow_run'), [{ pr: 1, head, commit: merge }]);
  assert.deepEqual(await candidates(api, { ...event, workflow_run: { ...observer,
    path: '.github/workflows/ui-verification-worker.yml' } }, 'workflow_run'), []);
  assert.deepEqual(await candidates(mockApi({ associated: [] }), { ...event,
    workflow_run: { ...observer, head_sha: base, pull_requests: [{ number: 1, head: { sha: head } }] } },
  'workflow_run'), [{ pr: 1, head }]);
});
test('only green Azure status wakes admission; authoritative eligibility still rechecks CI', async () => {
  const event = { repository, context: status.context, state: status.state, target_url: buildUrl,
    sender: status.creator, sha: head };
  assert.deepEqual(await candidates(mockApi(), event, 'status'), [{ pr: 1, head, commit: head }]);
  assert.deepEqual(await candidates(mockApi(), { ...event, state: 'pending' }, 'status'), []);
  assert.deepEqual(await candidates(mockApi(), { ...event, sender: { ...event.sender, id: 1 } }, 'status'), []);
  assert.equal((await runController(mockApi({ checks: () => [] }), event, 'status', options)).scope, null);
});
test('multiple eligible candidates fail closed; manual dispatch requires a default-branch ref and numeric PR', async () => {
  // The same head can be associated with two pull requests. Give each a distinct legitimate build.
  let checks = 0;
  const api = mockApi({ associated: [pull, { ...pull, number: 2 }],
    checks: () => ++checks <= 2 ? [check] : [{ ...check, details_url: buildUrl.replace('396739', '396740') }],
    azure: id => id === 396739 ? build : { ...build, id, sourceBranch: 'refs/pull/2/merge',
      triggerInfo: { ...build.triggerInfo, 'pr.number': '2' } } });
  const result = await runController(api, { repository, workflow_run: observer }, 'workflow_run', options);
  assert.equal(result.scope, null);
  assert.ok(result.reasons.includes('multiple-eligible-prs; no scope admitted'));
  assert.equal((await runController(api, { inputs: { pr: '1' } }, 'workflow_dispatch', { githubRef: 'refs/heads/other' })).scope, null);
  await assert.rejects(() => candidates(api, { inputs: { pr: '1;curl example' } }, 'workflow_dispatch'), /Invalid/);
});
