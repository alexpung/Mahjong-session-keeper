// Mahjong tile detection in the browser with onnxruntime-web (WebAssembly backend).
// Model: Mahjong-YOLO (YOLOv11 nano, MIT licence), exported by tools/model-export/export.py.
// Output tensor: [1, 4 + classes, anchors] = box centre x/y, width, height (640-px input space), then class scores.
//
// Called from Blazor (see Components/HandCapture.razor). Images stay in JS; only the small
// detection list and an object URL of the captured photo cross to .NET.

import * as ort from "../lib/onnxruntime-web/ort.wasm.min.mjs";

const MODEL_DIR = new URL("../models/", import.meta.url);
const ORT_DIR = new URL("../lib/onnxruntime-web/", import.meta.url);
// Candidates down to 0.15 are returned; the hand assembler keeps those under 0.3 only when they
// lie sideways next to a confident tile (the model is less sure of rotated tiles).
const CONF_THRESHOLD = 0.15;
const IOU_THRESHOLD = 0.5;
const MAX_DETECTIONS = 64;
const MAX_IMAGE_EDGE = 1600; // downscale big phone photos before keeping them
// A photo whose tiles mostly look this much wider than tall may be turned a quarter...
const SIDEWAYS_ASPECT = 1.2;
// ...and is turned when the model is this much surer of the turned photo.
const SIDEWAYS_MARGIN = 1.2;

let loading = null;
let photoUrl = null;

/** Loads the model once. Returns { classes, backend, threads }. */
export function init() {
    loading ??= (async () => {
        ort.env.wasm.wasmPaths = ORT_DIR.href;
        // Threads need cross-origin isolation, which GitHub Pages doesn't provide.
        ort.env.wasm.numThreads = self.crossOriginIsolated ? Math.min(4, navigator.hardwareConcurrency || 1) : 1;

        const manifest = await (await fetch(new URL("models.json", MODEL_DIR))).json();
        const session = await ort.InferenceSession.create(new URL(manifest.model, MODEL_DIR).href, {
            executionProviders: ["wasm"],
            graphOptimizationLevel: "all",
        });
        return { manifest, session };
    })().catch(err => {
        loading = null; // allow a retry
        throw err;
    });
    return loading.then(({ manifest }) => ({
        classes: manifest.classes,
        backend: "wasm",
        threads: ort.env.wasm.numThreads,
    }));
}

/** Detects tiles in the current frame of a playing <video>. */
export async function detectVideo(video) {
    if (!video?.videoWidth) throw new Error("The camera isn't ready yet.");
    return detectCanvas(drawScaled(video, video.videoWidth, video.videoHeight));
}

/** Detects tiles in the image chosen in an <input type="file">. */
export async function detectFileInput(input) {
    const file = input?.files?.[0];
    if (!file) throw new Error("No photo was chosen.");
    const bitmap = await createImageBitmap(file, { imageOrientation: "from-image" });
    try {
        return await detectCanvas(drawScaled(bitmap, bitmap.width, bitmap.height));
    } finally {
        bitmap.close();
        input.value = "";
    }
}

/** Detects tiles in an image at a URL (used by tests). */
export async function detectUrl(url) {
    const blob = await (await fetch(url)).blob();
    const bitmap = await createImageBitmap(blob);
    try {
        return await detectCanvas(drawScaled(bitmap, bitmap.width, bitmap.height));
    } finally {
        bitmap.close();
    }
}

/** Releases the last captured photo. */
export function releasePhoto() {
    if (photoUrl) URL.revokeObjectURL(photoUrl);
    photoUrl = null;
}

// ---- internals ----

function drawScaled(source, width, height) {
    const scale = Math.min(1, MAX_IMAGE_EDGE / Math.max(width, height));
    const canvas = document.createElement("canvas");
    canvas.width = Math.round(width * scale);
    canvas.height = Math.round(height * scale);
    canvas.getContext("2d").drawImage(source, 0, 0, canvas.width, canvas.height);
    return canvas;
}

async function detectCanvas(canvas) {
    let best = { canvas, ...(await detectRaw(canvas)) };
    let elapsedMs = best.elapsedMs;

    // Most tiles lying sideways means the phone was held sideways while the screen stayed upright
    // (orientation lock), so the photo came out turned. Try it turned both ways and keep the
    // reading the model is surest of: it was trained on upright tiles.
    if (lyingSideways(best.detections) || runsDown(best.detections, canvas)) {
        for (const turn of [1, -1]) {
            const turned = rotate(canvas, turn);
            const tried = { canvas: turned, ...(await detectRaw(turned)) };
            elapsedMs += tried.elapsedMs;
            if (score(tried.detections) > SIDEWAYS_MARGIN * score(best.detections)) best = tried;
        }
    }

    releasePhoto();
    photoUrl = URL.createObjectURL(await new Promise(r => best.canvas.toBlob(r, "image/jpeg", 0.85)));
    return { photoUrl, width: best.canvas.width, height: best.canvas.height, elapsedMs, detections: best.detections };
}

/** Wider than tall, for most of the tiles the model is sure of. An angled photo flattens upright tiles a little too. */
function lyingSideways(detections) {
    const aspects = detections.filter(d => d.confidence >= 0.3).map(d => d.width / d.height).sort((a, b) => a - b);
    return aspects.length >= 4 && aspects[Math.floor(aspects.length / 2)] > SIDEWAYS_ASPECT;
}

/**
 * A portrait photo whose tiles run down the picture rather than across it: a row of tiles shot with
 * the phone held sideways. Angled photos flatten the tiles, so their boxes needn't look wide.
 */
function runsDown(detections, canvas) {
    if (canvas.height <= canvas.width) return false;
    const sure = detections.filter(d => d.confidence >= 0.3);
    if (sure.length < 4) return false;
    const span = values => Math.max(...values) - Math.min(...values);
    return span(sure.map(d => d.y + d.height / 2)) > 1.5 * span(sure.map(d => d.x + d.width / 2));
}

/** How sure the model is of what it found: the confidence of the tiles it is reasonably sure of, added up. */
function score(detections) {
    return detections.filter(d => d.confidence >= 0.3).reduce((sum, d) => sum + d.confidence, 0);
}

/** The canvas turned a quarter: 1 clockwise, -1 anticlockwise. */
function rotate(canvas, turn) {
    const out = document.createElement("canvas");
    out.width = canvas.height;
    out.height = canvas.width;
    const ctx = out.getContext("2d");
    ctx.translate(out.width / 2, out.height / 2);
    ctx.rotate(turn * Math.PI / 2);
    ctx.drawImage(canvas, -canvas.width / 2, -canvas.height / 2);
    return out;
}

/** Runs the model on a canvas: the boxes in canvas pixels. */
async function detectRaw(canvas) {
    const { manifest, session } = await loading_();
    const size = manifest.inputSize;
    const { tensor, scale, padX, padY } = letterbox(canvas, size);

    const started = performance.now();
    const output = (await session.run({ [manifest.inputName]: tensor }))[session.outputNames[0]];
    const elapsedMs = Math.round(performance.now() - started);

    const detections = decode(output, manifest.classes)
        .map(d => ({
            label: d.label,
            confidence: Math.round(d.confidence * 1000) / 1000,
            // back to photo pixels
            x: Math.max(0, (d.x - padX) / scale),
            y: Math.max(0, (d.y - padY) / scale),
            width: d.width / scale,
            height: d.height / scale,
        }));
    return { detections, elapsedMs };
}

function loading_() {
    return init().then(() => loading);
}

/** Resizes into a size×size square keeping the aspect ratio, padded with grey (as Ultralytics does). */
function letterbox(canvas, size) {
    const scale = Math.min(size / canvas.width, size / canvas.height);
    const w = Math.round(canvas.width * scale);
    const h = Math.round(canvas.height * scale);
    const padX = Math.floor((size - w) / 2);
    const padY = Math.floor((size - h) / 2);

    const square = document.createElement("canvas");
    square.width = square.height = size;
    const ctx = square.getContext("2d", { willReadFrequently: true });
    ctx.fillStyle = "rgb(114,114,114)";
    ctx.fillRect(0, 0, size, size);
    ctx.drawImage(canvas, padX, padY, w, h);

    const rgba = ctx.getImageData(0, 0, size, size).data;
    const plane = size * size;
    const data = new Float32Array(3 * plane);
    for (let i = 0; i < plane; i++) {
        data[i] = rgba[i * 4] / 255;
        data[plane + i] = rgba[i * 4 + 1] / 255;
        data[2 * plane + i] = rgba[i * 4 + 2] / 255;
    }
    return { tensor: new ort.Tensor("float32", data, [1, 3, size, size]), scale, padX, padY };
}

/** Turns the raw head into boxes: best class per anchor, confidence filter, then NMS across classes. */
function decode(output, classes) {
    const [, channels, anchors] = output.dims;
    const out = output.data;
    const candidates = [];
    for (let a = 0; a < anchors; a++) {
        let best = 0, bestClass = -1;
        for (let c = 4; c < channels; c++) {
            const s = out[c * anchors + a];
            if (s > best) { best = s; bestClass = c - 4; }
        }
        if (best < CONF_THRESHOLD) continue;
        const cx = out[a], cy = out[anchors + a], w = out[2 * anchors + a], h = out[3 * anchors + a];
        candidates.push({ label: classes[bestClass], confidence: best, x: cx - w / 2, y: cy - h / 2, width: w, height: h });
    }

    // One detection per tile: class-agnostic NMS.
    candidates.sort((p, q) => q.confidence - p.confidence);
    const kept = [];
    for (const c of candidates) {
        if (kept.length >= MAX_DETECTIONS) break;
        if (kept.every(k => iou(k, c) < IOU_THRESHOLD)) kept.push(c);
    }
    return kept;
}

function iou(a, b) {
    const x1 = Math.max(a.x, b.x), y1 = Math.max(a.y, b.y);
    const x2 = Math.min(a.x + a.width, b.x + b.width), y2 = Math.min(a.y + a.height, b.y + b.height);
    const inter = Math.max(0, x2 - x1) * Math.max(0, y2 - y1);
    return inter / (a.width * a.height + b.width * b.height - inter);
}
