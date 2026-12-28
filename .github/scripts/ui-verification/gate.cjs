// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license.
'use strict';
const fs = require('node:fs');
const path = require('node:path');
const { VERSION, digest, reviewGate, directUI, projection, reusable } = require('./policy.cjs');

const CI_CONTEXT = 'PowerToys CI';
const AZURE_PROJECT = 'https://dev.azure.com/shine-oss/62769a65-d989-45e3-803c-9ad21fcf2ea2';
const CI_RESULTS = `${AZURE_PROJECT}/_build/results?buildId=`;
const isSha = value => typeof value === 'string' && /^[a-f0-9]{40}$/.test(value);
const positiveInt = value => Number.isSafeInteger(value) && value > 0;
const isAzureBot = user => user?.id === 36771401 && user.login === 'azure-pipelines[bot]' && user.type === 'Bot';
const isAzureApp = app => app?.id === 9426 && app.slug === 'azure-pipelines';

function buildIdFromUrl(url) {
  if (typeof url !== 'string' || !url.startsWith(CI_RESULTS)) return null;
  const suffix = url.slice(CI_RESULTS.length);
  const id = Number(suffix);
  return /^[1-9]\d*$/.test(suffix) && Number.isSafeInteger(id) ? id : null;
}

class API {
  constructor({ repository, token, fetcher = fetch }) {
    if (!/^[\w.-]+\/[\w.-]+$/.test(repository)) throw new Error('Invalid repository');
    this.repository = repository;
    this.token = token;
    this.fetcher = fetcher;
  }
  async request(route, init = {}) {
    const url = route.startsWith('https://') ? route : `https://api.github.com/${route}`;
    if (new URL(url).origin !== 'https://api.github.com') throw new Error('Foreign pagination URL');
    const response = await this.fetcher(url, {
      ...init, redirect: 'error', headers: { Authorization: `Bearer ${this.token}`, Accept: 'application/vnd.github+json',
        'X-GitHub-Api-Version': '2022-11-28', ...init.headers },
    });
    if (!response.ok) throw new Error(`GitHub API ${response.status}: ${route}`);
    return { data: response.status === 204 ? null : await response.json(), link: response.headers.get('link') };
  }
  async pages(route, key) {
    const result = [];
    let next = route + (route.includes('?') ? '&' : '?') + 'per_page=100';
    const seen = new Set();
    while (next) {
      if (seen.has(next)) throw new Error('Pagination loop');
      seen.add(next);
      const { data, link } = await this.request(next);
      const rows = key ? data[key] : data;
      if (!Array.isArray(rows)) throw new Error(`Invalid paged response: ${route}`);
      result.push(...rows);
      next = /<([^>]+)>;\s*rel="next"/.exec(link || '')?.[1];
    }
    return result;
  }
  async threads(pr) {
    const [owner, name] = this.repository.split('/');
    const result = [];
    let after = null;
    const seen = new Set();
    do {
      const { data } = await this.request('graphql', { method: 'POST', body: JSON.stringify({
        query: `query($owner:String!,$name:String!,$pr:Int!,$after:String) {
          repository(owner:$owner,name:$name) { pullRequest(number:$pr) {
            reviewThreads(first:100,after:$after) { pageInfo { hasNextPage endCursor }
              nodes { isResolved comments(first:100) { pageInfo { hasNextPage }
                nodes { pullRequestReview { databaseId } } } }
            }
          } }
        }`, variables: { owner, name, pr, after },
      }) });
      if (data.errors) throw new Error('Review thread query failed');
      const page = data.data?.repository?.pullRequest?.reviewThreads;
      if (!Array.isArray(page?.nodes) || typeof page.pageInfo?.hasNextPage !== 'boolean') {
        throw new Error('Missing or invalid review threads');
      }
      for (const thread of page.nodes) {
        // Do not silently truncate large discussions.
        if (!Array.isArray(thread.comments?.nodes) || typeof thread.comments.pageInfo?.hasNextPage !== 'boolean') {
          throw new Error('Invalid review-thread comments');
        }
        if (thread.comments.pageInfo.hasNextPage) throw new Error('Thread exceeds 100 comments; blocked');
        result.push({ isResolved: thread.isResolved,
          comments: thread.comments.nodes.map(c => ({ reviewId: c.pullRequestReview?.databaseId })) });
      }
      if (page.pageInfo.hasNextPage && (!page.pageInfo.endCursor || seen.has(page.pageInfo.endCursor))) {
        throw new Error('Invalid review-thread cursor');
      }
      seen.add(page.pageInfo.endCursor);
      after = page.pageInfo.hasNextPage ? page.pageInfo.endCursor : null;
    } while (after);
    return result;
  }
  async reviewRequests(pr) {
    const [owner, name] = this.repository.split('/');
    const result = [];
    let after = null;
    const seen = new Set();
    do {
      const { data } = await this.request('graphql', { method: 'POST', body: JSON.stringify({
        query: `query($owner:String!,$name:String!,$pr:Int!,$after:String) {
          repository(owner:$owner,name:$name) { pullRequest(number:$pr) {
            reviewRequests(first:100,after:$after) { pageInfo { hasNextPage endCursor }
              nodes { requestedReviewer { __typename ... on Bot { login } ... on User { login } } }
            }
          } }
        }`, variables: { owner, name, pr, after },
      }) });
      if (data.errors) throw new Error('Review request query failed');
      const page = data.data?.repository?.pullRequest?.reviewRequests;
      if (!Array.isArray(page?.nodes) || typeof page.pageInfo?.hasNextPage !== 'boolean') {
        throw new Error('Missing or invalid review requests');
      }
      for (const node of page.nodes) {
        const reviewer = node.requestedReviewer;
        if (!['Bot', 'User', 'Team', 'Mannequin'].includes(reviewer?.__typename) ||
            (['Bot', 'User'].includes(reviewer.__typename) && !reviewer.login)) {
          throw new Error('Unknown requested reviewer');
        }
        result.push({ type: reviewer.__typename, login: reviewer.login });
      }
      if (page.pageInfo.hasNextPage && (!page.pageInfo.endCursor || seen.has(page.pageInfo.endCursor))) {
        throw new Error('Invalid review-request cursor');
      }
      seen.add(page.pageInfo.endCursor);
      after = page.pageInfo.hasNextPage ? page.pageInfo.endCursor : null;
    } while (after);
    return result;
  }
  async readiness(pr) {
    const [owner, name] = this.repository.split('/');
    const { data } = await this.request('graphql', { method: 'POST', body: JSON.stringify({
      query: `query($owner:String!,$name:String!,$pr:Int!) {
        repository(owner:$owner,name:$name) { pullRequest(number:$pr) {
          headRefOid baseRefOid mergeStateStatus
        } }
      }`, variables: { owner, name, pr },
    }) });
    const state = data.data?.repository?.pullRequest;
    if (data.errors || !state?.headRefOid || !state.baseRefOid || !state.mergeStateStatus) {
      throw new Error('Missing or failed PR readiness query');
    }
    return state;
  }
  async azureBuild(id) {
    if (!positiveInt(id)) throw new Error('Invalid Azure build ID');
    const response = await this.fetcher(`${AZURE_PROJECT}/_apis/build/builds/${id}?api-version=7.1`,
      { redirect: 'error' });
    if (!response.ok) throw new Error(`Azure build API ${response.status}`);
    return response.json();
  }
}

async function ciEvidence(api, prefix, head) {
  // REST lists commit statuses newest first. A non-green or foreign latest exact status cannot
  // be rescued by an older one. The Azure Pipelines GitHub App now publishes a Check Run instead.
  const status = (await api.pages(`${prefix}/commits/${head}/statuses`)).find(s => s.context === CI_CONTEXT);
  const statusBuild = status && positiveInt(status.id) && status.state === 'success' &&
    isAzureBot(status.creator) && buildIdFromUrl(status.target_url);
  if (status && !statusBuild) return null;
  const checks = await api.pages(`${prefix}/commits/${head}/check-runs?check_name=PowerToys%20CI&filter=latest`, 'check_runs');
  const check = checks.filter(c => c.name === CI_CONTEXT && c.head_sha === head && isAzureApp(c.app))
    .sort((a, b) => b.id - a.id)[0];
  const checkBuild = check && positiveInt(check.id) && check.status === 'completed' &&
    check.conclusion === 'success' && buildIdFromUrl(check.details_url);
  if ((check && !checkBuild) || (statusBuild && checkBuild && statusBuild !== checkBuild)) return null;
  const buildId = checkBuild || statusBuild;
  return buildId ? { checkId: check?.id, statusId: status?.id, buildId } : null;
}

function validBuild(build, { buildId, pr, head, merge }) {
  return build?.id === buildId && build.status === 'completed' && build.result === 'succeeded' &&
    build.definition?.id === 3 && build.sourceBranch === `refs/pull/${pr}/merge` &&
    build.triggerInfo?.['pr.sourceSha'] === head && build.triggerInfo?.['pr.number'] === String(pr) &&
    isSha(merge) && build.sourceVersion === merge;
}

function policyDigest(root) {
  const files = new Map();
  function add(full) {
    const relative = path.relative(root, full).split(path.sep).join('/');
    files.set(relative, fs.readFileSync(full, 'utf8').replaceAll('\r\n', '\n'));
  }
  function walk(dir) {
    if (!fs.existsSync(dir)) return;
    for (const item of fs.readdirSync(dir, { withFileTypes: true })) {
      const full = path.join(dir, item.name);
      if (item.isDirectory()) walk(full);
      else if (!item.name.endsWith('.test.cjs')) add(full);
    }
  }
  for (const dir of ['.github/scripts/ui-verification', '.github/skills/powertoys-verification']) {
    walk(path.join(root, dir));
  }
  for (const file of ['.github/workflows/ui-verification.md', '.github/workflows/ui-verification-worker.yml',
    '.pipelines/InstallWinAppCli.ps1', '.pipelines/WinAppCli.Common.ps1', '.pipelines/winapp-cli/release.json',
    '.pipelines/installPowertoys.ps1']) {
    const full = path.join(root, file);
    if (fs.existsSync(full)) add(full);
  }
  return digest([...files.keys()].sort().map(file => [file, files.get(file)]));
}

async function evaluate(api, pr, { expectedHead, expectedCommit, root = process.cwd(), checkReuse = true } = {}) {
  const prefix = `repos/${api.repository}`;
  const getPR = async () => (await api.request(`${prefix}/pulls/${pr}`)).data;
  const before = await getPR();
  if (before.state !== 'open' || before.draft) return { eligible: false, reason: 'not-open-ready-pr' };
  if (expectedHead && before.head.sha !== expectedHead) return { eligible: false, reason: 'head-moved' };
  const { head: { sha: headSha }, base: { sha: baseSha }, merge_commit_sha: merge } = before;
  if (expectedCommit && ![headSha, merge].includes(expectedCommit)) return { eligible: false, reason: 'event-commit-moved' };
  if (!isSha(headSha) || !isSha(baseSha) || !isSha(merge)) return { eligible: false, reason: 'missing-current-commit' };
  const repo = (await api.request(prefix)).data;
  if (!repo.default_branch || before.base.repo?.full_name !== api.repository || before.base.ref !== repo.default_branch) {
    return { eligible: false, reason: 'not-default-base' };
  }
  const getReviews = async () => {
    const [reviews, reviewComments, threads, issueComments, requestedReviewers] = await Promise.all([
      api.pages(`${prefix}/pulls/${pr}/reviews`), api.pages(`${prefix}/pulls/${pr}/comments`),
      api.threads(pr), api.pages(`${prefix}/issues/${pr}/comments`), api.reviewRequests(pr),
    ]);
    return { head: headSha, reviews, reviewComments, threads, issueComments, requestedReviewers };
  };
  const reviews = await getReviews();
  const review = reviewGate(reviews);
  if (!review.eligible) return review;
  const readiness = await api.readiness(pr);
  if (readiness.headRefOid !== before.head.sha || readiness.baseRefOid !== before.base.sha) {
    return { eligible: false, reason: 'head-or-base-moved' };
  }
  if (!['CLEAN', 'HAS_HOOKS'].includes(readiness.mergeStateStatus)) {
    return { eligible: false, reason: 'pr-checks-not-ready', mergeStateStatus: readiness.mergeStateStatus };
  }
  const files = await api.pages(`${prefix}/pulls/${pr}/files`);
  if (files.length !== before.changed_files || files.length >= 3000) {
    throw new Error('Incomplete file pagination; UI scope unknown');
  }
  // An absent patch in a source-code modification could hide a direct native UI edit.
  if (files.some(f => [f.filename, f.previous_filename].filter(Boolean).some(p =>
    /^src\//.test(p) && /\.(?:cs|cpp|hpp|h|c)$/i.test(p)) && !f.patch)) {
    throw new Error('Missing source patch; direct UI scope unknown');
  }
  const uiFiles = files.filter(directUI);
  if (!uiFiles.length) return { eligible: false, reason: 'no-direct-ui-changes' };
  const [base, head] = await Promise.all([
    api.request(`${prefix}/git/trees/${baseSha}?recursive=1`),
    api.request(`${prefix}/git/trees/${headSha}?recursive=1`),
  ]);
  if (base.data.truncated || head.data.truncated) throw new Error('Incomplete tree; UI scope unknown');
  const projected = projection(uiFiles, base.data.tree, head.data.tree);
  const fingerprint = digest(projected);
  const policy = policyDigest(root);
  const result = { eligible: true, pr, head: headSha, base: baseSha, merge, fingerprint, policyDigest: policy,
    directPaths: [...new Set(projected.flatMap(f => [f.path, f.previous].filter(Boolean)))].sort(),
    reason: 'verification-required' };
  const ci = await ciEvidence(api, prefix, headSha);
  if (!ci) return { eligible: false, reason: 'official-pr-ci-not-green' };
  const [build, { data: testMerge }] = await Promise.all([
    api.azureBuild(ci.buildId), api.request(`${prefix}/git/commits/${merge}`),
  ]);
  if (testMerge.sha !== merge || testMerge.parents?.length !== 2 ||
      testMerge.parents[0].sha !== baseSha || testMerge.parents[1].sha !== headSha) {
    return { eligible: false, reason: 'test-merge-parents-mismatch' };
  }
  if (!validBuild(build, { ...result, buildId: ci.buildId })) {
    return { eligible: false, reason: 'official-ci-build-mismatch' };
  }
  result.buildId = ci.buildId;
  if (checkReuse) {
    const workflow = (await api.request(`${prefix}/actions/workflows/ui-verification-worker.yml`)).data;
    const name = `ui-success-v${VERSION}-pr${pr}-${fingerprint}-${policy}`;
    const artifacts = await api.pages(`${prefix}/actions/artifacts?name=${encodeURIComponent(name)}`, 'artifacts');
    const runs = new Map();
    for (const artifact of artifacts) {
      const id = artifact.workflow_run?.id;
      if (artifact.name !== name || artifact.expired || !(artifact.size_in_bytes > 0) ||
          !Number.isSafeInteger(id) || id < 1) continue;
      if (!runs.has(id)) runs.set(id, (await api.request(`${prefix}/actions/runs/${id}`)).data);
      const run = runs.get(id);
      if (run.id === id && reusable(run, [artifact], { pr, fingerprint, policyDigest: policy,
        workflowId: workflow.id, defaultBranch: repo.default_branch, repository: api.repository })) {
        result.eligible = false;
        result.reason = 'reused-successful-ui-verification';
        result.reusedRun = run.id;
        break;
      }
    }
  }
  const stillCurrent = p => p.state === 'open' && !p.draft && p.head.sha === headSha &&
    p.base.sha === baseSha && p.base.ref === before.base.ref && p.merge_commit_sha === merge;
  if (!stillCurrent(await getPR())) return { eligible: false, reason: 'head-base-or-merge-moved' };
  const [latestReviews, latestReadiness, latestCi] = await Promise.all([
    getReviews(), api.readiness(pr), ciEvidence(api, prefix, headSha),
  ]);
  if (digest(reviews) !== digest(latestReviews)) {
    return { eligible: false, reason: 'review-state-moved' };
  }
  if (digest(readiness) !== digest(latestReadiness)) return { eligible: false, reason: 'pr-readiness-moved' };
  if (digest(ci) !== digest(latestCi)) return { eligible: false, reason: 'official-pr-ci-moved' };
  if (!stillCurrent(await getPR())) return { eligible: false, reason: 'head-base-or-merge-moved' };
  return result;
}

module.exports = { API, evaluate, policyDigest, AZURE_PROJECT, CI_CONTEXT, isAzureBot, isAzureApp, isSha, buildIdFromUrl };
