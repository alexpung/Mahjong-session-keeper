// Scrolls a section into view inside its scrolling panel (in-page "#id" links would change the page's address).
export function scrollToId(id) {
    document.getElementById(id)?.scrollIntoView({ behavior: "smooth", block: "start" });
}
