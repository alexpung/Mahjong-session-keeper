// Draws the pictures behind the tournament's big screen (css/screens.css) into wwwroot/img/screens.
// Run: node tools/screens/make-backgrounds.mjs   (the same drawings every time)
import { fileURLToPath } from "node:url";
import fs from "node:fs";
import path from "node:path";

const out = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../../src/MahjongSessionKeeper.App/wwwroot/img/screens");
fs.mkdirSync(out, { recursive: true });

const n = v => +v.toFixed(1);
const save = (name, w, h, body) => fs.writeFileSync(path.join(out, name + ".svg"), `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}">${body}</svg>\n`);

/** Numbers that look random and never change. */
function random(seed) {
    return () => {
        seed = (seed + 0x6d2b79f5) | 0;
        let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
        t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
        return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
}

// ---- Clouds, as on lacquer: puffs that curl inwards on a flat base with trailing ends ----

/** A curl from the edge of a puff to its middle. */
function curl(x, y, r, turn, from) {
    const points = [];
    for (let i = 0; i <= 26; i++) {
        const a = from + turn * i * .36, d = r * (1 - i / 31);
        points.push(`${n(x + Math.cos(a) * d)} ${n(y + Math.sin(a) * d)}`);
    }
    return "M" + points.join("L");
}

const PUFFS = [[-92, -20, 30, 1], [-42, -48, 44, 1], [34, -40, 52, -1], [98, -20, 32, -1]];

function cloud(x, y, scale, { fill, stroke, width = 4, opacity = 1, flip = false }) {
    const base = `M-210 10C-170 -2 -140 8 -118 8H124C150 8 176 -4 226 12C180 14 160 26 120 26H-60C-100 26 -150 24 -210 10Z`;
    const puffs = PUFFS.map(([px, py, r]) => `<circle cx="${px}" cy="${py}" r="${r}"/>`).join("");
    const curls = PUFFS.map(([px, py, r, turn]) => `<path d="${curl(px, py, r - 1, turn, turn > 0 ? Math.PI * .75 : Math.PI * .25)}"/>`).join("");
    return `<g transform="translate(${x} ${y}) scale(${flip ? -scale : scale} ${scale})" opacity="${opacity}">
<g fill="${fill}" stroke="none">${puffs}<path d="M-110 -20H115V12H-110Z"/><path d="${base}"/></g>
<g fill="none" stroke="${stroke}" stroke-width="${width}" stroke-linecap="round" stroke-linejoin="round">${curls}<path d="${base}"/></g></g>`;
}

// Dark red: a repeating pattern of fine gold clouds.
{
    const c = { fill: "none", stroke: "#e8b84a", width: 3.2 };
    save("red", 640, 400, `<g opacity=".13">${cloud(160, 120, .62, c)}${cloud(480, 320, .62, { ...c, flip: true })}</g>`);
}

// Gold clouds: banks of them along the top and the bottom, darker where the text is.
{
    const next = random(8), bank = [];
    const row = (y, scale, opacity, step, shift) => {
        for (let x = shift; x < 2100; x += step * (.85 + next() * .3))
            bank.push(cloud(n(x), n(y + next() * 26), n(scale * 10 * (.9 + next() * .25)) / 10, { fill: "url(#g)", stroke: "#f6d98a", width: 2.6, opacity, flip: next() < .5 }));
    };
    row(1000, .8, .24, 400, 60);
    row(1050, 1, .38, 430, -60);
    row(1095, 1.2, .55, 470, 120);
    const top = [cloud(1650, 60, 1.1, { fill: "url(#g)", stroke: "#f6d98a", width: 2.6, opacity: .4 }), cloud(1890, 130, .85, { fill: "url(#g)", stroke: "#f6d98a", width: 2.6, opacity: .3, flip: true }),
        cloud(1130, 10, .8, { fill: "url(#g)", stroke: "#f6d98a", width: 2.6, opacity: .22 })];
    save("gold", 1920, 1080, `<defs><linearGradient id="g" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#8a6420"/><stop offset="1" stop-color="#2a1c08"/></linearGradient></defs>${top.join("")}${bank.join("")}`);
}

// ---- Ink wash: ridges that fade into mist, the far ones lighter ----
{
    const next = random(21);
    /** A ridge from peaks: rough lines between them, rougher close up. */
    const ridge = (peaks, rough) => {
        let line = peaks;
        for (let pass = 0; pass < 6; pass++, rough *= .52) {
            const finer = [line[0]];
            for (let i = 1; i < line.length; i++) {
                const [a, b] = [line[i - 1], line[i]];
                finer.push([(a[0] + b[0]) / 2, (a[1] + b[1]) / 2 + (next() - .5) * rough], b);
            }
            line = finer;
        }
        return `M-20 1100L${line.map(p => `${n(p[0])} ${n(p[1])}`).join("L")}L1940 1100Z`;
    };
    const layers = [
        ["#6d7376", .34, 620, 60, [[-20, 560], [180, 430], [330, 520], [520, 330], [640, 450], [860, 560], [1120, 470], [1300, 300], [1420, 210], [1540, 360], [1700, 290], [1940, 470]]],
        ["#565c60", .5, 760, 80, [[-20, 520], [130, 440], [300, 640], [560, 730], [820, 640], [1010, 720], [1240, 600], [1480, 480], [1620, 400], [1780, 560], [1940, 520]]],
        ["#3d4246", .7, 900, 90, [[-20, 760], [220, 620], [380, 700], [600, 860], [900, 830], [1200, 880], [1460, 740], [1700, 650], [1940, 740]]],
        ["#23272a", .95, 1080, 80, [[-20, 900], [260, 850], [520, 960], [900, 1000], [1300, 985], [1600, 900], [1940, 850]]],
    ];
    const defs = layers.map(([colour, strength, foot, , peaks], i) => {
        const top = Math.min(...peaks.map(p => p[1])) - 30;
        return `<linearGradient id="i${i}" gradientUnits="userSpaceOnUse" x1="0" x2="0" y1="${top}" y2="${foot}"><stop offset="0" stop-color="${colour}" stop-opacity="${strength}"/><stop offset="1" stop-color="${colour}" stop-opacity="${i === 3 ? strength : .03}"/></linearGradient>`;
    }).join("");
    const birds = [[1040, 250, 1], [1100, 222, .8], [1010, 205, .65]].map(([x, y, s]) => `<path d="M${n(x - 20 * s)} ${n(y - 8 * s)}Q${n(x - 8 * s)} ${n(y - 10 * s)} ${x} ${y}Q${n(x + 9 * s)} ${n(y - 12 * s)} ${n(x + 22 * s)} ${n(y - 7 * s)}"/>`).join("");
    save("ink", 1920, 1080, `<defs>${defs}<radialGradient id="m"><stop offset="0" stop-color="#d8d4c8" stop-opacity=".3"/><stop offset=".93" stop-color="#d8d4c8" stop-opacity=".22"/><stop offset="1" stop-color="#d8d4c8" stop-opacity="0"/></radialGradient></defs>
<circle cx="1010" cy="330" r="96" fill="url(#m)"/>${layers.map(([, , , rough, peaks], i) => `<path d="${ridge(peaks, rough)}" fill="url(#i${i})"/>`).join("")}<g fill="none" stroke="#9aa0a2" stroke-opacity=".5" stroke-width="3" stroke-linecap="round">${birds}</g>`);
}

// ---- Mahjong tiles: outlines, a face on each, on a repeating pattern ----
{
    const dot = (x, y, r) => `<circle cx="${x}" cy="${y}" r="${r}"/><circle cx="${x}" cy="${y}" r="${n(r * .4)}"/>`;
    const stick = (x, y, h = 34) => `<rect x="${x - 5}" y="${y - h / 2}" width="10" height="${h}" rx="5"/><path d="M${x - 5} ${y}H${x + 5}"/>`;
    const faces = [
        dot(0, 0, 32) + `<circle r="22"/>`,
        dot(-20, -34, 13) + dot(20, -34, 13) + dot(0, 0, 13) + dot(-20, 34, 13) + dot(20, 34, 13),
        stick(0, -26, 40) + stick(-20, 26, 40) + stick(20, 26, 40),
        `<rect x="-28" y="-44" width="56" height="88" rx="5"/><rect x="-20" y="-36" width="40" height="72" rx="3"/>`,
        [-38, 0, 38].map(y => [-22, 0, 22].map(x => dot(x, y, 10)).join("")).join(""),
        [-26, 26].map(y => [-22, 0, 22].map(x => stick(x, y, 42)).join("")).join(""),
    ];
    const tile = (x, y, turn, face) => `<g transform="translate(${x} ${y}) rotate(${turn})"><rect x="-46" y="-62" width="92" height="124" rx="13"/><path d="M-40 60Q-36 72 -26 72H34Q56 72 56 50V-46Q56 -56 46 -58"/>${faces[face]}</g>`;
    save("tiles", 720, 480, `<g fill="none" stroke="#bfe6e2" stroke-opacity=".085" stroke-width="3">${[[120, 120, -14, 0], [360, 120, 10, 2], [600, 120, -6, 3], [120, 360, 12, 5], [360, 360, -10, 1], [600, 360, 16, 4]].map(t => tile(...t)).join("")}</g>`);
}
