import { conversation, showDocuments, clearDocuments } from "./reading.js";
import { notesEditor } from "./notes.js";
import { applyUpdate } from "./updates.js";

const $ = id => document.getElementById(id);
const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
const wide = matchMedia("(min-width: 60rem) and (min-height: 32rem) and (orientation: landscape)");
const pairId = new URLSearchParams(location.hash.slice(1)).get("pair");
if (location.hash) history.replaceState(null, "", location.pathname);
if (/^[a-f0-9]{12}$/i.test(pairId)) {
    $("pairId").value = pairId;
    $("idLabel").hidden = true;
}

let state, events, retry, refreshing, refreshAgain, online = false, pending = false;
let currentView = "act", sideView = "advise";
const notes = notesEditor(request);
const master = conversation("act", (message, recorded) => command("game/act", { message }, recorded));
const advisor = conversation("advise", (message, recorded) => command("game/advise", { message }, recorded), () => {
    if (confirm("Svuotare la conversazione con il Consulente?")) command("game/clear-advisor");
});

function notice(message = "") {
    $("notice").hidden = !message;
    $("notice").querySelector("span").textContent = message;
}
$("notice").querySelector("button").onclick = () => notice();

async function request(path, body) {
    let response;
    try {
        const json = body && JSON.stringify(body);
        response = await fetch("/api/" + path, {
            signal: AbortSignal.timeout(12000), cache: "no-store",
            ...(json && {
                method: "POST", headers: { "X-VerbaFabula": "1", "Content-Type": "application/json" },
                body: json,
                keepalive: document.hidden && path.startsWith("notes/") && new Blob([json]).size < 60000
            })
        });
    } catch {
        throw new Error("Connessione al PC interrotta.");
    }
    if (response.status === 202) return null;
    const data = await response.json().catch(() => null);
    if (response.ok && data) return data;
    if (response.status === 401) unpair();
    const message = data?.message || (response.status === 429 ?
        "Troppe richieste. Attendi un minuto." : "Operazione non disponibile. Controlla il PC.");
    throw Object.assign(new Error(message), { status: response.status });
}

function connection(active, label) {
    online = active;
    $("connection").textContent = label;
    $("connection").classList.toggle("online", active);
    controls();
}

function unpair() {
    clearTimeout(retry);
    events?.close();
    events = null;
    if (state) {
        // Clear the old document and in-memory history when access is revoked.
        location.replace("/");
        return;
    }
    $("pairing").hidden = false;
    connection(false, "Da associare");
}

$("pair").onsubmit = async e => {
    e.preventDefault();
    const form = e.currentTarget;
    for (const control of form.elements) control.disabled = true;
    $("pairStatus").textContent = "Invio della richiesta…";
    try {
        const { ticket } = await request("pairing/request", {
            id: $("pairId").value.trim(), code: $("code").value, name: $("deviceName").value.trim()
        });
        $("pairStatus").textContent = "Conferma l’accesso sul PC.";
        while (true) {
            await delay(1400);
            if (await request("pairing/claim", { ticket })) break;
        }
        $("pairing").hidden = true;
        $("pairStatus").textContent = "";
        await refresh();
    } catch (error) {
        $("pairStatus").textContent = error.message;
        $("idLabel").hidden = false;
    } finally {
        $("code").value = "";
        for (const control of form.elements) control.disabled = false;
    }
};

function watch() {
    if (events) return;
    const source = events = new EventSource("/api/events");
    source.onopen = () => refresh();
    source.onmessage = e => {
        if (events === source && Number(e.data) > state.version) refresh();
    };
    source.onerror = () => {
        if (events !== source) return;
        source.close();
        events = null;
        lostConnection();
    };
}

function lostConnection() {
    clearTimeout(retry);
    notes.disconnect();
    connection(false, "Riconnessione…");
    retry = setTimeout(refresh, 2500);
}

// Coalesce simultaneous notifications. Reading Current after subscribing also
// catches any changes made between the initial GET and the first SSE event.
async function refresh() {
    if (refreshing) {
        refreshAgain = true;
        return refreshing;
    }
    refreshing = (async () => {
        do {
            refreshAgain = false;
            try {
                const content = state?.content;
                let response = await request(content == null ? "state" : "state?since=" + encodeURIComponent(content));
                let next = applyUpdate(state, response);
                if (!next) {
                    // Recover by reading only. Never replay a command or duplicate its messages.
                    response = await request("state");
                    next = response;
                }
                const resumed = !online;
                clearTimeout(retry);
                if (next !== state) render(next, response.campaign);
                connection(true, "Connesso");
                watch();
                if (resumed) notes.resume();
            } catch (err) {
                if (err.status !== 401) lostConnection();
                break;
            }
        } while (refreshAgain);
    })();
    try { await refreshing; } finally { refreshing = null; }
}

document.addEventListener("visibilitychange", () => {
    if (!state) return;
    if (document.hidden) notes.flush();
    else refresh().then(() => notes.resume());
});
window.addEventListener("online", () => { if (state) refresh(); });
window.addEventListener("offline", () => { if (state) lostConnection(); });
let releasingNotes;
window.addEventListener("pagehide", () => {
    events?.close();
    events = null;
    releasingNotes = notes.release();
});
window.addEventListener("pageshow", async e => {
    if (e.persisted) {
        await releasingNotes;
        await refresh();
        if (state?.campaign && !$("notes").hidden) notes.open();
    }
});

async function command(path, fields = {}, recorded) {
    if (!state || !online || pending || !state.idle) return;
    pending = true;
    notice();
    controls();
    const sessionId = state.campaign?.sessionId;
    const requestId = crypto.randomUUID();
    let releasedNotes = false;
    try {
        const payload = { requestId, operationId: state.operationId, sessionId, ...fields };
        if (path === "campaigns/leave") {
            if (!await notes.release()) return;
            releasedNotes = true;
        }
        try {
            await request(path, payload);
        } catch (err) {
            // The server may have accepted the command before the connection
            // failed. Only query the result. Never repeat the original POST.
            if (err.status) throw err;
            lostConnection();
        }
        let result;
        while (!result) {
            await delay(online ? 800 : 2500);
            try { result = await request("results/" + requestId); }
            catch (err) {
                if (err.status && err.status !== 429) throw err;
                lostConnection();
            }
        }
        await refresh();
        if (result.messageRecorded && sessionId === state.campaign?.sessionId) recorded?.();
        if (result.message) notice(result.message);
        if (path === "campaigns/create" && result.outcome === "Completed") $("character").value = "";
    } catch (err) {
        notice(err.message);
        await refresh();
    } finally {
        pending = false;
        controls();
        if (releasedNotes && state.campaign?.sessionId === sessionId && !$("notes").hidden)
            notes.open();
    }
}

$("cancel").onclick = async () => {
    $("cancel").disabled = true;
    try { await request("game/cancel", { operationId: state.operationId }); }
    catch (err) { notice(err.message); }
    await refresh();
};
$("prepare").onclick = () => command("game/prepare");
$("leave").onclick = () => {
    if (confirm("Tornare alle campagne su tutti i dispositivi?")) command("campaigns/leave");
};
$("refresh").onclick = () => command("catalog/refresh");
$("create").onsubmit = e => {
    e.preventDefault();
    if (!$("start").disabled) command("campaigns/create", {
        settingId: $("setting").value, character: $("custom").checked ? $("character").value : null
    });
};
$("character").oninput = controls;
$("custom").onchange = $("preset").onchange = $("setting").onchange = setting;

function setting() {
    const selected = state.catalog.settings.find(item => item.id === $("setting").value);
    $("description").textContent = selected?.description || (selected ? "" : "Nessuna ambientazione disponibile. Controlla il PC.");
    $("presetName").textContent = selected?.defaultCharacter || "Personaggio dell’ambientazione";
    $("character").hidden = !$("custom").checked;
    controls();
}

function showCatalog(catalog) {
    const previous = $("setting").value;
    $("setting").replaceChildren(...catalog.settings.map(s => new Option(s.title, s.id, false, s.id === previous)));
    setting();
    const list = $("saves");
    list.replaceChildren();
    if (!catalog.campaigns.length) {
        const hint = document.createElement("p");
        hint.textContent = "Non ci sono ancora salvataggi. Crea una campagna per iniziare.";
        list.append(hint);
    }
    for (const save of catalog.campaigns) {
        const button = document.createElement("button");
        const text = document.createElement("span");
        text.textContent = save.characterName + " · " + save.settingTitle;
        const detail = document.createElement("small");
        const date = new Date(save.updatedAt).toLocaleString("it", { dateStyle: "medium", timeStyle: "short" });
        detail.textContent = "Campagna " + save.number + " · " + date;
        text.append(detail);
        button.append(text);
        button.onclick = () => command("campaigns/load", { selection: save.selection });
        list.append(button);
    }
}

let dismissedAgentNotice;
$("dismissAgentNotice").onclick = () => {
    dismissedAgentNotice = state.agentNotice;
    controls();
};

function controls() {
    if (!state) return;
    const enabled = online && !pending;
    if (dismissedAgentNotice !== state.agentNotice) dismissedAgentNotice = null;
    const warning = !state.agentsAvailable
        ? "Nessuna CLI IA disponibile. " + (state.agentNotice || "") + " Apri Impostazioni IA sul PC."
        : !state.campaign && !dismissedAgentNotice ? state.agentNotice : null;
    $("agentNotice").hidden = !warning;
    $("dismissAgentNotice").hidden = !state.agentsAvailable;
    $("agentNotice").querySelector("span").textContent = warning || "";
    $("progress").classList.toggle("interrupted", state.canPrepare);
    $("start").disabled = !enabled || !state.canCreate || !$("setting").value ||
        ($("custom").checked && !$("character").value.trim());
    $("refresh").disabled = !enabled || !state.inMenu;
    for (const button of $("saves").querySelectorAll("button")) button.disabled = !enabled || !state.canLoad;
    $("leave").disabled = !enabled || !state.canLeave;
    $("prepare").disabled = !enabled || !state.canPrepare;
    $("cancel").disabled = !online || !state.canCancel;
    master.enable(enabled && state.canAct);
    advisor.enable(enabled && state.canAdvise, enabled && state.canClearAdvisor);
    $("progress").hidden = !state.status && !state.operation && !state.canPrepare && !pending;
    $("progress").classList.toggle("busy", Boolean(state.operation || pending));
    $("status").textContent = state.status || (state.canPrepare ? "Preparazione interrotta. Controlla il messaggio sul PC e riprova." :
        pending || state.operation ? "Operazione in corso…" : "");
    $("cancel").hidden = !state.cancellable;
    $("prepare").hidden = !state.canPrepare;
}

let changing = false;
async function select(view) {
    if (changing || !state?.campaign) return;
    const session = state.campaign.sessionId;
    const side = view === "act" ? sideView : view;
    const visible = wide.matches ? ["act", side] : [view];
    if (!$("notes").hidden && !visible.includes("notes")) {
        changing = true;
        const released = await notes.release();
        changing = false;
        if (!released || state.campaign?.sessionId !== session) return;
    }
    currentView = view;
    sideView = side;
    $("game").classList.toggle("twoPanels", visible.length === 2);
    const wasHidden = $("notes").hidden;
    for (const tab of document.querySelectorAll("nav button")) {
        const id = tab.dataset.view;
        $(id).hidden = !visible.includes(id);
        if (id === view) tab.setAttribute("aria-current", "page");
        else tab.removeAttribute("aria-current");
    }
    if (wasHidden && !$("notes").hidden) notes.open();
}
for (const button of document.querySelectorAll("nav button")) button.onclick = () => select(button.dataset.view);
wide.onchange = () => select(document.activeElement?.closest(".panel")?.id ?? currentView);

function render(next, changes) {
    const old = state;
    state = next;
    const campaign = next.campaign;
    const reset = old?.campaign?.sessionId !== campaign?.sessionId;
    $("catalog").hidden = Boolean(campaign);
    $("game").hidden = $("leave").hidden = !campaign;
    if (reset) {
        notes.reset(campaign?.sessionId);
        $("notes").hidden = true;
        changing = false;
        notice();
    }
    if (!campaign) {
        if (reset) {
            master.render([], true);
            advisor.render([], true);
            clearDocuments();
            $("location").textContent = $("turn").textContent = $("weather").textContent = "";
        }
        if (reset || (old?.catalog !== state.catalog &&
            JSON.stringify(old?.catalog) !== JSON.stringify(state.catalog))) showCatalog(state.catalog);
        return;
    }
    if (reset) {
        sideView = "advise";
        select("act");
    }
    const previous = old?.campaign;
    if (campaign !== previous) {
        const scene = campaign.scene;
        if (reset || scene !== previous.scene || campaign.characterName !== previous.characterName || campaign.phase !== previous.phase) {
            $("location").textContent = scene?.locationName || campaign.characterName || campaign.settingTitle;
            $("weather").textContent = scene ?
                [scene.day + " " + scene.month + " " + scene.year, scene.time, scene.temperatureC + " °C", scene.weather].join(" · ") :
                campaign.phase === "AwaitingAnswer" ? "Il Game Master attende un chiarimento." : "Scena iniziale da completare";
        }
        if (reset || previous.turn !== campaign.turn) $("turn").textContent = "Turno " + campaign.turn;
        if (reset || changes.gameChatAppend || previous.gameChat !== campaign.gameChat)
            master.render(campaign.gameChat, reset, changes.gameChatAppend?.from);
        if (reset || changes.advisorChatAppend || previous.advisorChat !== campaign.advisorChat)
            advisor.render(campaign.advisorChat, reset, changes.advisorChatAppend?.from);
        if (reset || previous.journal !== campaign.journal || previous.characterSections !== campaign.characterSections ||
            previous.characterName !== campaign.characterName) showDocuments(campaign, reset, changes);
    }
    if (next.notes !== old?.notes) notes.refresh(next.notes);
}

refresh();
