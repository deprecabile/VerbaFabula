// Regenerate with Node.js built with full ICU. The game never needs Node or a network.
import { readFileSync, writeFileSync } from "node:fs";

const iso = JSON.parse(readFileSync(new URL("iso.json", import.meta.url), "utf8"));
const locales = JSON.parse(readFileSync(new URL("languages.json", import.meta.url), "utf8"))
    .map(code => [code, Intl.getCanonicalLocales(code)[0]]);
const unknown = {
    eng: "Unknown language",
    ita: "Lingua sconosciuta",
    spa: "Idioma desconocido",
    fra: "Langue inconnue",
    deu: "Unbekannte Sprache",
    tur: "Bilinmeyen dil",
    "zho-hans": "未知语言",
    jpn: "不明な言語"
};
const names = new Map();
function name(tag, language) {
    if (!names.has(tag))
        names.set(tag, new Intl.DisplayNames(tag, { type: "language", fallback: "none" }));
    return names.get(tag).of(language);
}

function code(tag) {
    const [primary, ...suffix] = tag.toLowerCase().split("-");
    return [iso[primary] || primary, ...suffix].join("-");
}

const tags = new Set(["zh-Hans", "zh-Hant", "pt-BR", "pt-PT", "es-419", "en-GB", "en-US", "sr-Latn", "sr-Cyrl", "und"]);
const letters = "abcdefghijklmnopqrstuvwxyz";
for (const a of letters)
    for (const b of letters)
        for (const c of ["", ...letters]) {
            const tag = a + b + c;
            if (["mul", "und", "zxx", "mis"].includes(tag) || !name("en", tag)) continue;
            const canonical = Intl.getCanonicalLocales(tag)[0];
            if (name("en", canonical)) tags.add(canonical);
        }

const languages = {};
for (const [key, tag] of [...tags].map(tag => [code(tag), tag]).sort(([a], [b]) => a.localeCompare(b, "en"))) {
    if (tag === "und") {
        languages[key] = { native: unknown.eng, ...unknown };
        continue;
    }
    // Some ICU editions label both Akan and Twi as Akan. Keep them distinguishable without showing tags.
    if (key === "twi") {
        languages[key] = { native: "Twi", ...Object.fromEntries(locales.map(([code]) => [code, "Twi"])) };
        continue;
    }
    const native = Intl.DisplayNames.supportedLocalesOf([tag]).length ? name(tag, tag) : null;
    const fallback = native || name("en", tag);
    languages[key] = { native: fallback };
    for (const [localeCode, locale] of locales) languages[key][localeCode] = name(locale, tag) || fallback;
}

writeFileSync(new URL("names.json", import.meta.url), JSON.stringify(languages, null, 2) + "\n");
console.log(Object.keys(languages).length, "CLDR", process.versions.cldr);
