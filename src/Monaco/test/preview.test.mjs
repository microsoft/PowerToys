// Run with `node --test` in src/Monaco.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { compileFunction } from 'node:vm';

// Run the host page's inline script without loading the editor or starting WebView2.
const html = readFileSync(new URL('../index.html', import.meta.url), 'utf8');
const script = html.match(/<script>([\s\S]*?)<\/script>/i)[1]
    .replace('"[[PT_CODE]]"', 'payload')
    .replaceAll(/\[\[PT_\w+\]\]/g, 'false');
const preview = compileFunction(`${script}\nreturn code;`, ['payload', 'Uint8Array', 'atob']);

function checkPreview(arrayType, decodeBinary) {
    const decode = input => preview(Buffer.from(input).toString('base64'), arrayType, decodeBinary);
    for (const text of ['', 'a', 'ab', 'abc', '\uFEFFhello', '中文 😊 e\u0301\r\n%20\0']) {
        assert.equal(decode(text), text);
    }

    assert.throws(() => decode([0xc3, 0x28]), TypeError);
    assert.throws(() => decode([0xf0, 0x9f, 0x98]), TypeError);
}

test('Preview decodes UTF-8 using Uint8Array.fromBase64', { skip: typeof Uint8Array.fromBase64 !== 'function' }, () => {
    checkPreview(Uint8Array, () => assert.fail('Unexpected atob call'));
});

test('Preview decodes UTF-8 on runtimes without Uint8Array.fromBase64', () => {
    class LegacyUint8Array extends Uint8Array {
        static fromBase64 = undefined;
    }

    checkPreview(LegacyUint8Array, atob);
});
