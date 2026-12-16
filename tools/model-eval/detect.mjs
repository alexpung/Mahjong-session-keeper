// Runs the app's detector (wwwroot/js/detector.js, with the model in wwwroot/models) on photos in Chromium,
// as the app does, and writes each photo's detections to <out>/<name>.json for Score to read.
// Usage: node tools/model-eval/detect.mjs <photos dir> <out dir>
// Needs `npm ci` in src/MahjongSessionKeeper.App first (it copies onnxruntime-web into wwwroot/lib) and
// Playwright with Chromium.
import { createServer } from "node:http";
import { readFile, readdir, mkdir, writeFile } from "node:fs/promises";
import { extname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { createRequire } from "node:module";

const require = createRequire(import.meta.url);
const { chromium } = require("playwright");
const [photos, out] = process.argv.slice(2).map(p => resolve(p));
if (!photos || !out) throw new Error("Usage: node detect.mjs <photos dir> <out dir>");
const wwwroot = fileURLToPath(new URL("../../src/MahjongSessionKeeper.App/wwwroot/", import.meta.url));
const types = { ".html": "text/html", ".js": "text/javascript", ".mjs": "text/javascript", ".json": "application/json",
    ".wasm": "application/wasm", ".onnx": "application/octet-stream", ".jpg": "image/jpeg", ".jpeg": "image/jpeg", ".png": "image/png" };

const server = createServer(async (req, res) => {
    const path = decodeURIComponent(new URL(req.url, "http://x").pathname);
    if (path === "/") return res.writeHead(200, { "content-type": "text/html" }).end("<!DOCTYPE html><title>eval</title>");
    const file = path.startsWith("/photos/") ? join(photos, path.slice(8)) : join(wwwroot, path);
    try { res.writeHead(200, { "content-type": types[extname(file).toLowerCase()] ?? "application/octet-stream" }).end(await readFile(file)); }
    catch { res.writeHead(404).end(); }
});
await new Promise(r => server.listen(0, r));
const base = `http://localhost:${server.address().port}`;

await mkdir(out, { recursive: true });
const browser = await chromium.launch();
const page = await browser.newPage();
await page.goto(base + "/");
for (const name of (await readdir(photos)).filter(f => /\.(jpe?g|png)$/i.test(f)).sort()) {
    const result = await page.evaluate(async url => {
        const det = await import("/js/detector.js");
        await det.init();
        const r = await det.detectUrl(url);
        delete r.photoUrl;
        return r;
    }, `/photos/${name}`);
    const key = name.replace(/^IMG_/i, "").replace(/\.[^.]+$/, "");
    await writeFile(join(out, key + ".json"), JSON.stringify(result));
    console.log(`${key}: ${result.detections.length} boxes, ${result.elapsedMs} ms`);
}
await browser.close();
server.close();
