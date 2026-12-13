// A missing field means "keep", while null, false, "" and [] are explicit changes.
// Never apply an append to a different snapshot or a different history length.
export function applyUpdate(state, response) {
    if (!Object.hasOwn(response, "baseContent")) return response;
    const { baseContent, ...changed } = response;
    if (!state || baseContent !== state.content || !changed.content || changed.version < state.version)
        return null;
    if (changed.content === state.content) return state;

    const next = { ...state, ...changed };
    if (changed.catalog) next.catalog = { ...state.catalog, ...changed.catalog };
    if (changed.notes) next.notes = { ...state.notes, ...changed.notes };
    if (!Object.hasOwn(changed, "campaign")) return next;

    const previous = state.campaign;
    if (!previous || !changed.campaign || "sessionId" in changed.campaign) return null;
    const { gameChatAppend, advisorChatAppend, journalAppend, sectionChanges, ...fields } = changed.campaign;
    const campaign = { ...previous, ...fields };
    if (fields.scene) campaign.scene = { ...previous.scene, ...fields.scene };
    const chats = [["gameChat", gameChatAppend], ["advisorChat", advisorChatAppend]];
    for (const [key, append] of chats) {
        if (!append) continue;
        if (key in fields || previous[key].length !== append.from || !Array.isArray(append.items)) return null;
    }
    if (journalAppend) {
        if ("journal" in fields || previous.journal.length !== journalAppend.from ||
            typeof journalAppend.text !== "string") return null;
        campaign.journal = previous.journal + journalAppend.text;
    }
    if (sectionChanges) {
        if ("characterSections" in fields || !Array.isArray(sectionChanges)) return null;
        const pages = previous.characterSections.slice();
        for (const { index, section } of sectionChanges) {
            if (!Number.isInteger(index) || index < 0 || index >= pages.length || !section) return null;
            pages[index] = section;
        }
        campaign.characterSections = pages;
    }
    // Only mutate after validating every offset. This tab owns the chat arrays and
    // processes one response at a time, so appending costs only the new messages.
    for (const [key, append] of chats)
        if (append) for (const item of append.items) campaign[key].push(item);
    next.campaign = campaign;
    return next;
}
