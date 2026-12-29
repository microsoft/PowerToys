// Copyright (c) Microsoft Corporation. Licensed under the MIT license.
'use strict';
const fs = require('node:fs/promises');
const { createReadStream, createWriteStream } = require('node:fs');
const { createHash } = require('node:crypto');
const { execFileSync } = require('node:child_process');
const { pipeline } = require('node:stream/promises');
const { Readable, Transform } = require('node:stream');
const path = require('node:path');
const { API, verifyCiSnapshot, AZURE_PROJECT } = require('./gate.cjs');
const { dispatchDigest, parseClaims } = require('./policy.cjs');

const TRIGGER_FILE = 'ui-verification-trigger.lock.yml';
const TRIGGER_PATH = `.github/workflows/${TRIGGER_FILE}`;
const sha = value => typeof value === 'string' && /^[a-f0-9]{40}$/.test(value);
const decimal = value => typeof value === 'string' && /^[1-9]\d*$/.test(value) && Number.isSafeInteger(Number(value));

async function admitDispatch(api, repo, inputs, verify = verifyCiSnapshot) {
  const { pr, head, base, merge, build_id, trigger_run, trigger_attempt, claims } = inputs ?? {};
  if (![pr, build_id, trigger_run, trigger_attempt].every(decimal) || ![head, base, merge].every(sha)) {
    throw new Error('Invalid verification dispatch inputs');
  }
  const scope = { pr: Number(pr), head, base, merge, buildId: Number(build_id), claims: parseClaims(claims) };
  const dispatch = `Dispatch UI verification ${dispatchDigest(inputs)}`;
  const prefix = `repos/${api.repository}/actions`;
  const route = `${prefix}/runs/${trigger_run}`;
  const [{ data: workflow }, { data: run }] = await Promise.all([
    api.request(`${prefix}/workflows/${TRIGGER_FILE}`), api.request(route),
  ]);
  if (!repo.default_branch || repo.full_name !== api.repository || workflow.path !== TRIGGER_PATH ||
      run.workflow_id !== workflow.id || run.path?.split('@')[0] !== TRIGGER_PATH ||
      run.id !== Number(trigger_run) || run.run_attempt !== Number(trigger_attempt) ||
      run.repository?.id !== repo.id || run.head_repository?.id !== repo.id ||
      run.head_branch !== repo.default_branch || run.event !== 'check_run' ||
      !['in_progress', 'completed'].includes(run.status)) {
    throw new Error('Verification dispatch is not from the trusted check run trigger and attempt');
  }
  const jobs = await api.pages(`${route}/attempts/${trigger_attempt}/jobs`, 'jobs');
  if (!jobs.some(job => job.name === 'dispatch' && job.steps?.some(step => step.name === dispatch &&
      (step.status === 'in_progress' || step.conclusion === 'success')))) {
    throw new Error('The trusted run attempt did not dispatch these exact inputs');
  }
  await verify(api, scope);
  return scope;
}

async function sha256(file) {
  const hash = createHash('sha256');
  for await (const chunk of createReadStream(file)) hash.update(chunk);
  return hash.digest('hex');
}

async function get(url, headers) {
  const response = await fetch(url, { headers, signal: AbortSignal.timeout(180_000) });
  if (!response.ok) throw new Error(`Evidence request failed (HTTP ${response.status}): ${new URL(url).pathname}`);
  return response;
}

async function downloadInstaller(route, directory, request = get) {
  const name = 'build-x64-Release';
  const base = `${route}/artifacts?${new URLSearchParams({ artifactName: name, 'api-version': '7.1' })}`;
  const file = (id, filename) => {
    if (!/^[a-f0-9]{64}(?:01|02)$/i.test(id)) throw new Error('Invalid Azure artifact file identifier');
    return request(`${base}&${new URLSearchParams({ fileId: id, fileName: filename })}`);
  };
  const artifact = await (await request(base)).json();
  if (artifact.name !== name || artifact.resource?.type !== 'PipelineArtifact') throw new Error('Missing x64 Release pipeline artifact');
  const manifest = await (await file(artifact.resource.data, 'manifest.json')).json();
  const installers = manifest.items.filter(entry => /^\/PowerToysSetup-[\d.]+-x64\.exe$/i.test(entry.path));
  const checksums = manifest.items.filter(entry => entry.path === '/hash_machine_x64.txt');
  if (installers.length !== 1 || checksums.length !== 1) throw new Error('Expected exactly one x64 machine installer and checksum');
  const entry = installers[0];
  const filename = entry.path.slice(1);
  const size = entry.blob?.size;
  if (!Number.isSafeInteger(size) || size < 2 || size > 1024 ** 3) throw new Error('Invalid x64 installer size');
  const expected = (await (await file(checksums[0].blob.id, 'hash_machine_x64.txt')).text()).trim().toLowerCase();
  if (!/^[a-f0-9]{64}$/.test(expected)) throw new Error('Invalid CI installer checksum');
  const installer = path.join(directory, filename);
  const partial = `${installer}.part`;
  const hash = createHash('sha256');
  let bytes = 0;
  try {
    const response = await file(entry.blob.id, filename);
    await pipeline(Readable.fromWeb(response.body), new Transform({
      transform(chunk, encoding, done) {
        bytes += chunk.length;
        if (bytes > size) return done(new Error('Installer exceeds manifest size'));
        hash.update(chunk);
        done(null, chunk);
      },
    }), createWriteStream(partial, { flags: 'wx' }));
    if (bytes !== size || hash.digest('hex') !== expected) throw new Error('CI installer size or SHA256 mismatch');
    await fs.rename(partial, installer);
  } catch (error) {
    await fs.rm(partial, { force: true });
    throw error;
  }
  return { filename, size, sha256: expected };
}

function decodeMedia(file) {
  const image = path.extname(file) === '.png';
  const args = image ? ['-frames:v', '1', '-pix_fmt', 'rgba', '-f', 'hash', '-hash', 'sha256', '-'] :
    ['-progress', 'pipe:1', '-f', 'null', '-'];
  const output = execFileSync('ffmpeg', ['-nostdin', '-v', 'error', '-xerror', '-i', file, '-map', '0:v:0', ...args],
    { encoding: 'utf8', timeout: 120_000, stdio: 'pipe', windowsHide: true });
  const hash = /^SHA256=([a-f0-9]{64})\r?$/im.exec(output)?.[1];
  if (image ? !hash : !/^frame=[1-9]\d*\r?$/m.test(output)) {
    throw new Error(`No decodable frames: ${path.basename(file)}`);
  }
  return hash;
}

async function validatePassedCheck(directory, check, decode) {
  const images = [];
  if (typeof check.screenshot !== 'string' || typeof check.original !== 'string' ||
      check.screenshot.toLowerCase() === check.original.toLowerCase()) {
    throw new Error('Incomplete PASS evidence');
  }
  for (const [key, extension] of [['video', 'mp4'], ['screenshot', 'png'], ['original', 'png']]) {
    const name = check[key];
    if (typeof name !== 'string' || !new RegExp(`^[a-zA-Z0-9][a-zA-Z0-9_.-]*\\.${extension}$`).test(name)) {
      throw new Error(`Invalid ${key} evidence path`);
    }
    const file = path.join(directory, name);
    const info = await fs.lstat(file);
    if (!info.isFile() || info.size < 12) throw new Error(`Missing ${key} evidence`);
    const fd = await fs.open(file, 'r');
    try {
      const header = Buffer.alloc(12);
      await fd.read(header, 0, header.length, 0);
      if (extension === 'mp4' ? header.toString('ascii', 4, 8) !== 'ftyp'
        : header.subarray(0, 8).toString('hex') !== '89504e470d0a1a0a') {
        throw new Error(`Invalid ${extension} evidence: ${name}`);
      }
    } finally {
      await fd.close();
    }
    const hash = await decode(file);
    if (extension === 'png') images.push(hash);
  }
  if (images.length !== 2 || !images.every(Boolean) || images[0] === images[1]) {
    throw new Error('Annotated screenshot is identical to the original');
  }
}

async function normalizeResult(directory, claims, decode = decodeMedia) {
  const file = path.join(directory, 'result.json');
  const stat = await fs.lstat(file);
  if (!stat.isFile() || stat.size > 256000) throw new Error('Missing or invalid result manifest');
  const result = JSON.parse(await fs.readFile(file, 'utf8'));
  const statuses = ['PASS', 'FAIL', 'BLOCKED'];
  if (typeof result?.summary !== 'string' || !result.summary.trim() || !Array.isArray(result.findings) ||
      !Array.isArray(result.checks) || result.checks.length !== claims.length) {
    throw new Error('Incomplete UI result manifest');
  }
  const checks = [];
  for (const [i, { behavior, paths, expected }] of claims.entries()) {
    const check = result.checks[i];
    const fallback = { claim: behavior, expected, paths, status: 'BLOCKED' };
    if (check?.claim !== behavior || check.expected !== expected || !Array.isArray(check.paths) ||
        check.paths.length !== paths.length || !paths.every((p, j) => p === check.paths[j]) ||
        typeof check.observed !== 'string' || !check.observed.trim() || !statuses.includes(check.status)) {
      checks.push({ ...fallback, observed: 'Missing or mismatched claim result.' });
    } else if (check.status === 'PASS') {
      try {
        await validatePassedCheck(directory, check, decode);
        checks.push(check);
      } catch {
        checks.push({ ...fallback, observed: 'Passing result lacks valid video or screenshot evidence.' });
      }
    } else {
      checks.push(check);
    }
  }
  const status = checks.some(c => c.status === 'FAIL') ? 'FAIL' :
    checks.every(c => c.status === 'PASS') ? 'PASS' : 'BLOCKED';
  return { status, summary: result.summary, checks, findings: result.findings };
}

async function main() {
  const { UI_SCOPE, UI_CONTEXT, UI_EVIDENCE, GITHUB_REPOSITORY, GITHUB_TOKEN, GITHUB_OUTPUT,
    GITHUB_EVENT_PATH, GITHUB_RUN_ATTEMPT } = process.env;
  const api = new API({ repository: GITHUB_REPOSITORY, token: GITHUB_TOKEN });
  if (process.argv.includes('--admit')) {
    const { repository, inputs } = JSON.parse(await fs.readFile(GITHUB_EVENT_PATH, 'utf8'));
    const scope = await admitDispatch(api, repository, inputs);
    await fs.appendFile(GITHUB_OUTPUT, `scope=${Buffer.from(JSON.stringify(scope)).toString('base64url')}\n`);
    return;
  }
  const scope = JSON.parse(Buffer.from(UI_SCOPE, 'base64url'));
  const { pr, head, base, merge, buildId, claims } = scope;
  if (![pr, buildId].every(n => Number.isSafeInteger(n) && n > 0) ||
      ![head, base, merge].every(sha)) throw new Error('Invalid admitted scope');
  parseClaims(JSON.stringify(claims));
  if (process.argv.includes('--result')) {
    const result = await normalizeResult(UI_EVIDENCE, claims);
    await fs.writeFile(path.join(UI_EVIDENCE, 'verified-result.json'), JSON.stringify(result), { flag: 'wx' });
    if (result.status !== 'PASS') throw new Error(`Windows verification: ${result.status}`);
    await fs.writeFile(path.join(UI_CONTEXT, 'success.json'),
      JSON.stringify({ pr, head, base, merge, buildId, claims, runAttempt: Number(GITHUB_RUN_ATTEMPT) }), { flag: 'wx' });
    return;
  }

  await fs.mkdir(UI_CONTEXT, { recursive: true });
  await fs.mkdir(UI_EVIDENCE, { recursive: true });
  await verifyCiSnapshot(api, scope);
  if (process.argv.includes('--recheck')) {
    const { build: installer } = JSON.parse(await fs.readFile(path.join(UI_CONTEXT, 'verification.json'), 'utf8'));
    const files = (await fs.readdir(UI_CONTEXT)).filter(name => /^PowerToys.*\.exe$/i.test(name));
    if (files.length !== 1 || files[0] !== installer.filename ||
        await sha256(path.join(UI_CONTEXT, files[0])) !== installer.sha256) {
      throw new Error('The CI installer changed before installation');
    }
    return;
  }
  const route = `${AZURE_PROJECT}/_apis/build/builds/${buildId}`;
  const installer = await downloadInstaller(route, UI_CONTEXT);
  await fs.writeFile(path.join(UI_CONTEXT, 'verification.json'), JSON.stringify({
    build: { ...installer, sourceRevision: merge, buildId },
    claims,
  }, null, 2));
  const summary = `Downloaded ${installer.filename} from Azure CI ${buildId}: ${installer.size} bytes, SHA256 ${installer.sha256}`;
  await fs.writeFile(path.join(UI_EVIDENCE, 'installer.log'), `${summary}\n`);
  console.log(summary);
}

if (require.main === module) main().catch(error => { console.error(error.message); process.exitCode = 1; });
module.exports = { admitDispatch, downloadInstaller, normalizeResult };
