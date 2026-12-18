import { language, text as translate } from "./locale.js";

const byId = id => document.getElementById(id);

function element(tag, text, css) {
    const el = document.createElement(tag);
    if (text) el.textContent = text;
    if (css) el.className = css;
    return el;
}

function translated(el, key) {
    el.dataset.i18n = key;
    el.textContent = translate(key);
    return el;
}

// Only produce formatting elements. A link, image or script in a message never
// becomes an actionable URL or HTML, even when the campaign was imported.
function formatLine(el, text, chat) {
    const tokens = /\*\*([^*\n]+)\*\*|\*([^*\n]+)\*|_([^_\n]+)_|`([^`\n]+)`|!?\[([^\]\n]+)\]\([^)\n]*\)/g;
    let index = 0;
    for (const match of text.matchAll(tokens)) {
        el.append(text.slice(index, match.index));
        const [, bold, star, italic, code, label] = match;
        if (label) el.append(label);
        else el.append(element(code ? "code" : bold || (chat && star) ? "strong" : "em", bold || star || italic || code));
        index = match.index + match[0].length;
    }
    el.append(text.slice(index));
}

function paragraphs(parent, text, chat = false) {
    let list;
    for (let line of text.replace(/\r\n?/g, "\n").split("\n")) {
        if (chat) line = line.replaceAll("\\*", "*");
        const item = /^\s*([-+*•]|\d+[.)])\s+(.*)/.exec(line);
        if (item) {
            const kind = /^\d/.test(item[1]) ? "ol" : "ul";
            if (list?.localName !== kind) {
                list = element(kind);
                list.dir = "auto";
                parent.append(list);
            }
            const li = element("li");
            li.dir = "auto";
            formatLine(li, item[2], chat);
            list.append(li);
            continue;
        }
        list = null;
        if (!line.trim()) continue;
        const heading = !chat && /^(#{1,6})\s+(.+)/.exec(line);
        const block = element(heading ? (heading[1].length === 1 ? "h3" : "h4") : "p");
        block.dir = "auto";
        formatLine(block, heading ? heading[2] : line, chat);
        parent.append(block);
    }
}

const sections = byId("sections");
const character = byId("characterText");
const journal = byId("journalText");
let pages = [];
let journalText = "";

export function clearDocuments() {
    pages = [];
    journalText = "";
    const name = byId("name");
    delete name.dataset.i18n;
    name.textContent = "";
    sections.replaceChildren();
    character.replaceChildren();
    journal.replaceChildren();
}

function renderSection(page) {
    const block = element("section");
    const text = page.markdown.replace(/<!--[\s\S]*?-->/g, "").trim();
    if (!text.startsWith("# ")) {
        const heading = element("h3", page.title);
        heading.dir = "auto";
        block.append(heading);
    }
    paragraphs(block, text);
    if (!page.hasContent) block.append(translated(element("p", "", "empty"), "web.client.undiscovered"));
    return block;
}

function showPages() {
    const shown = sections.value === "all" ? pages : [pages[Number(sections.value)]];
    character.replaceChildren(...shown.map(renderSection));
    if (!shown.length) character.append(translated(element("p", "", "empty"), "web.client.emptySheet"));
    character.scrollTop = 0;
}
sections.onchange = showPages;

export function showDocuments(campaign, reset, changes) {
    if (reset || "characterName" in changes) {
        const name = byId("name");
        if (campaign.characterName) {
            delete name.dataset.i18n;
            name.textContent = campaign.characterName;
        } else translated(name, "web.client.protagonist");
    }
    const next = campaign.characterSections;
    if (!reset && changes.sectionChanges) {
        const scroll = character.scrollTop;
        for (const { index, section } of changes.sectionChanges) {
            if (section.title !== pages[index].title) sections.options[index + 1].text = section.title;
            const position = sections.value === "all" ? index : Number(sections.value) === index ? 0 : -1;
            if (position >= 0) character.children[position].replaceWith(renderSection(section));
        }
        pages = next;
        character.scrollTop = scroll;
    } else if (reset || (pages !== next && (next.length !== pages.length || next.some((p, i) =>
        p.title !== pages[i].title || p.markdown !== pages[i].markdown || p.hasContent !== pages[i].hasContent)))) {
        const previous = reset ? null : pages[Number(sections.value)]?.title;
        const scroll = reset ? 0 : character.scrollTop;
        pages = next;
        sections.replaceChildren(translated(new Option("", "all"), "web.client.fullSheet"));
        pages.forEach((page, i) => {
            const option = new Option(page.title, String(i), false, page.title === previous);
            option.dir = "auto";
            sections.add(option);
        });
        showPages();
        character.scrollTop = scroll;
    }
    if (reset || campaign.journal !== journalText) {
        const scroll = reset ? 0 : journal.scrollTop;
        const entry = changes.journalAppend?.text;
        // A new journal entry starts after a blank line. Partial lines need reparsing.
        if (!reset && journalText.trim() && entry?.startsWith("\n\n")) {
            paragraphs(journal, entry);
        } else {
            journal.replaceChildren();
            if (campaign.journal.trim()) paragraphs(journal, campaign.journal);
            else journal.append(translated(element("p", "", "empty"), "web.client.emptyJournal"));
        }
        journalText = campaign.journal;
        journal.scrollTop = scroll;
    }
}

export function conversation(id, send, clear) {
    const panel = byId(id);
    const advisor = id === "advise";
    panel.append(byId("chatTemplate").content.cloneNode(true));
    const title = advisor ? "web.ui.advisor" : "web.ui.master";
    translated(panel.querySelector("h2"), title);
    const log = panel.querySelector("article");
    log.dataset.i18nAriaLabel = title;
    const input = panel.querySelector("textarea");
    input.dataset.i18nPlaceholder = advisor ? "web.client.advicePlaceholder" : "web.client.actionPlaceholder";
    input.dataset.i18nAriaLabel = advisor ? "web.client.adviceLabel" : "web.client.actionLabel";
    const submit = panel.querySelector(".compose button");
    submit.dataset.i18nAriaLabel = advisor ? "web.client.sendAdvice" : "web.client.sendAction";
    const clearButton = panel.querySelector(".clear");
    clearButton.hidden = !advisor;
    clearButton.onclick = clear;
    const search = panel.querySelector(".find");
    const lookup = panel.querySelector(".lookup");
    const query = lookup.querySelector("input");
    const [previous, next] = lookup.querySelectorAll("button");
    const hits = lookup.querySelector("output");
    let matches = [], cursor = 0, lines = [], enabled = false, follow = true;

    function jump(step = 0, scrollIntoView = true) {
        log.querySelector(".found")?.classList.remove("found");
        next.disabled = previous.disabled = matches.length < 2;
        const total = matches.length;
        hits.value = total ? ((cursor + step + total) % total + 1) + "/" + total : query.value ? "0" : "";
        if (total) {
            cursor = (cursor + step + total) % total;
            matches[cursor].classList.add("found");
            if (scrollIntoView) matches[cursor].scrollIntoView({ block: "center" });
        }
    }
    function find(keepPosition = false) {
        const current = matches[cursor];
        const needle = query.value.toLocaleLowerCase(language).trim();
        matches = needle ? [...log.children].filter(el => el.textContent.toLocaleLowerCase(language).includes(needle)) : [];
        cursor = keepPosition ? Math.max(matches.indexOf(current), 0) : 0;
        jump(0, !keepPosition);
    }
    search.onclick = () => {
        lookup.hidden = !lookup.hidden;
        search.setAttribute("aria-expanded", String(!lookup.hidden));
        if (lookup.hidden) query.value = "";
        else query.focus();
        find();
    };
    query.oninput = () => find();
    query.onkeydown = e => { if (e.key === "Enter" && !e.isComposing) jump(e.shiftKey ? -1 : 1); };
    previous.onclick = () => jump(-1);
    next.onclick = () => jump(1);
    function allow() { submit.disabled = !enabled || !input.value.trim(); }
    input.oninput = allow;
    input.onkeydown = e => {
        if (e.key === "Enter" && (e.ctrlKey || e.metaKey) && !e.isComposing) input.form.requestSubmit();
    };
    input.form.onsubmit = e => {
        e.preventDefault();
        if (submit.disabled) return;
        const draft = input.value;
        follow = true;
        send(draft.trim(), () => {
            if (input.value === draft) input.value = "";
            allow();
        });
    };
    log.onscroll = () => {
        if (!panel.hidden) follow = log.scrollHeight - log.scrollTop - log.clientHeight < 60;
    };
    function scroll() {
        if (follow && !panel.hidden && !query.value) log.scrollTop = log.scrollHeight;
    }
    new ResizeObserver(scroll).observe(log);

    return {
        localize() { if (query.value) find(true); },
        enable(value, canClear) {
            enabled = value;
            clearButton.disabled = !canClear;
            allow();
        },
        render(history, reset, appendFrom) {
            if (reset) {
                input.value = "";
                follow = true;
            }
            const rebuild = reset || history.length < lines.length ||
                (appendFrom === undefined && lines.some((line, i) =>
                    line.text !== history[i].text || line.speaker !== history[i].speaker));
            if (rebuild) {
                log.replaceChildren();
                lines = [];
                query.value = "";
                lookup.hidden = true;
                search.setAttribute("aria-expanded", "false");
                find();
            }
            const start = appendFrom ?? lines.length;
            if (!start) {
                log.replaceChildren();
                if (!history.length) log.append(translated(element("p", "", "empty"),
                    advisor ? "web.client.emptyAdvice" : "web.client.emptyAction"));
            }
            lines = history;
            if (start === history.length) return;
            const fragment = document.createDocumentFragment();
            for (let index = start; index < history.length; index++) {
                const { speaker, text } = history[index];
                const mine = speaker === "player";
                const message = element("div", "", mine ? "message mine" : "message");
                const label = mine ? "web.client.player" : speaker === "advisor" ? "web.ui.advisor" : "web.ui.master";
                message.append(translated(element("b"), label));
                if (mine) {
                    const paragraph = element("p", text);
                    paragraph.dir = "auto";
                    message.append(paragraph);
                } else paragraphs(message, text, true);
                fragment.append(message);
            }
            log.append(fragment);
            if (query.value) find();
            scroll();
        }
    };
}
