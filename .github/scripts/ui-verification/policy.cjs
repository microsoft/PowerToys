// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. No API calls or execution of PR-controlled code here.
'use strict';
const { createHash } = require('node:crypto');
const COPILOT = new Set(['copilot-pull-request-reviewer[bot]', 'copilot-pull-request-reviewer']);
const digest = value => createHash('sha256').update(JSON.stringify(value)).digest('hex');
const isDecimal = value => typeof value === 'string' && /^[1-9]\d*$/.test(value) && Number.isSafeInteger(Number(value));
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
      !fields.slice(1, 4).every(value => /^[a-f0-9]{40}$/.test(value))) {
    throw new Error('Invalid dispatch inputs');
  }
  parseClaims(inputs.claims);
  return digest(fields);
}

module.exports = { digest, isDecimal, cleanSummary, reviewGate, changedPaths, parseClaims, dispatchDigest };
