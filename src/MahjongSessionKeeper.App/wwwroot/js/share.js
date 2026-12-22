// Sends a message through the phone's share menu, or copies it where there is none.
// Returns "shared", "copied", "cancelled" or "failed".
export async function share(text, url) {
    if (navigator.share) {
        try {
            await navigator.share({ text, url });
            return "shared";
        } catch (err) {
            if (err?.name === "AbortError") return "cancelled";
        }
    }
    try {
        await navigator.clipboard.writeText(`${text}\n${url}`);
        return "copied";
    } catch {
        return "failed";
    }
}
