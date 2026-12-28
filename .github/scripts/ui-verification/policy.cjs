// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. No API calls or execution of PR-controlled code here.
'use strict';
const { createHash } = require('node:crypto');
const path = require('node:path').posix;
const VERSION = 2;
const NATIVE_EVENTS = new Set(['workflow_dispatch', 'workflow_run', 'status', 'check_run']);
const COPILOT = new Set(['copilot-pull-request-reviewer[bot]', 'copilot-pull-request-reviewer']);
const digest = value => createHash('sha256').update(JSON.stringify(value)).digest('hex');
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
    const previous = latest.get(review.user.id);
    if (!previous || Number(review.id) > Number(previous.id)) latest.set(review.user.id, review);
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

function directUI(file) {
  const names = [file.filename, file.previous_filename].filter(Boolean);
  return names.some(p => {
    if (!p.startsWith('src/') || /(?:^|\/)(?:tests?|.*(?:UnitTests|UITests|FuzzTests))\//i.test(p)) return false;
    if (/\.(?:xaml|rc|rc2|resx|resw|ico|cur|png|jpe?g|svg|bmp|html?|css|scss|tsx|jsx)$/i.test(p)) return true;
    if (/\.xaml\.(?:cs|cpp|h)$/i.test(p)) return true;
    // Direct native UI edits can also live in otherwise backend-looking directories.
    if (/\.(?:cpp|h|hpp|c|cs)$/i.test(p) && (file.patch || '').split('\n').some(line =>
      (/^[+-](?![+-])/.test(line) || /^@@.*@@/.test(line)) &&
      !/^[+-]\s*(?:\/\/|\/\*|\*|<!--)/.test(line) &&
      /\b(?:\w*(?:WndProc|WindowProc|DialogProc)|On(?:Paint|Size|Render|Click|Command)|Update(?:Tray|Menu|Taskbar)|CreateWindow(?:Ex)?[AW]?|SetWindowPos|ShowWindow|SetWindowText[AW]?|Draw(?:Text|Line|Bitmap|Rectangle|Ellipse)[AW]?|InvalidateRect|DwmSetWindowAttribute|SetDlgItem\w*|WM_(?:PAINT|SIZE|COMMAND|DRAWITEM|INITDIALOG|NCHITTEST|SETCURSOR|HOTKEY|CHAR|KEYDOWN|KEYUP|MOUSEMOVE|LBUTTONDOWN|LBUTTONUP|RBUTTONDOWN|RBUTTONUP)|ContentDialog|MessageBox[AW]?)\b/.test(line))) return true;
    if (/(?:ViewModels?|Models?|Core|Engine|Services?)\//i.test(p) || /ViewModel[^/]*\.(?:cs|cpp|h)$/i.test(p)) return false;
    if (/(?:^|\/)(?:Views?|Controls?|UserControls|Pages?|Dialogs?|UI|UIComponents|Assets|Resources|Strings)\//i.test(p) &&
        /\.(?:cs|cpp|h|hpp|c|idl|json|xml|js|ts)$/i.test(p)) return true;
    if (/(?:Window|Dialog|Control|Page|View|Menu|Tray|Flyout|Overlay|Editor|Renderer)[^/]*\.(?:cs|cpp|h|hpp)$/i.test(path.basename(p)) ||
        /(?:UI|Gui)[^/]*\.(?:cs|cpp|h|hpp)$/.test(path.basename(p))) return true;
    return false;
  });
}

function projection(files, baseTree, headTree) {
  const base = new Map(baseTree.map(f => [f.path, f.sha]));
  const head = new Map(headTree.map(f => [f.path, f.sha]));
  return files.filter(directUI).map(f => ({
    path: f.filename, previous: f.previous_filename || '', status: f.status,
    before: base.get(f.previous_filename || f.filename) || null,
    after: head.get(f.filename) || null,
  })).sort((a, b) => a.path < b.path ? -1 : a.path > b.path ? 1 : 0);
}

function reusable(run, artifacts, { pr, fingerprint, policyDigest, workflowId, defaultBranch, repository }) {
  return run.conclusion === 'success' && run.status === 'completed' &&
    run.workflow_id === workflowId && NATIVE_EVENTS.has(run.event) &&
    run.head_branch === defaultBranch && run.repository?.full_name === repository &&
    run.head_repository?.full_name === repository &&
    artifacts.some(a => !a.expired && a.size_in_bytes > 0 &&
      a.name === `ui-success-v${VERSION}-pr${pr}-${fingerprint}-${policyDigest}`);
}

module.exports = { VERSION, COPILOT, digest, isCopilot, cleanSummary, reviewGate, directUI, projection, reusable };
