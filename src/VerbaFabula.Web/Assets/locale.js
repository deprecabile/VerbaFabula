export let language = document.documentElement.lang;
let strings;
const edited = new WeakSet();
document.addEventListener("input", event => {
    if (event.target.hasAttribute("data-i18n-value")) edited.add(event.target);
});

export function text(key, fields = {}) {
    if (!strings || !Object.hasOwn(strings, key)) return "";
    return strings[key].replace(/\{([a-zA-Z]+)\}/g, (token, name) =>
        Object.hasOwn(fields, name) ? fields[name] : token);
}

export function message(code, fallback = "") {
    return { code, fallback };
}

export function messageText(value) {
    return value ? text(value.code) || value.fallback : "";
}

export async function fetchLocale(path) {
    const url = strings ? path + "?since=" + encodeURIComponent(language) : path;
    const response = await fetch(url, { signal: AbortSignal.timeout(6000), cache: "no-store" });
    if (!response.ok) return null;
    return response.json();
}

export function applyLocale(locale) {
    if (!locale?.text) return false;
    strings = locale.text;
    document.documentElement.lang = language = locale.uiLanguage;
    for (const element of document.querySelectorAll("[data-i18n]"))
        element.textContent = text(element.dataset.i18n);
    for (const attr of ["aria-label", "placeholder", "value"]) {
        const key = "data-i18n-" + attr;
        for (const element of document.querySelectorAll("[" + key + "]")) {
            const translated = text(element.getAttribute(key));
            if (attr === "value") {
                const pristine = !edited.has(element) && element.value === element.defaultValue;
                element.defaultValue = translated;
                if (pristine) element.value = translated;
            } else {
                element.setAttribute(attr, translated);
            }
        }
    }
    return true;
}
