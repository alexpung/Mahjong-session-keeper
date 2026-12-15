// Whether the page is out of sight (another tab, phone locked), so polling can rest.
export function isHidden() {
    return document.hidden === true;
}

// A screen big enough for the big-screen layout: a monitor, a TV or a laptop, not a phone.
export function isBigScreen() {
    return window.matchMedia("(min-width: 1100px) and (min-height: 600px)").matches;
}

// A phone, upright or sideways: too small for the big-screen layout.
export function isSmallScreen() {
    return window.matchMedia("(max-width: 700px), (max-height: 500px)").matches;
}
