// Copies the files the app loads from npm packages into wwwroot/lib (run by `npm ci`).
// onnxruntime-web: only the WebAssembly build is used: ort.wasm.min.mjs loads
// ort-wasm-simd-threaded.mjs, which loads ort-wasm-simd-threaded.wasm.
// Noto Sans JP: the font for Japanese text, in slices by character range, so a browser
// downloads only the slices a page uses, and only when the page is in Japanese.
// jsQR: reads QR codes where the browser can't by itself (Safari); loaded only when somebody scans.
import { copyFileSync, cpSync, mkdirSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const from = join(here, "node_modules", "onnxruntime-web", "dist");
const to = join(here, "wwwroot", "lib", "onnxruntime-web");
const files = ["ort.wasm.min.mjs", "ort-wasm-simd-threaded.mjs", "ort-wasm-simd-threaded.wasm"];

mkdirSync(to, { recursive: true });
for (const f of files) copyFileSync(join(from, f), join(to, f));
console.log(`Copied ${files.length} onnxruntime-web files to wwwroot/lib/onnxruntime-web`);

const font = join(here, "node_modules", "@fontsource-variable", "noto-sans-jp");
const fontTo = join(here, "wwwroot", "lib", "noto-sans-jp");
mkdirSync(fontTo, { recursive: true });
copyFileSync(join(font, "index.css"), join(fontTo, "noto-sans-jp.css"));
copyFileSync(join(font, "LICENSE"), join(fontTo, "LICENSE"));
cpSync(join(font, "files"), join(fontTo, "files"), { recursive: true });
console.log("Copied Noto Sans JP to wwwroot/lib/noto-sans-jp");

const jsqr = join(here, "node_modules", "jsqr");
const jsqrTo = join(here, "wwwroot", "lib", "jsqr");
mkdirSync(jsqrTo, { recursive: true });
copyFileSync(join(jsqr, "dist", "jsQR.js"), join(jsqrTo, "jsQR.js"));
copyFileSync(join(jsqr, "LICENSE"), join(jsqrTo, "LICENSE"));
console.log("Copied jsQR to wwwroot/lib/jsqr");
