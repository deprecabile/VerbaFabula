// Optional smoke test in a headless Chromium browser, using a synthetic campaign.
import { readFileSync } from "node:fs";
import { createServer } from "node:http";
import { execFile } from "node:child_process";
import { promisify } from "node:util";
import assert from "node:assert/strict";

const browser = process.argv[2];
if (!browser) throw Error("Indica il percorso dell’eseguibile di Chrome o Edge.");
const assets = new URL("../../src/VerbaFabula.Web/Assets/", import.meta.url);
const files = new Map();
for (const name of ["web.js", "notes.js", "updates.js", "reading.js", "app.css", "index.html"])
    files.set("/" + name, readFileSync(new URL(name, assets), "utf8"));
const palette = readFileSync(new URL("../../VerbaFabula.Desktop/Theme/Palette.xaml", assets), "utf8");
const colors = [...palette.matchAll(/x:Key="(\w+)"(?: Color="|>)(#[\da-fA-F]{6}\b|\{StaticResource \w+\})/g)];
files.set("/palette.css", ":root {" + colors.map(([, key, value]) =>
    "--" + key + ":" + value.replace(/\{StaticResource (\w+)\}/, "var(--$1)") + ";").join("") + "}");

function simulate() {
    window.confirm = () => true;
    window.step = 1;
    window.EventSource = class {
        constructor() { window.advance = () => this.onmessage({ data: ++window.step }); }
    };
    window.calls = [];
    window.fetch = async path => {
        calls.push(path);
        if (path === "/api/state" && window.step === 1) return Response.json({
            version: 1, idle: true, inMenu: true, canCreate: false, agentsAvailable: false,
            agentNotice: "Verifica il PATH.", catalog: { settings: [{ id: "demo", title: "Prova" }], campaigns: [] }
        });
        if (path === "/api/state" && window.step <= 3) return Response.json({
            version: window.step, idle: true, inMenu: true, canCreate: true, agentsAvailable: true,
            agentNotice: "VerbaFabula usa OpenAI Codex.", catalog: { settings: [{ id: "demo", title: "Prova" }], campaigns: [] }
        });
        if (path === "/api/state") return Response.json({
            version: window.step, idle: true, agentsAvailable: true, canPrepare: window.step === 4,
            canAct: window.step > 4, canAdvise: window.step > 4, canLeave: true, canClearAdvisor: true,
            campaign: { sessionId: "s", characterName: "Ada", turn: 8, gameChat: [], advisorChat: [],
                characterSections: [], journal: "", phase: "Playing" }
        });
        if (path === "/api/notes/open" && window.retrying) return Response.json({
            editing: false, leaseId: null, document: [], pending: true, error: true
        });
        if (path === "/api/notes/open") return Response.json({
            editing: true, leaseId: "l", sequence: 0, revision: 1, document: []
        });
        if (path === "/api/notes/update") return Response.json({ sequence: 1, pending: true });
        if (path === "/api/notes/release") {
            window.retrying = true;
            return Response.json({ pending: true, error: true, status: "Errore disco" });
        }
        throw Error(path);
    };
}
files.set("/index.html", files.get("/index.html").replace("<head>", "<head><script>(" + simulate + ")()</script>"));

async function exercise() {
    const frame = document.querySelector("iframe");
    const doc = frame.contentDocument;
    const find = selector => doc.querySelector(selector);
    const delay = () => new Promise(resolve => setTimeout(resolve, 50));
    const check = (condition, name) => { if (!condition) throw Error(name); };
    const measurements = [];
    try {
        for (let i = 0; i < 20 && find("#catalog").hidden; i++) await delay();
        check(!find("#agentNotice").hidden && find("#agentNotice").textContent.includes("PATH") &&
            find("#start").disabled, "creazione senza CLI");
        check(find("#dismissAgentNotice").hidden, "avviso obbligatorio chiudibile");
        frame.contentWindow.advance();
        await delay();
        check(!find("#dismissAgentNotice").hidden && !find("#start").disabled, "ripiego temporaneo");
        find("#dismissAgentNotice").click();
        frame.contentWindow.advance();
        await delay();
        check(find("#agentNotice").hidden, "avviso chiuso riproposto");
        frame.contentWindow.advance();
        await delay();
        check(!find("#game").hidden && find("#agentNotice").hidden && !find("#prepare").hidden &&
            find("#status").textContent.includes("Preparazione interrotta"), "ripresa della preparazione");
        frame.contentWindow.advance();
        await delay();
        check(find("#prepare").hidden && find("#progress").hidden, "ripresa completata");
        for (const [width, height] of [[568, 320], [640, 360], [844, 390], [390, 844]]) {
            frame.width = width;
            frame.height = height;
            await delay();
            for (const view of ["act", "advise"]) {
                find("[data-view=" + view + "]").click();
                const panel = find("#" + view);
                const input = panel.querySelector("textarea");
                const tools = panel.querySelector(".tools");
                const compose = panel.querySelector(".compose");
                const style = element => frame.contentWindow.getComputedStyle(element);
                const landscape = width > height;
                check(input.clientWidth >= width * 0.45, "campo troppo stretto " + width + " " + view);
                check(doc.documentElement.scrollWidth <= width, "overflow " + width);
                check((style(tools.querySelector("h2")).display === "none") === landscape, "titolo " + width);
                if (landscape) check(tools.offsetTop === compose.offsetTop && style(tools).borderTopWidth === "1px" &&
                    style(tools).borderTop === style(compose).borderTop &&
                    style(tools).backgroundColor === style(panel).backgroundColor &&
                    style(tools).backgroundColor === style(compose).backgroundColor, "bordi e sfondo " + width);
                for (const b of panel.querySelectorAll("button:not([hidden])")) {
                    if (b.closest("[hidden]")) continue;
                    check(b.offsetWidth >= 48 && b.offsetHeight >= 48, "pulsante " + b.className + " " + width);
                }
                measurements.push(width + " " + view + " " + input.clientWidth + "px");
                const search = panel.querySelector(".find");
                search.click();
                check(panel.querySelector(".lookup input").clientWidth > 100, "ricerca " + width);
                check((compose.offsetWidth === 0) === landscape, "ricerca e invio " + width);
                search.click();
                if (landscape) {
                    input.focus();
                    frame.height = 132;
                    await delay();
                    check(input.offsetHeight > 0 && input.getBoundingClientRect().bottom <= 132, "tastiera " + width);
                    frame.height = height;
                    input.blur();
                    await delay();
                }
            }
        }
        frame.width = 1200;
        frame.height = 720;
        // The media-query change event can follow the first layout at tablet width.
        for (let i = 0; i < 20 && !find("#game").classList.contains("twoPanels"); i++) await delay();
        check(find("#act").offsetWidth > 0 && find("#advise").offsetWidth > 0, "due pannelli su tablet");
        frame.width = 390;
        frame.height = 844;
        await delay();
        find("[data-view=notes]").click();
        await delay();
        const editor = find("#editor");
        check(editor.isContentEditable, "editor non disponibile");
        editor.textContent = "Bozza";
        editor.dispatchEvent(new Event("input"));
        find("#leave").click();
        await delay();
        check(!find("#retryNotes").hidden && editor.textContent === "Bozza" && !editor.isContentEditable, "bozza sostituita");
        check(frame.contentWindow.calls.filter(path => path === "/api/notes/open").length === 1 &&
            !frame.contentWindow.calls.includes("/api/campaigns/leave"), "riapertura dopo errore");
        const page = frame.contentWindow;
        page.dispatchEvent(new page.PageTransitionEvent("pagehide", { persisted: true }));
        page.dispatchEvent(new page.PageTransitionEvent("pageshow", { persisted: true }));
        await delay();
        check(!find("#retryNotes").hidden && editor.textContent === "Bozza" && !editor.isContentEditable,
            "bozza sostituita al ripristino della pagina");
        document.body.textContent = "OK " + measurements.join(", ") + ", uscita con errore disco";
    } catch (error) { document.body.textContent = "Errore " + error.message; }
}
files.set("/", '<body><iframe src="/index.html" width="568" height="320"></iframe><script>window.onload=' +
    exercise + "</script></body>");
const server = createServer((req, res) => {
    const content = files.get(req.url);
    if (!content) { res.writeHead(404).end(); return; }
    const type = req.url.endsWith(".js") ? "text/javascript" : req.url.endsWith(".css") ? "text/css" : "text/html";
    res.writeHead(200, { "Content-Type": type + "; charset=utf-8" }).end(content);
});
await new Promise(resolve => server.listen(0, "127.0.0.1", resolve));
try {
    const { stdout } = await promisify(execFile)(browser, ["--headless", "--disable-background-networking",
        "--dump-dom", "--virtual-time-budget=5000", "http://127.0.0.1:" + server.address().port + "/"],
        { windowsHide: true, timeout: 30000 });
    const output = stdout.match(/<body>([^<]*)/)?.[1];
    assert.match(output ?? "", /^OK /);
    console.log(output);
} finally {
    server.close();
}
