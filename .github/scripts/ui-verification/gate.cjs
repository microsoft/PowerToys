// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license.
'use strict';
const { createHash } = require('node:crypto');

const CI_CONTEXT = 'PowerToys CI';
const AZURE_PROJECT = 'https://dev.azure.com/shine-oss/62769a65-d989-45e3-803c-9ad21fcf2ea2';
const CI_RESULTS = `${AZURE_PROJECT}/_build/results?buildId=`;
const isSha = value => typeof value === 'string' && /^[a-f0-9]{40}$/.test(value);
const isDecimal = value => typeof value === 'string' && /^[1-9]\d*$/.test(value) && Number.isSafeInteger(Number(value));
const positiveInt = value => Number.isSafeInteger(value) && value > 0;
const isAzureBot = user => user?.id === 36771401 && user.login === 'azure-pipelines[bot]' && user.type === 'Bot';
const isAzureApp = app => app?.id === 9426 && app.slug === 'azure-pipelines';

function buildIdFromUrl(url) {
  if (typeof url !== 'string' || !url.startsWith(CI_RESULTS)) return null;
  const suffix = url.slice(CI_RESULTS.length);
  return isDecimal(suffix) ? Number(suffix) : null;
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
  async #graphqlPull(pr, fields, failure, after) {
    const [owner, name] = this.repository.split('/');
    const paged = after !== undefined;
    const { data } = await this.request('graphql', { method: 'POST', body: JSON.stringify({
      query: `query($owner:String!,$name:String!,$pr:Int!${paged ? ',$after:String' : ''}) {
        repository(owner:$owner,name:$name) { pullRequest(number:$pr) { ${fields} } }
      }`, variables: paged ? { owner, name, pr, after } : { owner, name, pr },
    }) });
    if (data.errors) throw new Error(failure);
    return data.data?.repository?.pullRequest;
  }
  async #reviewPages(pr, field, kind, nodes, normalize) {
    const fields = `${field}(first:100,after:$after) { pageInfo { hasNextPage endCursor } nodes { ${nodes} } }`;
    const result = [];
    let after = null;
    const seen = new Set();
    while (true) {
      const pull = await this.#graphqlPull(pr, fields, `Review ${kind} query failed`, after);
      const page = pull?.[field];
      if (!Array.isArray(page?.nodes) || typeof page.pageInfo?.hasNextPage !== 'boolean') {
        throw new Error(`Missing or invalid review ${kind}s`);
      }
      result.push(...page.nodes.map(normalize));
      if (!page.pageInfo.hasNextPage) return result;
      after = page.pageInfo.endCursor;
      if (!after || seen.has(after)) throw new Error(`Invalid review-${kind} cursor`);
      seen.add(after);
    }
  }
  async threads(pr) {
    return this.#reviewPages(pr, 'reviewThreads', 'thread',
      'isResolved comments(first:100) { pageInfo { hasNextPage } nodes { pullRequestReview { databaseId } } }',
      thread => {
        // Do not silently truncate large discussions.
        if (!Array.isArray(thread.comments?.nodes) || typeof thread.comments.pageInfo?.hasNextPage !== 'boolean') {
          throw new Error('Invalid review-thread comments');
        }
        if (thread.comments.pageInfo.hasNextPage) throw new Error('Thread exceeds 100 comments; blocked');
        return { isResolved: thread.isResolved,
          comments: thread.comments.nodes.map(c => ({ reviewId: c.pullRequestReview?.databaseId })) };
      });
  }
  async reviewRequests(pr) {
    return this.#reviewPages(pr, 'reviewRequests', 'request',
      'requestedReviewer { __typename ... on Bot { login } ... on User { login } }',
      ({ requestedReviewer: reviewer }) => {
        if (!['Bot', 'User', 'Team', 'Mannequin'].includes(reviewer?.__typename) ||
            (['Bot', 'User'].includes(reviewer.__typename) && !reviewer.login)) {
          throw new Error('Unknown requested reviewer');
        }
        return { type: reviewer.__typename, login: reviewer.login };
      });
  }
  async readiness(pr) {
    const failure = 'Missing or failed PR readiness query';
    const state = await this.#graphqlPull(pr, 'headRefOid baseRefOid mergeStateStatus', failure);
    if (!state?.headRefOid || !state.baseRefOid || !state.mergeStateStatus) throw new Error(failure);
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

async function evaluate(api, pr, { expectedHead, expectedCommit, expectedSignal, eventBuild } = {}) {
  const prefix = `repos/${api.repository}`;
  const getPR = async () => (await api.request(`${prefix}/pulls/${pr}`)).data;
  const before = await getPR();
  if (before.number !== pr || before.state !== 'open' || before.draft || !before.head?.repo) {
    return { eligible: false, reason: 'not-open-ready-pr' };
  }
  if (before.head.repo.full_name !== api.repository) {
    return { eligible: false, reason: 'not-same-repository-head' };
  }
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
  const ci = await ciEvidence(api, prefix, headSha);
  if (!ci) return { eligible: false, reason: 'official-pr-ci-not-green' };
  if (expectedSignal && (expectedSignal.head !== headSha || expectedSignal.id !== ci.checkId ||
      expectedSignal.buildId !== ci.buildId)) {
    return { eligible: false, reason: 'event-not-latest-official-green-check' };
  }
  const [build, { data: testMerge }] = await Promise.all([
    eventBuild || api.azureBuild(ci.buildId), api.request(`${prefix}/git/commits/${merge}`),
  ]);
  if (testMerge.sha !== merge || testMerge.parents?.length !== 2 ||
      testMerge.parents[0].sha !== baseSha || testMerge.parents[1].sha !== headSha) {
    return { eligible: false, reason: 'test-merge-parents-mismatch' };
  }
  if (!validBuild(build, { pr, head: headSha, merge, buildId: ci.buildId })) {
    return { eligible: false, reason: 'official-ci-build-mismatch' };
  }
  const stillCurrent = p => p.number === pr && p.state === 'open' && !p.draft &&
    p.head?.repo?.full_name === api.repository && p.head.sha === headSha &&
    p.base?.repo?.full_name === api.repository && p.base.sha === baseSha && p.base.ref === repo.default_branch &&
    p.merge_commit_sha === merge && p.changed_files === before.changed_files &&
    p.title === before.title && p.body === before.body;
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
  const paths = changedPaths(files);
  return { eligible: true, reason: 'verification-required', pr, head: headSha, base: baseSha, merge,
    buildId: ci.buildId, defaultBranch: repo.default_branch, paths, pull: before,
    snapshot: digest([pr, headSha, baseSha, merge, ci, readiness, reviews, paths, before.title, before.body,
      repo.default_branch, before.head.repo.full_name]) };
}

async function verifyCiSnapshot(api, { pr, head, base, merge, buildId }) {
  if (![pr, buildId].every(value => isDecimal(String(value))) || ![head, base, merge].every(isSha)) {
    throw new Error('Invalid CI snapshot');
  }
  const current = await evaluate(api, Number(pr), { expectedHead: head, expectedCommit: merge });
  if (!current.eligible || current.base !== base || current.merge !== merge || current.buildId !== Number(buildId)) {
    throw new Error(`PR/CI snapshot is stale or ineligible: ${current.reason}`);
  }
  return current.pull;
}

const COPILOT = new Set(['copilot-pull-request-reviewer[bot]', 'copilot-pull-request-reviewer']);
const digest = value => createHash('sha256').update(JSON.stringify(value)).digest('hex');
const dispatchFields = ['pr', 'head', 'base', 'merge', 'build_id', 'trigger_run', 'trigger_attempt', 'claims'];
const repoPath = value => typeof value === 'string' && value.length <= 512 &&
  !/[\p{Cc}\\:]/u.test(value) && value.split('/').every(part => part && part !== '.' && part !== '..' && part !== '.git');
const isCopilot = user => user?.type === 'Bot' && COPILOT.has(user.login);
const timestamp = value => typeof value === 'string' &&
  /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?Z$/.test(value) ? Date.parse(value) : NaN;

function cleanSummary(review) {
  let excluded = false;
  let htmlDepth = 0;
  const body = String(review.body || '').split(/(<\/?(?:pre|code|blockquote)\b[^>]*>)/gi).map(part => {
    if (/^<\/?(?:pre|code|blockquote)\b[^>]*>$/i.test(part)) {
      excluded = true;
      htmlDepth = part.startsWith('</') ? Math.max(0, htmlDepth - 1) : htmlDepth + 1;
      return '\n';
    }
    return htmlDepth ? '\n' : part;
  }).join('');
  let fence = null;
  const lines = body.split(/\r?\n/).filter(line => {
    const marker = /^\s*(`{3,}|~{3,})/.exec(line)?.[1];
    if (marker) {
      excluded = true;
      if (!fence) fence = marker;
      else if (marker[0] === fence[0] && marker.length >= fence.length) fence = null;
      return false;
    }
    if (/^\s*>/.test(line)) { excluded = true; return false; }
    return !fence;
  }).map(line => line.replace(/<\/?[a-z][^>]*>/gi, '').replace(/[*_`]/g, '').replace(/^\s*[-+]\s+/, '').trim());
  const positive = lines.some(line =>
    /^(?:Copilot (?:reviewed (?:all changed files|\d+ out of \d+ changed files)(?: in this pull request)? and )?generated (?:no|0)(?: new)? comments[.!]?|(?:Comments generated:\s*0 new|Findings:\s*None|0 open findings)[.!]?)$/i.test(line));
  const negative = lines.some(line => {
    const coverage = /^Copilot reviewed (\d+) out of (\d+) changed files\b/i.exec(line);
    return (coverage && (Number(coverage[1]) === 0 || Number(coverage[1]) !== Number(coverage[2]))) ||
      /\b(?:generated [1-9]\d*(?: new)? comments|Comments generated:\s*[1-9]\d*|Findings:\s*[1-9]\d*|[1-9]\d* open (?:findings|issues?)|Previously missed\s*\([1-9]\d*\)|review (?:was )?(?:skipped|failed|incomplete)|(?:couldn't|could not|wasn't able to|was not able to|unable to) review|One or more issues must be addressed before approval)/i.test(line) ||
      /^###\s+(?:(?:🟡|🔵)\s+)?(?:Changes recommended|Needs a closer look)\s*$/u.test(line) ||
      /\[P[0-3]\]/.test(line);
  });
  if (lines.includes('<!-- ccr-overview-v2 -->')) {
    // Captured v2 disposition: mfittko/dev-loops#2291; zero issues alone is not clean.
    const headers = lines.filter(line => /^###\s+/.test(line));
    return !negative && headers.length === 1 && /^###\s+(?:🟢\s+)?Approval recommended$/u.test(headers[0]);
  }
  return !negative && (positive || (review.state === 'APPROVED' && !excluded));
}

function reviewGate({ head, reviews, reviewComments, threads, issueComments, requestedReviewers = [] }) {
  if (threads.some(t => !t.isResolved)) return { eligible: false, reason: 'unresolved-review-thread' };
  if (reviews.some(r => r.state === 'PENDING')) return { eligible: false, reason: 'pending-review' };
  if (requestedReviewers.length) return { eligible: false, reason: 'review-requested' };
  const botReviews = reviews.filter(r => isCopilot(r.user));
  if (!botReviews.length) return { eligible: false, reason: 'no-copilot-review' };
  const latest = new Map();
  for (const review of botReviews) {
    const submitted = timestamp(review.submitted_at);
    if (!Number.isFinite(submitted)) return { eligible: false, reason: 'latest-copilot-review-not-clean-current-head' };
    const previous = latest.get(review.user.id);
    const previousAt = timestamp(previous?.submitted_at);
    if (!previous || submitted > previousAt || (submitted === previousAt && Number(review.id) > Number(previous.id))) {
      latest.set(review.user.id, review);
    }
  }
  for (const review of latest.values()) {
    if (review.commit_id !== head || !Number.isFinite(timestamp(review.submitted_at)) ||
        !['APPROVED', 'COMMENTED'].includes(review.state) || !cleanSummary(review)) {
      return { eligible: false, reason: 'latest-copilot-review-not-clean-current-head' };
    }
    // Review body is intentionally NOT required to be empty: clean summaries contain prose.
    // Resolving old findings does not erase their association with the latest review.
    if (reviewComments.some(c => c.pull_request_review_id === review.id) ||
        threads.some(t => t.comments.some(c => c.reviewId === review.id))) {
      return { eligible: false, reason: 'latest-copilot-review-has-findings' };
    }
  }
  const earliestCleanAt = Math.min(...[...latest.values()].map(r => timestamp(r.submitted_at)));
  for (const comment of [...issueComments, ...reviewComments]) {
    if (!comment.user?.type || !comment.user?.login) {
      return { eligible: false, reason: 'unknown-comment-author' };
    }
    if (!isCopilot(comment.user)) continue;
    const created = timestamp(comment.created_at);
    const updated = timestamp(comment.updated_at);
    if (!Number.isFinite(created) || !Number.isFinite(updated) || updated < created) {
      return { eligible: false, reason: 'unknown-copilot-comment-freshness' };
    }
    const ownReview = latest.get(comment.user.id);
    const cleanAt = ownReview ? timestamp(ownReview.submitted_at) : earliestCleanAt;
    if (Math.max(created, updated) >= cleanAt) {
      return { eligible: false, reason: 'new-copilot-conversation-comment' };
    }
  }
  return { eligible: true, reason: 'clean-current-head', reviewIds: [...latest.values()].map(r => r.id).sort() };
}

function changedPaths(files) {
  return [...new Set(files.flatMap(file => [file.filename, file.previous_filename].filter(repoPath)))].sort();
}

function parseClaims(serialized, allowedPaths) {
  if (typeof serialized !== 'string' || Buffer.byteLength(serialized) > 12000) {
    throw new Error('Invalid claims payload size or type');
  }
  let claims;
  try { claims = JSON.parse(serialized); } catch { throw new Error('Invalid claims JSON'); }
  if (!Array.isArray(claims) || claims.length < 1 || claims.length > 3) throw new Error('Expected one to three claims');
  const allowed = allowedPaths && new Set(allowedPaths);
  const text = value => typeof value === 'string' && value.trim() !== '' && value.length <= 500 && !/\p{Cc}/u.test(value);
  for (const claim of claims) {
    if (!claim || Object.keys(claim).sort().join(',') !== 'behavior,expected,paths' ||
        !text(claim.behavior) || !text(claim.expected) || !Array.isArray(claim.paths) ||
        claim.paths.length < 1 || claim.paths.length > 6 || new Set(claim.paths).size !== claim.paths.length ||
        claim.paths.some(file => !repoPath(file) || (allowed && !allowed.has(file)))) {
      throw new Error('Invalid claim or path outside the PR diff');
    }
  }
  return claims;
}

function dispatchDigest(inputs) {
  const fields = dispatchFields.map(key => inputs[key]);
  if (fields.some(value => typeof value !== 'string') ||
      ![0, 4, 5, 6].every(index => isDecimal(fields[index])) ||
      !fields.slice(1, 4).every(isSha)) {
    throw new Error('Invalid dispatch inputs');
  }
  parseClaims(inputs.claims);
  return digest(fields);
}

module.exports = { API, evaluate, verifyCiSnapshot, AZURE_PROJECT, CI_CONTEXT, isAzureBot, isAzureApp, isSha,
  buildIdFromUrl, digest, isDecimal, cleanSummary, reviewGate, changedPaths, parseClaims, dispatchDigest };
