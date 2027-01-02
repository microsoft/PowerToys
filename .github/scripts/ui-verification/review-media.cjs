'use strict';

const fs = require('node:fs');
const path = require('node:path');

const MEDIA = [
  { field: 'screenshot', extension: 'png', type: 'image/png', limit: 10_000_000 },
  { field: 'video', extension: 'mp4', type: 'video/mp4', limit: 100_000_000 },
];
const NAME = /^[a-z0-9][a-z0-9_.-]{0,119}\.(?:png|mp4)$/i;
const ASSET = /^https:\/\/github\.com\/user-attachments\/assets\/[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}(?:\/[a-z0-9][a-z0-9_.-]{0,127})?$/i;
const HEADING = '### Inline UI evidence';

function readRegular(file, limit) {
  const stat = fs.lstatSync(file);
  if (!stat.isFile() || stat.size < 1 || stat.size > limit) throw Error('Invalid file');
  const fd = fs.openSync(file, fs.constants.O_RDONLY | (fs.constants.O_NOFOLLOW ?? 0) | (fs.constants.O_NONBLOCK ?? 0));
  try {
    const opened = fs.fstatSync(fd);
    if (!opened.isFile() || opened.size !== stat.size || opened.ino !== stat.ino || opened.dev !== stat.dev) {
      throw Error('File changed');
    }
    const bytes = Buffer.alloc(stat.size);
    let offset = 0;
    while (offset < bytes.length) {
      const read = fs.readSync(fd, bytes, offset, bytes.length - offset);
      if (!read) throw Error('File changed');
      offset += read;
    }
    if (fs.fstatSync(fd).size !== bytes.length) throw Error('File changed');
    return bytes;
  } finally {
    fs.closeSync(fd);
  }
}

function validPng(bytes) {
  if (bytes.length <= 45 || bytes.subarray(0, 16).toString('hex') !== '89504e470d0a1a0a0000000d49484452' ||
      [16, 20].some(offset => !bytes.readUInt32BE(offset) || bytes.readUInt32BE(offset) > 8192)) return false;
  let hasPixels = false;
  let offset = 33;
  for (let count = 0; count < 4096 && offset + 12 <= bytes.length; count++) {
    const length = bytes.readUInt32BE(offset);
    const type = bytes.toString('latin1', offset + 4, offset + 8);
    offset += length + 12;
    if (type === 'IDAT' && length > 0) hasPixels = true;
    if (type === 'IEND') return hasPixels && offset === bytes.length && length === 0 &&
      bytes.readUInt32BE(offset - 4) === 0xae426082;
  }
  return false;
}

function validMp4(bytes) {
  if (bytes.length < 16 || bytes.toString('latin1', 4, 8) !== 'ftyp' || bytes.readUInt32BE(0) < 16) return false;
  let offset = 0;
  let hasMetadata = false;
  let hasData = false;
  for (let count = 0; count < 4096 && offset + 8 <= bytes.length; count++) {
    const remaining = bytes.length - offset;
    const length32 = bytes.readUInt32BE(offset);
    const header = length32 === 1 ? 16 : 8;
    if (remaining < header) return false;
    const length = length32 === 1 ? Number(bytes.readBigUInt64BE(offset + 8)) : length32 || remaining;
    if (length < header || length > remaining) return false;
    const type = bytes.toString('latin1', offset + 4, offset + 8);
    if (type === 'moov' && length > header) hasMetadata = true;
    if (type === 'mdat' && length > header) hasData = true;
    offset += length;
  }
  return offset === bytes.length && hasMetadata && hasData;
}

async function uploadAttachment({ token, repositoryId, name, type, bytes }, fetcher = fetch) {
  const query = new URLSearchParams({ name, content_type: type, repository_id: repositoryId });
  const response = await fetcher(`https://uploads.github.com/user-attachments/assets?${query}`, {
    method: 'POST', redirect: 'error', body: bytes, signal: AbortSignal.timeout(30_000),
    headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/octet-stream',
      Accept: 'application/vnd.github+json', 'X-GitHub-Api-Version': '2022-11-28' },
  });
  if (!response.ok) {
    await response.body?.cancel();
    return;
  }
  const chunks = [];
  let length = 0;
  for await (const chunk of response.body) {
    length += chunk.length;
    if (length > 64_000) return;
    chunks.push(chunk);
  }
  const data = JSON.parse(Buffer.concat(chunks).toString('utf8'));
  return data.asset_url ?? data.url;
}

// The caller supplies only the exact same-attempt Windows artifact on this trusted reporter.
async function enrichReview(env = process.env, { upload = uploadAttachment } = {}) {
  const { UI_REVIEW_EVIDENCE: directory, GH_AW_AGENT_OUTPUT: output, UI_MEDIA_UPLOAD_TOKEN: token,
    GITHUB_REPOSITORY_ID: repositoryId, WINDOWS_RESULT: windowsResult } = env;
  if (!directory || !output || !/^(?:gh[po]_[a-z0-9]+|github_pat_[a-z0-9_]+|[a-f0-9]{40})$/i.test(token ?? '') ||
      /\s/.test(token) || !/^[1-9]\d{0,19}$/.test(repositoryId ?? '') || /\s/.test(repositoryId)) return 0;

  const root = path.resolve(directory);
  if (fs.realpathSync(root) !== root || !fs.lstatSync(root).isDirectory()) return 0;
  const result = JSON.parse(readRegular(path.join(root, 'verified-result.json'), 256_000));
  const { status, checks } = result ?? {};
  if (!['PASS', 'FAIL'].includes(status) || !Array.isArray(checks) || checks.length < 1 || checks.length > 3 ||
      (status === 'PASS' ? windowsResult !== 'success' || !checks.every(check => check?.status === 'PASS')
        : !checks.some(check => check?.status === 'FAIL'))) return 0;

  const payload = JSON.parse(readRegular(output, 2_000_000));
  if (!Array.isArray(payload?.items)) return 0;
  const reviews = payload.items.filter(item => item?.type === 'submit_pull_request_review');
  const review = reviews[0];
  if (reviews.length !== 1 || review.event !== 'COMMENT' || typeof review.body !== 'string' ||
      !review.body.trim() || review.body.includes(HEADING) || review.body.length > 60_000) return 0;

  const names = new Map();
  for (const check of checks) {
    for (const field of ['screenshot', 'video', 'original']) {
      const name = check?.[field];
      if (typeof name !== 'string') continue;
      const key = name.toLowerCase();
      if (!names.has(key)) names.set(key, { name, field });
      else if (field !== 'video' || names.get(key)?.field !== field || names.get(key)?.name !== name) names.set(key, null);
    }
  }
  const diskNames = new Map();
  const entries = fs.opendirSync(root);
  try {
    let count = 0;
    for (let entry; (entry = entries.readSync());) {
      if (++count > 256) return 0;
      const key = entry.name.toLowerCase();
      if (names.has(key)) diskNames.set(key, diskNames.has(key) ? null : entry.name);
    }
  } finally {
    entries.closeSync();
  }
  const sections = [];
  const seenVideos = new Set();
  let count = 0;
  for (const [index, check] of checks.entries()) {
    if (check?.status !== status) continue;
    const lines = [];
    for (const { field, extension, type, limit } of MEDIA) {
      const name = check[field];
      if (typeof name !== 'string' || name.trim() !== name || !NAME.test(name) || !name.endsWith(`.${extension}`) ||
          names.get(name.toLowerCase())?.field !== field || diskNames.get(name.toLowerCase()) !== name) continue;
      if (field === 'video') {
        if (seenVideos.has(name)) continue;
        seenVideos.add(name);
      }
      try {
        const bytes = readRegular(path.join(root, name), limit);
        // PASS media was decoded on Windows; diagnostic files receive format checks only.
        if (!(extension === 'png' ? validPng(bytes) : validMp4(bytes))) continue;
        const url = await upload({ token, repositoryId, name, type, bytes });
        if (typeof url !== 'string' || url.trim() !== url || !ASSET.test(url)) continue;
        lines.push(field === 'video' ? url :
          `![${check.status === 'PASS' ? 'Annotated' : 'Diagnostic'} screenshot](${url})`);
        count++;
      } catch {
        // Files and uploads are optional; leave the existing artifact link intact.
      }
    }
    if (lines.length) sections.push(`**Check ${index + 1} (${check.status})**\n\n${lines.join('\n\n')}`);
  }
  if (!count) return 0;
  review.body += `\n\n${HEADING}\n\n${sections.join('\n\n')}\n`;
  // Replace atomically so a write failure cannot truncate the native review.
  const pending = `${output}.review-media`;
  const fd = fs.openSync(pending, 'wx', 0o600);
  try {
    try { fs.writeFileSync(fd, JSON.stringify(payload)); } finally { fs.closeSync(fd); }
    fs.renameSync(pending, output);
  } finally {
    fs.rmSync(pending, { force: true });
  }
  return count;
}

if (require.main === module) {
  enrichReview().catch(() => console.warn('Inline UI evidence unavailable; keeping the native review.'));
}

module.exports = { enrichReview, uploadAttachment };
