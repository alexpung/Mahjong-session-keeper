// Whether the page is out of sight (another tab, phone locked), so polling can rest.
export function isHidden() {
    return document.hidden === true;
}
