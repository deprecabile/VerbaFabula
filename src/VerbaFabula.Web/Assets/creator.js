import { text } from "./locale.js";

const $ = id => document.getElementById(id);

export function creatorEditor(request, command, visibility, notice) {
    const editorId = crypto.randomUUID();
    const area = $("draftDescription");
    const composer = $("draftMessage");
    let settingId, view, draftError, pending = false, composition = false;
    let online = false, saveFailed = false, creating = false, timer, savedText = "", firstInput;
    let freezing = false, released = false, leaving = false, agentsAvailable = false;

    function select(pane) {
        $("draft").dataset.pane = pane;
        $("draftDescriptionTab").setAttribute("aria-pressed", String(pane === "description"));
        $("draftChatTab").setAttribute("aria-pressed", String(pane === "chat"));
    }
    $("draftDescriptionTab").onclick = () => select("description");
    $("draftChatTab").onclick = () => select("chat");
    $("draftResolve").onclick = () => {
        select("description");
        const list = $("draftConflicts");
        list.querySelector("button:not(:disabled)")?.focus({ preventScroll: true });
        list.scrollIntoView({ block: "start" });
    };

    function dirty() { return area.value !== savedText; }
    window.addEventListener("beforeunload", event => {
        if (!settingId || !dirty() || released) return;
        event.preventDefault();
        event.returnValue = "";
    });
    function controls() {
        const editing = online && view?.editing && !creating && !leaving && !released;
        const conflicts = Boolean(view?.conflicts?.length);
        area.readOnly = !editing || freezing;
        $("draftAcquire").hidden = !view || view.editing;
        $("draftAcquire").disabled = pending || !online || composition;
        $("draftRetry").hidden = !saveFailed || !view?.editing;
        $("draftRetry").disabled = pending || !editing || composition;
        $("draftCopy").hidden = !dirty() || (editing && !saveFailed);
        $("draftUndo").hidden = !view?.editing || !view.canUndo;
        $("draftUndo").disabled = !editing || pending || composition || Boolean(view?.requestId);
        $("draftReset").disabled = !editing || pending || composition;
        $("draftSend").disabled = !agentsAvailable || !editing || pending || composition || Boolean(view?.requestId) ||
            conflicts || !composer.value.trim();
        $("draftCancel").hidden = !view?.requestId;
        $("draftCancel").disabled = !editing || pending || composition;
        $("draftResolve").hidden = !conflicts;
        $("draftCreate").hidden = conflicts;
        $("draftCreate").disabled = !agentsAvailable || !editing || pending || composition || !area.value.trim() || conflicts;
        $("draftBack").disabled = pending || composition || creating;
        for (const button of $("draftConflicts").querySelectorAll("button"))
            button.disabled = !editing || pending || composition || Boolean(view?.requestId);
        const status = text(draftError || view?.errorCode) || view?.error || (saveFailed ? text("pg.saveFailed") :
            dirty() && (!online || !view?.editing) ? text("pg.localChanges") :
            view && !view.editing ? text("pg.readOnly") :
            conflicts ? text("pg.conflict") :
            pending && dirty() ? text("pg.saving") :
            view?.requestId ? text("pg.busy") : !dirty() ? text("pg.saved") : "");
        $("draftStatus").classList.toggle("conflict", conflicts);
        if ($("draftStatus").textContent !== status) $("draftStatus").textContent = status;
    }

    // Keep the native selection and scroll offsets when a server edit changes the value.
    function replace(value) {
        const previous = area.value;
        if (previous === value) return;
        let prefix = 0, suffix = 0;
        while (prefix < previous.length && prefix < value.length && previous[prefix] === value[prefix]) prefix++;
        while (suffix < previous.length - prefix && suffix < value.length - prefix &&
            previous[previous.length - suffix - 1] === value[value.length - suffix - 1]) suffix++;
        const offset = index => index <= prefix ? index :
            index >= previous.length - suffix ? index + value.length - previous.length :
            Math.min(index, value.length - suffix);
        const { selectionStart, selectionEnd, selectionDirection, scrollTop, scrollLeft } = area;
        area.value = value;
        area.setSelectionRange(offset(selectionStart), offset(selectionEnd), selectionDirection);
        area.scrollTop = scrollTop;
        area.scrollLeft = scrollLeft;
    }

    function render(next, replaceText) {
        const before = view;
        view = next;
        if (replaceText) {
            savedText = next.text;
            replace(savedText);
        }
        $("draftSetting").textContent = next.title;
        $("draftSettingDescription").textContent = next.description;

        if (JSON.stringify(before?.chat) !== JSON.stringify(next.chat)) {
            const log = $("draftChat");
            const atEnd = log.scrollHeight - log.clientHeight - log.scrollTop < 24;
            log.replaceChildren(...next.chat.map(line => {
                const speaker = document.createElement("strong");
                speaker.dataset.i18n = line.speaker === "player" ? "pg.you" : "pg.role";
                speaker.textContent = text(speaker.dataset.i18n);
                const entry = document.createElement("p");
                const body = document.createElement("bdi");
                body.textContent = line.text;
                entry.append(speaker, document.createElement("br"), body);
                return entry;
            }));
            if (atEnd) log.scrollTop = log.scrollHeight;
        }
        if (JSON.stringify(before?.conflicts) !== JSON.stringify(next.conflicts)) {
            const list = $("draftConflicts");
            list.replaceChildren(...next.conflicts.map((conflict, index) => {
                const item = document.createElement("div");
                item.append(document.createElement("hr"));
                for (const [label, value, action] of [
                    ["pg.mine", conflict.current, "Keep"], ["pg.proposed", conflict.proposed, "Accept"]
                ]) {
                    const content = document.createElement("p");
                    const name = document.createElement("strong");
                    const body = document.createElement("bdi");
                    name.dataset.i18n = label;
                    name.textContent = text(label);
                    body.textContent = value;
                    content.append(name, document.createElement("br"), body);
                    item.append(content);
                    const button = document.createElement("button");
                    button.type = "button";
                    button.dataset.i18n = action === "Keep" ? "pg.keep" : "pg.accept";
                    button.textContent = text(button.dataset.i18n);
                    button.onclick = () => edit(action, { index });
                    item.append(button);
                }
                return item;
            }));
        }
        controls();
    }

    function schedule(delay = 1600) {
        clearTimeout(timer);
        if (!settingId || !online || creating || released) return;
        // Continuous typing must not postpone autosave and the lease heartbeat forever.
        if (dirty() && !saveFailed && view?.editing && !composition && !pending) {
            firstInput ??= performance.now();
            delay = Math.min(delay, Math.max(0, firstInput + 1600 - performance.now()));
        } else firstInput = undefined;
        timer = setTimeout(tick, delay);
    }

    function payload() {
        return { editorId, draftId: view.draftId, revision: view.revision,
            text: area.value, requestId: view.requestId };
    }

    async function edit(action, fields = {}) {
        if (!settingId || !view?.editing || pending || composition || !online || creating) return false;
        const submitted = payload();
        pending = true;
        freezing = !["Save", "Send"].includes(action);
        draftError = null;
        controls();
        try {
            const result = await request("creator/edit", { ...submitted, action, ...fields });
            if (result.error || !result.view) {
                draftError = result.errorCode || "pg.unavailable";
                saveFailed ||= dirty() || action === "Sync";
                return false;
            }
            saveFailed = false;
            if (action === "Save" || action === "Send") {
                savedText = submitted.text;
                render(result.view, area.value === submitted.text && !composition);
            } else {
                render(result.view, true);
            }
            return true;
        } catch {
            saveFailed ||= dirty() || action === "Sync";
            draftError = saveFailed ? "pg.localChanges" : "pg.unavailable";
            return false;
        } finally {
            pending = freezing = false;
            controls();
            schedule(dirty() && !saveFailed ? 350 : 1600);
        }
    }

    async function read(acquire = false) {
        if (pending || !online || !settingId || creating) return false;
        pending = true;
        try {
            const response = await request("creator/read", { editorId, settingId, acquire });
            const next = response.view;
            if (!next) {
                if (view && dirty()) {
                    view = { ...view, editing: false };
                    draftError = "pg.localChanges";
                } else if (view) close();
                return false;
            }
            // Never replace an unreconciled local edit or allow it to overwrite
            // a new lease holder's work on reconnect.
            if (dirty() && (next.draftId !== view?.draftId || next.revision !== view?.revision || !next.editing)) {
                if (next.draftId === view?.draftId && next.editing && area.value === next.text) {
                    savedText = next.text;
                    draftError = null;
                    saveFailed = false;
                    render(next, false);
                } else {
                    if (next.editing) await request("creator/release", { editorId, settingId });
                    if (view) view = { ...view, editing: false };
                    draftError = "pg.localChanges";
                }
            } else {
                if (acquire && next.editing) draftError = null;
                render(next, !dirty() && !composition);
            }
            return true;
        } catch {
            if (view && dirty()) draftError = "pg.localChanges";
            return false;
        } finally {
            pending = false;
            controls();
            schedule();
        }
    }

    async function tick() {
        if (!settingId || pending || creating || !online) return;
        if (!await read()) return;
        if (view?.editing && !composition && !saveFailed) {
            if (view.ready) await edit("Sync");
            else if (dirty()) await edit("Save");
        }
    }

    async function open(id, prepare, current) {
        if (settingId || !online) return;
        settingId = id;
        draftError = null;
        if (!await read(true)) {
            clearTimeout(timer);
            const result = await prepare();
            if (result?.outcome !== "Completed" || !await read(true)) {
                close();
                return;
            }
        }
        if (!current()) {
            await release();
            close();
            return;
        }
        $("draftWorld").open = !matchMedia("(max-width: 46rem)").matches;
        select("description");
        visibility(true);
        $("draftBack").focus();
    }

    function close() {
        clearTimeout(timer);
        settingId = view = draftError = null;
        savedText = area.value = composer.value = "";
        saveFailed = released = composition = false;
        firstInput = undefined;
        $("draftChat").replaceChildren();
        $("draftConflicts").replaceChildren();
        visibility(false);
    }

    async function release(hidden = false) {
        if (!settingId || pending || creating || composition || leaving) return false;
        leaving = true;
        controls();
        try { return await saveAndRelease(hidden); }
        finally { leaving = false; controls(); }
    }

    async function saveAndRelease(hidden) {
        if (dirty() && !await edit("Save")) {
            if (hidden) return false;
            if (!confirm(text("pg.leaveConfirm"))) return false;
        }
        if (!online) return true;
        const body = { editorId, settingId };
        pending = true;
        controls();
        try {
            await request("creator/release", body);
            released = true;
            clearTimeout(timer);
            return true;
        } catch (error) {
            if (!hidden) notice(error.localized);
            return false;
        } finally {
            pending = false;
            controls();
        }
    }
    area.oncompositionstart = () => { composition = true; controls(); };
    area.oncompositionend = () => { composition = false; controls(); schedule(350); };
    area.oninput = () => { controls(); schedule(350); };
    composer.oninput = controls;
    $("draftBack").onclick = async () => { if (await release()) close(); };
    $("draftAcquire").onclick = () => read(true);
    $("draftRetry").onclick = () => edit(view?.ready ? "Sync" : "Save");
    $("draftCopy").onclick = async () => {
        area.focus();
        area.select();
        try { await navigator.clipboard.writeText(area.value); }
        catch { /* Leave a selectable copy when clipboard access is unavailable. */ }
    };
    $("draftUndo").onclick = () => edit("Undo");
    $("draftCancel").onclick = () => edit("Cancel");
    $("draftReset").onclick = async () => {
        if (confirm(text("pg.resetConfirm")) && await edit("Reset")) composer.value = "";
    };
    $("draftCompose").onsubmit = async event => {
        event.preventDefault();
        if ($("draftSend").disabled) return;
        const message = composer.value;
        if (await edit("Send", { message }) && composer.value === message) composer.value = "";
        controls();
    };
    $("draftCreate").onclick = async () => {
        if ($("draftCreate").disabled) return;
        const confirmed = payload();
        if (confirmed.requestId && !confirm(text("pg.createConfirm"))) return;
        creating = true;
        controls();
        try {
            const result = await command("creator/create", { ...confirmed, commandId: crypto.randomUUID() });
            if (result?.outcome === "Completed") close();
        } finally {
            creating = false;
            controls();
            schedule(0);
        }
    };

    return {
        open, close, release, controls, dirty,
        setAgents(available) { agentsAvailable = available; controls(); },
        resume() { released = false; schedule(0); },
        setOnline(value) {
            if (online === value) return;
            online = value;
            controls();
            schedule(0);
        },
        changed() { if (!dirty()) schedule(0); },
        flush() { if (dirty()) return edit("Save"); }
    };
}
