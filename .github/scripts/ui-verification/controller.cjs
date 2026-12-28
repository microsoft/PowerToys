// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license.
'use strict';
const fs = require('node:fs');
const { API, evaluate, CI_CONTEXT, isAzureBot, isAzureApp, isSha, buildIdFromUrl } = require('./gate.cjs');

const OBSERVER = 'UI review state changed';
const OBSERVER_PATH = '.github/workflows/ui-verification-observer.yml';
const OWN_WORKFLOW = /(?:^|\/)ui-verification(?:[-.][^/]*)?\.(?:yml|yaml)(?:@.*)?$/;
const prNumber = value => (typeof value === 'number' || typeof value === 'string') &&
  /^[1-9]\d*$/.test(value) && Number.isSafeInteger(Number(value));

async function candidates(api, event, eventName) {
  if (eventName === 'workflow_dispatch') {
    if (!prNumber(event.inputs?.pr)) throw new Error('Invalid PR number');
    return [{ pr: Number(event.inputs.pr) }];
  }
  if (event.repository?.full_name !== api.repository) throw new Error('Unrecognized admission repository');
  let sha, attached, observer = false;
  if (eventName === 'workflow_run') {
    const run = event.workflow_run;
    observer = run?.name === OBSERVER && run.path === OBSERVER_PATH;
    if (!observer && (OWN_WORKFLOW.test(run?.path) || run?.name === OBSERVER)) return [];
    if (run?.status !== 'completed' || run.conclusion !== 'success' || !run.path?.startsWith('.github/workflows/') ||
        run.repository?.full_name !== api.repository) return [];
    sha = run.head_sha;
    attached = run.pull_requests;
  } else if (eventName === 'check_run') {
    const check = event.check_run;
    // Actions completions are covered by workflow_run; never wake on the worker's own checks.
    if (event.action !== 'completed' || check?.conclusion !== 'success' ||
        check.app?.slug === 'github-actions') return [];
    if (check.name === CI_CONTEXT && (!isAzureApp(check.app) || !buildIdFromUrl(check.details_url))) return [];
    sha = check.head_sha;
    attached = check.pull_requests;
  } else if (eventName === 'status') {
    if (event.context !== CI_CONTEXT || event.state !== 'success' ||
        !isAzureBot(event.sender) || !buildIdFromUrl(event.target_url)) return [];
    sha = event.sha;
  } else {
    throw new Error('Unrecognized admission event');
  }
  if (!isSha(sha)) throw new Error('Unrecognized admission commit');
  const found = new Map();
  // When GitHub supplies an associated observer PR, its head can differ from the run SHA.
  // Revalidate it against current metadata; fork associations can be absent.
  for (const pull of attached || []) {
    if (prNumber(pull.number) && isSha(pull.head?.sha) &&
        (observer || pull.head.sha === sha || pull.merge_commit_sha === sha)) {
      found.set(pull.number, { pr: pull.number, head: pull.head.sha, ...(observer ? {} : { commit: sha }) });
    }
  }
  const prefix = `repos/${api.repository}`;
  const associate = async commit => {
    for (const pull of await api.pages(`${prefix}/commits/${commit}/pulls`)) {
      if (prNumber(pull.number) && pull.state === 'open' && isSha(pull.head?.sha) &&
          (pull.head.sha === commit || pull.merge_commit_sha === commit) &&
          (pull.head.sha === sha || pull.merge_commit_sha === sha) && pull.base?.repo?.full_name === api.repository) {
        found.set(pull.number, { pr: pull.number, head: pull.head.sha, commit: sha });
      }
    }
  };
  await associate(sha);
  if (!found.size && eventName === 'workflow_run') {
    // GitHub's commit-to-PR API may return no PRs for the synthetic merge commit itself.
    // Look up its immutable head parent, then still require an exact current test-merge match.
    const { data: commit } = await api.request(`${prefix}/git/commits/${sha}`);
    const headParent = commit.sha === sha && commit.parents?.length === 2 && commit.parents[1].sha;
    if (isSha(headParent)) await associate(headParent);
  }
  return [...found.values()];
}

async function runController(api, event, eventName, { root, githubRef = process.env.GITHUB_REF } = {}) {
  const results = [];
  let scope = null;
  if (eventName === 'workflow_dispatch') {
    const { data: repo } = await api.request(`repos/${api.repository}`);
    if (!repo.default_branch || githubRef !== `refs/heads/${repo.default_branch}`) {
      return { scope, reasons: ['manual-dispatch-not-default-branch'] };
    }
  }
  for (const { pr, head, commit } of await candidates(api, event, eventName)) {
    results.push({ pr, ...await evaluate(api, pr, { expectedHead: head, expectedCommit: commit, root }) });
  }
  const reasons = results.map(result => `PR #${result.pr}: ${result.reason}`);
  const eligible = results.filter(result => result.eligible);
  if (eligible.length > 1) reasons.push('multiple-eligible-prs; no scope admitted');
  if (eligible.length === 1) {
    const { pr, head, base, merge, fingerprint, policyDigest, directPaths, buildId } = eligible[0];
    scope = { pr, head, base, merge, fingerprint, policyDigest, directPaths, buildId };
  }
  return { scope, reasons: reasons.length ? reasons : ['no-current-pr-for-event'] };
}

if (require.main === module) {
  (async () => {
    const api = new API({ repository: process.env.GITHUB_REPOSITORY, token: process.env.GITHUB_TOKEN });
    const event = JSON.parse(fs.readFileSync(process.env.GITHUB_EVENT_PATH, 'utf8'));
    const { scope, reasons } = await runController(api, event, process.env.GITHUB_EVENT_NAME);
    const encoded = scope ? Buffer.from(JSON.stringify(scope)).toString('base64url') : '';
    if (encoded.length > 200000) throw new Error('Admitted scope exceeds output limit');
    fs.appendFileSync(process.env.GITHUB_OUTPUT,
      `scope=${encoded}\npr=${scope?.pr ?? ''}\nhead=${scope?.head ?? ''}\nbase=${scope?.base ?? ''}\n`);
    fs.appendFileSync(process.env.GITHUB_STEP_SUMMARY, `### UI verification admission\n\n${reasons.map(r => `- ${r}\n`).join('')}`);
  })().catch(error => {
    if (process.env.GITHUB_STEP_SUMMARY) {
      fs.appendFileSync(process.env.GITHUB_STEP_SUMMARY, '### UI verification admission\n\n- Admission could not be verified.\n');
    }
    console.error(error.message);
    process.exitCode = 1;
  });
}
module.exports = { candidates, runController };
