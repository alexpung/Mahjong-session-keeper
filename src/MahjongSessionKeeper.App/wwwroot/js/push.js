// Notifications for this phone (Web Push). sw.js shows them.

/** What this browser can do: "ready", "denied", "home" (an iPhone, once the app is on the home screen) or "none". */
export function state() {
    const iPhone = /iPhone|iPad|iPod/.test(navigator.userAgent) || (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);
    if (!("serviceWorker" in navigator) || !("PushManager" in window) || !("Notification" in window)) return iPhone ? "home" : "none";
    return Notification.permission === "denied" ? "denied" : "ready";
}

function details(subscription) {
    const { endpoint, keys } = subscription.toJSON();
    return { endpoint, p256dh: keys.p256dh, auth: keys.auth };
}

/** This phone's subscription, or null when it has none. */
export async function current() {
    if (state() !== "ready" || Notification.permission !== "granted") return null;
    const subscription = await (await navigator.serviceWorker.getRegistration())?.pushManager.getSubscription();
    return subscription ? details(subscription) : null;
}

/** Asks for leave, from a tap, and subscribes with the server's key; null when the answer is no. */
export async function subscribe(key) {
    // First: iPhones only ask while the tap is fresh.
    if (await Notification.requestPermission() !== "granted") return null;
    await navigator.serviceWorker.register("sw.js");
    const { pushManager } = await navigator.serviceWorker.ready;
    const options = { userVisibleOnly: true, applicationServerKey: key };
    try {
        return details(await pushManager.subscribe(options));
    } catch (err) {
        if (err?.name !== "InvalidStateError") throw err;
        // Subscribed with another server's key.
        await (await pushManager.getSubscription())?.unsubscribe();
        return details(await pushManager.subscribe(options));
    }
}
