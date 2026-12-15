// Copies the onnxruntime-web files the app loads into wwwroot/lib (run by `npm ci`).
// Only the WebAssembly build is used: ort.wasm.min.mjs loads ort-wasm-simd-threaded.mjs,
// which loads ort-wasm-simd-threaded.wasm.
import { copyFileSync, mkdirSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const from = join(here, "node_modules", "onnxruntime-web", "dist");
const to = join(here, "wwwroot", "lib", "onnxruntime-web");
const files = ["ort.wasm.min.mjs", "ort-wasm-simd-threaded.mjs", "ort-wasm-simd-threaded.wasm"];

mkdirSync(to, { recursive: true });
for (const f of files) copyFileSync(join(from, f), join(to, f));
console.log(`Copied ${files.length} onnxruntime-web files to wwwroot/lib/onnxruntime-web`);
