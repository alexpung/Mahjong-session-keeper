// Draws the app's icon, the 1-sou (bird) mahjong tile, and writes every size of it into wwwroot.
// Run: node tools/icons/make-icons.mjs   (needs Playwright's Chromium)
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";
import fs from "node:fs";
import path from "node:path";

const { chromium } = createRequire(import.meta.url)("playwright");
const out = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../../src/MahjongSessionKeeper.App/wwwroot");

const INK = "#0f3d2a", IVORY = "#fffaea", RED = "#cf2e27", BLUE = "#1d5fa8", GOLD = "#f2b632";

// A tail feather pointing up from (0,0), `len` long and `w` wide.
const feather = (angle, len, w, fill, eye) => `<g transform="translate(262 346) rotate(${angle})">
  <path d="M0 0C${-w * .3} ${-len * .35} ${-w * .62} ${-len * .6} ${-w * .5} ${-len + w * .42}A${w * .5} ${w * .5} 0 0 1 ${w * .5} ${-len + w * .42}C${w * .62} ${-len * .6} ${w * .3} ${-len * .35} 0 0Z" fill="${fill}" stroke="${IVORY}" stroke-width="5"/>
  ${eye(-len + w * .47)}</g>`;

function bird(small) {
    const eye = small
        ? y => `<circle cy="${y}" r="23" fill="${GOLD}"/>`
        : y => `<circle cy="${y}" r="21" fill="${GOLD}"/><circle cy="${y + 2}" r="14.5" fill="${BLUE}"/><circle cy="${y + 4}" r="6.5" fill="${RED}"/>`;
    // The outer feathers are shorter, so that the fan stays on the tile.
    const fan = (n, spread, len, w, fill, e) => Array.from({ length: n }, (_, i) => -spread + 2 * spread * i / (n - 1))
        .sort((a, b) => Math.abs(b) - Math.abs(a)).map(a => feather(a, len * (1 - .27 * (a / spread) ** 2), w, fill, e)).join("");
    const tail = small
        ? fan(5, 74, 290, 112, "#118048", eye)
        : fan(8, 75, 286, 72, "#0b6b3a", eye) + fan(7, 66, 190, 56, "#23a05a", y => `<circle cy="${y}" r="10" fill="${GOLD}"/>`);
    const legs = `<g fill="none" stroke="${RED}" stroke-width="${small ? 20 : 11}" stroke-linecap="round" stroke-linejoin="round">${small
        ? `<path d="M238 400V452M292 400V452"/>`
        : `<path d="M240 405V446M214 456L240 444L264 456M240 444V460M290 405V446M264 456L290 444L316 456M290 444V460"/>`}</g>`;
    // Head and neck to the left, breast, and a short tail to the right.
    const body = `<path d="M196 176C230 168 256 190 254 224C252 254 262 268 292 284C326 302 350 326 372 368C350 372 344 374 334 386C312 414 268 424 232 410C190 394 172 350 184 304C190 278 200 262 198 240C176 244 160 232 158 212C157 192 172 180 196 176Z" fill="${RED}" stroke="${IVORY}" stroke-width="${small ? 16 : 10}" stroke-linejoin="round" paint-order="stroke"/>`;
    const beak = `<path d="M164 194L${small ? 108 : 118} 218L166 228Z" fill="${GOLD}" stroke="${IVORY}" stroke-width="${small ? 10 : 6}" stroke-linejoin="round" paint-order="stroke"/>`;
    const face = `<circle cx="197" cy="206" r="${small ? 15 : 12}" fill="#fff"/><circle cx="194" cy="206" r="${small ? 9 : 6.5}" fill="${INK}"/>`;
    const crest = small ? "" : `<g stroke="${IVORY}" stroke-width="13" stroke-linecap="round"><path d="M200 180L178 138M207 178L204 128M214 180L230 138"/></g>
        <g stroke="${RED}" stroke-width="6" stroke-linecap="round"><path d="M200 182L178 138M207 180L204 128M214 182L230 138"/></g>
        <g fill="${BLUE}" stroke="${IVORY}" stroke-width="3.5"><circle cx="178" cy="136" r="10"/><circle cx="204" cy="126" r="10"/><circle cx="230" cy="136" r="10"/></g>`;
    const wing = small ? "" : `<path d="M226 318C262 304 312 326 346 366C312 388 262 390 236 366C222 352 218 334 226 318Z" fill="${BLUE}" stroke="${IVORY}" stroke-width="5"/>
        <path d="M250 338C276 338 298 350 316 364M250 358C268 362 282 364 296 370" fill="none" stroke="${IVORY}" stroke-width="5" stroke-linecap="round"/>
        <path d="M206 262C214 268 224 270 234 266M200 284C212 292 226 294 240 288" fill="none" stroke="${GOLD}" stroke-width="6" stroke-linecap="round"/>`;
    return tail + legs + crest + beak + body + face + wing;
}

// The tile: ivory face on a green back, seen slightly from above.
const tile = small => `<defs>
    <linearGradient id="f" x2="0" y2="1"><stop stop-color="#fffef8"/><stop offset="1" stop-color="#f7edd2"/></linearGradient>
    <linearGradient id="b" x2="0" y2="1"><stop stop-color="#1f9a5b"/><stop offset="1" stop-color="#0c5a33"/></linearGradient></defs>
  <rect x="16" y="24" width="480" height="480" rx="84" fill="url(#b)"/>
  <rect x="16" y="24" width="480" height="454" rx="84" fill="#d9c99c"/>
  <rect x="16" y="8" width="480" height="456" rx="84" fill="url(#f)"${small ? "" : ` stroke="#e6d9b4" stroke-width="4"`}/>
  <g transform="translate(-6 -26)">${bird(small)}</g>`;

const svg = inner => `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512">${inner}</svg>\n`;
const plain = svg(tile(false));
const tiny = svg(tile(true));

// At 16 px a shrunk drawing turns blurry, so this one is set pixel by pixel.
const colours = { w: IVORY, s: "#d9c99c", e: "#128048", g: "#0b6b3a", r: RED, y: GOLD, b: BLUE, k: INK };
const mini = svg([
    ".wwwwwwwwwwwwww.",
    "wwwwwwggggwwwwww",
    "wwwggwgyygwggwww",
    "wwgyygggggggyygw",
    "wwggggrrggggggww",
    "wwwggrrrrgggggww",
    "wggwyykrrgggwggw",
    "gyygwrrrrgggggyg",
    "wgggwwrrrrrggggw",
    "wwwwwwrrrrrrrwww",
    "wwwwwwrrbbrrrrww",
    "wwwwwwwrrrrrwwww",
    "wwwwwwwwrwrwwwww",
    "wwwwwwwwwwwwwwww",
    "esssssssssssssse",
    ".eeeeeeeeeeeeee.",
].flatMap((row, y) => [...row].map((c, x) => colours[c]
    ? `<rect x="${x * 32}" y="${y * 32}" width="32" height="32" fill="${colours[c]}"/>` : "")).join(""));
// Phones cut home screen icons to their own shape, so the tile sits on the app's dark green with room around it.
const home = svg(`<rect width="512" height="512" fill="#0b2e20"/><g transform="translate(51 51) scale(.8)">${tile(false)}</g>`);

const browser = await chromium.launch();
const page = await browser.newPage();
async function png(source, size) {
    await page.setViewportSize({ width: size, height: size });
    await page.setContent(`<style>*{margin:0}svg{display:block;width:${size}px;height:${size}px}</style>${source}`);
    return page.screenshot({ omitBackground: true });
}

// favicon.ico: a small header, then one PNG per size.
const images = [];
for (const size of [16, 32, 48]) images.push({ size, data: await png(size === 16 ? mini : size === 32 ? tiny : plain, size) });
const head = Buffer.alloc(6 + 16 * images.length);
head.writeUInt16LE(1, 2);
head.writeUInt16LE(images.length, 4);
let offset = head.length;
images.forEach(({ size, data }, i) => {
    const at = 6 + 16 * i;
    head.writeUInt8(size, at);
    head.writeUInt8(size, at + 1);
    head.writeUInt16LE(1, at + 4);
    head.writeUInt16LE(32, at + 6);
    head.writeUInt32LE(data.length, at + 8);
    head.writeUInt32LE(offset, at + 12);
    offset += data.length;
});
fs.writeFileSync(path.join(out, "favicon.ico"), Buffer.concat([head, ...images.map(i => i.data)]));
fs.writeFileSync(path.join(out, "icon-192.png"), await png(home, 192));
fs.writeFileSync(path.join(out, "icon-512.png"), await png(home, 512));
await browser.close();
