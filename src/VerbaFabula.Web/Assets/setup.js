import { applyLocale, fetchLocale } from "./locale.js";

// Keep the pairing identifier in the browser. The HTTP listener never receives it.
if (/^#pair=[0-9a-f]{12}$/i.test(location.hash)) {
    for (const link of document.querySelectorAll("a.continue")) link.hash = location.hash;
}

async function updateLocale() {
    try {
        const locale = await fetchLocale("locale");
        if (!locale) return;
        applyLocale(locale);
    } catch {
        // The last rendered guide remains usable while the PC is unreachable.
    }
    setTimeout(updateLocale, 3000);
}

setTimeout(updateLocale, 3000);
