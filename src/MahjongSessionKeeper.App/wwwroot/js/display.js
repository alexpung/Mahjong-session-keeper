// Full screen and keeping the screen awake for the big-screen display.
let wantAwake = false;
let lock = null;

async function requestLock() {
    try {
        lock = await navigator.wakeLock?.request("screen") ?? null;
    } catch {
        lock = null; // Not allowed (e.g. battery saver); the screen may dim.
    }
}

document.addEventListener("visibilitychange", () => {
    if (wantAwake && document.visibilityState === "visible") requestLock();
});

export async function keepAwake() {
    wantAwake = true;
    await requestLock();
}

export async function release() {
    wantAwake = false;
    await lock?.release().catch(() => { });
    lock = null;
}

export async function toggleFullscreen(element) {
    if (document.fullscreenElement || document.webkitFullscreenElement) {
        await (document.exitFullscreen?.() ?? document.webkitExitFullscreen?.());
    } else {
        await (element.requestFullscreen?.() ?? element.webkitRequestFullscreen?.());
    }
}
