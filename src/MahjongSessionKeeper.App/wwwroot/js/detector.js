// Mahjong tile detection in the browser with onnxruntime-web (WebAssembly backend).
// Model: Mahjong-YOLO (YOLOv11 nano, MIT licence), exported by tools/model-export/export.py.
// The input size is dynamic: each photo is read at 640 and at 960 pixels (longest edge) and the two
// readings merged, since each size finds tiles the other misses. More sizes (800, 1120, 1280, 1600)
// were tried on the sample photos: they found no more hands right, and 1280 made one wrong. Plain
// White Dragons the model misses are found by their blank faces instead (see findBlankFaces).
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
// A White Dragon with a plain face is the tile the model most often misses: where it misses one, its
// score for that tile is about nil, and reading the photo at more sizes or with bigger models doesn't
// find it. So White Dragons are also looked for without the model: patches of the photo the size of a
// tile face that are ivory (little colour, as bright as the tiles' faces), flat (brightness nearly
// even) and free of ink. Glyph faces spread 30 to 90 levels of brightness; plain faces stay under 9.
const BLANK = {
    saturation: 0.3,   // the most colour a face may have
    brightness: 0.85,  // as bright as this share of the tile faces' usual brightness
    flatness: 4,       // the most spread of brightness around each pixel
    minHeight: 0.5, maxHeight: 1.5, // a patch is this many tile heights high...
    minWidth: 0.5, maxWidth: 4.5,   // ...and this many tile widths wide (a few faces side by side)
    filled: 0.6,       // and covers this much of its bounding box
};
const BLANK_CONFIDENCE = 0.45; // under DetectedTile.LowConfidence: shown for a check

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
    best.detections = findBlankFaces(best.canvas, best.detections);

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
 * Adds a White Dragon on each blank ivory face the model didn't find (see BLANK). The tiles the model
 * is sure of give the size of a face and how bright an ivory face is in this photo.
 */
function findBlankFaces(canvas, detections) {
    const sure = detections.filter(d => d.confidence >= 0.3 && d.label !== FACE_DOWN);
    if (sure.length < 3) return detections;
    const { width: W, height: H } = canvas;
    const rgba = canvas.getContext("2d", { willReadFrequently: true }).getImageData(0, 0, W, H).data;

    const grey = new Float32Array(W * H);
    const coloured = new Uint8Array(W * H);
    for (let i = 0; i < W * H; i++) {
        const r = rgba[i * 4], g = rgba[i * 4 + 1], b = rgba[i * 4 + 2];
        const max = Math.max(r, g, b), min = Math.min(r, g, b);
        grey[i] = 0.299 * r + 0.587 * g + 0.114 * b;
        coloured[i] = max > 0 && (max - min) / max >= BLANK.saturation ? 1 : 0;
    }
    const peaks = sure.map(d => facePeak(grey, W, H, d)).filter(v => v !== null);
    if (!peaks.length) return detections;
    const ivory = BLANK.brightness * median(peaks);
    const tileW = median(sure.map(d => d.width)), tileH = median(sure.map(d => d.height));

    // Flat ivory pixels: the spread of brightness in a small window around each, from running sums.
    const k = Math.max(3, Math.floor(tileW / 10) | 1), half = k >> 1;
    const sum = new Float64Array((W + 1) * (H + 1)), squares = new Float64Array((W + 1) * (H + 1));
    for (let y = 0; y < H; y++) {
        let row = 0, rowSq = 0;
        for (let x = 0; x < W; x++) {
            const v = grey[y * W + x];
            row += v; rowSq += v * v;
            sum[(y + 1) * (W + 1) + x + 1] = sum[y * (W + 1) + x + 1] + row;
            squares[(y + 1) * (W + 1) + x + 1] = squares[y * (W + 1) + x + 1] + rowSq;
        }
    }
    let mask = new Uint8Array(W * H);
    for (let y = 0; y < H; y++) {
        const y0 = Math.max(0, y - half), y1 = Math.min(H, y + half + 1);
        for (let x = 0; x < W; x++) {
            const i = y * W + x;
            if (coloured[i] || grey[i] <= ivory) continue;
            const x0 = Math.max(0, x - half), x1 = Math.min(W, x + half + 1);
            const n = (x1 - x0) * (y1 - y0);
            const at = (yy, xx, t) => t[yy * (W + 1) + xx];
            const s = at(y1, x1, sum) - at(y0, x1, sum) - at(y1, x0, sum) + at(y0, x0, sum);
            const q = at(y1, x1, squares) - at(y0, x1, squares) - at(y1, x0, squares) + at(y0, x0, squares);
            const mean = s / n;
            if (q / n - mean * mean < BLANK.flatness * BLANK.flatness) mask[i] = 1;
        }
    }
    mask = dilate(erode(mask, W, H), W, H); // drop specks

    const found = [];
    for (const p of patches(mask, W, H)) {
        const w = p.x1 - p.x0 + 1, h = p.y1 - p.y0 + 1;
        if (h <= BLANK.minHeight * tileH || h >= BLANK.maxHeight * tileH || w <= BLANK.minWidth * tileW
            || w >= BLANK.maxWidth * tileW || p.area <= BLANK.filled * w * h) continue;
        // A wide patch is faces side by side: split it into as many as fit. A face keeps its own shape,
        // so a White Dragon lying sideways (the claimed tile of a pung) reads as sideways.
        const faces = Math.max(1, Math.round(w / (0.95 * tileW)));
        for (let j = 0; j < faces; j++) {
            const box = {
                label: "5z", confidence: BLANK_CONFIDENCE,
                x: p.x0 + j * w / faces - 0.15 * tileW, y: p.y0 - 0.15 * tileH,
                width: w / faces + 0.3 * tileW, height: h + 0.3 * tileH,
            };
            if (![...sure, ...found].some(d => iou(box, d) > 0.3)) found.push(box);
        }
    }
    if (!found.length) return detections;
    // A weak candidate on a blank face is that face read as something else.
    return [...detections.filter(d => d.confidence >= 0.3 || found.every(f => iou(d, f) <= 0.3)), ...found];
}

/** The bright end (90th percentile) of the middle half of a tile's face: its ivory. Null if not wholly in the photo. */
function facePeak(grey, W, H, d) {
    const x = Math.floor(d.x + d.width / 4), y = Math.floor(d.y + d.height / 4);
    const w = Math.max(2, Math.floor(d.width / 2)), h = Math.max(2, Math.floor(d.height / 2));
    if (x < 0 || y < 0 || x + w > W || y + h > H) return null;
    const values = new Float32Array(w * h);
    for (let yy = 0; yy < h; yy++) for (let xx = 0; xx < w; xx++) values[yy * w + xx] = grey[(y + yy) * W + x + xx];
    values.sort();
    return values[Math.floor(values.length * 0.9)];
}

/** 3×3 erosion and dilation of a 0/1 mask. */
function erode(m, W, H) { return morph(m, W, H, true); }
function dilate(m, W, H) { return morph(m, W, H, false); }
function morph(m, W, H, all) {
    const out = new Uint8Array(W * H);
    for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) {
        let hit = all ? 1 : 0;
        for (let dy = -1; dy <= 1; dy++) for (let dx = -1; dx <= 1; dx++) {
            const yy = y + dy, xx = x + dx;
            const v = yy >= 0 && yy < H && xx >= 0 && xx < W ? m[yy * W + xx] : 0;
            if (all && !v) hit = 0;
            if (!all && v) hit = 1;
        }
        out[y * W + x] = hit;
    }
    return out;
}

/** Connected patches of a 0/1 mask (8-way): bounding box and pixel count of each. */
function patches(m, W, H) {
    const seen = new Uint8Array(W * H), stack = new Int32Array(W * H), out = [];
    for (let start = 0; start < W * H; start++) {
        if (!m[start] || seen[start]) continue;
        let top = 0, area = 0, x0 = W, y0 = H, x1 = 0, y1 = 0;
        stack[top++] = start; seen[start] = 1;
        while (top) {
            const i = stack[--top], x = i % W, y = (i - x) / W;
            area++;
            if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y;
            for (let dy = -1; dy <= 1; dy++) for (let dx = -1; dx <= 1; dx++) {
                const yy = y + dy, xx = x + dx;
                if (yy < 0 || yy >= H || xx < 0 || xx >= W) continue;
                const j = yy * W + xx;
                if (m[j] && !seen[j]) { seen[j] = 1; stack[top++] = j; }
            }
        }
        out.push({ x0, y0, x1, y1, area });
    }
    return out;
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
