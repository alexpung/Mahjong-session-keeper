// Reads QR codes from the camera's <video>. The pictures stay on the phone.
import { start as startCamera, stop as stopCamera } from "./camera.js";

const EVERY_MS = 150;
const LARGEST = 960; // pixels: enough for a code across a hall, and quick to read
let scanning = 0; // the current scan's number, or that of one since stopped
let open = false;

// Tells `page` each text it reads, until the page takes one or stop() is called.
export async function start(video, page) {
    const mine = ++scanning;
    open = true;
    await startCamera(video);
    if (!open) stopCamera(video); // closed while the browser was asking for permission
    if (mine !== scanning) return;
    const read = await reader();
    let last = null;
    while (mine === scanning) {
        let text = null;
        if (video.readyState >= 2 && video.videoWidth > 0) {
            try {
                text = await read(video);
            } catch {
                // a frame that couldn't be read: the next one may be
            }
        }
        if (mine !== scanning) return;
        if (text && text !== last) {
            last = text;
            if (await page.invokeMethodAsync("Read", text)) return;
        }
        await new Promise(r => setTimeout(r, EVERY_MS));
    }
}

export function stop(video) {
    scanning++;
    open = false;
    stopCamera(video);
}

// The browser's own reader where there is one (Android), otherwise jsQR (iPhone, computers).
async function reader() {
    try {
        if ((await globalThis.BarcodeDetector?.getSupportedFormats())?.includes("qr_code")) {
            const detector = new BarcodeDetector({ formats: ["qr_code"] });
            return async video => (await detector.detect(video))[0]?.rawValue ?? null;
        }
    } catch {
        // there, but not working
    }
    if (!globalThis.jsQR) await import("../lib/jsqr/jsQR.js"); // puts itself on the window
    const canvas = document.createElement("canvas");
    const context = canvas.getContext("2d", { willReadFrequently: true });
    return video => {
        const scale = Math.min(1, LARGEST / Math.max(video.videoWidth, video.videoHeight));
        canvas.width = Math.round(video.videoWidth * scale);
        canvas.height = Math.round(video.videoHeight * scale);
        context.drawImage(video, 0, 0, canvas.width, canvas.height);
        const { data, width, height } = context.getImageData(0, 0, canvas.width, canvas.height);
        return globalThis.jsQR(data, width, height, { inversionAttempts: "dontInvert" })?.data || null;
    };
}
