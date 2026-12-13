import test from "node:test";
import assert from "node:assert/strict";

// Small DOM doubles for the native ES modules. No browser storage, timers or network.
class Element {
    constructor(nodeName, ...children) {
        this.nodeName = nodeName;
        this.parts = new Map();
        this.classList = { toggle() {} };
        this.childNodes = [];
        this.append(...children);
    }
    get firstChild() { return this.childNodes[0]; }
    get isContentEditable() { return this.contentEditable === "true"; }
    hasChildNodes() { return this.childNodes.length > 0; }
    append(...children) {
        for (const child of children) {
            if (child.nodeName === "fragment") { this.append(...child.childNodes); continue; }
            if (this.childNodes.length) this.childNodes.at(-1).nextSibling = child;
            child.parentNode = this;
            this.childNodes.push(child);
        }
    }
    replaceChildren(...children) { this.childNodes = []; this.append(...children); }
    querySelector(selector) {
        if (!this.parts.has(selector)) this.parts.set(selector, new Element(selector));
        return this.parts.get(selector);
    }
    querySelectorAll(selector) {
        return selector === "button" ? [new Element("BUTTON"), new Element("BUTTON")] : [];
    }
    setAttribute() {}
    addEventListener() {}
    showModal() { this.open = true; }
}
const text = data => ({ nodeType: 3, data });
const dom = globalThis.document = new Element("document");
dom.getElementById = id => dom.querySelector("#" + id);
dom.createDocumentFragment = () => new Element("fragment");
dom.createTextNode = text;
dom.createElement = tag => new Element(tag.toUpperCase());
globalThis.Node = { TEXT_NODE: 3 };
globalThis.setInterval = () => {};
const editor = dom.querySelector("#editor");
const status = dom.querySelector("#noteStatus");
status.parentElement = new Element("footer");
const retry = dom.querySelector("#retryNotes");
const { notesEditor } = await import("../../src/VerbaFabula.Web/Assets/notes.js");

const documentOf = value => [{ list: null, runs: [{ text: value, bold: false, italic: false, underline: false }] }];
function fixture() {
    const calls = [];
    const remote = { document: documentOf("Originale"), sequence: 0, revision: 0,
        leaseId: "L1", editing: true, pending: false, error: false };
    const errors = new Set();
    const notes = notesEditor(async (path, body) => {
        const action = path.slice(6);
        calls.push({ action, ...body });
        if (errors.has(action)) throw new Error("Connessione interrotta");
        if (action === "update") Object.assign(remote, { document: body.document, sequence: body.sequence, pending: true });
        return { ...remote };
    });
    notes.reset("partita");
    return { calls, remote, errors, notes };
}
function write(value) {
    editor.replaceChildren(text(value));
    editor.oninput();
}

test("un conflitto libera l’esclusiva ricevuta senza rinnovarla o sostituire la bozza", async () => {
    for (const failedRelease of [false, true]) {
        const { notes, remote, calls, errors } = fixture();
        await notes.open();
        write("Bozza");
        errors.add("update");
        assert.equal(await notes.release(), false);
        assert.equal(editor.isContentEditable, false);
        assert.equal(retry.hidden, false);
        errors.clear();
        if (failedRelease) errors.add("release");
        remote.leaseId = "L2";
        await Promise.all([notes.resume(), notes.resume()]);
        notes.refresh({ inUse: false, revision: 2 });
        assert.equal(await notes.release(), false);
        assert.deepEqual(calls.map(c => c.action), ["open", "update", "open", "release"]);
        assert.equal(calls.at(-1).leaseId, "L2");
        assert.equal(editor.firstChild.data, "Bozza");
        assert.match(status.textContent, /bozza/);
        globalThis.confirm = () => false;
        await retry.onclick();
        assert.equal(calls.length, 4);
        globalThis.confirm = () => true;
        errors.add("open");
        await retry.onclick();
        await notes.resume();
        assert.equal(calls.length, 5);
        assert.equal(editor.firstChild.data, "Bozza");
        errors.clear();
        await retry.onclick();
        assert.equal(editor.firstChild.firstChild.data, "Originale");
    }
});

test("risposta perduta dopo update ricevuto e nessuna duplicazione", async () => {
    const { notes, calls, remote, errors } = fixture();
    await notes.open();
    write("Bozza");
    errors.add("update");
    assert.equal(await notes.flush(), false);
    Object.assign(remote, { document: documentOf("Bozza"), sequence: 1 });
    await notes.resume();
    assert.equal(editor.isContentEditable, true);
    assert.deepEqual(calls.map(c => c.action), ["open", "update", "open"]);
});

test("rilascio fallito e documento RTF precedente durante i tentativi del PC", async () => {
    const { notes, remote, calls } = fixture();
    await notes.open();
    write("Bozza");
    remote.error = true;
    assert.equal(await notes.release(), false);
    assert.equal(retry.hidden, false);
    Object.assign(remote, { editing: false, leaseId: null, document: documentOf("Vecchio") });
    notes.refresh({ revision: 1, inUse: true });
    await notes.resume();
    await notes.open();
    assert.equal(editor.firstChild.data, "Bozza");
    assert.equal(editor.isContentEditable, false);
    assert.equal(retry.hidden, false);
    assert.equal(await notes.release(), false);
    assert.equal(calls.filter(c => c.action === "release").length, 1);
    Object.assign(remote, { editing: true, pending: false, error: false, leaseId: "L2", document: documentOf("Bozza") });
    await retry.onclick();
    assert.equal(editor.isContentEditable, true);
    assert.equal(retry.hidden, true);
});

test("disconnessione, ripresa sulla stessa esclusiva e cambio di campagna", async () => {
    const { notes, calls } = fixture();
    await notes.open();
    write("Da inviare");
    notes.disconnect();
    assert.equal(editor.isContentEditable, false);
    await notes.resume();
    assert.equal(calls.at(-1).action, "update");
    assert.equal(calls.at(-1).leaseId, "L1");
    assert.equal(editor.isContentEditable, true);
    write("Da recuperare");
    notes.reset("nuova");
    const recovery = dom.querySelector("#recovery");
    assert.equal(recovery.open, true);
    assert.equal(recovery.querySelector("article").firstChild.data, "Da recuperare");
    assert.equal(editor.childNodes.length, 0);
});

test("a capo inline, segnaposto di paragrafo e lista", async () => {
    const { notes, calls } = fixture();
    await notes.open();
    const br = () => new Element("BR");
    editor.replaceChildren(new Element("DIV", new Element("B", new Element("I", text("Uno"), br())),
        text("due"), br()), new Element("P", new Element("U", br())),
        new Element("UL", new Element("LI", text("Tre"), br(), br())));
    editor.oninput();
    await notes.flush();
    const paragraphs = calls[1].document;
    assert.deepEqual(paragraphs.map(p => p.runs.map(r => r.text).join("")), ["Uno\ndue", "", "Tre\n"]);
    assert.equal(paragraphs[0].runs[1].bold && paragraphs[0].runs[1].italic, true);
    assert.equal(paragraphs[2].list, "bullet");
});

test("chat con trim e modifica della bozza dopo l’invio", async () => {
    globalThis.ResizeObserver = class { observe() {} };
    dom.getElementById("chatTemplate").content = { cloneNode: () => new Element("fragment") };
    const { conversation } = await import("../../src/VerbaFabula.Web/Assets/reading.js");
    for (const id of ["act", "advise"]) {
        const panel = dom.getElementById(id);
        const input = panel.querySelector("textarea");
        input.form = {};
        input.value = "  Uno\ndue  ";
        let recorded;
        const chat = conversation(id, (message, callback) => {
            assert.equal(message, "Uno\ndue");
            recorded = callback;
        });
        chat.enable(true, true);
        input.form.onsubmit({ preventDefault() {} });
        input.value += " ";
        recorded();
        assert.equal(input.value, "  Uno\ndue   ");
        input.form.onsubmit({ preventDefault() {} });
        recorded();
        assert.equal(input.value, "");
    }
});
