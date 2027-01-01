// Copyright (c) Microsoft Corporation. Licensed under the MIT license.

const ado = 'https://dev.azure.com/shine-oss/PowerToys';
const branch = 'refs/heads/main';
const pipelineId = 36;
const definitionPath = '.pipelines/v2/templates/pipeline-ui-tests-automation.yml';
const title = '[UI Tests] Weekly main health';
const issueMarker = '<!-- powertoys-weekly-ui-tests:v1 -->';
const bot = 'github-actions[bot]';
const requiredStages = [
  'Build_x64',
  'Build_arm64',
  'Test_x64Win10_FullBuild',
  'Test_x64Win11_FullBuild',
  'Test_arm64_FullBuild',
];
const hour = 60 * 60 * 1000;

async function getAzureJson(path, parameters = {}) {
  const query = new URLSearchParams({ 'api-version': '7.1', ...parameters });
  const response = await fetch(`${ado}/_apis/build/${path}?${query}`, {
    headers: { Accept: 'application/json' },
    redirect: 'error',
    signal: AbortSignal.timeout(30_000),
  });
  if (!response.ok || !response.headers.get('content-type')?.includes('application/json')) {
    throw new Error(`Azure did not return build JSON for ${path} (HTTP ${response.status}).`);
  }
  return response.json();
}

export function weeklySlot(now) {
  const start = new Date(now);
  start.setUTCHours(6, 0, 0, 0);
  start.setUTCDate(start.getUTCDate() - ((start.getUTCDay() + 1) % 7));
  if (start > now) {
    start.setUTCDate(start.getUTCDate() - 7);
  }
  return start;
}

export async function inspectWeeklyRun(now, readAzure = getAzureJson) {
  const start = weeklySlot(now);
  if (now - start >= 48 * hour) {
    return null;
  }
  const definition = await readAzure(`definitions/${pipelineId}`);
  if (definition.id !== pipelineId || definition.process?.yamlFilename !== definitionPath ||
      definition.repository?.id !== 'microsoft/PowerToys' || definition.repository?.defaultBranch !== branch) {
    throw new Error(`Azure definition ${pipelineId} is not the PowerToys weekly main pipeline.`);
  }
  const builds = await readAzure('builds', {
    definitions: pipelineId,
    branchName: branch,
    reasonFilter: 'schedule',
    minTime: start.toISOString(),
    queryOrder: 'queueTimeDescending',
    '$top': '1',
  });
  if (!Array.isArray(builds.value) || builds.value.length > 1) {
    throw new Error('Azure returned an unexpected weekly build list.');
  }

  const [build] = builds.value;
  const overdue = now - start >= 12 * hour;
  const week = start.toISOString().slice(0, 10);
  if (!build) {
    return overdue ? {
      key: `missing-${week}`,
      text: `No scheduled main build was found for ${week} (06:00 UTC). Check the Azure definition and its schedule.`,
    } : null;
  }
  if (!Number.isSafeInteger(build.id) || build.id <= 0 || build.definition?.id !== pipelineId ||
      build.sourceBranch !== branch || !['schedule', 'scheduleForced'].includes(build.reason) ||
      typeof build.sourceVersion !== 'string' || !/^[0-9a-f]{40}$/i.test(build.sourceVersion) ||
      !Number.isFinite(Date.parse(build.queueTime)) || Date.parse(build.queueTime) < +start) {
    throw new Error('Azure returned a build that does not match the scheduled main revision.');
  }
  const link = `[Azure build ${build.id}](${ado}/_build/results?buildId=${build.id})`;
  const details = `${link} on \`main\` at \`${build.sourceVersion}\` (${week} UTC).`;
  if (build.status !== 'completed') {
    return overdue ? {
      key: `overdue-${build.id}`,
      text: `${details} Still not complete 12 hours after the weekly schedule. Investigate queue or infrastructure health.`,
    } : null;
  }
  if (build.result !== 'succeeded') {
    if (!['failed', 'canceled', 'partiallySucceeded'].includes(build.result)) {
      throw new Error(`Completed Azure build ${build.id} has no recognized result.`);
    }
    return {
      key: `build-${build.id}`,
      text: `${details} Result: **${build.result}**. Compare build, deployment, and UI test evidence before proposing a fix.`,
    };
  }

  const timeline = await readAzure(`builds/${build.id}/timeline`);
  if (!Array.isArray(timeline.records)) {
    throw new Error(`Azure returned no stage timeline for build ${build.id}.`);
  }
  const incomplete = requiredStages.filter(id => {
    const records = timeline.records.filter(record => record.type === 'Stage' && record.identifier === id);
    records.sort((a, b) => b.attempt - a.attempt);
    return records[0]?.state !== 'completed' || records[0]?.result !== 'succeeded';
  });
  return incomplete.length ? {
    key: `build-${build.id}`,
    text: `${details} The run reported success but these required stages did not: ${incomplete.map(id => `\`${id}\``).join(', ')}.`,
  } : null;
}

export async function syncTrackingIssue(github, repo, alert) {
  const notice = `<!-- powertoys-weekly-ui-tests:event:${alert.key} -->\n${alert.text}`;
  const results = await github.paginate(github.rest.search.issuesAndPullRequests, {
    q: `repo:${repo.owner}/${repo.repo} is:issue in:title "${title}"`,
    per_page: 100,
  });
  const matching = results.filter(issue => issue.title === title && issue.user?.login === bot && issue.body?.includes(issueMarker));
  if (matching.length > 1) {
    throw new Error('Multiple bot-owned weekly UI tracking issues exist; keep one before retrying.');
  }
  const [issue] = matching;
  if (!issue) {
    await github.rest.issues.create({
      ...repo,
      title,
      body: `${issueMarker}\nTracking issue for Saturday UI tests on \`main\`. See [the stabilization skill](https://github.com/microsoft/PowerToys/blob/main/.github/skills/ui-tests-weekly-stabilization/SKILL.md) for triage. Close after triage; a new failure will reopen this issue.\n\n${notice}`,
    });
    return;
  }
  const target = { ...repo, issue_number: issue.number };
  const marker = notice.split('\n', 1)[0];
  if (issue.body.includes(marker)) {
    return;
  }
  const comments = await github.paginate(github.rest.issues.listComments, { ...target, per_page: 100 });
  if (comments.some(comment => comment.user?.login === bot && comment.body?.includes(marker))) {
    return;
  }
  if (issue.state === 'closed') {
    await github.rest.issues.update({ ...target, state: 'open' });
  }
  await github.rest.issues.createComment({ ...target, body: notice });
}

export async function notifyWeeklyUiTests(github, repo) {
  const alert = await inspectWeeklyRun(new Date());
  if (alert) {
    await syncTrackingIssue(github, repo, alert);
  }
}
