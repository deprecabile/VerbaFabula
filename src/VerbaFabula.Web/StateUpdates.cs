using System.Collections.Immutable;
using VerbaFabula.Application;
using VerbaFabula.Core;
using VerbaFabula.Localization;
using Fields = System.Collections.Generic.Dictionary<string, object?>;

namespace VerbaFabula.Web;

// Only the public wire representation belongs here. Application decides what changed.
internal static class StateUpdates
{
    internal static Fields Project(SessionUpdate update)
    {
        var s = update.State;
        var loc = WebLocalization.For(s.UiLanguage);
        bool languageChanged = update.Changed(SessionField.UiLanguage);
        bool campaignLanguageChanged = update.Changed(SessionField.CampaignLanguage);
        Fields result = new() { ["content"] = update.Cursor, ["version"] = s.Version, ["creatorVersion"] = s.CreatorVersion };
        if (update.BaseCursor is Guid cursor) result["baseContent"] = cursor;

        void Set(Fields target, string key, SessionField field, object? value)
        {
            if (update.Changed(field)) target[key] = value;
        }

        if (languageChanged) result["uiLanguage"] = loc.Locale;
        Set(result, "operationId", SessionField.OperationId, s.OperationId);
        Set(result, "operation", SessionField.Operation, s.Operation?.ToString());
        Set(result, "cancelling", SessionField.Cancelling, s.Cancelling);
        Set(result, "stopping", SessionField.Stopping, s.Stopping);
        Set(result, "idle", SessionField.Idle, s.Idle);
        Set(result, "inMenu", SessionField.InMenu, s.InMenu);
        Set(result, "agentsAvailable", SessionField.AgentsAvailable, s.AgentsAvailable);
        if (languageChanged || update.Changed(SessionField.AgentNotice))
        {
            var (code, message) = AgentNotice(loc, s.AgentNotice);
            result["agentNotice"] = message;
            result["agentNoticeCode"] = code;
        }
        Set(result, "canCreate", SessionField.CanCreate, s.CanCreate);
        Set(result, "canLoad", SessionField.CanLoad, s.CanLoad);
        Set(result, "canAct", SessionField.CanAct, s.CanAct);
        Set(result, "canAdvise", SessionField.CanAdvise, s.CanAdvise);
        Set(result, "canPrepare", SessionField.CanPrepare, s.CanPrepare);
        Set(result, "canLeave", SessionField.CanLeave, s.CanLeave);
        Set(result, "canCancel", SessionField.CanCancel, s.CanCancel);
        Set(result, "cancellable", SessionField.Cancellable, s.Cancellable);
        Set(result, "canClearAdvisor", SessionField.CanClearAdvisor, s.CanClearAdvisor);
        // Never send local exception or catalog diagnostics to the browser.
        if (languageChanged || update.Changed(SessionField.Status) || update.Changed(SessionField.Operation))
            result["status"] = s.Operation is null ? null : Progress(loc, s.Status);

        if (s.Notes is { } n)
        {
            var notes = new Fields();
            Set(notes, "inUse", SessionField.NotesInUse, n.InUse);
            Set(notes, "pending", SessionField.NotesPending, n.Pending);
            Set(notes, "error", SessionField.NotesError, n.Error);
            if (languageChanged || update.Changed(SessionField.NotesStatus) || update.Changed(SessionField.NotesError))
            {
                string code = NoteStatusCode(n);
                notes["status"] = loc.Text(code);
                notes["statusCode"] = code;
            }
            Set(notes, "revision", SessionField.NotesRevision, n.Revision);
            if (notes.Count != 0) result["notes"] = notes;
        }
        else if (update.Changed(SessionField.NotesInUse)) result["notes"] = null;

        var catalog = new Fields();
        if (languageChanged || campaignLanguageChanged)
            catalog["campaignLanguage"] = NarrativePresentation.Name(s.CampaignLanguage, loc.Code);
        if (languageChanged || campaignLanguageChanged || update.SettingsChanged)
            catalog["settings"] = s.Catalog.Settings.Select(loc.Preview).Select(a => new
            {
                a.Id, a.Title, a.Description, a.DefaultCharacter, a.TranslationNeeded
            });
        if (update.CampaignsChanged || (languageChanged && !s.Catalog.Campaigns.IsEmpty))
            catalog["campaigns"] = s.Catalog.Campaigns.Select(a => new
            {
                a.Selection, a.SettingId, a.SettingTitle, a.Number, a.CharacterName, a.UpdatedAt,
                Language = NarrativePresentation.Name(a.Language, loc.Code)
            });
        if (catalog.Count > 0) result["catalog"] = catalog;

        if (s.Campaign is not { } c)
        {
            if (update.IsFull) result["campaign"] = null;
            return result;
        }
        var changes = new Fields();
        if (update.IsFull) changes["sessionId"] = c.SessionId;
        Set(changes, "characterName", SessionField.CharacterName, c.CharacterName);
        Set(changes, "settingTitle", SessionField.SettingTitle, c.SettingTitle);
        Set(changes, "number", SessionField.Number, c.Number);
        Set(changes, "turn", SessionField.Turn, c.Turn);
        Set(changes, "phase", SessionField.Phase, c.Phase.ToString());
        Set(changes, "needsPreparation", SessionField.NeedsPreparation, c.NeedsPreparation);
        if (c.Scene is { } scene)
        {
            var fields = new Fields();
            Set(fields, "locationName", SessionField.LocationName, scene.LocationName);
            Set(fields, "day", SessionField.Day, scene.Day);
            if (update.Changed(SessionField.Month) || (languageChanged && c.Gregorian))
                fields["month"] = NarrativePresentation.Month(scene.Month, c.Gregorian, loc.Culture);
            Set(fields, "year", SessionField.Year, scene.Year);
            Set(fields, "time", SessionField.Time, scene.Time);
            Set(fields, "temperatureC", SessionField.TemperatureC, scene.TemperatureC);
            Set(fields, "weather", SessionField.Weather, scene.Weather);
            if (fields.Count != 0) changes["scene"] = fields;
        }
        else if (update.Changed(SessionField.Day)) changes["scene"] = null;

        Chat(changes, "gameChat", c.GameChat, update.GameChat);
        Chat(changes, "advisorChat", c.AdvisorChat, update.AdvisorChat);
        if (update.Journal.AppendFrom is int from)
            changes["journalAppend"] = new { from, text = c.Journal[from..] };
        else if (update.Journal.Changed) changes["journal"] = c.Journal;

        if (update.ReplaceSections)
            changes["characterSections"] = c.CharacterSections.Select(Section);
        else if (update.SectionsChanged)
            changes["sectionChanges"] = update.ChangedSections.Select(index =>
                new { index, section = Section(c.CharacterSections[index]) });
        if (changes.Count > 0) result["campaign"] = changes;
        return result;
    }

    private static void Chat(Fields changes, string key, ImmutableArray<ChatLine> lines, SequenceChange change)
    {
        if (change.AppendFrom is int from) changes[key + "Append"] = new { from, items = Lines(lines, from) };
        else if (change.Changed) changes[key] = Lines(lines, 0);
    }

    private static IEnumerable<object> Lines(ImmutableArray<ChatLine> lines, int from)
    {
        for (var i = from; i < lines.Length; i++)
            yield return new { lines[i].Speaker, lines[i].Text };
    }

    private static object Section(CharacterSection section) => new { section.Title, section.Markdown, section.HasContent };

    internal static string Progress(WebLocalization loc, AppMessage? message)
    {
        if (message?.Code is "engine.translating" or "engine.checkingModels" &&
            message.Arguments.GetValueOrDefault("current") is int current &&
            message.Arguments.GetValueOrDefault("total") is int total && current > 0 && current <= total)
        {
            return loc.Text(message.Code).Replace("{current}", current.ToString(loc.Culture), StringComparison.Ordinal)
                .Replace("{total}", total.ToString(loc.Culture), StringComparison.Ordinal);
        }
        return loc.Text(message?.Code switch
        {
            "engine.opening" or "engine.curating" or "engine.character" or "engine.repair" or
            "engine.ideas" or "engine.plots" or "session.refreshing" or "session.deleting" or
            "session.creating" or "session.loading" or "session.leaving" or "session.cancelling" or
            "session.acting" or "session.advising" or "session.clearingAdvisor" or "session.preparing" => message.Code,
            _ => "web.client.busy"
        });
    }

    internal static bool IsPublicNoteStatus(string code) =>
        code is "notes.personal" or "notes.openFailed" or "notes.dirty" or "notes.saving" or "notes.saved" or "notes.failed";

    internal static string NoteStatusCode(NotesState state, bool saved = true) =>
        !saved ? "notes.failed" : IsPublicNoteStatus(state.Status.Code) ? state.Status.Code :
            state.Error ? "notes.failed" : "notes.personal";

    private static (string? Code, string? Message) AgentNotice(WebLocalization loc, AppMessage? notice)
    {
        if (notice is null) return (null, null);
        if (notice.Code == "agents.initialSaveFailed" && ProviderName(notice, "provider") is { } provider)
            return (notice.Code + ":" + provider, loc.Text(notice.Code).Replace("{provider}", provider, StringComparison.Ordinal));
        if (notice.Code == "agents.providerFallback" && ProviderName(notice, "preferred") is { } preferred &&
            ProviderName(notice, "selected") is { } selected)
        {
            var text = loc.Text(notice.Code).Replace("{preferred}", preferred, StringComparison.Ordinal)
                .Replace("{selected}", selected, StringComparison.Ordinal);
            return (notice.Code + ":" + selected, text);
        }
        return ("web.status.agentSettings", loc.Text("web.status.agentSettings"));
    }

    private static string? ProviderName(AppMessage notice, string key) =>
        notice.Arguments.GetValueOrDefault(key) is string name && name is "Google Antigravity" or "OpenAI Codex" or "Claude Code"
            ? name : null;
}
