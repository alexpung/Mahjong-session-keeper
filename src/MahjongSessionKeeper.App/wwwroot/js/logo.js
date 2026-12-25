// Makes the organizer's logo small enough to send (TournamentLogo.MaxBytes), on this phone.

const WIDTH = 640, HEIGHT = 240;

/** The picture chosen in an <input type="file"> as a data: URL of at most `most` bytes; null when it can't be read. */
export async function read(input, most) {
    const file = input.files?.[0];
    input.value = ""; // so that the same file can be chosen again
    if (!file) return null;
    const url = URL.createObjectURL(file);
    try {
        const image = new Image();
        image.src = url;
        await image.decode();
        return shrink(image, most, file.type === "image/svg+xml");
    } catch {
        return null;
    } finally {
        URL.revokeObjectURL(url);
    }
}

function shrink(image, most, vector) {
    // An SVG may not say how big it is.
    const width = image.naturalWidth || WIDTH, height = image.naturalHeight || HEIGHT;
    const fit = Math.min(WIDTH / width, HEIGHT / height, vector ? Infinity : 1);
    let look = null;
    for (const less of [1, .8, .65, .5, .4, .3, .2]) {
        const w = Math.max(1, Math.round(width * fit * less)), h = Math.max(1, Math.round(height * fit * less));
        const canvas = document.createElement("canvas");
        [canvas.width, canvas.height] = [w, h];
        let context = canvas.getContext("2d");
        context.imageSmoothingQuality = "high";
        context.drawImage(image, 0, 0, w, h);
        look ??= inspect(context.getImageData(0, 0, w, h).data);
        if (look.dark) {
            // Dark lettering without a ground of its own can't be seen on the big screen: it gets a white one.
            const edge = Math.round(h * .1);
            [canvas.width, canvas.height] = [w + 2 * edge, h + 2 * edge];
            context.fillStyle = "#fff";
            context.fillRect(0, 0, canvas.width, canvas.height);
            context.imageSmoothingQuality = "high";
            context.drawImage(image, edge, edge, w, h);
        }
        // Browsers without WebP give a PNG for it.
        const kinds = [["image/png"], ["image/webp", .88]];
        if (look.dark || !look.clear) kinds.push(["image/jpeg", .88]);
        for (const [type, quality] of kinds) {
            const data = canvas.toDataURL(type, quality);
            const text = data.slice(data.indexOf(",") + 1);
            if (text.length / 4 * 3 <= most) return data;
        }
    }
    return null;
}

/** Whether one can see through parts of it, and whether what is left is mostly dark. */
function inspect(pixels) {
    let seen = 0, dark = 0, through = 0;
    for (let i = 0; i < pixels.length; i += 4) {
        if (pixels[i + 3] < 128) { through++; continue; }
        seen++;
        if (.2126 * pixels[i] + .7152 * pixels[i + 1] + .0722 * pixels[i + 2] < 80) dark++;
    }
    const clear = through > pixels.length / 4 * .02;
    return { clear, dark: clear && dark > seen * .3 };
}
