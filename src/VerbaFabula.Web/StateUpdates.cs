using System.Collections.Immutable;
using VerbaFabula.Application;
using VerbaFabula.Core;
using Fields = System.Collections.Generic.Dictionary<string, object?>;

namespace VerbaFabula.Web;

// Only the public wire representation belongs here. Application decides what changed.
internal static class StateUpdates
{
    internal static Fields Project(SessionUpdate update)
    {
        var s = update.State;
        Fields result = new() { ["content"] = update.Cursor, ["version"] = s.Version };
        if (update.BaseCursor is Guid cursor) result["baseContent"] = cursor;

        void Set(Fields target, string key, SessionField field, object? value)
        {
            if (update.Changed(field)) target[key] = value;
        }

        Set(result, "operationId", SessionField.OperationId, s.OperationId);
        Set(result, "operation", SessionField.Operation, s.Operation?.ToString());
        Set(result, "cancelling", SessionField.Cancelling, s.Cancelling);
        Set(result, "stopping", SessionField.Stopping, s.Stopping);
        Set(result, "idle", SessionField.Idle, s.Idle);
        Set(result, "inMenu", SessionField.InMenu, s.InMenu);
        Set(result, "agentsAvailable", SessionField.AgentsAvailable, s.AgentsAvailable);
        Set(result, "agentNotice", SessionField.AgentNotice, s.AgentNotice);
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
        if (update.Changed(SessionField.Status) || update.Changed(SessionField.Operation))
            result["status"] = s.Operation is null ? null : s.Status;

        if (s.Notes is { } n)
        {
            var notes = new Fields();
            Set(notes, "inUse", SessionField.NotesInUse, n.InUse);
            Set(notes, "pending", SessionField.NotesPending, n.Pending);
            Set(notes, "error", SessionField.NotesError, n.Error);
            Set(notes, "status", SessionField.NotesStatus, n.Status);
            Set(notes, "revision", SessionField.NotesRevision, n.Revision);
            if (notes.Count != 0) result["notes"] = notes;
        }
        else if (update.Changed(SessionField.NotesInUse)) result["notes"] = null;

        var catalog = new Fields();
        if (update.SettingsChanged)
            catalog["settings"] = s.Catalog.Settings.Select(a => new { a.Id, a.Title, a.Description, a.DefaultCharacter });
        if (update.CampaignsChanged)
            catalog["campaigns"] = s.Catalog.Campaigns.Select(a => new
                { a.Selection, a.SettingId, a.SettingTitle, a.Number, a.CharacterName, a.UpdatedAt });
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
            Set(fields, "month", SessionField.Month, scene.Month);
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
}
