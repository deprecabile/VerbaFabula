import { message, messageText, text } from "./locale.js";

const editor = document.querySelector("#editor");
const tools = [...document.querySelectorAll("[data-format]")];
const status = document.querySelector("#noteStatus");
const retry = document.querySelector("#retryNotes");

function render(paragraphs) {
    const fragment = document.createDocumentFragment();
    let list;
    for (const paragraph of paragraphs) {
        const kind = paragraph.list === "bullet" ? "ul" : paragraph.list === "number" ? "ol" : null;
        if (!kind) list = null;
        else if (list?.localName !== kind) {
            list = document.createElement(kind);
            fragment.append(list);
        }
        const line = document.createElement(kind ? "li" : "div");
        (list ?? fragment).append(line);
        for (const run of paragraph.runs) {
            if (!run.text) continue;
            let node = document.createTextNode(run.text);
            for (const [tag, enabled] of [["b", run.bold], ["i", run.italic], ["u", run.underline]]) {
                if (!enabled) continue;
                const parent = document.createElement(tag);
                parent.append(node);
                node = parent;
            }
            line.append(node);
        }
        if (!line.hasChildNodes()) line.append(document.createElement("br"));
    }
    editor.replaceChildren(fragment);
}

// The editable DOM is never serialized as HTML. Only paragraphs and styled
// text runs cross the network, including when Android wraps text in <div>s.
function capture() {
    const paragraphs = [];
    let current;
    function begin(list = null) {
        current = { list, runs: [] };
        paragraphs.push(current);
    }
    function visit(node, bold = false, italic = false, underline = false) {
        const tag = node.nodeName;
        if (node.nodeType === Node.TEXT_NODE || tag === "BR") {
            if (!current) begin();
            // A sentinel is last in the whole block, not just inside an inline style.
            if (tag === "BR") {
                let end = node;
                while (!end.nextSibling && end.parentNode !== editor &&
                    !["DIV", "P", "LI"].includes(end.parentNode.nodeName)) end = end.parentNode;
                if (!end.nextSibling) return;
            }
            current.runs.push({ text: tag === "BR" ? "\n" : node.data, bold, italic, underline });
            return;
        }
        // Chrome wraps a newly formatted list inside its old paragraph.
        const wrapper = ["UL", "OL"].includes(node.firstChild?.nodeName);
        const block = ["DIV", "P", "LI"].includes(tag) && !wrapper;
        if (block) {
            const list = node.parentNode.nodeName;
            begin(list === "UL" ? "bullet" : list === "OL" ? "number" : null);
        }
        for (const child of node.childNodes) {
            visit(child, bold || tag === "B" || tag === "STRONG",
                italic || tag === "I" || tag === "EM", underline || tag === "U");
        }
        if (block) current = null;
    }
    for (const node of editor.childNodes) visit(node);
    return paragraphs;
}

let displayed, appended;

function localize() {
    status.textContent = [messageText(displayed), messageText(appended)].filter(Boolean).join(" ");
}

function show(value = null, error = false, hint = null) {
    displayed = value;
    appended = hint;
    localize();
    status.parentElement.classList.toggle("error", error);
    retry.hidden = !error;
}

function editable(enabled) {
    if (editor.isContentEditable !== enabled) editor.contentEditable = String(enabled);
    for (const tool of tools) tool.disabled = !enabled;
}

export function notesEditor(request) {
    let sessionId, editorId, leaseId, revision, sequence, dirty = false, pending = false;
    let timer, generation = 0, task = Promise.resolve(), mode = "closed";

    function setMode(next) {
        mode = next;
        editable(mode === "editing");
    }

    function pause(value) {
        if (mode !== "conflict") setMode("error");
        show(value, true, dirty || pending ? message("web.client.copyNotes") : null);
    }

    function reset(id) {
        clearTimeout(timer);
        generation++;
        if (dirty || (pending && (mode === "error" || mode === "conflict"))) {
            // A different view closed the campaign while this tablet still
            // had unsent input. Leave a selectable copy in memory only.
            const recovery = document.querySelector("#recovery");
            recovery.querySelector("article").replaceChildren(...editor.childNodes);
            recovery.showModal();
        }
        editor.replaceChildren();
        sessionId = id;
        editorId = crypto.randomUUID();
        leaseId = null;
        revision = sequence = 0;
        dirty = pending = false;
        setMode("closed");
        show();
    }

    // All requests, including renewals, are ordered for each editor. A campaign
    // transition invalidates both queued requests and outstanding responses.
    function queue(action) {
        const token = generation;
        const run = async () => {
            if (mode === "closed" || token !== generation) return false;
            try {
                return await action(token);
            } catch (err) {
                if (token === generation) pause(err.localized ?? message("web.error.requestFailed"));
                return false;
            }
        };
        task = task.then(run);
        return task;
    }

    async function send(token, action, fields = {}) {
        const result = await request("notes/" + action, {
            sessionId, editorId, leaseId: action === "open" ? undefined : leaseId, ...fields
        });
        if (generation !== token) return null;
        return result;
    }

    function report(result) {
        if (mode === "reading") show(message("web.client.notesReadOnly"));
        else if (dirty) show(message("web.client.notesDirty"));
        else show(message(result.statusCode || "notes.personal", result.status), result.error);
    }

    function open(discard = false) {
        if (!sessionId) return;
        if (mode === "closed") setMode("opening");
        return queue(async token => {
            if ((mode === "conflict") !== discard) return false;
            if (mode === "opening") show(message("web.client.notesOpening"));
            const result = await send(token, "open");
            if (!result) return false;
            const sameLease = result.editing && result.leaseId === leaseId && result.sequence === sequence;
            // After a failed release the PC can still be retrying its write. A
            // read-only open would return the older document from disk.
            if (pending && !result.editing && (result.pending || result.error)) {
                pause(message("web.client.notesPending"));
                return false;
            }
            // Losing the lease or a revision while offline must not overwrite
            // another editor's work, nor replace the text still on screen.
            if (!discard && (dirty || pending) && !sameLease) {
                if (JSON.stringify(capture()) !== JSON.stringify(result.document)) {
                    setMode("conflict");
                    leaseId = null;
                    show(message("web.client.notesConflict"), true);
                    if (result.editing) {
                        try {
                            await send(token, "release", { leaseId: result.leaseId });
                        } catch {
                            // Never replace the conflict prompt or renew this lease.
                            // The server expires it if the release did not arrive.
                        }
                    }
                    return false;
                }
                dirty = false;
            }
            if (discard) dirty = false;
            if (!dirty && (mode !== "editing" || !sameLease || revision !== result.revision))
                render(result.document);
            leaseId = result.leaseId;
            sequence = result.sequence;
            revision = result.revision;
            pending = result.editing && result.pending;
            setMode(result.editing ? "editing" : "reading");
            report(result);
            return dirty ? update(token) : true;
        });
    }

    async function update(token) {
        if (!dirty) return true;
        if (mode !== "editing" && mode !== "releasing") return false;
        const document = capture();
        const result = await send(token, "update", { sequence: sequence + 1, document });
        if (!result) return false;
        sequence = result.sequence;
        revision = result.revision;
        pending = result.pending;
        dirty = JSON.stringify(capture()) !== JSON.stringify(document);
        if (mode !== "error") report(result);
        return true;
    }

    function finish(release) {
        if (mode === "closed") return Promise.resolve(true);
        clearTimeout(timer);
        return queue(async token => {
            if (mode === "conflict" || (mode === "error" && (dirty || pending || leaseId))) return false;
            if (mode === "editing") {
                if (release) setMode("releasing");
                if (!await update(token)) return false;
                const result = await send(token, release ? "release" : "flush");
                if (!result) return false;
                revision = result.revision;
                pending = result.pending || result.error;
                if (release) leaseId = null;
                if (result.error) {
                    pause(message(result.statusCode || "notes.failed", result.status));
                    return false;
                }
                if (mode === "editing") report(result);
            }
            if (release) {
                setMode("closed");
                generation++;
            }
            return true;
        });
    }

    function changed() {
        if (mode !== "editing") return;
        dirty = true;
        clearTimeout(timer);
        show(message("web.client.notesDirty"));
        timer = setTimeout(() => queue(update), 250);
    }
    editor.oninput = changed;
    editor.onblur = () => { if (mode === "editing") finish(false); };
    editor.ondrop = e => e.preventDefault();
    editor.onpaste = e => {
        e.preventDefault();
        if (mode === "editing") document.execCommand("insertText", false, e.clipboardData.getData("text/plain"));
    };
    editor.onbeforeinput = e => {
        if (["insertFromDrop", "formatIndent", "formatOutdent", "insertLink"].includes(e.inputType))
            e.preventDefault();
    };
    for (const button of tools) {
        button.onmousedown = event => event.preventDefault();
        button.onclick = () => {
            if (mode !== "editing") return;
            editor.focus();
            // Native commands retain the browser's undo stack and selection.
            document.execCommand("styleWithCSS", false, false);
            document.execCommand(button.dataset.format);
        };
    }
    document.addEventListener("selectionchange", () => {
        if (document.activeElement === editor)
            for (const button of tools)
                button.setAttribute("aria-pressed", String(document.queryCommandState(button.dataset.format)));
    });
    retry.onclick = () => {
        const discard = mode === "conflict";
        if (discard && !confirm(text("web.client.confirmDiscardNotes"))) return;
        return open(discard);
    };
    const recovery = document.querySelector("#recovery");
    recovery.oncancel = event => event.preventDefault();
    recovery.querySelector("button").onclick = () => {
        recovery.querySelector("article").replaceChildren();
        recovery.close();
    };

    setInterval(() => {
        if (mode !== "editing") return;
        queue(async token => {
            if (mode !== "editing") return;
            const result = await send(token, "ping");
            if (result && mode === "editing") {
                revision = result.revision;
                pending = result.pending;
                report(result);
            }
        });
    }, 15000);

    return {
        reset, open, localize, release: () => finish(true), flush: () => finish(false),
        disconnect() {
            if (mode === "editing") pause(message("web.client.disconnected"));
        },
        resume() { if (mode !== "closed") return open(); },
        refresh(state) {
            if (!state) return;
            if (mode === "reading" && (revision !== state.revision || !state.inUse)) open();
            if (mode === "editing" && !dirty) {
                revision = state.revision;
                pending = state.pending;
                report(state);
            }
        }
    };
}
