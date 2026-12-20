// Links marked data-share save through the phone's share sheet (Save Image, Save to Files…) where it can.
// A home-screen web app on iPhone ignores <a download> for blob: and data: links, so those saved nothing.
// Elsewhere (a computer, or a browser that can't share files) the link downloads as before.

(() => {
    const cache = new Map(); // href -> File, read ahead on touch so the share sheet opens straight from the tap

    const standalone = () => matchMedia("(display-mode: standalone)").matches || navigator.standalone === true;
    const wanted = () => !!navigator.canShare && (standalone() || matchMedia("(pointer: coarse)").matches);

    function fromData(href, name) {
        const comma = href.indexOf(",");
        const head = href.slice(5, comma);
        const type = head.split(";")[0] || "text/plain";
        const body = head.includes(";base64")
            ? Uint8Array.from(atob(href.slice(comma + 1)), c => c.charCodeAt(0))
            : decodeURIComponent(href.slice(comma + 1));
        return new File([body], name, { type });
    }

    async function read(link) {
        const href = link.href, name = link.getAttribute("download") || "download";
        const key = href + "\n" + name;
        if (cache.has(key)) return cache.get(key);
        let file;
        if (href.startsWith("data:")) file = fromData(href, name);
        else {
            const blob = await (await fetch(href)).blob();
            file = new File([blob], name, { type: blob.type });
        }
        if (cache.size > 8) cache.clear();
        cache.set(key, file);
        return file;
    }

    const linkOf = event => event.target instanceof Element ? event.target.closest("a[data-share][download]") : null;

    document.addEventListener("pointerdown", event => {
        const link = linkOf(event);
        if (link && wanted()) read(link).catch(() => { });
    }, true);

    document.addEventListener("click", async event => {
        const link = linkOf(event);
        if (!link || link.dataset.shareFallback || !wanted()) return;
        event.preventDefault();
        let file;
        try {
            file = await read(link);
        } catch {
            return download(link);
        }
        if (!navigator.canShare({ files: [file] })) return download(link);
        try {
            await navigator.share({ files: [file] });
        } catch (e) {
            if (e?.name !== "AbortError") download(link);
        }
    }, true);

    function download(link) {
        link.dataset.shareFallback = "1";
        try { link.click(); } finally { delete link.dataset.shareFallback; }
    }
})();
