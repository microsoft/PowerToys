'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const path = require('node:path');
const { createHash, randomUUID } = require('node:crypto');
const { admitDispatch, downloadInstaller, normalizeResult } = require('./ci-installer.cjs');

async function temporary(t) {
  const root = path.join(__dirname, `.test-ui-${randomUUID()}`);
  await fs.mkdir(root);
  t.after(() => fs.rm(root, { force: true, recursive: true }));
  return root;
}

for (const corrupt of [false, true]) {
  test(`installer uses only the manifest, checksum and selected file (corrupt=${corrupt})`, async t => {
    const root = await temporary(t);
    const ids = ['a'.repeat(64) + '01', 'b'.repeat(64) + '01', 'c'.repeat(64) + '02'];
    const installer = Buffer.from('MZexample');
    const filename = 'PowerToysSetup-0.0.1-x64.exe';
    const responses = [
      { name: 'build-x64-Release', resource: { type: 'PipelineArtifact', data: ids[0] } },
      { items: [
        { path: `/${filename}`, blob: { id: ids[2], size: installer.length } },
        { path: '/hash_machine_x64.txt', blob: { id: ids[1] } },
        { path: '/unrelated.pdb', blob: { id: 'never-requested' } },
      ] },
      createHash('sha256').update(installer).digest('hex'),
      corrupt ? Buffer.from('MZcorrupt') : installer,
    ];
    const seen = [];
    const download = downloadInstaller('https://example.test/123', root, async url => {
      seen.push(new URL(url).searchParams.get('fileId'));
      const body = responses.shift();
      return typeof body === 'object' && !Buffer.isBuffer(body) ? Response.json(body) : new Response(body);
    });
    if (corrupt) {
      await assert.rejects(download, /SHA256 mismatch/);
      assert.deepEqual(await fs.readdir(root), []);
    } else {
      assert.equal((await download).filename, filename);
      assert.deepEqual(await fs.readFile(path.join(root, filename)), installer);
    }
    assert.deepEqual(seen, [null, ...ids]);
  });
}

test('trusted dispatch binds the exact attempt and every original wire string', async () => {
  const head = 'a'.repeat(40);
  const base = 'b'.repeat(40);
  const merge = 'c'.repeat(40);
  const claims = [{ behavior: 'Clear checkbox', paths: ['src/a.xaml'], expected: 'Off' }];
  const wire = { pr: '118', head, base, merge, build_id: '13', trigger_run: '42', trigger_attempt: '2',
    claims: `${JSON.stringify(claims)} ` };
  const digest = createHash('sha256').update(JSON.stringify(Object.values(wire))).digest('hex');
  const path = '.github/workflows/ui-verification-trigger.lock.yml';
  const repo = { id: 8, full_name: 'microsoft/PowerToys', default_branch: 'main' };
  const run = { workflow_id: 11, path, id: 42, run_attempt: 2, repository: { id: repo.id },
    head_repository: { id: repo.id }, head_branch: 'main', event: 'check_run', status: 'in_progress' };
  const step = { name: `Dispatch UI verification ${digest}`, status: 'in_progress' };
  const api = { repository: repo.full_name,
    request: async route => ({ data: route.includes('/workflows/') ? { id: 11, path } : run }),
    pages: async (route, key) => {
      assert.match(route, /\/runs\/42\/attempts\/2\/jobs$/);
      assert.equal(key, 'jobs');
      return [{ name: 'dispatch', steps: [step] }];
    } };
  const scope = { pr: 118, head, base, merge, buildId: 13, claims };
  let ciChecks = 0;
  const admit = inputs => admitDispatch(api, repo, inputs, async (checkedAPI, checkedScope) => {
    ciChecks++;
    assert.equal(checkedAPI, api);
    assert.deepEqual(checkedScope, scope);
  });
  assert.deepEqual(await admit(wire), scope);
  await assert.rejects(admit({ ...wire, claims: wire.claims.trim() }), /exact inputs/);
  await assert.rejects(admit({ ...wire, trigger_attempt: '1' }), /trigger and attempt/);
  run.event = 'workflow_dispatch';
  await assert.rejects(admit(wire), /trigger and attempt/);
  run.event = 'check_run';
  run.head_branch = 'pull-request-branch';
  await assert.rejects(admit(wire), /trigger and attempt/);
  assert.equal(ciChecks, 1);
});

test('a passing manifest covers each admitted behavior and supplies decodable distinct media', async t => {
  const root = await temporary(t);
  const paths = ['src/a.xaml'];
  const claims = [{ behavior: 'Clear checkbox', expected: 'Off', paths }];
  const second = { behavior: 'Set checkbox', expected: 'On', paths };
  const decoded = [];
  const decode = async file => {
    decoded.push(path.basename(file));
    return createHash('sha256').update(await fs.readFile(file)).digest('hex');
  };
  const validate = scope => normalizeResult(root, scope, decode);
  const check = { status: 'PASS', claim: 'Clear checkbox', expected: 'Off', observed: 'Off',
    paths, video: 'test.mp4', screenshot: 'story.png', original: 'original.png' };
  await fs.writeFile(path.join(root, 'test.mp4'), Buffer.from('0000ftyp0000'));
  const image = suffix => Buffer.from(`89504e470d0a1a0a0000000${suffix}`, 'hex');
  await fs.writeFile(path.join(root, check.screenshot), image(1));
  await fs.writeFile(path.join(root, check.original), image(0));
  const result = (checks = [check]) => fs.writeFile(path.join(root, 'result.json'),
    JSON.stringify({ status: 'PASS', summary: 'Tested the checkbox', findings: [], checks }));
  await result();
  assert.equal((await validate(claims)).status, 'PASS');
  assert.deepEqual(decoded, ['test.mp4', 'story.png', 'original.png']);
  const fail = { claim: second.behavior, expected: second.expected, paths, status: 'FAIL', observed: 'Stayed off' };
  await result([check, fail]);
  const mixed = await normalizeResult(root, [...claims, second], decode);
  assert.equal(mixed.status, 'FAIL');
  assert.deepEqual(mixed.checks.map(item => item.status), ['PASS', 'FAIL']);
  await result([{ ...fail, claim: 'Unrelated' }]);
  assert.equal((await normalizeResult(root, [second], () => {})).status, 'BLOCKED');
  await result();
  await assert.rejects(validate([...claims, second]), /Incomplete UI result manifest/);
  await result([check, check]);
  assert.equal((await validate([...claims, second])).checks[1].status, 'BLOCKED');
  await result();
  assert.equal((await normalizeResult(root, claims, () => { throw Error('decode failed'); })).status, 'BLOCKED');
  assert.equal((await normalizeResult(root, claims, () => 'same decoded pixels')).status, 'BLOCKED');
  await fs.writeFile(path.join(root, check.original), image(1));
  assert.equal((await validate(claims)).status, 'BLOCKED');
  check.original = '../outside.png';
  await result();
  assert.equal((await validate(claims)).status, 'BLOCKED');
  check.original = check.screenshot.toUpperCase();
  await result();
  assert.equal((await validate(claims)).status, 'BLOCKED');
});
