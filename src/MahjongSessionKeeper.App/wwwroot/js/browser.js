// Small reads of the browser, without eval (the site's Content Security Policy forbids it).
export function language() {
    return navigator.language || '';
}
