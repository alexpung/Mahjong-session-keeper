// Mahjong tile detection in the browser with onnxruntime-web (WebAssembly backend).
// Model: the one models.json names (a YOLOv11 Small trained on riichi tiles, AGPL-3.0; see models/LICENSE-*).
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
// The model may see a tile on bare table (wood grain, a shadow). Under `sure`, a box with less than this
// share of ivory, colourless and `bright` against the photo's faces, is no tile: real faces, 9p and 8p
// included, show 0.25 or more, bare wood about none.
const BARE = { sure: 0.7, ivory: 0.12, saturation: 0.35, bright: 0.6 };
// Flower and season tiles (a label the manifest may give their classes) are not part of a hand: dropped.
const FLOWER = "flower";
// Ivory faces stay well under this colour saturation even in warm light; tile backs are far above it.
const FACE_DOWN_SATURATION = 0.35;
// A box at least this much smaller than another, and this much inside it, is a fragment of that tile.
const FRAGMENT_AREA = 1.5;
const FRAGMENT_INSIDE = 0.6;
// A helper model's tile is added only where it overlaps no tile of the main model's by this much.
const HELPER_OVERLAP = 0.3;
// ...but where the main model is unsure of a tile (under `unsure`) and a helper's box on the same tile
// (`same` overlap) is sure of another (`sure` or more), the helper's label is taken, marked for review
// (`confidence`): Alex's model reads a sideways upside-down 7m surely that the main one calls a 1z.
const HELPER_OVERRULE = { unsure: 0.5, same: 0.3, sure: 0.8, confidence: 0.45 };
// A box this much on each of two others, and this much on the two together, is those two read as one.
const STRADDLE = { part: 0.25, whole: 0.8 };
// ...unless two such boxes fill this much of the bigger one: then the bigger box is the two tiles as one.
const PAIR_FILL = 0.7;
const MAX_IMAGE_EDGE = 1600; // downscale big phone photos before keeping them
// A photo whose tiles mostly look this much wider than tall may be turned a quarter...
const SIDEWAYS_ASPECT = 1.2;
// ...and is turned when the model is this much surer of the turned photo.
const SIDEWAYS_MARGIN = 1.2;
// ...unless its tiles lie sideways in a line running down it (lyingInColumn): then it is certainly turned,
// and is turned upright however sure the model is of it as it stands (a model trained on tiles turned every
// way reads them as surely sideways). Which way is up shows in the photo itself (see uprightTurn).
const COLUMN = {
    gap: 0.5,      // tiles of a line are under this share of a tile's width apart...
    level: 0.3,    // ...level within this share of a tile's length...
    size: 1.4,     // ...and no more than this many times longer than one another
    clear: 6,      // a line down of this many tiles, twice any across, is a hand whatever the boxes' shape
    off: 0.6,      // a tile this many tile lengths off the line lies above or below it
    most: 3,       // tiles off the line count this much at most, against one for each tile's red ink
    ink: 0.08,     // the red ink's middle is this share of the tile from the black ink's
    least: 0.02,   // and each covers this share of the face
};
// Tiles with red ink at the foot and black at the head.
const RED_FOOT = new Set(["1m", "2m", "3m", "4m", "5m", "6m", "7m", "8m", "9m", "6p", "7p"]);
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
    // Tiles near the camera look bigger than those further off (a heap behind the hand can look half
    // the size): a patch is measured against this many sure tiles nearest it, not all of them.
    neighbours: 5,
    // A single face lying sideways (the claimed tile of a pung) is lower than an upright face and
    // about as wide as one is tall: a patch under this many tile heights high and this many tile
    // widths wide is one tile, not two upright faces side by side.
    sidewaysHeight: 0.8, sidewaysWidth: 1.6,
};
const BLANK_CONFIDENCE = 0.45; // under DetectedTile.LowConfidence: shown for a check
// A concealed kong is laid back, tile, tile, back, and the model mostly misses the backs: a plain
// coloured face it never learnt. So beside two identical tiles side by side, the spot either side is
// looked at for a back: a patch of one colour the size and shape of the tiles next to it. Sets differ
// (yellow, green, blue, red, black backs; small and large tiles), so nothing is fixed but the shape:
// the colour is read from the spot itself and the size from the two tiles.
const BACK = {
    seed: 0.3,         // the colour is read from the middle of the spot, this share of a tile across
    evenness: 0.3,     // the most spread of brightness in that middle, as a share of its brightness
    saturation: 0.3,   // a back has this much colour at least (ivory faces stay under it)...
    dark: 0.55,        // ...or is darker than this share of the tile faces' ivory
    chroma: 0.05,      // a pixel is the back's colour when its share of red, green and blue is this close
    darkDistance: 40,  // (a dark back's colour is read by plain distance: its shares are noise)
    light: [0.55, 1.8], // and its brightness within these shares of the back's (gloss and shade)
    window: [1.8, 1.5], // the patch is looked for this many tile widths, heights each way from the spot
    width: [0.6, 1.45], height: [0.65, 1.6], // a back is this many tile widths wide, heights high
    filled: 0.6,       // and covers this much of its box
    gap: 0.45,         // and lies within this share of a tile of the tile beside it
    match: 0.08,       // the two backs of a kong are one colour: their shares this close
};
const BACK_CONFIDENCE = 0.6;
// A second look at what the model was unsure of or missed. Its scores for each tile there are kept from
// every reading of the photo and added up: a tile it scores weakly in each reading can still stand out.
const SECOND_LOOK = {
    doubtful: 0.5,   // a sideways tile under this confidence (DetectedTile.LowConfidence) is read again
    switchBy: 1.5,   // and takes another label when that adds up to this many times its own, and to
                     // `least` at the very least: where the model scores its own label about nil, its
                     // leftovers for other tiles are noise
    near: 0.3,       // scores are taken within this share of a tile of its centre
    least: 0.05,     // a gap's tile takes the model's label when that adds up to this much...
    clearBy: 2,      // ...and this many times the next best; else it is left for the scorer to name
    // A tile laid upside down (players don't always turn them round) is one the model never learnt: an
    // upright tile under this confidence is also read with the photo turned half round, and switches by
    // `switchBy` as a sideways one does. An upside-down 5m reads as a 6m (0.6) the right way up, and as a
    // 5m (0.8) turned.
    unsureUpright: 0.7,
};
// The model is never sure of a 7m: right, it scores it about 0.2, and an upside-down or worn one goes to
// 6m or 9m, with a trace of 7m left. A 6m or 9m it is unsure of (under `weak` added up over the upright
// readings) with at least `trace` of 7m is taken for a 7m, marked for review. A clear 6m or 9m leaves
// 7m nil.
const SEVEN = { from: new Set(["6m", "9m"]), weak: 1.0, trace: 0.03, confidence: 0.45 };
// A tile found in a gap is kept only in line with the hand (HandAssembler keeps tiles from 0.15 to 0.3
// beside the hand) and marked for review.
const GAP_CONFIDENCE = 0.25;

let loading = null;
let active = null; // the model readWith is reading with: the main one or a helper
let photoUrl = null;

/** Loads the model once. Returns { classes, backend, threads }. */
export function init() {
    loading ??= (async () => {
        ort.env.wasm.wasmPaths = ORT_DIR.href;
        // Threads need cross-origin isolation, which GitHub Pages doesn't provide.
        ort.env.wasm.numThreads = self.crossOriginIsolated ? Math.min(4, navigator.hardwareConcurrency || 1) : 1;

        const manifest = await (await fetch(new URL("models.json", MODEL_DIR))).json();
        const open = async m => ({
            manifest: m,
            session: await ort.InferenceSession.create(new URL(m.model, MODEL_DIR).href, {
                executionProviders: ["wasm"],
                graphOptimizationLevel: "all",
            }),
        });
        // manifest.helpers: further models whose readings fill places the main model found nothing.
        const helpers = await Promise.all((manifest.helpers ?? []).map(open));
        return { ...(await open(manifest)), helpers };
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
    canvas.getContext("2d", { willReadFrequently: true }).drawImage(source, 0, 0, canvas.width, canvas.height);
    return canvas;
}

/**
 * Reads the photo with the main model, then with each helper model, which only adds tiles where the
 * main model found none (by HELPER_OVERLAP): the main model is surer of what it does find (a helper
 * trained on fewer of these tiles misreads some with confidence), but a helper finds tiles it misses,
 * such as Red Dragons at the ends of an upside-down row. A helper whose reading turned the photo
 * another way than the main model's is left out.
 */
async function detectCanvas(canvas) {
    const loaded = await loading_();
    const best = await readWith(loaded, canvas);
    for (const helper of loaded.helpers) {
        const extra = await readWith(helper, canvas);
        best.elapsedMs += extra.elapsedMs;
        if (extra.canvas.width !== best.canvas.width || extra.canvas.height !== best.canvas.height) continue;
        for (const d of best.detections) {
            if (d.confidence >= HELPER_OVERRULE.unsure || d.label === FACE_DOWN || d.label === "5z") continue;
            const h = extra.detections.find(h => h.confidence >= HELPER_OVERRULE.sure && h.label !== d.label
                && h.label !== FACE_DOWN && h.label !== "UNKNOWN" && iou(d, h) >= HELPER_OVERRULE.same);
            if (h) { d.label = h.label; d.confidence = HELPER_OVERRULE.confidence; }
        }
        best.detections.push(...extra.detections.filter(h => best.detections.every(d => iou(d, h) < HELPER_OVERLAP)
            && !straddles({ ...h, confidence: 0 }, best.detections)));
    }
    active = loaded;
    best.detections = best.detections.filter(d => d.label !== FLOWER);

    releasePhoto();
    photoUrl = URL.createObjectURL(await new Promise(r => best.canvas.toBlob(r, "image/jpeg", 0.85)));
    return { photoUrl, width: best.canvas.width, height: best.canvas.height, elapsedMs: best.elapsedMs, detections: best.detections };
}

/** One model's reading of the photo, with every step after it; the model stays active meanwhile. */
async function readWith(model, canvas) {
    active = model;
    const [first, ...more] = model.manifest.inputSizes;
    let best = { canvas, ...(await detectRaw(canvas, first)) };
    let elapsedMs = best.elapsedMs;
    const readings = () => [{ ...best.raw, turn: 0 }];

    // A line of sideways tiles down the photo is a hand shot with the phone held sideways: turn it upright.
    if (lyingInColumn(best.detections)) {
        const turn = uprightTurn(canvas, best.detections);
        // Its readings as shot, at each size, are kept and merged with those of the turned photo: small tiles
        // (dora indicators beyond the hand) may show, or read right, in one only.
        const asShot = [...best.detections];
        for (const size of more) {
            const again = await detectRaw(canvas, size);
            elapsedMs += again.elapsedMs;
            asShot.push(...again.detections);
        }
        const turned = rotate(canvas, turn);
        best = { canvas: turned, ...(await detectRaw(turned, first)) };
        elapsedMs += best.elapsedMs;
        best.detections = suppress([...asShot.map(d => turnedBox(d, turn, canvas)), ...best.detections]);
    }
    // Otherwise most tiles lying sideways may mean the phone was held sideways while the screen stayed upright
    // (orientation lock), so the photo came out turned. Try it turned both ways and keep the
    // reading the model is surest of: it was trained on upright tiles.
    else if (lyingSideways(best.detections) || runsDown(best.detections, canvas)) {
        for (const turn of [1, -1]) {
            const turned = rotate(canvas, turn);
            const tried = { canvas: turned, ...(await detectRaw(turned, first)) };
            elapsedMs += tried.elapsedMs;
            if (score(tried.detections) > SIDEWAYS_MARGIN * score(best.detections)) best = tried;
        }
    }

    // Read again bigger: small or faint tiles one size misses, the other often finds.
    const read = readings();
    for (const size of more) {
        const again = await detectRaw(best.canvas, size);
        elapsedMs += again.elapsedMs;
        read.push({ ...again.raw, turn: 0 });
        best.detections = suppress([...best.detections, ...again.detections]);
    }

    markFaceDown(best.canvas, best.detections);
    best.detections = dropBareTable(best.canvas, best.detections);
    best.detections = findBacks(best.canvas, best.detections);
    best.detections = findBlankFaces(best.canvas, best.detections);
    elapsedMs += await secondLook(best.canvas, best.detections, read, first, model.manifest.inputSizes);
    return { canvas: best.canvas, detections: best.detections, elapsedMs };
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

/** Drops the unsure tiles that show no ivory: bare table read as a tile (see BARE). */
function dropBareTable(canvas, detections) {
    const sure = detections.filter(d => d.confidence >= BARE.sure && d.label !== FACE_DOWN);
    if (!sure.length || detections.every(d => d.confidence >= BARE.sure)) return detections;
    const { width: W, height: H } = canvas;
    const image = { rgba: canvas.getContext("2d", { willReadFrequently: true }).getImageData(0, 0, W, H).data, W, H };
    const bright = BARE.bright * median(sure.map(d => faceIvory(image, d)));
    return detections.filter(d => {
        if (d.confidence >= BARE.sure || d.label === FACE_DOWN) return true;
        let ivory = 0, all = 0;
        for (let y = Math.max(0, Math.round(d.y + 0.1 * d.height)); y < Math.min(H, d.y + 0.9 * d.height); y++)
            for (let x = Math.max(0, Math.round(d.x + 0.1 * d.width)); x < Math.min(W, d.x + 0.9 * d.width); x++) {
                const i = y * W + x, r = image.rgba[i * 4], g = image.rgba[i * 4 + 1], b = image.rgba[i * 4 + 2];
                const max = Math.max(r, g, b);
                all++;
                if (max - Math.min(r, g, b) < BARE.saturation * max && grey(image.rgba, i) > bright) ivory++;
            }
        return !all || ivory >= BARE.ivory * all;
    });
}

/**
 * Adds the face-down ends of each concealed kong the model found only the middle of (see BACK): beside
 * two identical upright tiles side by side, a back each side of them. Both backs must be there (one may
 * be the model's own), and of one colour, or neither is added.
 */
function findBacks(canvas, detections) {
    const isBack = d => d.label === FACE_DOWN;
    const upright = detections.filter(d => d.confidence >= 0.3 && !isBack(d) && !PLAIN_LABELS.has(d.label)
        && d.width < 1.2 * d.height);
    if (upright.length < 2) return detections;
    const { width: W, height: H } = canvas;
    const rgba = canvas.getContext("2d", { willReadFrequently: true }).getImageData(0, 0, W, H).data;
    const image = { rgba, W, H };

    const found = [];
    for (const a of upright) for (const b of upright) {
        if (a === b || a.label !== b.label || !sideBySide(a, b)) continue;
        const ivory = Math.max(faceIvory(image, a), faceIvory(image, b));
        const ends = [[a, -1], [b, 1]].map(([tile, side]) => {
            const spot = besideSpot(tile, side);
            // (A weak guess there is often the back itself, read as some tile: it doesn't count.)
            const there = [...detections, ...found].filter(d => (d.confidence >= 0.3 || isBack(d))
                && overlapX(d, spot) > 0.3 * tile.width && level(d, tile));
            if (there.length) return there.length === 1 && isBack(there[0]) ? { box: there[0], known: true } : null;
            const back = readBack(image, tile, side, ivory);
            return back && { box: back, known: false };
        });
        if (!ends[0] || !ends[1] || ends.every(e => e.known)) continue;
        if (ends.every(e => !e.known) && shareDistance(ends[0].box.colour, ends[1].box.colour) > BACK.match) continue;
        for (const e of ends) if (!e.known) found.push(e.box);
    }
    if (!found.length) return detections;
    // A weak guess on a back found is that back read as a tile.
    const kept = detections.filter(d => d.confidence >= 0.3 || found.every(f => inside(d, f) <= 0.5));
    return [...kept, ...found.map(({ colour, ...box }) => box)];
}

/** Two tiles of a size, the second just right of the first, level with it. */
function sideBySide(a, b) {
    const w = Math.min(a.width, b.width), gap = b.x - (a.x + a.width);
    return gap > -0.2 * w && gap < 0.35 * w && level(a, b)
        && Math.max(a.width, b.width) < 1.3 * w && Math.max(a.height, b.height) < 1.3 * Math.min(a.height, b.height);
}

function level(a, b) {
    return Math.abs(a.y + a.height / 2 - (b.y + b.height / 2)) < 0.4 * Math.min(a.height, b.height);
}

/** The place a tile's neighbour on that side (-1 left, 1 right) would lie. */
function besideSpot(tile, side) {
    return { x: tile.x + side * tile.width * 1.05, y: tile.y, width: tile.width, height: tile.height };
}

function overlapX(a, b) {
    return Math.max(0, Math.min(a.x + a.width, b.x + b.width) - Math.max(a.x, b.x));
}

/** A tile's ivory: the bright end of its face (as facePeak), straight from the photo. */
function faceIvory({ rgba, W, H }, d) {
    const values = [];
    for (let y = Math.max(0, Math.floor(d.y + d.height / 4)); y < Math.min(H, d.y + 3 * d.height / 4); y++)
        for (let x = Math.max(0, Math.floor(d.x + d.width / 4)); x < Math.min(W, d.x + 3 * d.width / 4); x++)
            values.push(grey(rgba, y * W + x));
    values.sort((p, q) => p - q);
    return values.length ? values[Math.floor(values.length * 0.9)] : 255;
}

/**
 * The face-down tile lying beside `tile` on that side, or null: the patch of the spot's colour, grown out
 * from it, must be a tile's size and shape. The table round a back is one colour too, but much bigger.
 */
function readBack(image, tile, side, ivory) {
    const { rgba, W, H } = image;
    const tw = tile.width, th = tile.height;
    // The neighbour may lie close or a little apart: try a few spots out from the tile.
    for (const out of [0.55, 0.7, 0.85]) {
        const cx = side < 0 ? tile.x - out * tw : tile.x + tw + out * tw, cy = tile.y + th / 2;
        const seed = colourAt(image, cx, cy, BACK.seed * tw, BACK.seed * th);
        if (!seed || seed.spread > BACK.evenness * seed.grey) continue;
        const max = Math.max(...seed.rgb), min = Math.min(...seed.rgb);
        const saturation = max ? (max - min) / max : 0;
        if (saturation < BACK.saturation && seed.grey > BACK.dark * ivory) continue; // ivory: a face

        // Pixels of the back's colour round the spot.
        const x0 = Math.max(0, Math.floor(cx - BACK.window[0] * tw)), x1 = Math.min(W, Math.ceil(cx + BACK.window[0] * tw));
        const y0 = Math.max(0, Math.floor(cy - BACK.window[1] * th)), y1 = Math.min(H, Math.ceil(cy + BACK.window[1] * th));
        const w = x1 - x0, h = y1 - y0;
        const dark = seed.grey < 60;
        const share = shares(seed.rgb);
        let mask = new Uint8Array(w * h);
        for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
            const i = ((y0 + y) * W + x0 + x) * 4;
            const rgb = [rgba[i], rgba[i + 1], rgba[i + 2]];
            const g = 0.299 * rgb[0] + 0.587 * rgb[1] + 0.114 * rgb[2];
            mask[y * w + x] = dark
                ? Math.hypot(rgb[0] - seed.rgb[0], rgb[1] - seed.rgb[1], rgb[2] - seed.rgb[2]) < BACK.darkDistance ? 1 : 0
                : g > BACK.light[0] * seed.grey && g < BACK.light[1] * seed.grey && shareDistance(shares(rgb), share) < BACK.chroma ? 1 : 0;
        }
        // A glossy back shines nearly white in places: fill such holes and bites. Then thin lines of the
        // colour (the backing layer showing along a face-up tile's edge) mustn't join the back to its
        // neighbours: wear them away, and grow what's left back.
        const close = Math.max(1, Math.round(tw / 8)), r = Math.max(1, Math.round(tw / 20));
        mask = wear(grow(mask, w, h, close), w, h, close);
        mask = grow(wear(mask, w, h, r), w, h, r);

        const start = nearestSet(mask, w, h, Math.round(cx - x0), Math.round(cy - y0), Math.round(BACK.seed * tw / 2));
        if (start < 0) continue;
        const p = patchAt(mask, w, h, start);
        if (p.x0 === 0 || p.y0 === 0 || p.x1 === w - 1 || p.y1 === h - 1) continue; // runs on: the table
        // The solid body of the patch, leaving out thin parts joined to it (a shadow or seam as dark as a
        // black back, a strip of a neighbour's edge): the columns, then the rows, at least a third as full
        // as its fullest (a shine can bite deep into a back), running on from the spot.
        const columns = solidRun(p.pixels, i => i % w, Math.round(cx - x0));
        const inColumns = p.pixels.filter(i => i % w >= columns[0] && i % w <= columns[1]);
        const rows = solidRun(inColumns, i => Math.floor(i / w), Math.round(cy - y0));
        const area = inColumns.filter(i => Math.floor(i / w) >= rows[0] && Math.floor(i / w) <= rows[1]).length;
        const bw = columns[1] - columns[0] + 1, bh = rows[1] - rows[0] + 1;
        if (bw < BACK.width[0] * tw || bw > BACK.width[1] * tw || bh < BACK.height[0] * th || bh > BACK.height[1] * th
            || area < BACK.filled * bw * bh) continue;
        const box = { x: x0 + columns[0], y: y0 + rows[0], width: bw, height: bh };
        const gap = side < 0 ? tile.x - (box.x + box.width) : box.x - (tile.x + tw);
        if (gap > BACK.gap * tw || gap < -0.25 * tw) continue;
        // In the tile's line and size, so the hand assembler lines it up with the tile beside it.
        return {
            label: FACE_DOWN, confidence: BACK_CONFIDENCE,
            x: box.x, y: tile.y, width: Math.min(box.width, 1.2 * tw), height: th,
            colour: share,
        };
    }
    return null;
}

/** The median colour of a w×h patch centred at (cx, cy), with its brightness and the spread of that. */
function colourAt({ rgba, W, H }, cx, cy, w, h) {
    const rs = [], gs = [], bs = [], greys = [];
    for (let y = Math.max(0, Math.round(cy - h / 2)); y < Math.min(H, cy + h / 2); y++)
        for (let x = Math.max(0, Math.round(cx - w / 2)); x < Math.min(W, cx + w / 2); x++) {
            const i = (y * W + x) * 4;
            rs.push(rgba[i]); gs.push(rgba[i + 1]); bs.push(rgba[i + 2]); greys.push(grey(rgba, y * W + x));
        }
    if (greys.length < 4) return null;
    const at = (v, q) => [...v].sort((p, s) => p - s)[Math.floor(v.length * q)];
    return { rgb: [at(rs, 0.5), at(gs, 0.5), at(bs, 0.5)], grey: at(greys, 0.5), spread: at(greys, 0.85) - at(greys, 0.15) };
}

function grey(rgba, i) {
    return 0.299 * rgba[i * 4] + 0.587 * rgba[i * 4 + 1] + 0.114 * rgba[i * 4 + 2];
}

/** Shares of red and green in a colour: its hue and colourfulness without its brightness. */
function shares([r, g, b]) {
    const sum = r + g + b || 1;
    return [r / sum, g / sum];
}

function shareDistance(p, q) {
    return Math.hypot(p[0] - q[0], p[1] - q[1]);
}

/** Erosion and dilation of a 0/1 mask by a square of radius r, from running sums. */
function wear(m, W, H, r) { return square(m, W, H, r, true); }
function grow(m, W, H, r) { return square(m, W, H, r, false); }
function square(m, W, H, r, all) {
    const sum = new Int32Array((W + 1) * (H + 1));
    for (let y = 0; y < H; y++) {
        let row = 0;
        for (let x = 0; x < W; x++) {
            row += m[y * W + x];
            sum[(y + 1) * (W + 1) + x + 1] = sum[y * (W + 1) + x + 1] + row;
        }
    }
    const out = new Uint8Array(W * H);
    for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) {
        const xa = Math.max(0, x - r), xb = Math.min(W, x + r + 1), ya = Math.max(0, y - r), yb = Math.min(H, y + r + 1);
        const n = sum[yb * (W + 1) + xb] - sum[ya * (W + 1) + xb] - sum[yb * (W + 1) + xa] + sum[ya * (W + 1) + xa];
        out[y * W + x] = all ? (n === (xb - xa) * (yb - ya) ? 1 : 0) : (n > 0 ? 1 : 0);
    }
    return out;
}

/** The set pixel of the mask nearest (x, y), within `reach`; -1 if none. */
function nearestSet(m, W, H, x, y, reach) {
    let best = -1, bestDistance = Infinity;
    for (let yy = Math.max(0, y - reach); yy <= Math.min(H - 1, y + reach); yy++)
        for (let xx = Math.max(0, x - reach); xx <= Math.min(W - 1, x + reach); xx++) {
            const distance = (xx - x) ** 2 + (yy - y) ** 2;
            if (m[yy * W + xx] && distance < bestDistance) { best = yy * W + xx; bestDistance = distance; }
        }
    return best;
}

/**
 * The run of lines (columns or rows, by `line`) across some pixels that are at least a third as full as
 * the fullest, holding line `at` or else the run nearest it: [first, last].
 */
function solidRun(pixels, line, at) {
    const counts = new Map();
    for (const i of pixels) counts.set(line(i), (counts.get(line(i)) ?? 0) + 1);
    const most = Math.max(...counts.values());
    const lines = [...counts.keys()].filter(k => counts.get(k) >= most / 3).sort((p, q) => p - q);
    const runs = [];
    for (const k of lines) {
        if (runs.length && k === runs.at(-1)[1] + 1) runs.at(-1)[1] = k;
        else runs.push([k, k]);
    }
    const distance = ([a, b]) => at < a ? a - at : at > b ? at - b : 0;
    return runs.reduce((best, run) => distance(run) < distance(best) ? run : best);
}

/** The connected patch (8-way) of the mask holding pixel `start`: its bounding box and pixels. */
function patchAt(m, W, H, start) {
    const seen = new Uint8Array(W * H), stack = new Int32Array(W * H), pixels = [];
    let top = 0, x0 = W, y0 = H, x1 = 0, y1 = 0;
    stack[top++] = start; seen[start] = 1;
    while (top) {
        const i = stack[--top], x = i % W, y = (i - x) / W;
        pixels.push(i);
        if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y;
        for (let dy = -1; dy <= 1; dy++) for (let dx = -1; dx <= 1; dx++) {
            const yy = y + dy, xx = x + dx;
            if (yy < 0 || yy >= H || xx < 0 || xx >= W) continue;
            const j = yy * W + xx;
            if (m[j] && !seen[j]) { seen[j] = 1; stack[top++] = j; }
        }
    }
    return { x0, y0, x1, y1, pixels };
}

/**
 * Looks again where the model was unsure or missed a tile, adding up its scores from every reading:
 * - a sideways tile it is unsure of (the claimed tile of a meld) is also read with the photo turned a
 *   quarter each way, upright as the model learnt tiles, and relabelled when another tile adds up to
 *   clearly more;
 * - a gap a tile wide in a line of touching tiles, showing an ivory face, is a tile it missed: it gets
 *   the model's label where one adds up clearly ahead, else UNKNOWN, and is marked for review.
 * Changes `detections` in place; returns the time the extra readings took.
 */
async function secondLook(canvas, detections, readings, size, sizes) {
    let elapsedMs = 0;
    // The 7m rule fits the Mahjong-YOLO model's weak 6m/9m; another model may say "sevenRule": false.
    const sevenRule = active.manifest.sevenRule ?? true;
    const upright = readings.filter(r => r.turn === 0);
    const unsure = detections.filter(d => d.width <= 1.2 * d.height && d.confidence < SECOND_LOOK.unsureUpright
        && d.label !== FACE_DOWN && !PLAIN_LABELS.has(d.label));
    if (unsure.length) {
        const flipped = rotate(rotate(canvas, 1), 1);
        const halfRound = [];
        for (const s of sizes) {
            const turned = await detectRaw(flipped, s);
            elapsedMs += turned.elapsedMs;
            halfRound.push({ ...turned.raw, turn: 2 });
        }
        for (const d of unsure) {
            const scores = scoresAt([...upright, ...halfRound], d);
            const [label, total] = [...scores].sort((p, q) => q[1] - p[1])[0] ?? [];
            if (label && label !== d.label && total >= SECOND_LOOK.least
                && total > SECOND_LOOK.switchBy * (scores.get(d.label) ?? 0)) d.label = label;
            if (sevenRule && SEVEN.from.has(d.label) && (scoresAt(upright, d).get(d.label) ?? 0) < SEVEN.weak
                && (scores.get("7m") ?? 0) >= SEVEN.trace) {
                d.label = "7m";
                d.confidence = Math.min(d.confidence, SEVEN.confidence);
            }
        }
    }

    // A plain face isn't doubted: the model scores a blank White Dragon about nil, so whatever else it
    // scores there would win, and findBlankFaces found it free of ink, which no other tile is.
    const doubtful = detections.filter(d => d.width > 1.2 * d.height && d.confidence < SECOND_LOOK.doubtful
        && d.label !== FACE_DOWN && !PLAIN_LABELS.has(d.label));
    if (doubtful.length) {
        for (const turn of [1, -1]) {
            const turned = await detectRaw(rotate(canvas, turn), size);
            elapsedMs += turned.elapsedMs;
            readings.push({ ...turned.raw, turn });
        }
        for (const d of doubtful) {
            const scores = scoresAt(readings, d);
            const [label, total] = [...scores].sort((p, q) => q[1] - p[1])[0] ?? [];
            if (label && label !== d.label && total >= SECOND_LOOK.least
                && total > SECOND_LOOK.switchBy * (scores.get(d.label) ?? 0)) d.label = label;
        }
    }

    for (const gap of findGaps(canvas, detections)) {
        const [[label, total] = [], [, next] = [null, 0]] = [...scoresAt(upright, gap)].sort((p, q) => q[1] - p[1]);
        const sure = label && total >= SECOND_LOOK.least && total >= SECOND_LOOK.clearBy * next;
        detections.push({ ...gap, label: sure ? label : "UNKNOWN", confidence: GAP_CONFIDENCE });
    }
    return elapsedMs;
}

/**
 * The model's score for each tile at a box, added up over readings: in each, the best of the anchors
 * whose centre lies near the box's centre. A reading of the photo turned a quarter (turn 1 clockwise,
 * -1 anticlockwise) or half round (turn 2) has the centre moved to match.
 */
function scoresAt(readings, box) {
    const totals = new Map();
    const reach = SECOND_LOOK.near * Math.min(box.width, box.height);
    for (const { output, classes, scale, padX, padY, turn, width, height } of readings) {
        let [px, py] = [box.x + box.width / 2, box.y + box.height / 2];
        // The reading's photo is the original turned: width and height are the turned photo's.
        if (turn === 2) [px, py] = [width - px, height - py];
        else if (turn === 1) [px, py] = [width - py, px];
        else if (turn === -1) [px, py] = [py, height - px];
        const [, channels, anchors] = output.dims;
        const out = output.data;
        const best = new Float32Array(channels - 4);
        for (let a = 0; a < anchors; a++) {
            const cx = (out[a] - padX) / scale, cy = (out[anchors + a] - padY) / scale;
            if (Math.abs(cx - px) > reach || Math.abs(cy - py) > reach) continue;
            for (let c = 4; c < channels; c++) best[c - 4] = Math.max(best[c - 4], out[c * anchors + a]);
        }
        best.forEach((v, c) => { if (v > 0) totals.set(classes[c], (totals.get(classes[c]) ?? 0) + v); });
    }
    return totals;
}

/**
 * Places a tile is missing from a line: between two upright tiles in line, a space of one or two tiles
 * that nothing was found in and that shows tile faces (ivory, as bright as the faces beside it), not the
 * table. Boxes the size of the tiles either side.
 */
function findGaps(canvas, detections) {
    const upright = detections.filter(d => d.confidence >= 0.3 && d.label !== FACE_DOWN && d.width < 1.2 * d.height);
    if (upright.length < 2) return [];
    const { width: W, height: H } = canvas;
    const image = { rgba: canvas.getContext("2d", { willReadFrequently: true }).getImageData(0, 0, W, H).data, W, H };
    const gaps = [];
    for (const a of upright) for (const b of upright) {
        if (b.x <= a.x || !level(a, b)) continue;
        const w = Math.min(a.width, b.width), h = (a.height + b.height) / 2;
        if (Math.max(a.width, b.width) > 1.3 * w || Math.max(a.height, b.height) > 1.3 * Math.min(a.height, b.height)) continue;
        // Touching tiles stand a little closer than their boxes are wide: count the missing ones by that.
        const pitch = 0.9 * w, apart = (b.x + b.width / 2 - (a.x + a.width / 2)) / pitch;
        const missing = Math.round(apart) - 1;
        if (missing < 1 || missing > 2 || Math.abs(apart - Math.round(apart)) > 0.35) continue;
        const between = { x: a.x + a.width, width: b.x - (a.x + a.width) };
        if (detections.some(d => d !== a && d !== b && overlapX(d, between) > 0.3 * w && level(d, a))) continue;
        const ivory = Math.min(faceIvory(image, a), faceIvory(image, b));
        const step = (b.x + b.width / 2 - (a.x + a.width / 2)) / (missing + 1);
        for (let k = 1; k <= missing; k++) {
            const cx = a.x + a.width / 2 + k * step, cy = (a.y + a.height / 2 + b.y + b.height / 2) / 2;
            const box = { x: cx - w / 2, y: cy - h / 2, width: w, height: h };
            if (showsFace(image, box, ivory) && !gaps.some(g => iou(g, box) > 0.3)) gaps.push(box);
        }
    }
    return gaps;
}

/** The middle of a box is mostly ivory, as bright as the faces beside it: a tile's face, not the table. */
function showsFace({ rgba, W, H }, box, ivory) {
    let face = 0, all = 0;
    for (let y = Math.max(0, Math.round(box.y + box.height / 4)); y < Math.min(H, box.y + 3 * box.height / 4); y++)
        for (let x = Math.max(0, Math.round(box.x + box.width / 4)); x < Math.min(W, box.x + 3 * box.width / 4); x++) {
            const i = (y * W + x) * 4, max = Math.max(rgba[i], rgba[i + 1], rgba[i + 2]), min = Math.min(rgba[i], rgba[i + 1], rgba[i + 2]);
            all++;
            if (max && (max - min) / max < BLANK.saturation && grey(rgba, y * W + x) > 0.75 * ivory) face++;
        }
    return all > 0 && face >= 0.5 * all;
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
    const tileW = median(sure.map(d => d.width));
    // The size of a tile round a point: the median of the sure tiles nearest it.
    const tileAt = (x, y) => {
        const centre = d => Math.hypot(d.x + d.width / 2 - x, d.y + d.height / 2 - y);
        const nearest = [...sure].sort((p, q) => centre(p) - centre(q)).slice(0, BLANK.neighbours);
        return [median(nearest.map(d => d.width)), median(nearest.map(d => d.height))];
    };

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
        if (p.area < 16) continue; // a speck
        const [tileW, tileH] = tileAt((p.x0 + p.x1) / 2, (p.y0 + p.y1) / 2);
        if (h <= BLANK.minHeight * tileH || h >= BLANK.maxHeight * tileH || w <= BLANK.minWidth * tileW
            || w >= BLANK.maxWidth * tileW || p.area <= BLANK.filled * w * h) continue;
        // A wide patch is faces side by side: split it into as many as fit. A face keeps its own shape,
        // so a White Dragon lying sideways (the claimed tile of a pung) reads as sideways.
        const sideways = h < BLANK.sidewaysHeight * tileH && w < BLANK.sidewaysWidth * tileW;
        const faces = sideways ? 1 : Math.max(1, Math.round(w / (0.95 * tileW)));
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

/**
 * Most tiles lie sideways, and their longest line of touching tiles runs down the photo, not across it. A
 * photo taken low flattens the tiles, so their boxes needn't look wide when the line down is a clear one.
 */
function lyingInColumn(detections) {
    const sure = detections.filter(d => d.confidence >= 0.3);
    const down = longestLine(sure.map(quarterTurned)).length, across = longestLine(sure).length;
    return lyingSideways(detections) ? down > across : down >= COLUMN.clear && down >= 2 * across;
}

/** A box with across and down swapped, so a line down the photo can be followed as one across. */
function quarterTurned(d) {
    return { ...d, x: d.y, y: d.x, width: d.height, height: d.width };
}

/** Where a box of the canvas lies once the canvas is turned a quarter, as rotate turns it. */
function turnedBox(d, turn, { width, height }) {
    return {
        ...d, width: d.height, height: d.width,
        x: turn === 1 ? height - (d.y + d.height) : d.y,
        y: turn === 1 ? d.x : width - (d.x + d.width),
    };
}

/** The longest line, left to right, of tiles touching side by side, level and of a size. */
function longestLine(boxes) {
    const long = d => Math.max(d.width, d.height);
    let longest = [];
    for (const start of boxes) {
        const line = [start];
        for (;;) {
            const a = line.at(-1);
            const next = boxes.filter(b => {
                const size = Math.min(long(a), long(b));
                return b.x + b.width / 2 > a.x + a.width / 2
                    && Math.abs(a.y + a.height / 2 - (b.y + b.height / 2)) <= COLUMN.level * size
                    && b.x - (a.x + a.width) <= COLUMN.gap * Math.min(a.width, b.width)
                    && Math.max(long(a), long(b)) <= COLUMN.size * size;
            }).sort((p, q) => p.x - q.x)[0];
            if (!next) break;
            line.push(next);
        }
        if (line.length > longest.length) longest = line;
    }
    return longest;
}

/**
 * The quarter turn (1 clockwise, -1 anticlockwise) that puts a photo of a sideways hand the right way up.
 * The model reads a tile as surely upside down, so its confidence can't tell. Two things can: melds, dora
 * indicators and discards lie beyond the hand, away from the player; and character tiles, 6p and 7p have
 * their red ink at the foot (a player may have some upside down, but seldom most).
 */
function uprightTurn(canvas, detections) {
    const boxes = detections.filter(d => d.confidence >= 0.5).map(quarterTurned);
    const line = longestLine(boxes);
    const centre = d => [d.x + d.width / 2, d.y + d.height / 2];
    // The line through the hand (least squares: the photo may be a little askew).
    const points = line.map(centre), mean = i => points.reduce((sum, p) => sum + p[i], 0) / (points.length || 1);
    const [mx, my] = [mean(0), mean(1)];
    const spread = points.reduce((sum, [x]) => sum + (x - mx) ** 2, 0);
    const slope = spread ? points.reduce((sum, [x, y]) => sum + (x - mx) * (y - my), 0) / spread : 0;
    const length = median(boxes.map(d => Math.max(d.width, d.height)));

    // Above zero: the tiles' heads point right in the photo as taken.
    let beyond = 0, ink = 0;
    for (const d of boxes) {
        if (line.includes(d)) continue;
        const [x, y] = centre(d), off = (y - my - slope * (x - mx)) / length;
        if (Math.abs(off) > COLUMN.off) beyond += Math.sign(off);
    }
    const ctx = canvas.getContext("2d", { willReadFrequently: true });
    for (const d of detections)
        if (d.confidence >= 0.5 && RED_FOOT.has(d.label) && d.width > 1.1 * d.height) ink += headSide(ctx, d);
    const right = Math.max(-COLUMN.most, Math.min(COLUMN.most, beyond)) + ink;
    return right >= 0 ? -1 : 1;
}

/** Which side of a sideways tile its head is on, by its ink: 1 right, -1 left, 0 can't tell. */
function headSide(ctx, d) {
    const x0 = Math.round(d.x + 0.1 * d.width), y0 = Math.round(d.y + 0.1 * d.height);
    const w = Math.max(1, Math.round(0.8 * d.width)), h = Math.max(1, Math.round(0.8 * d.height));
    const px = ctx.getImageData(x0, y0, w, h).data;
    const levels = new Float32Array(w * h);
    for (let i = 0; i < w * h; i++) levels[i] = (px[i * 4] + px[i * 4 + 1] + px[i * 4 + 2]) / 3;
    const ivory = [...levels].sort((p, q) => p - q)[Math.floor(w * h * 0.85)];
    let red = 0, redX = 0, black = 0, blackX = 0;
    for (let i = 0; i < w * h; i++) {
        const r = px[i * 4], g = px[i * 4 + 1], b = px[i * 4 + 2], max = Math.max(r, g, b);
        if (r > 50 && g < 0.6 * r && b < 0.7 * r) { red++; redX += i % w; }
        else if (levels[i] < 0.5 * ivory && max - Math.min(r, g, b) < 0.45 * max) { black++; blackX += i % w; }
    }
    if (Math.min(red, black) < COLUMN.least * w * h) return 0;
    const apart = (blackX / black - redX / red) / w;
    return Math.abs(apart) > COLUMN.ink ? Math.sign(apart) : 0;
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
    const ctx = out.getContext("2d", { willReadFrequently: true }); // its pixels are read after
    ctx.translate(out.width / 2, out.height / 2);
    ctx.rotate(turn * Math.PI / 2);
    ctx.drawImage(canvas, -canvas.width / 2, -canvas.height / 2);
    return out;
}

/** Runs the model on a canvas with its longest edge at `size` input pixels: the boxes in canvas pixels. */
async function detectRaw(canvas, size) {
    const { manifest, session } = active;
    const { tensor, scale, padX, padY } = letterbox(canvas, size, manifest);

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
    return { detections, elapsedMs, raw: { output, classes: manifest.classes, scale, padX, padY, width: canvas.width, height: canvas.height } };
}

function loading_() {
    return init().then(() => loading);
}

/**
 * Resizes so the longest edge is `size`, keeping the aspect ratio, and pads with grey up to the next
 * multiple of 32 each way (as Ultralytics does when it predicts): a 4:3 photo is read at 640×480.
 * A model with a fixed square input (manifest.square, such as RF-DETR) is padded to size × size, in
 * the colour it was trained with (manifest.padColour: grey level 0-255). manifest.smoothing "high"
 * shrinks the photo smoothly, as training tools do; the browser's default ("low") leaves fine strokes
 * jagged, which RF-DETR misreads (a sure 1z read as an unsure 6z) though the YOLO model doesn't mind.
 */
function letterbox(canvas, size, { square = false, padColour = 114, smoothing = "low" } = {}) {
    const scale = size / Math.max(canvas.width, canvas.height);
    const w = Math.round(canvas.width * scale);
    const h = Math.round(canvas.height * scale);
    const inW = square ? size : Math.ceil(w / STRIDE) * STRIDE;
    const inH = square ? size : Math.ceil(h / STRIDE) * STRIDE;
    const padX = Math.floor((inW - w) / 2);
    const padY = Math.floor((inH - h) / 2);

    const input = document.createElement("canvas");
    input.width = inW;
    input.height = inH;
    const ctx = input.getContext("2d", { willReadFrequently: true });
    ctx.fillStyle = `rgb(${padColour},${padColour},${padColour})`;
    ctx.fillRect(0, 0, inW, inH);
    ctx.imageSmoothingQuality = smoothing;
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
    // A box that two others lie mostly inside, and that they nearly fill, is two tiles side by side or
    // stacked (the claimed tile on top of an added kong) read as one: the two stay, it goes.
    const covers = t => kept.filter(f => f !== t && area(t) >= FRAGMENT_AREA * area(f) && inside(f, t) > FRAGMENT_INSIDE);
    const merged = new Set(kept.filter(t => {
        const parts = covers(t);
        return parts.length >= 2 && parts.reduce((sum, f) => sum + area(f) * inside(f, t), 0) >= PAIR_FILL * area(t);
    }));
    // A box straddling two surer tiles side by side, half on each, is the two read once more as one.
    const whole = kept.filter(t => !merged.has(t) && !straddles(t, kept));
    // A box lying mostly inside one much bigger is part of that tile read as another, however sure.
    return whole.filter(f => !whole.some(t => t !== f && area(t) >= FRAGMENT_AREA * area(f) && inside(f, t) > FRAGMENT_INSIDE));
}

/** Box c lies across two surer boxes, a good part on each and nearly all on the two together. */
function straddles(c, boxes) {
    const on = boxes.filter(b => b !== c && b.confidence > c.confidence && inside(c, b) >= STRADDLE.part);
    return on.length >= 2 && on.some(p => on.some(q => p !== q && iou(p, q) < 0.3 && inside(c, p) + inside(c, q) >= STRADDLE.whole));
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
