// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license.
'use strict';
const fs = require('node:fs');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const {
  API, evaluate, CI_CONTEXT, isAzureApp, isSha, buildIdFromUrl, isDecimal, parseClaims, dispatchDigest,
  changedPaths, digest,
} = require('./gate.cjs');

const VERIFIER = 'ui-verification.lock.yml';
const positiveInt = value => Number.isSafeInteger(value) && value > 0;

function greenSignal(api, event, eventName, ref) {
  const repo = event.repository;
  const check = event.check_run;
  if (repo?.full_name !== api.repository || !repo.default_branch || ref !== `refs/heads/${repo.default_branch}` ||
      eventName !== 'check_run' || event.action !== 'completed' || check?.status !== 'completed' ||
      check.conclusion !== 'success' || check.name !== CI_CONTEXT || !isAzureApp(check.app) ||
      !positiveInt(check.id) || !isSha(check.head_sha)) return null;
  const buildId = buildIdFromUrl(check.details_url);
  return buildId ? { id: check.id, head: check.head_sha, buildId } : null;
}

async function runController(api, event, eventName, { githubRef = process.env.GITHUB_REF } = {}) {
  const signal = greenSignal(api, event, eventName, githubRef);
  if (!signal) return { eligible: false, reason: 'not-official-green-ci-event' };
  // The trusted build names one PR even if the check SHA belongs to several stacked PRs.
  const eventBuild = await api.azureBuild(signal.buildId);
  const pr = eventBuild?.triggerInfo?.['pr.number'];
  if (eventBuild?.id !== signal.buildId || eventBuild.status !== 'completed' || eventBuild.result !== 'succeeded' ||
      eventBuild.definition?.id !== 3 || !isDecimal(pr) || eventBuild.sourceBranch !== `refs/pull/${pr}/merge` ||
      eventBuild.triggerInfo?.['pr.sourceSha'] !== signal.head || !isSha(eventBuild.sourceVersion)) {
    return { eligible: false, reason: 'event-build-not-current-pr-ci' };
  }
  return evaluate(api, Number(pr), { expectedHead: signal.head, expectedCommit: eventBuild.sourceVersion,
    expectedSignal: signal, eventBuild });
}

async function priorSuccess(api, { pr, defaultBranch }) {
  const prefix = `repos/${api.repository}/actions`;
  const unavailable = reason => ({ reason });
  try {
    const { data: workflow } = await api.request(`${prefix}/workflows/${VERIFIER}`);
    const workflowPath = `.github/workflows/${VERIFIER}`;
    if (workflow.path !== workflowPath || !positiveInt(workflow.id)) {
      return unavailable('Verifier workflow identity could not be established.');
    }
    const name = `ui-success-pr${pr}`;
    const { data: { artifacts } } = await api.request(`${prefix}/artifacts?name=${name}&per_page=100`);
    const ordered = artifacts.filter(a => a.name === name && a.expired === false &&
      positiveInt(a.id) && positiveInt(a.size_in_bytes) && a.size_in_bytes <= 65536 &&
      positiveInt(a.workflow_run?.id) && Number.isFinite(Date.parse(a.created_at)))
      .sort((a, b) => Date.parse(b.created_at) - Date.parse(a.created_at) || b.id - a.id);
    for (const artifact of ordered) {
      const id = artifact.workflow_run.id;
      const route = `${prefix}/runs/${id}`;
      const { data: run } = await api.request(route);
      if (run.id !== id || run.display_title !== `UI verification for PR ${pr}` ||
          run.workflow_id !== workflow.id || run.path?.split('@')[0] !== workflowPath ||
          run.event !== 'workflow_dispatch' || run.head_branch !== defaultBranch ||
          run.repository?.full_name !== api.repository || run.head_repository?.full_name !== api.repository) continue;
      // Only attempt one can run Windows; a later report-only rerun cannot replace its proof.
      const jobs = await api.pages(`${route}/attempts/1/jobs`, 'jobs');
      if (!jobs.some(job => job.name === 'windows' && job.conclusion === 'success')) continue;
      return { run: id, attempt: 1, artifact: artifact.id,
        reason: 'The latest verified Windows pass offered a receipt.' };
    }
    return unavailable('No completed verifier attempt has a usable Windows success receipt in the bounded history.');
  } catch {
    return unavailable('Prior verifier run or artifact metadata could not be verified.');
  }
}

function readSmallJson(file, maxBytes) {
  const stat = fs.lstatSync(file);
  if (!stat.isFile() || stat.size > maxBytes) throw new Error('Invalid JSON file size/type');
  return JSON.parse(fs.readFileSync(file, 'utf8'));
}

function validateReceipt(receipt, pr, attempt) {
  if (receipt?.pr !== Number(pr) || !positiveInt(receipt.runAttempt) || receipt.runAttempt !== Number(attempt) ||
      !positiveInt(receipt.buildId) ||
      ![receipt.head, receipt.base, receipt.merge].every(isSha) || !Array.isArray(receipt.claims)) {
    throw new Error('Invalid prior verifier receipt');
  }
  return { ...receipt, claims: parseClaims(JSON.stringify(receipt.claims)) };
}

function reviewContext({ result, prior, receipt, diffSince }) {
  return {
    title: result.pull.title,
    description: result.pull.body,
    changedPaths: result.paths,
    previousVerification: receipt ? { run: prior.run, claims: receipt.claims, head: receipt.head,
      incrementalDiff: diffSince } : { status: 'no-verifiable-prior-result', reason: prior.reason },
    fullDiff: 'ui-context/full.diff',
  };
}

const contextDigest = (pull, paths) => digest([
  pull.head.sha, pull.base.sha, pull.merge_commit_sha, pull.title, pull.body, paths,
]);

async function loadSelectionSource(api, { pr, merge, contextHash }) {
  if (!isDecimal(pr) || !isSha(merge)) throw new Error('Invalid admitted source');
  const route = `repos/${api.repository}/pulls/${pr}`;
  const [{ data: pull }, files] = await Promise.all([api.request(route), api.pages(`${route}/files`)]);
  const paths = changedPaths(files);
  if (pull.number !== Number(pr) || pull.merge_commit_sha !== merge || files.length !== pull.changed_files ||
      contextDigest(pull, paths) !== contextHash) throw new Error('PR inputs changed after admission');
  return { pr: Number(pr), merge, base: pull.base.sha, pull, paths };
}

function stage(result, env) {
  const root = path.resolve('ui-context');
  fs.mkdirSync(root);
  const candidate = path.resolve('ui-candidate');
  const git = (...args) => execFileSync('git', ['--no-pager', '-C', candidate, ...args],
    { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
  if (git('rev-parse', 'HEAD').trim() !== result.merge) throw new Error('Checkout does not match the CI source revision');
  git('fetch', '--no-tags', '--depth=1', 'origin', result.base);
  const diff = (from, to, dest) => git('diff', '--no-ext-diff', '--no-textconv', '--find-renames',
    `--output=${path.join(root, dest)}`, from, to, '--');
  // The validated test merge and its base provide the complete effective PR diff without shallow merge-base lookup.
  diff(result.base, result.merge, 'full.diff');
  const prior = { run: env.PRIOR_RUN, reason: env.PRIOR_REASON };
  let receipt, incrementalDiff;
  if (prior.run && env.PRIOR_DOWNLOADED === 'true') {
    try {
      const proof = validateReceipt(readSmallJson(path.join(env.RUNNER_TEMP, 'ui-prior-result', 'success.json'), 20000),
        result.pr, env.PRIOR_ATTEMPT);
      if (proof.merge !== result.merge) git('fetch', '--no-tags', '--depth=1', 'origin', proof.merge);
      diff(proof.merge, result.merge, 'incremental.diff');
      receipt = proof;
      incrementalDiff = 'ui-context/incremental.diff';
    } catch {
      prior.reason = 'Latest successful run proof was malformed or its commit comparison was unavailable; review the full diff.';
    }
  } else if (prior.run) {
    prior.reason = 'Latest successful run proof could not be downloaded; review the full diff.';
  }
  // Keep the candidate checkout outside the model's normal worktree and expose only inert source files.
  const source = path.join(candidate, 'src');
  if (fs.lstatSync(source, { throwIfNoEntry: false })?.isDirectory()) {
    fs.renameSync(source, path.join(root, 'src'));
  }
  fs.rmSync(candidate, { recursive: true, force: true });
  fs.writeFileSync(path.join(root, 'review.json'), JSON.stringify(reviewContext({ result, prior, receipt, diffSince: incrementalDiff })));
}

function dispatchInputs(result, serialized, env) {
  const inputs = {
    pr: String(result.pr), head: result.head, base: result.base, merge: result.merge, build_id: String(result.buildId),
    trigger_run: env.GITHUB_RUN_ID, trigger_attempt: env.GITHUB_RUN_ATTEMPT,
    claims: JSON.stringify(parseClaims(serialized, result.paths)),
  };
  return { inputs, hash: dispatchDigest(inputs) };
}

async function assertPreflight(api, env, snapshot) {
  const { GITHUB_RUN_ID: run, GITHUB_RUN_ATTEMPT: attempt } = env;
  if (![run, attempt].every(isDecimal)) throw new Error('Invalid trigger run or attempt');
  const jobs = await api.pages(`repos/${api.repository}/actions/runs/${run}/attempts/${attempt}/jobs`, 'jobs');
  const step = `Admit UI snapshot ${snapshot}`;
  if (!jobs.some(job => job.name === 'preflight' && job.conclusion === 'success' &&
      job.steps?.some(item => item.name === step && item.conclusion === 'success'))) {
    throw new Error('Current snapshot does not match the preflight of this trigger attempt');
  }
}

async function main(env) {
  const api = new API({ repository: env.GITHUB_REPOSITORY, token: env.GITHUB_TOKEN });
  const mode = process.argv[2];
  if (mode === '--stage') {
    return stage(await loadSelectionSource(api, {
      pr: env.ADMITTED_PR, merge: env.ADMITTED_MERGE, contextHash: env.ADMITTED_CONTEXT,
    }), env);
  }
  const event = JSON.parse(fs.readFileSync(env.GITHUB_EVENT_PATH, 'utf8'));
  const result = await runController(api, event, env.GITHUB_EVENT_NAME, { githubRef: env.GITHUB_REF });
  const output = values => fs.appendFileSync(env.GITHUB_OUTPUT,
    Object.entries(values).map(([key, value]) => `${key}=${value}\n`).join(''));
  if (!mode) {
    fs.appendFileSync(env.GITHUB_STEP_SUMMARY, `### UI verification admission\n\n- ${result.reason}\n`);
    if (!result.eligible) return;
    const prior = await priorSuccess(api, result);
    output({ snapshot: result.snapshot, pr: result.pr, merge: result.merge,
      context_hash: contextDigest(result.pull, result.paths), prior_run: prior.run || '', prior_attempt: prior.attempt || '',
      prior_artifact: prior.artifact || '',
      prior_reason: prior.reason });
    return;
  }
  if (!result.eligible) {
    throw new Error(`PR/CI snapshot changed since preflight: ${result.reason}`);
  }
  if (mode !== '--dispatch') throw new Error('Unknown controller mode');
  await assertPreflight(api, env, result.snapshot);
  const { items } = readSmallJson(env.GH_AW_AGENT_OUTPUT, 65536);
  const selected = items?.filter(item => item?.type === 'dispatch');
  if (selected?.length !== 1) throw new Error('Expected exactly one claim submission');
  const { inputs, hash } = dispatchInputs(result, selected[0].claims, env);
  output({ hash, wire: JSON.stringify(inputs), ref: result.defaultBranch });
}

if (require.main === module) main(process.env).catch(error => {
  // Never print candidate diff text, artifact contents, or model output to the Actions log.
  console.error(error instanceof Error && !error.stderr ? error.message : 'Exact PR source could not be staged');
  process.exitCode = 1;
});

module.exports = {
  greenSignal, runController, priorSuccess, validateReceipt, reviewContext, dispatchInputs, assertPreflight,
  loadSelectionSource,
};
