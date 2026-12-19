// Cloudflare Turnstile: proof that a person's browser, not a script, is starting a cloud game.
// Loaded only when the server asks for it (a 428 answer to the first save of a game).
let loading = null;

function load() {
    if (window.turnstile) return Promise.resolve(window.turnstile);
    if (loading) return loading;
    loading = new Promise((resolve, reject) => {
        const script = document.createElement('script');
        script.src = 'https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit';
        script.async = true;
        script.onload = () => window.turnstile ? resolve(window.turnstile) : reject(new Error('Turnstile did not load'));
        script.onerror = () => { loading = null; reject(new Error('Turnstile did not load')); };
        document.head.appendChild(script);
    });
    return loading;
}

// A one-time token for siteKey. Usually there is nothing to see; when Cloudflare wants a click, the box
// shows at the bottom of the screen until it is done.
export async function getToken(siteKey) {
    const turnstile = await load();
    const box = document.createElement('div');
    box.className = 'turnstile-box';
    document.body.appendChild(box);
    try {
        return await new Promise((resolve, reject) => {
            turnstile.render(box, {
                sitekey: siteKey,
                appearance: 'interaction-only',
                callback: token => resolve(token),
                'error-callback': () => reject(new Error('Turnstile failed')),
                'timeout-callback': () => reject(new Error('Turnstile timed out')),
            });
            setTimeout(() => reject(new Error('Turnstile timed out')), 120000);
        });
    } finally {
        try { turnstile.remove(box); } catch { /* already gone */ }
        box.remove();
    }
}
