import { creatorEditor } from "./creator.js";
import { conversation, showDocuments, clearDocuments } from "./reading.js";
import { notesEditor } from "./notes.js";
import { applyUpdate } from "./updates.js";
import { applyLocale, fetchLocale, language, message, messageText, text } from "./locale.js";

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
let localeReady = false, localeRequest, visibleNotice, pairStatus;
let currentView = "act", sideView = "advise";
const notes = notesEditor(request);
const creator = creatorEditor(request, command, visible => {
    $("draft").hidden = !visible;
    $("catalog").hidden = visible || Boolean(state?.campaign);
    $("game").hidden = visible || !state?.campaign;
    $("leave").hidden = $("game").hidden;
    if (!visible && !state?.campaign) $("openDraft").focus();
}, notice);
const master = conversation("act", (message, recorded) => command("game/act", { message }, recorded));
const advisor = conversation("advise", (message, recorded) => command("game/advise", { message }, recorded), () => {
    if (confirm(text("web.client.confirmClear"))) command("game/clear-advisor");
});

function notice(value = null) {
    visibleNotice = value;
    $("notice").hidden = !value;
    $("notice").querySelector("span").textContent = messageText(value);
}
function showPairStatus(value = null) {
    pairStatus = value;
    $("pairStatus").textContent = messageText(value);
}
$("notice").querySelector("button").onclick = () => notice();

function updateLocale() {
    localeRequest ??= (async () => {
        try {
            const locale = await fetchLocale("/api/pairing/locale");
            if (!locale) return false;
            localeReady = true;
            if (applyLocale(locale)) {
                notice(visibleNotice);
                showPairStatus(pairStatus);
                notes.localize();
                creator.controls();
                master.localize();
                advisor.localize();
            }
            return true;
        } finally {
            localeRequest = null;
        }
    })();
    return localeRequest;
}

async function request(path, body) {
    let response;
    try {
        const json = body && JSON.stringify(body);
        response = await fetch("/api/" + path, {
            signal: AbortSignal.timeout(12000), cache: "no-store",
            ...(json && {
                method: "POST", headers: { "X-VerbaFabula": "1", "Content-Type": "application/json" },
                body: json,
                keepalive: document.hidden && (path.startsWith("notes/") || path.startsWith("creator/")) && new Blob([json]).size < 60000
            })
        });
    } catch {
        throw Object.assign(new Error(), { localized: message("web.client.disconnected") });
    }
    if (response.status === 202) return null;
    const data = await response.json().catch(() => null);
    if (response.ok && data) return data;
    if (response.status === 401) unpair();
    const code = data?.messageCode ?? (response.status === 429 ? "web.client.rateLimited" : "web.error.requestFailed");
    throw Object.assign(new Error(), { localized: message(code, data?.message), status: response.status });
}

function connection(active, key) {
    online = active;
    creator.setOnline(active);
    $("connection").dataset.i18n = key;
    $("connection").textContent = text(key);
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
    connection(false, "web.ui.unpaired");
}

$("pair").onsubmit = async e => {
    e.preventDefault();
    const form = e.currentTarget;
    for (const control of form.elements) control.disabled = true;
    showPairStatus(message("web.client.pairSending"));
    try {
        const { ticket } = await request("pairing/request", {
            id: $("pairId").value.trim(), code: $("code").value, name: $("deviceName").value.trim()
        });
        showPairStatus(message("web.client.pairWaiting"));
        while (true) {
            await delay(1400);
            if (await request("pairing/claim", { ticket })) break;
        }
        $("pairing").hidden = true;
        showPairStatus();
        await refresh();
    } catch (error) {
        showPairStatus(error.localized ?? message("web.error.requestFailed"));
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
    connection(false, "web.ui.reconnecting");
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
                if (!localeReady || next.uiLanguage !== language) {
                    if (!await updateLocale()) throw new Error();
                    if (next.uiLanguage !== language) {
                        refreshAgain = true;
                        continue;
                    }
                }
                const resumed = !online;
                clearTimeout(retry);
                if (next !== state) render(next, response.campaign);
                connection(true, "web.ui.connected");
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
    if (document.hidden) { notes.flush(); creator.flush(); }
    else refresh().then(() => notes.resume());
});
window.addEventListener("online", () => { if (state) refresh(); });
window.addEventListener("offline", () => { if (state) lostConnection(); });
let releasingNotes, releasingCreator;
window.addEventListener("pagehide", () => {
    events?.close();
    events = null;
    releasingNotes = notes.release();
    releasingCreator = creator.release(true);
});
window.addEventListener("pageshow", async e => {
    if (e.persisted) {
        await Promise.all([releasingNotes, releasingCreator]);
        creator.resume();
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
    const requestId = fields.commandId ?? crypto.randomUUID();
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
        if (result.message) notice(message(result.messageCode, result.message));
        return result;
    } catch (err) {
        notice(err.localized ?? message("web.error.requestFailed"));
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
    catch (err) { notice(err.localized ?? message("web.error.requestFailed")); }
    await refresh();
};
$("prepare").onclick = () => command("game/prepare");
$("leave").onclick = () => {
    if (confirm(text("web.client.confirmLeave"))) command("campaigns/leave");
};
$("refresh").onclick = () => command("catalog/refresh");
$("create").onsubmit = e => {
    e.preventDefault();
    if (!$("start").disabled) command("campaigns/create", { settingId: $("setting").value });
};
$("openDraft").onclick = async () => {
    const settingId = $("setting").value;
    $("openDraft").disabled = true;
    await creator.open(settingId, async () => {
        if (settingId !== $("setting").value) return null;
        const result = await command("creator/open", { settingId });
        const retry = result?.messageCode === "pg.cacheFailed";
        $("openDraft").dataset.i18n = retry ? "pg.retryCache" : "pg.open";
        $("openDraft").textContent = text($("openDraft").dataset.i18n);
        return result;
    }, () => settingId === $("setting").value && !state?.campaign);
    controls();
};
$("setting").onchange = () => {
    $("openDraft").dataset.i18n = "pg.open";
    $("openDraft").textContent = text("pg.open");
    setting();
};

function setting() {
    const selected = state.catalog.settings.find(item => item.id === $("setting").value);
    $("description").textContent = selected?.description || (selected ? "" : text("web.client.noSettings"));
    $("campaignLanguage").textContent = state.catalog.campaignLanguage;
    $("translationWarning").hidden = !selected?.translationNeeded;
    $("presetName").textContent = selected?.defaultCharacter || text("web.client.defaultCharacter");
    controls();
}

function showCatalog(catalog) {
    const previous = $("setting").value;
    $("setting").replaceChildren(...catalog.settings.map(s => {
        const option = new Option(s.title, s.id, false, s.id === previous);
        option.dir = "auto";
        return option;
    }));
    setting();
    const list = $("saves");
    list.replaceChildren();
    if (!catalog.campaigns.length) {
        const hint = document.createElement("p");
        hint.textContent = text("web.client.noSaves");
        list.append(hint);
    }
    for (const save of catalog.campaigns) {
        const button = document.createElement("button");
        const label = document.createElement("span");
        const characterName = document.createElement("bdi");
        characterName.textContent = save.characterName;
        const settingTitle = document.createElement("bdi");
        settingTitle.textContent = save.settingTitle;
        label.append(characterName, " · ", settingTitle);
        const detail = document.createElement("small");
        const date = new Date(save.updatedAt).toLocaleString(language, { dateStyle: "medium", timeStyle: "short" });
        detail.textContent = text("web.client.saveDetail", { number: save.number.toLocaleString(language), date });
        const languageDetail = document.createElement("small");
        languageDetail.textContent = text("web.client.campaignLanguage", { language: save.language });
        label.append(detail, languageDetail);
        button.append(label);
        button.onclick = () => command("campaigns/load", { selection: save.selection });
        list.append(button);
    }
}

let dismissedAgentNotice;
$("dismissAgentNotice").onclick = () => {
    dismissedAgentNotice = state.agentNoticeCode;
    controls();
};

function controls() {
    if (!state) return;
    const enabled = online && !pending;
    if (dismissedAgentNotice !== state.agentNoticeCode) dismissedAgentNotice = null;
    const warning = !state.agentsAvailable
        ? text("web.client.agentsUnavailable")
        : !state.campaign && !dismissedAgentNotice ? state.agentNotice : null;
    $("agentNotice").hidden = !warning;
    $("dismissAgentNotice").hidden = !state.agentsAvailable;
    $("agentNotice").querySelector("span").textContent = warning || "";
    $("progress").classList.toggle("interrupted", state.canPrepare);
    $("start").disabled = !enabled || !state.canCreate || !$("setting").value;
    $("openDraft").disabled = !enabled || !state.inMenu || !$("setting").value;
    creator.setAgents(state.agentsAvailable);
    $("refresh").disabled = !enabled || !state.inMenu;
    for (const button of $("saves").querySelectorAll("button")) button.disabled = !enabled || !state.canLoad;
    $("leave").disabled = !enabled || !state.canLeave;
    $("prepare").disabled = !enabled || !state.canPrepare;
    $("cancel").disabled = !online || !state.canCancel;
    master.enable(enabled && state.canAct);
    advisor.enable(enabled && state.canAdvise, enabled && state.canClearAdvisor);
    $("progress").hidden = !state.status && !state.operation && !state.canPrepare && !pending;
    $("progress").classList.toggle("busy", Boolean(state.operation || pending));
    $("status").textContent = state.status || (state.canPrepare ? text("web.client.preparationInterrupted") :
        pending || state.operation ? text("web.client.busy") : "");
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
    const languageChanged = old?.uiLanguage !== next.uiLanguage;
    state = next;
    const campaign = next.campaign;
    const reset = old?.campaign?.sessionId !== campaign?.sessionId;
    $("catalog").hidden = Boolean(campaign) || !$("draft").hidden;
    if (campaign && !$("draft").hidden && !creator.dirty()) creator.close();
    if (old?.creatorVersion !== next.creatorVersion) creator.changed();
    $("game").hidden = $("leave").hidden = !campaign || !$("draft").hidden;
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
        if (languageChanged || reset || (old?.catalog !== state.catalog &&
            JSON.stringify(old?.catalog) !== JSON.stringify(state.catalog))) showCatalog(state.catalog);
        return;
    }
    if (reset) {
        sideView = "advise";
        select("act");
    }
    const previous = old?.campaign;
    if (campaign !== previous || languageChanged) {
        const scene = campaign.scene;
        if (languageChanged || reset || scene !== previous.scene || campaign.characterName !== previous.characterName || campaign.phase !== previous.phase) {
            $("location").textContent = scene?.locationName || campaign.characterName || campaign.settingTitle;
            $("weather").textContent = scene ?
                text("web.client.scene", { ...scene, temperature: scene.temperatureC }) :
                campaign.phase === "AwaitingAnswer" ? text("web.client.awaitingAnswer") : text("web.client.initialScene");
        }
        if (languageChanged || reset || previous.turn !== campaign.turn)
            $("turn").textContent = text("web.client.turn", { turn: campaign.turn.toLocaleString(language) });
        if (reset || changes?.gameChatAppend || previous.gameChat !== campaign.gameChat)
            master.render(campaign.gameChat, reset, changes?.gameChatAppend?.from);
        if (reset || changes?.advisorChatAppend || previous.advisorChat !== campaign.advisorChat)
            advisor.render(campaign.advisorChat, reset, changes?.advisorChatAppend?.from);
        if (reset || previous.journal !== campaign.journal || previous.characterSections !== campaign.characterSections ||
            previous.characterName !== campaign.characterName) showDocuments(campaign, reset, changes ?? {});
    }
    if (next.notes !== old?.notes) notes.refresh(next.notes);
}

async function updatePairingLocale() {
    if (state) return;
    try { await updateLocale(); }
    catch { /* The pairing page remains in the last language received. */ }
    if (!state) setTimeout(updatePairingLocale, 3000);
}

await updatePairingLocale();
refresh();
