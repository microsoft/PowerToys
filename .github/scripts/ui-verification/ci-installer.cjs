// Copyright (c) Microsoft Corporation. Licensed under the MIT license.
'use strict';
const fs = require('node:fs/promises');
const { createWriteStream } = require('node:fs');
const { createHash } = require('node:crypto');
const { execFileSync } = require('node:child_process');
const { pipeline } = require('node:stream/promises');
const { Readable, Transform } = require('node:stream');
const path = require('node:path');
const { API, evaluate, AZURE_PROJECT } = require('./gate.cjs');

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

async function validateResult(directory, directPaths, decode = file => {
  const progress = execFileSync('ffmpeg', ['-nostdin', '-v', 'error', '-xerror', '-progress', 'pipe:1',
    '-i', file, '-map', '0:v:0', '-f', 'null', '-'],
    { encoding: 'utf8', timeout: 120_000, stdio: 'pipe', windowsHide: true });
  if (!/^frame=[1-9]\d*\r?$/m.test(progress)) throw new Error(`No decodable frames: ${path.basename(file)}`);
}) {
  const result = JSON.parse(await fs.readFile(path.join(directory, 'result.json'), 'utf8'));
  if (result.status !== 'PASS' || !Array.isArray(result.checks) || !result.checks.length) {
    throw new Error(`Windows verification did not pass: ${result.status}`);
  }
  const covered = new Set();
  const decoded = new Set();
  for (const check of result.checks) {
    if (check.status !== 'PASS' || !['claim', 'expected', 'observed'].every(key => check[key]?.trim()) ||
        !check.screenshot || !check.original || check.screenshot.toLowerCase() === check.original.toLowerCase() ||
        !Array.isArray(check.paths) || !check.paths.length || check.paths.some(p => !directPaths.includes(p))) {
      throw new Error('Incomplete PASS evidence');
    }
    check.paths.forEach(p => covered.add(p));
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
      if (!decoded.has(name.toLowerCase())) {
        decode(file);
        decoded.add(name.toLowerCase());
      }
    }
  }
  if (directPaths.some(p => !covered.has(p))) throw new Error('PASS did not cover all admitted UI paths');
}

async function main() {
  const { UI_SCOPE, UI_CONTEXT, UI_EVIDENCE, GITHUB_REPOSITORY, GITHUB_TOKEN, GITHUB_OUTPUT } = process.env;
  const scope = JSON.parse(Buffer.from(UI_SCOPE, 'base64url'));
  const { pr, head, base, merge, buildId, fingerprint, policyDigest } = scope;
  if (![pr, buildId].every(n => Number.isSafeInteger(n) && n > 0) ||
      ![head, base, merge].every(s => /^[a-f0-9]{40}$/.test(s)) ||
      ![fingerprint, policyDigest].every(s => /^[a-f0-9]{64}$/.test(s))) throw new Error('Invalid admitted scope');
  if (process.argv.includes('--result')) {
    await validateResult(UI_EVIDENCE, scope.directPaths);
    await fs.writeFile(path.join(UI_CONTEXT, 'success.json'), JSON.stringify(scope));
    await fs.appendFile(GITHUB_OUTPUT, `checkpoint=ui-success-v2-pr${pr}-${fingerprint}-${policyDigest}\n`);
    return;
  }

  const api = new API({ repository: GITHUB_REPOSITORY, token: GITHUB_TOKEN });
  const live = await evaluate(api, pr, { expectedHead: head, root: process.cwd(), checkReuse: false });
  if (!live.eligible || ['base', 'merge', 'buildId', 'fingerprint', 'policyDigest'].some(key => live[key] !== scope[key])) {
    throw new Error(`PR or CI no longer matches admission (${live.reason})`);
  }
  if (process.argv.includes('--recheck')) return;

  await fs.mkdir(UI_CONTEXT, { recursive: true });
  await fs.mkdir(UI_EVIDENCE, { recursive: true });
  const route = `${AZURE_PROJECT}/_apis/build/builds/${buildId}`;
  const installer = await downloadInstaller(route, UI_CONTEXT);
  const prefix = `repos/${GITHUB_REPOSITORY}/pulls/${pr}`;
  const [{ data: metadata }, files] = await Promise.all([api.request(prefix), api.pages(`${prefix}/files`)]);
  if (metadata.head.sha !== head || metadata.base.sha !== base || files.length !== metadata.changed_files) {
    throw new Error('PR moved while preparing UI context');
  }
  await fs.writeFile(path.join(UI_CONTEXT, 'pr.json'), JSON.stringify({
    ...scope, installer, title: metadata.title, body: metadata.body,
    files: files.filter(f => scope.directPaths.includes(f.filename) || scope.directPaths.includes(f.previous_filename)),
  }, null, 2));
  console.log(`Downloaded ${installer.filename} from Azure CI ${buildId}: ${installer.size} bytes, SHA256 ${installer.sha256}`);
}

if (require.main === module) main().catch(error => { console.error(error.message); process.exitCode = 1; });
module.exports = { downloadInstaller, validateResult };
