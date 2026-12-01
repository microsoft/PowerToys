// Copyright (c) Microsoft Corporation. Licensed under the MIT license.

import assert from 'node:assert/strict';
import { test } from 'node:test';
import { inspectWeeklyRun, syncTrackingIssue } from '../scripts/notify-weekly-ui-tests.mjs';

const saturday = new Date('2026-12-05T06:00:00Z');
const morning = new Date('2026-12-05T10:00:00Z');
const evening = new Date('2026-12-05T19:00:00Z');
const definition = {
  id: 36,
  process: { yamlFilename: '.pipelines/v2/templates/pipeline-ui-tests-automation.yml' },
  repository: { id: 'microsoft/PowerToys', defaultBranch: 'refs/heads/main' },
};
const failedBuild = {
  id: 42, definition: { id: 36 }, sourceBranch: 'refs/heads/main', reason: 'schedule',
  sourceVersion: 'a'.repeat(40), queueTime: saturday.toISOString(), status: 'completed', result: 'failed',
};
const stages = ['Build_x64', 'Build_arm64', 'Test_x64Win10_FullBuild', 'Test_x64Win11_FullBuild', 'Test_arm64_FullBuild']
  .map(identifier => ({ identifier, type: 'Stage', attempt: 1, state: 'completed', result: 'succeeded' }));

function azure(build, records = stages) {
  return async (path, params) => {
    switch (path) {
      case 'definitions/36': return definition;
      case 'builds':
        assert.equal(params.branchName, 'refs/heads/main');
        assert.equal(params.reasonFilter, 'schedule');
        assert.equal(params.minTime, saturday.toISOString());
        return { value: build ? [build] : [] };
      case 'builds/42/timeline': return { records };
      default: assert.fail(`Unexpected Azure call: ${path}`);
    }
  };
}

test('reports a scheduled main failure with just the pinned build identity', async () => {
  const alert = await inspectWeeklyRun(morning, azure(failedBuild));
  assert.equal(alert.key, 'build-42');
  assert.match(alert.text, /buildId=42/);
  assert.match(alert.text, new RegExp(failedBuild.sourceVersion));
});

test('reports missing and incomplete runs only after the weekly grace period', async () => {
  assert.equal(await inspectWeeklyRun(morning, azure()), null);
  assert.equal((await inspectWeeklyRun(evening, azure())).key, 'missing-2026-12-05');
  const running = azure({ ...failedBuild, status: 'inProgress', result: null });
  assert.equal(await inspectWeeklyRun(morning, running), null);
  assert.equal((await inspectWeeklyRun(evening, running)).key, 'overdue-42');
});

test('does not reprocess the previous Saturday before the new scheduled slot', async () => {
  const before = new Date('2026-12-05T05:30:00Z');
  assert.equal(await inspectWeeklyRun(before, () => assert.fail('Unexpected Azure call')), null);
});

test('rejects a manual or non-main build rather than sounding a false alert', async () => {
  await assert.rejects(inspectWeeklyRun(morning, azure({ ...failedBuild, reason: 'manual' })), /scheduled main/);
  await assert.rejects(inspectWeeklyRun(morning, azure({ ...failedBuild, sourceBranch: 'refs/heads/feature' })), /scheduled main/);
});

test('reports success only when the latest attempts of all required stages succeeded', async () => {
  const build = { ...failedBuild, result: 'succeeded' };
  assert.equal(await inspectWeeklyRun(morning, azure(build)), null);
  const missing = await inspectWeeklyRun(morning, azure(build, stages.slice(0, -1)));
  assert.match(missing.text, /Test_arm64_FullBuild/);
  const retried = { ...stages[0], attempt: 2, result: 'skipped' };
  const incomplete = await inspectWeeklyRun(morning, azure(build, [retried, ...stages]));
  assert.match(incomplete.text, /Build_x64/);
});

const repo = { owner: 'microsoft', repo: 'PowerToys' };
const issue = {
  number: 9, title: '[UI Tests] Weekly main health', state: 'closed',
  body: '<!-- powertoys-weekly-ui-tests:v1 -->',
  user: { login: 'github-actions[bot]' },
};
const alert = { key: 'build-42', text: 'Azure build 42 failed.' };
const marker = '<!-- powertoys-weekly-ui-tests:event:build-42 -->';

function fakeGitHub(issues = [], comments = []) {
  const calls = [];
  function record(name) {
    return async args => { calls.push([name, args]); };
  }
  return {
    calls,
    github: {
      paginate: async method => method === 'search' ? issues : comments,
      rest: {
        search: { issuesAndPullRequests: 'search' },
        issues: {
          listComments: 'comments', create: record('create'),
          createComment: record('comment'), update: record('update'),
        },
      },
    },
  };
}

test('creates a bot-owned tracking issue for the first failure, not adopting a human copy', async () => {
  const { github, calls } = fakeGitHub([{ ...issue, user: { login: 'someone' } }]);
  await syncTrackingIssue(github, repo, alert);
  assert.deepEqual(calls.map(([name]) => name), ['create']);
  assert.ok(calls[0][1].body.includes(marker));
});

test('reopens the same issue for a new failure, but never repeats an acknowledged failure', async () => {
  const fresh = fakeGitHub([issue]);
  await syncTrackingIssue(fresh.github, repo, alert);
  assert.deepEqual(fresh.calls.map(([name]) => name), ['update', 'comment']);
  assert.equal(fresh.calls[0][1].issue_number, issue.number);
  assert.equal(fresh.calls[0][1].state, 'open');

  const acknowledged = fakeGitHub([issue], [{ body: marker, user: issue.user }]);
  await syncTrackingIssue(acknowledged.github, repo, alert);
  assert.deepEqual(acknowledged.calls, []);

  const firstEvent = fakeGitHub([{ ...issue, body: `${issue.body}\n${marker}` }]);
  await syncTrackingIssue(firstEvent.github, repo, alert);
  assert.deepEqual(firstEvent.calls, []);
});

test('comments on an already-open issue instead of creating another', async () => {
  const { github, calls } = fakeGitHub([{ ...issue, state: 'open' }]);
  await syncTrackingIssue(github, repo, alert);
  assert.deepEqual(calls.map(([name]) => name), ['comment']);
  assert.equal(calls[0][1].issue_number, issue.number);
});
