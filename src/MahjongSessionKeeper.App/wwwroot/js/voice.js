// Spoken calls (riichi, the yaku, the limit): short clips played one after another through Web Audio.
// Browsers keep sound off until the page is tapped or a key is pressed, so the first touch anywhere turns it on.
let ctx = null;
let sources = [];
let token = 0;
const cache = new Map();

function context() {
    if (!ctx) {
        const Ctx = window.AudioContext || window.webkitAudioContext;
        if (!Ctx) return null;
        ctx = new Ctx();
    }
    return ctx;
}

function unlock() {
    const c = context();
    if (c && c.state !== "running") c.resume().catch(() => { });
}

for (const name of ["pointerdown", "touchend", "keydown"]) {
    document.addEventListener(name, unlock, { capture: true, passive: true });
}

function load(url) {
    if (!cache.has(url)) {
        const clip = fetch(url)
            .then(r => (r.ok ? r.arrayBuffer() : Promise.reject(new Error(r.status))))
            .then(data => new Promise((resolve, reject) => context().decodeAudioData(data, resolve, reject)))
            .catch(() => { cache.delete(url); return null; });
        cache.set(url, clip);
    }
    return cache.get(url);
}

/** True when sound can play now (the page has been touched since it loaded). */
export function ready() {
    return !!ctx && ctx.state === "running";
}

/** Turns sound on, from a tap; answers whether it is on. */
export async function turnOn() {
    const c = context();
    if (!c) return false;
    try { await c.resume(); } catch { }
    return c.state === "running";
}

/** Fetches clips ahead of time, so a call starts on cue. */
export function preload(urls) {
    if (context()) urls.forEach(load);
}

/**
 * Plays the clips in turn, gapMs apart, starting after delayMs. Stops anything still playing first.
 * Answers false when the browser keeps sound off (nothing touched yet).
 */
export async function play(urls, gapMs, delayMs) {
    stop();
    const mine = token;
    const c = context();
    if (!c) return false;
    if (c.state !== "running") {
        try { await c.resume(); } catch { }
    }
    if (c.state !== "running") return false;
    const clips = await Promise.all(urls.map(load));
    if (mine !== token) return true; // stopped or replaced while loading
    let at = c.currentTime + Math.max(0, delayMs) / 1000;
    for (const clip of clips) {
        if (!clip) continue;
        const source = c.createBufferSource();
        source.buffer = clip;
        source.connect(c.destination);
        source.start(at);
        sources.push(source);
        at += clip.duration + gapMs / 1000;
    }
    return true;
}

/** Rings for a judge: three rising notes, twice, loud enough for a hall. No clip to fetch first. */
export function ring() {
    const c = context();
    if (!c || c.state !== "running") return false;
    [0, 0.16, 0.32, 0.8, 0.96, 1.12].forEach((at, i) => {
        const start = c.currentTime + at;
        const note = c.createOscillator();
        const volume = c.createGain();
        note.type = "triangle";
        note.frequency.value = [784, 988, 1319][i % 3];
        volume.gain.setValueAtTime(0.0001, start);
        volume.gain.exponentialRampToValueAtTime(0.8, start + 0.02);
        volume.gain.exponentialRampToValueAtTime(0.0001, start + 0.3);
        note.connect(volume).connect(c.destination);
        note.start(start);
        note.stop(start + 0.32);
    });
    return true;
}

export function stop() {
    token++;
    for (const s of sources) {
        try { s.stop(); } catch { }
    }
    sources = [];
}
