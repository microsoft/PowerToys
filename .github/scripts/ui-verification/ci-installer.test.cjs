'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const path = require('node:path');
const os = require('node:os');
const { createHash } = require('node:crypto');
const { downloadInstaller, validateResult } = require('./ci-installer.cjs');

async function temporary(t) {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'powertoys-ui-'));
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

test('a passing claim requires decodable distinct media and covers all admitted paths', async t => {
  const root = await temporary(t);
  const paths = ['src/a.xaml'];
  const decoded = [];
  const validate = scope => validateResult(root, scope, file => decoded.push(path.basename(file)));
  const check = { status: 'PASS', claim: 'Clear checkbox', expected: 'Off', observed: 'Off',
    paths, video: 'test.mp4', screenshot: 'story.png', original: 'original.png' };
  await fs.writeFile(path.join(root, 'test.mp4'), Buffer.from('0000ftyp0000'));
  for (const name of [check.screenshot, check.original]) {
    await fs.writeFile(path.join(root, name), Buffer.from('89504e470d0a1a0a00000000', 'hex'));
  }
  const result = () => fs.writeFile(path.join(root, 'result.json'), JSON.stringify({ status: 'PASS', checks: [check] }));
  await result();
  await validate(paths);
  assert.deepEqual(decoded, ['test.mp4', 'story.png', 'original.png']);
  await assert.rejects(validate([...paths, 'src/b.xaml']), /did not cover/);
  await assert.rejects(validateResult(root, paths, () => { throw Error('decode failed'); }), /decode failed/);
  check.original = '../outside.png';
  await result();
  await assert.rejects(validate(paths), /Invalid original evidence path/);
  check.original = check.screenshot.toUpperCase();
  await result();
  await assert.rejects(validate(paths), /Incomplete PASS evidence/);
});
