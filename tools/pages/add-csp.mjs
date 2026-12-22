// Adds a Content Security Policy to the published index.html, for GitHub Pages, which can't send headers.
// Usage: node tools/pages/add-csp.mjs <wwwroot> [api-base-url]
// Inline scripts (Blazor's import map) are allowed by their hash, so the hash is taken after publishing.
// The policy keeps a script that got into the page from sending the keeper key anywhere but the API.
import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

const [root, apiBaseUrl = ''] = process.argv.slice(2);
if (!root) {
    console.error('Usage: node add-csp.mjs <wwwroot> [api-base-url]');
    process.exit(2);
}

const file = join(root, 'index.html');
const html = readFileSync(file, 'utf8');
if (html.includes('Content-Security-Policy')) {
    console.error('index.html already has a Content-Security-Policy');
    process.exit(1);
}

const hashes = [...html.matchAll(/<script(?![^>]*\bsrc=)[^>]*>([\s\S]*?)<\/script>/g)]
    .map(m => `'sha256-${createHash('sha256').update(m[1], 'utf8').digest('base64')}'`);

const api = apiBaseUrl ? new URL(apiBaseUrl).origin : '';
// The live connection is a WebSocket, which an https: source doesn't cover.
const live = api.replace(/^http/, 'ws');
const turnstile = 'https://challenges.cloudflare.com';
const policy = [
    "default-src 'self'",
    // wasm-unsafe-eval: .NET and onnxruntime-web compile WebAssembly.
    `script-src 'self' 'wasm-unsafe-eval' ${hashes.join(' ')} ${turnstile}`,
    // Blazor and the app set style attributes.
    "style-src 'self' 'unsafe-inline'",
    // Photos are blob: and data: URLs made on the phone.
    "img-src 'self' blob: data:",
    "media-src 'self' blob:",
    "font-src 'self'",
    `connect-src 'self' blob: data: ${api} ${live}`.trim(),
    "worker-src 'self' blob:",
    `frame-src ${turnstile}`,
    "object-src 'none'",
    "base-uri 'self'",
    "form-action 'self'",
].join('; ').replace(/ +/g, ' ');

const meta = `<meta http-equiv="Content-Security-Policy" content="${policy}" />`;
const out = html.replace(/(<meta charset="utf-8" \/>)/, `$1\n    ${meta}`);
if (out === html) {
    console.error('Could not find <meta charset="utf-8" /> in index.html');
    process.exit(1);
}
writeFileSync(file, out);
console.log(meta);
