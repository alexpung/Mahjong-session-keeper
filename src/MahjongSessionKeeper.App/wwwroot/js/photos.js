// Hand photos kept on this phone (IndexedDB), never uploaded. At the end of a game they can be shared through
// the phone's share sheet (WhatsApp, Save to Photos, Files…) or downloaded as a ZIP with a folder per winner.

const DB_NAME = "msk-photos";
const STORE = "photos";

let dbPromise = null;

function db() {
    dbPromise ??= new Promise((resolve, reject) => {
        const request = indexedDB.open(DB_NAME, 1);
        request.onupgradeneeded = () => {
            const store = request.result.createObjectStore(STORE, { keyPath: ["game", "hand"] });
            store.createIndex("game", "game");
            store.createIndex("savedAt", "savedAt");
        };
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => { dbPromise = null; reject(request.error); };
    });
    return dbPromise;
}

async function run(mode, work) {
    const database = await db();
    return new Promise((resolve, reject) => {
        const tx = database.transaction(STORE, mode);
        let result;
        Promise.resolve(work(tx.objectStore(STORE))).then(r => { result = r; });
        tx.oncomplete = () => resolve(result);
        tx.onerror = () => reject(tx.error);
        tx.onabort = () => reject(tx.error);
    });
}

const done = request => new Promise((resolve, reject) => {
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
});

/** Keeps the photo at a blob: URL (the detector's) as hand number `hand` of game `game`. */
export async function save(game, hand, url) {
    const blob = await (await fetch(url)).blob();
    await run("readwrite", store => { store.put({ game, hand, blob, savedAt: Date.now() }); });
}

export async function remove(game, hand) {
    await run("readwrite", store => { store.delete([game, hand]); });
}

/** The hand numbers of a game that have photos, in order. */
export async function hands(game) {
    const keys = await run("readonly", store => done(store.index("game").getAllKeys(game)));
    return keys.map(k => k[1]).sort((a, b) => a - b);
}

export async function removeGame(game) {
    const keys = await run("readonly", store => done(store.index("game").getAllKeys(game)));
    await run("readwrite", store => { for (const key of keys) store.delete(key); });
}

/** Removes photos older than `days`: they are kept on the phone for a while, not for ever. */
export async function prune(days) {
    const before = Date.now() - days * 24 * 60 * 60 * 1000;
    const keys = await run("readonly", store => done(store.index("savedAt").getAllKeys(IDBKeyRange.upperBound(before))));
    if (keys.length) await run("readwrite", store => { for (const key of keys) store.delete(key); });
}

// ---- Sharing ----

// Files made by prepare(), ready for share(): the share sheet only opens straight from a tap, so the
// slow part (reading and captioning the photos) happens before.
let prepared = [];

/**
 * Reads a game's photos and stamps each with its caption. items: [{ hand, folder, name, title, detail }].
 * Returns how many are ready and whether this browser can share files.
 */
export async function prepare(game, items) {
    prepared = [];
    for (const item of items) {
        const record = await run("readonly", store => done(store.get([game, item.hand])));
        if (!record) continue;
        const blob = await captioned(record.blob, item.title, item.detail);
        prepared.push({ folder: item.folder, file: new File([blob], item.name, { type: "image/jpeg", lastModified: record.savedAt }) });
    }
    const canShare = prepared.length > 0 && !!navigator.canShare && navigator.canShare({ files: [prepared[0].file] });
    return { count: prepared.length, canShare };
}

/** Opens the share sheet with one folder's photos (or all with null). Call it straight from a tap. */
export async function share(folder, title) {
    const files = prepared.filter(p => folder === null || p.folder === folder).map(p => p.file);
    if (!files.length) return "none";
    try {
        await navigator.share({ files, title });
        return "shared";
    } catch (e) {
        return e?.name === "AbortError" ? "cancelled" : `failed: ${e?.message ?? e}`;
    }
}

/** Downloads one folder's photos (or all with null) one by one: for browsers that can't share files. */
export function download(folder) {
    for (const p of prepared.filter(p => folder === null || p.folder === folder)) save_(p.file, p.file.name);
}

/** Downloads every prepared photo as one ZIP, a folder per winner. */
export async function downloadZip(name) {
    const entries = [];
    for (const p of prepared) entries.push({ path: `${p.folder}/${p.file.name}`, data: new Uint8Array(await p.file.arrayBuffer()), date: new Date(p.file.lastModified) });
    save_(new Blob([zip(entries)], { type: "application/zip" }), name);
}

function save_(blob, name) {
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = name;
    document.body.append(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 60_000);
}

/** The photo with a band under it saying whose hand it was, the round and the points. */
async function captioned(blob, title, detail) {
    const image = await createImageBitmap(blob);
    const { width, height } = image; // read before close(), which makes them 0
    const band = Math.max(64, Math.round(width * 0.085));
    const canvas = document.createElement("canvas");
    canvas.width = width;
    canvas.height = height + band;
    const g = canvas.getContext("2d");
    g.drawImage(image, 0, 0);
    image.close();
    g.fillStyle = "#10201a";
    g.fillRect(0, height, width, band);
    const pad = Math.round(band * 0.25);
    const font = "system-ui, -apple-system, 'Segoe UI', 'PingFang TC', 'Microsoft JhengHei', sans-serif";
    g.textBaseline = "alphabetic";
    g.fillStyle = "#e8b84a";
    g.font = `700 ${Math.round(band * 0.36)}px ${font}`;
    g.fillText(fit(g, title, canvas.width - 2 * pad), pad, height + band * 0.45);
    g.fillStyle = "#f2f5f3";
    g.font = `400 ${Math.round(band * 0.27)}px ${font}`;
    g.fillText(fit(g, detail, canvas.width - 2 * pad), pad, height + band * 0.84);
    return new Promise(resolve => canvas.toBlob(resolve, "image/jpeg", 0.88));
}

function fit(g, text, width) {
    if (g.measureText(text).width <= width) return text;
    let t = text;
    while (t.length > 1 && g.measureText(t + "…").width > width) t = t.slice(0, -1);
    return t + "…";
}

// ---- A small ZIP writer (stored, no compression: photos are already compressed) ----

const CRC_TABLE = (() => {
    const table = new Uint32Array(256);
    for (let n = 0; n < 256; n++) {
        let c = n;
        for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
        table[n] = c >>> 0;
    }
    return table;
})();

function crc32(data) {
    let c = 0xffffffff;
    for (let i = 0; i < data.length; i++) c = CRC_TABLE[(c ^ data[i]) & 0xff] ^ (c >>> 8);
    return (c ^ 0xffffffff) >>> 0;
}

function dosTime(d) {
    return {
        time: (d.getHours() << 11) | (d.getMinutes() << 5) | Math.floor(d.getSeconds() / 2),
        date: ((Math.max(d.getFullYear(), 1980) - 1980) << 9) | ((d.getMonth() + 1) << 5) | d.getDate(),
    };
}

export function zip(entries) {
    const encoder = new TextEncoder();
    const parts = [];
    const central = [];
    let offset = 0;
    for (const entry of entries) {
        const name = encoder.encode(entry.path);
        const crc = crc32(entry.data);
        const { time, date } = dosTime(entry.date ?? new Date());
        const local = new DataView(new ArrayBuffer(30));
        local.setUint32(0, 0x04034b50, true);
        local.setUint16(4, 20, true);
        local.setUint16(6, 0x0800, true); // names in UTF-8
        local.setUint16(8, 0, true); // stored
        local.setUint16(10, time, true);
        local.setUint16(12, date, true);
        local.setUint32(14, crc, true);
        local.setUint32(18, entry.data.length, true);
        local.setUint32(22, entry.data.length, true);
        local.setUint16(26, name.length, true);
        parts.push(new Uint8Array(local.buffer), name, entry.data);

        const header = new DataView(new ArrayBuffer(46));
        header.setUint32(0, 0x02014b50, true);
        header.setUint16(4, 20, true);
        header.setUint16(6, 20, true);
        header.setUint16(8, 0x0800, true);
        header.setUint16(10, 0, true);
        header.setUint16(12, time, true);
        header.setUint16(14, date, true);
        header.setUint32(16, crc, true);
        header.setUint32(20, entry.data.length, true);
        header.setUint32(24, entry.data.length, true);
        header.setUint16(28, name.length, true);
        header.setUint32(42, offset, true);
        central.push(new Uint8Array(header.buffer), name);
        offset += 30 + name.length + entry.data.length;
    }
    const size = central.reduce((n, p) => n + p.length, 0);
    const end = new DataView(new ArrayBuffer(22));
    end.setUint32(0, 0x06054b50, true);
    end.setUint16(8, entries.length, true);
    end.setUint16(10, entries.length, true);
    end.setUint32(12, size, true);
    end.setUint32(16, offset, true);
    return new Blob([...parts, ...central, new Uint8Array(end.buffer)]);
}
