// Mahjong tile detection in the browser with onnxruntime-web (WebAssembly backend).
// Model: Mahjong-YOLO (YOLOv11 nano, MIT licence), exported by tools/model-export/export.py.
// The input size is dynamic: each photo is read at 640 and at 960 pixels (longest edge) and the two
// readings merged, since each size finds tiles the other misses. More sizes (800, 1120, 1280, 1600)
// were tried on the sample photos: they found no more hands right, and 1280 made one wrong. Plain
// White Dragons the model misses are found by their blank faces instead (see fillBlanks).
// Output tensor: [1, 4 + classes, anchors] = box centre x/y, width, height (input pixels), then class scores.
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
const MAX_DETECTIONS = 96;
const STRIDE = 32; // the model's input sides are multiples of this
// Labels the model gives a plain face: a tile lying face down reads as one of these.
const PLAIN_LABELS = new Set(["5z", "UNKNOWN"]);
const FACE_DOWN = "back"; // HandAssembler.FaceDown
// Ivory faces stay well under this colour saturation even in warm light; tile backs are far above it.
const FACE_DOWN_SATURATION = 0.35;
// A box at least this much smaller than another, and this much inside it, is a fragment of that tile.
const FRAGMENT_AREA = 1.5;
const FRAGMENT_INSIDE = 0.6;
const MAX_IMAGE_EDGE = 1600; // downscale big phone photos before keeping them
// A photo whose tiles mostly look this much wider than tall may be turned a quarter...
const SIDEWAYS_ASPECT = 1.2;
// ...and is turned when the model is this much surer of the turned photo.
const SIDEWAYS_MARGIN = 1.2;
// A White Dragon with a plain face is the tile the model most often misses, and reading the photo
// at more sizes doesn't find it. Where a row of tiles carries on over a blank ivory face, that face
// is taken as one: little colour, almost no spread of brightness, no ink, and as bright as the faces
// beside it. (Glyph faces spread 30 to 90 levels of brightness; plain faces stay under 9.)
const BLANK = { saturation: 0.3, spread: 10, ink: 0.01, brightness: 0.85 };
const BLANK_CONFIDENCE = 0.45; // under DetectedTile.LowConfidence: shown for a check
const MAX_BLANK_FILLS = 6;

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
    const [first, ...more] = (await loading_()).manifest.inputSizes;
    let best = { canvas, ...(await detectRaw(canvas, first)) };
    let elapsedMs = best.elapsedMs;

    // Most tiles lying sideways means the phone was held sideways while the screen stayed upright
    // (orientation lock), so the photo came out turned. Try it turned both ways and keep the
    // reading the model is surest of: it was trained on upright tiles.
    if (lyingSideways(best.detections) || runsDown(best.detections, canvas)) {
        for (const turn of [1, -1]) {
            const turned = rotate(canvas, turn);
            const tried = { canvas: turned, ...(await detectRaw(turned, first)) };
            elapsedMs += tried.elapsedMs;
            if (score(tried.detections) > SIDEWAYS_MARGIN * score(best.detections)) best = tried;
        }
    }

    // Read again bigger: small or faint tiles one size misses, the other often finds.
    for (const size of more) {
        const again = await detectRaw(best.canvas, size);
        elapsedMs += again.elapsedMs;
        best.detections = suppress([...best.detections, ...again.detections]);
    }

    markFaceDown(best.canvas, best.detections);
    best.detections = fillBlanks(best.canvas, best.detections);

    releasePhoto();
    photoUrl = URL.createObjectURL(await new Promise(r => best.canvas.toBlob(r, "image/jpeg", 0.85)));
    return { photoUrl, width: best.canvas.width, height: best.canvas.height, elapsedMs, detections: best.detections };
}

/**
 * The model reads a tile lying face down as a White Dragon (a plain face), but a back is a solid colour
 * (yellow, green, blue) and a White Dragon's face is ivory: those whose middle is strongly coloured are
 * relabelled FACE_DOWN. The ends of a concealed kong are laid this way.
 */
function markFaceDown(canvas, detections) {
    const ctx = canvas.getContext("2d", { willReadFrequently: true });
    for (const d of detections) {
        if (!PLAIN_LABELS.has(d.label)) continue;
        // The middle 40% of the box: clear of the edges, frames and the tile's sides.
        const x = Math.round(d.x + d.width * 0.3), y = Math.round(d.y + d.height * 0.3);
        const w = Math.max(1, Math.round(d.width * 0.4)), h = Math.max(1, Math.round(d.height * 0.4));
        const px = ctx.getImageData(x, y, w, h).data;
        let saturation = 0;
        for (let i = 0; i < px.length; i += 4) {
            const max = Math.max(px[i], px[i + 1], px[i + 2]), min = Math.min(px[i], px[i + 1], px[i + 2]);
            saturation += max === 0 ? 0 : (max - min) / max;
        }
        if (saturation / (px.length / 4) > FACE_DOWN_SATURATION) d.label = FACE_DOWN;
    }
}

/**
 * Adds a White Dragon where a row of tiles carries on over a blank ivory face. A row is two tiles
 * side by side (level, the same size, about a tile apart); the next place along, at the same
 * spacing, is looked at, and a White Dragon found there carries the row on to the next one.
 */
function fillBlanks(canvas, detections) {
    const sure = detections.filter(d => d.confidence >= 0.3);
    const pixels = canvas.getContext("2d", { willReadFrequently: true });
    const faces = sure.filter(d => d.label !== FACE_DOWN).map(d => faceStats(pixels, d)).filter(f => f).map(f => f.bright90);
    const usual = faces.length ? median(faces) : 0;
    const added = [];
    const queue = [];
    for (const a of sure) for (const b of sure) if (a !== b && inLine(a, b)) queue.push([a, b]);
    while (queue.length && added.length < MAX_BLANK_FILLS) {
        const [a, b] = queue.shift();
        const step = centreX(a) - centreX(b);
        const slot = { label: "5z", confidence: BLANK_CONFIDENCE, x: a.x + step, y: a.y, width: a.width, height: a.height };
        if ([...sure, ...added].some(d => iou(slot, d) > 0.3)) continue;
        const own = a.label === FACE_DOWN || a.label === "5z" ? null : faceStats(pixels, a);
        const s = faceStats(pixels, slot);
        if (!s || s.saturation >= BLANK.saturation || s.spread >= BLANK.spread || s.ink >= BLANK.ink
            || s.mean <= BLANK.brightness * (own?.bright90 ?? usual)) continue;
        added.push(slot);
        queue.push([slot, a]);
    }
    if (!added.length) return detections;
    // A weak candidate where a White Dragon was found is that tile, read as something else.
    return [...detections.filter(d => d.confidence >= 0.3 || added.every(f => iou(d, f) <= 0.3)), ...added];
}

function centreX(d) { return d.x + d.width / 2; }
function centreY(d) { return d.y + d.height / 2; }

/** b is the tile beside a in the same row: level with it, about its size, about one tile along. */
function inLine(a, b) {
    const dx = Math.abs(centreX(a) - centreX(b));
    return Math.abs(centreY(a) - centreY(b)) < 0.3 * a.height && b.height / a.height > 0.75 && b.height / a.height < 1.33
        && dx > 0.6 * a.width && dx < 1.6 * a.width;
}

/**
 * The middle half of a box, as plain numbers: mean colour saturation, mean and spread of brightness,
 * the share of ink (pixels well darker than the face's usual) and the bright end of the face.
 * Null when the box isn't wholly in the photo.
 */
function faceStats(ctx, d) {
    const x = Math.floor(d.x + d.width / 4), y = Math.floor(d.y + d.height / 4);
    const w = Math.max(2, Math.floor(d.width / 2)), h = Math.max(2, Math.floor(d.height / 2));
    if (x < 0 || y < 0 || x + w > ctx.canvas.width || y + h > ctx.canvas.height) return null;
    const px = ctx.getImageData(x, y, w, h).data;
    const n = px.length / 4;
    const grey = new Float32Array(n);
    let saturation = 0, sum = 0;
    for (let i = 0; i < n; i++) {
        const r = px[i * 4], g = px[i * 4 + 1], b = px[i * 4 + 2];
        const max = Math.max(r, g, b), min = Math.min(r, g, b);
        saturation += max === 0 ? 0 : (max - min) / max;
        grey[i] = 0.299 * r + 0.587 * g + 0.114 * b;
        sum += grey[i];
    }
    const mean = sum / n;
    let squares = 0;
    for (const v of grey) squares += (v - mean) ** 2;
    const sorted = grey.slice().sort();
    const middle = sorted[Math.floor(n / 2)];
    let ink = 0;
    for (const v of grey) if (v < 0.7 * middle) ink++;
    return { saturation: saturation / n, mean, spread: Math.sqrt(squares / n), ink: ink / n, bright90: sorted[Math.floor(n * 0.9)] };
}

function median(values) {
    const sorted = [...values].sort((p, q) => p - q);
    return sorted[Math.floor(sorted.length / 2)];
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

/** Runs the model on a canvas with its longest edge at `size` input pixels: the boxes in canvas pixels. */
async function detectRaw(canvas, size) {
    const { manifest, session } = await loading_();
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

/**
 * Resizes so the longest edge is `size`, keeping the aspect ratio, and pads with grey up to the next
 * multiple of 32 each way (as Ultralytics does when it predicts): a 4:3 photo is read at 640×480.
 */
function letterbox(canvas, size) {
    const scale = size / Math.max(canvas.width, canvas.height);
    const w = Math.round(canvas.width * scale);
    const h = Math.round(canvas.height * scale);
    const inW = Math.ceil(w / STRIDE) * STRIDE;
    const inH = Math.ceil(h / STRIDE) * STRIDE;
    const padX = Math.floor((inW - w) / 2);
    const padY = Math.floor((inH - h) / 2);

    const input = document.createElement("canvas");
    input.width = inW;
    input.height = inH;
    const ctx = input.getContext("2d", { willReadFrequently: true });
    ctx.fillStyle = "rgb(114,114,114)";
    ctx.fillRect(0, 0, inW, inH);
    ctx.drawImage(canvas, padX, padY, w, h);

    const rgba = ctx.getImageData(0, 0, inW, inH).data;
    const plane = inW * inH;
    const data = new Float32Array(3 * plane);
    for (let i = 0; i < plane; i++) {
        data[i] = rgba[i * 4] / 255;
        data[plane + i] = rgba[i * 4 + 1] / 255;
        data[2 * plane + i] = rgba[i * 4 + 2] / 255;
    }
    return { tensor: new ort.Tensor("float32", data, [1, 3, inH, inW]), scale, padX, padY };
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

    return suppress(candidates);
}

/** One detection per tile: class-agnostic NMS, surest first, then fragments inside whole tiles go. */
function suppress(candidates) {
    candidates.sort((p, q) => q.confidence - p.confidence);
    const kept = [];
    for (const c of candidates) {
        if (kept.length >= MAX_DETECTIONS) break;
        if (kept.every(k => iou(k, c) < IOU_THRESHOLD)) kept.push(c);
    }
    // A box lying mostly inside one much bigger is part of that tile read as another, however sure.
    return kept.filter(f => !kept.some(t => t !== f && area(t) >= FRAGMENT_AREA * area(f) && inside(f, t) > FRAGMENT_INSIDE));
}

function area(b) {
    return b.width * b.height;
}

/** How much of box a lies inside box b. */
function inside(a, b) {
    const x1 = Math.max(a.x, b.x), y1 = Math.max(a.y, b.y);
    const x2 = Math.min(a.x + a.width, b.x + b.width), y2 = Math.min(a.y + a.height, b.y + b.height);
    return Math.max(0, x2 - x1) * Math.max(0, y2 - y1) / area(a);
}

function iou(a, b) {
    const x1 = Math.max(a.x, b.x), y1 = Math.max(a.y, b.y);
    const x2 = Math.min(a.x + a.width, b.x + b.width), y2 = Math.min(a.y + a.height, b.y + b.height);
    const inter = Math.max(0, x2 - x1) * Math.max(0, y2 - y1);
    return inter / (a.width * a.height + b.width * b.height - inter);
}
