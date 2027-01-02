'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const { enrichReview, uploadAttachment } = require('./review-media.cjs');

const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=', 'base64');
const mp4 = Buffer.concat([Buffer.from('000000106674797069736f6d00000000', 'hex'),
  Buffer.from('000000096d6f6f7600000000096d64617400', 'hex')]);
const pngUrl = 'https://github.com/user-attachments/assets/87ea82f8-490d-4228-a72c-02c887066015';
const mp4Url = 'https://github.com/user-attachments/assets/a20e6c92-8fdb-4bee-8bcd-9711c6b76c67';
const body = '## AI UI verification\n\n[Download evidence](https://github.com/org/repo/actions/runs/10/artifacts/12)';

function fixture(t) {
  const root = fs.mkdtempSync(path.join(__dirname, '.review-media-test-'));
  t.after(() => fs.rmSync(root, { force: true, recursive: true }));
  const evidence = path.join(root, 'evidence');
  const output = path.join(root, 'agent_output.json');
  const env = { UI_REVIEW_EVIDENCE: evidence, GH_AW_AGENT_OUTPUT: output, UI_MEDIA_UPLOAD_TOKEN: 'ghp_test',
    GITHUB_REPOSITORY_ID: '123', WINDOWS_RESULT: 'success' };
  const payload = { items: [
    { type: 'noop', message: 'untouched' },
    { type: 'submit_pull_request_review', event: 'COMMENT', body, pull_request_number: 118 },
  ], errors: [{ code: 'untouched' }], metadata: { retry: 1 } };
  const check = { status: 'PASS', screenshot: 'annotated.png', original: 'original.png', video: 'test.mp4' };
  fs.mkdirSync(evidence);
  const write = (name, bytes) => fs.writeFileSync(path.join(evidence, name), bytes);
  const save = () => fs.writeFileSync(output, JSON.stringify(payload));
  const manifest = (status = 'PASS', checks = [check]) => write('verified-result.json', JSON.stringify({ status, checks }));
  write(check.screenshot, png);
  write(check.original, png);
  write(check.video, mp4);
  save();
  manifest();

  const read = () => JSON.parse(fs.readFileSync(output, 'utf8'));
  const calls = [];
  const success = async ({ name, type, bytes }) => {
    calls.push(name);
    if (type === 'image/png') {
      assert.deepEqual(bytes, png);
      return pngUrl;
    }
    assert.equal(type, 'video/mp4');
    assert.deepEqual(bytes, mp4);
    return mp4Url;
  };
  return { env, payload, check, write, save, manifest, read, calls, success };
}

test('embeds PASS media in the native COMMENT only and keeps the artifact fallback', async t => {
  const f = fixture(t);
  assert.equal(await enrichReview(f.env, { upload: f.success }), 2);
  assert.deepEqual(f.calls, ['annotated.png', 'test.mp4']);
  const actual = f.read();
  assert.equal(actual.items[1].body, `${body}\n\n### Inline UI evidence\n\n**Check 1 (PASS)**\n\n` +
    `![Annotated screenshot](${pngUrl})\n\n${mp4Url}\n`);
  actual.items[1].body = body;
  assert.deepEqual(actual, f.payload);
  assert.equal(await enrichReview(f.env, { upload: f.success }), 0);
});

test('embeds only matching FAIL diagnostics and tolerates missing media', async t => {
  const f = fixture(t);
  f.env.WINDOWS_RESULT = 'failure';
  f.manifest('FAIL', [f.check, { status: 'FAIL', screenshot: 'diagnostic.png', video: 'missing.mp4' },
    { status: 'BLOCKED', screenshot: 'blocked.png' }]);
  f.write('diagnostic.png', png);
  f.write('blocked.png', png);
  assert.equal(await enrichReview(f.env, { upload: f.success }), 1);
  assert.deepEqual(f.calls, ['diagnostic.png']);
  assert.equal(f.read().items[1].body, `${body}\n\n### Inline UI evidence\n\n**Check 2 (FAIL)**\n\n` +
    `![Diagnostic screenshot](${pngUrl})\n`);
});

test('uploads and displays an exact shared recording once without allowing case aliases', async t => {
  const f = fixture(t);
  f.manifest('PASS', [{ status: 'PASS', video: 'test.mp4' }, { status: 'PASS', video: 'TEST.mp4' }]);
  assert.equal(await enrichReview(f.env, { upload: f.success }), 0);
  f.manifest('PASS', [{ status: 'PASS', video: 'test.mp4' }, { status: 'PASS', video: 'test.mp4' }]);
  assert.equal(await enrichReview(f.env, { upload: f.success }), 1);
  assert.deepEqual(f.calls, ['test.mp4']);
  assert.equal(f.read().items[1].body, `${body}\n\n### Inline UI evidence\n\n**Check 1 (PASS)**\n\n${mp4Url}\n`);
});

test('never enriches BLOCKED, inconsistent PASS, non-COMMENT or absent credentials', async t => {
  const f = fixture(t);
  const run = () => enrichReview(f.env, { upload: f.success });
  f.manifest('BLOCKED');
  assert.equal(await run(), 0);
  f.manifest();
  f.env.WINDOWS_RESULT = 'failure';
  assert.equal(await run(), 0);
  f.env.WINDOWS_RESULT = 'success';
  for (const event of [undefined, 'APPROVE', 'REQUEST_CHANGES']) {
    f.payload.items[1].event = event;
    f.save();
    assert.equal(await run(), 0);
  }
  f.payload.items[1].event = 'COMMENT';
  f.save();
  for (const token of ['', 'ghs_installation']) {
    f.env.UI_MEDIA_UPLOAD_TOKEN = token;
    assert.equal(await run(), 0);
  }
  assert.deepEqual(f.calls, []);
  assert.deepEqual(f.read(), f.payload);
});

test('rejects unsafe names, case aliases, nonfiles and truncated diagnostics', async t => {
  const f = fixture(t);
  const run = () => enrichReview(f.env, { upload: f.success });
  f.manifest('FAIL', [{ status: 'FAIL', screenshot: '../annotated.png', video: 'truncated.mp4' },
    { status: 'FAIL', screenshot: 'annotated.png' },
    { status: 'FAIL', original: 'ANNOTATED.png', screenshot: 'directory.png' }]);
  f.write('truncated.mp4', mp4.subarray(0, -1));
  fs.mkdirSync(path.join(f.env.UI_REVIEW_EVIDENCE, 'directory.png'));
  assert.equal(await run(), 0);
  f.manifest('FAIL', [{ status: 'FAIL', screenshot: 'oversized.png', video: 'test.mp4' }]);
  const oversized = path.join(f.env.UI_REVIEW_EVIDENCE, 'oversized.png');
  f.write('oversized.png', png);
  fs.truncateSync(oversized, 10_000_001);
  f.write('test.mp4', png);
  assert.equal(await run(), 0);
  assert.deepEqual(f.calls, []);
  assert.deepEqual(f.read(), f.payload);
});

test('rejects symlink candidates even when they point to valid files', async t => {
  const f = fixture(t);
  try {
    fs.symlinkSync('annotated.png', path.join(f.env.UI_REVIEW_EVIDENCE, 'linked.png'), 'file');
  } catch (error) {
    if (error.code === 'EPERM') return t.skip('Account cannot create symlinks');
    throw error;
  }
  f.manifest('FAIL', [{ status: 'FAIL', screenshot: 'linked.png' }]);
  assert.equal(await enrichReview(f.env, { upload: f.success }), 0);
  assert.deepEqual(f.calls, []);
  assert.deepEqual(f.read(), f.payload);
});

test('keeps a successful upload after another fails and ignores unsafe returned URLs', async t => {
  const f = fixture(t);
  const run = upload => enrichReview(f.env, { upload });
  assert.equal(await run(async ({ name }) => name.endsWith('.png') ? `${pngUrl}\n` : `${mp4Url}/..`), 0);
  assert.deepEqual(f.read(), f.payload);
  assert.equal(await run(async media => {
    if (media.name.endsWith('.png')) throw new Error('Rejected');
    return f.success(media);
  }), 1);
  assert.equal(f.read().items[1].body, `${body}\n\n### Inline UI evidence\n\n**Check 1 (PASS)**\n\n${mp4Url}\n`);
});

test('uploads bytes only to the GitHub attachments endpoint and tolerates rejected auth', async () => {
  const args = { token: 'gho_test', repositoryId: '123', name: 'test.mp4', type: 'video/mp4', bytes: mp4 };
  const result = await uploadAttachment(args, async (url, options) => {
    assert.equal(url, 'https://uploads.github.com/user-attachments/assets?name=test.mp4&content_type=video%2Fmp4&repository_id=123');
    assert.equal(options.method, 'POST');
    assert.equal(options.redirect, 'error');
    assert.equal(options.headers.Authorization, 'Bearer gho_test');
    assert.deepEqual(options.body, mp4);
    return Response.json({ asset_url: mp4Url });
  });
  assert.equal(result, mp4Url);
  assert.equal(await uploadAttachment(args, async () => new Response('Unauthorized', { status: 401 })), undefined);
});
