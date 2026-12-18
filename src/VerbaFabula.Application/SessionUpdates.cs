using System.Collections.Immutable;

namespace VerbaFabula.Application;

// AppendFrom is an index in the current snapshot (UTF-16 units for the journal).
// A changed sequence with no offset replaces the old sequence, including a clear.
public readonly record struct SequenceChange(bool Changed, int? AppendFrom = null);

public enum SessionField
{
    OperationId, Operation, Cancelling, Stopping, Idle, InMenu, CanCreate, CanLoad, CanAct, CanAdvise,
    CanPrepare, CanLeave, CanCancel, Cancellable, CanClearAdvisor, Status, AgentsAvailable, AgentNotice, PreparationNotice, UiLanguage, CampaignLanguage,
    NotesInUse, NotesPending, NotesError, NotesStatus, NotesRevision,
    CharacterName, SettingTitle, Number, Turn, Phase, NeedsPreparation,
    LocationName, Day, Month, Year, Time, TemperatureC, Weather
}

public sealed record SessionUpdate(
    Guid Cursor, Guid? BaseCursor, GameSessionState State, ImmutableHashSet<SessionField> ChangedFields,
    bool SettingsChanged, bool CampaignsChanged, SequenceChange GameChat, SequenceChange AdvisorChat,
    SequenceChange Journal, bool ReplaceSections, ImmutableArray<int> ChangedSections)
{
    public bool IsFull => BaseCursor is null;
    public bool SectionsChanged => ReplaceSections || !ChangedSections.IsEmpty;
    public bool Changed(SessionField field) => IsFull || ChangedFields.Contains(field);
}

internal sealed record CampaignRevision(bool GameContinues, bool AdvisorContinues, bool JournalContinues,
    ImmutableArray<int> Sections)
{
    internal static CampaignRevision Compare(PlayingCampaign? old, PlayingCampaign next)
    {
        if (old == null || old.SessionId != next.SessionId)
            return new(false, false, false, []);

        var changed = ImmutableArray.CreateBuilder<int>();
        for (int i = 0; i < next.CharacterSections.Length; i++)
            if (i >= old.CharacterSections.Length || next.CharacterSections[i] != old.CharacterSections[i])
                changed.Add(i);

        return new(next.GameChat.AsSpan().StartsWith(old.GameChat.AsSpan()),
            next.AdvisorChat.AsSpan().StartsWith(old.AdvisorChat.AsSpan()),
            next.Journal.StartsWith(old.Journal, StringComparison.Ordinal), changed.ToImmutable());
    }
}

// Owned by GameSessionManager under its gate. No old chat lines, wiki documents or
// journal bodies are kept. Independent observers can catch up after skipping events.
internal sealed class SessionUpdates
{
    internal const int Capacity = 64;
    private readonly Queue<Frame> recent = new();
    private Frame current = new(Guid.NewGuid(), Values(new()), 0, 0, [], default, default, default);

    private sealed record Frame(Guid Id, Dictionary<SessionField, object?> Fields, long Settings,
        long Saves, ImmutableArray<long> Sections, Series Game, Series Advisor, Series Journal);

    private readonly record struct Series(long Generation, int Length)
    {
        public Series Advance(bool continues, int length, long version) =>
            new(continues ? Generation : version, length);

        public SequenceChange Since(Series? previous) => previous is not { } prior || prior.Generation != Generation
            ? new(true) : prior.Length == Length ? default : new(true, prior.Length);
    }

    internal void Record(GameSessionState old, GameSessionState next, CampaignRevision? revision)
    {
        long version = next.Version;
        if (old.Campaign?.SessionId != next.Campaign?.SessionId)
            recent.Clear();
        else
        {
            recent.Enqueue(current);
            if (recent.Count >= Capacity) recent.Dequeue();
        }

        var frame = current with { Id = Guid.NewGuid(), Fields = Values(next) };
        if (!ReferenceEquals(old.Catalog, next.Catalog))
            frame = frame with
            {
                Settings = old.Catalog.Settings.AsSpan().SequenceEqual(next.Catalog.Settings.AsSpan()) ? frame.Settings : version,
                Saves = old.Catalog.Campaigns.AsSpan().SequenceEqual(next.Catalog.Campaigns.AsSpan()) ? frame.Saves : version
            };

        if (revision != null && next.Campaign is { } campaign)
        {
            var sections = frame.Sections;
            if (old.Campaign?.SessionId != campaign.SessionId || sections.Length != campaign.CharacterSections.Length)
                sections = [.. Enumerable.Repeat(version, campaign.CharacterSections.Length)];
            else if (!revision.Sections.IsEmpty)
            {
                var changed = sections.ToBuilder();
                foreach (int index in revision.Sections) changed[index] = version;
                sections = changed.MoveToImmutable();
            }
            frame = frame with
            {
                Sections = sections,
                Game = frame.Game.Advance(revision.GameContinues, campaign.GameChat.Length, version),
                Advisor = frame.Advisor.Advance(revision.AdvisorContinues, campaign.AdvisorChat.Length, version),
                Journal = frame.Journal.Advance(revision.JournalContinues, campaign.Journal.Length, version)
            };
        }
        current = frame;
    }

    internal SessionUpdate Read(GameSessionState state, Guid? since)
    {
        var prior = since == current.Id ? current : since.HasValue ? recent.FirstOrDefault(f => f.Id == since) : null;
        bool replace = prior == null || prior.Sections.Length != current.Sections.Length;
        var sections = ImmutableArray.CreateBuilder<int>();
        if (!replace && prior!.Sections != current.Sections)
            for (int i = 0; i < current.Sections.Length; i++)
                if (current.Sections[i] != prior.Sections[i]) sections.Add(i);

        var fields = ImmutableHashSet.CreateBuilder<SessionField>();
        if (prior != null && prior != current)
            foreach (var (field, value) in current.Fields)
                if (!Equals(value, prior.Fields[field])) fields.Add(field);

        return new(current.Id, prior?.Id, state, fields.ToImmutable(),
            current.Settings != prior?.Settings, current.Saves != prior?.Saves,
            current.Game.Since(prior?.Game), current.Advisor.Since(prior?.Advisor),
            current.Journal.Since(prior?.Journal), replace, sections.ToImmutable());
    }

    private static Dictionary<SessionField, object?> Values(GameSessionState s)
    {
        var c = s.Campaign;
        var scene = c?.Scene;
        return new()
        {
            [SessionField.UiLanguage] = s.UiLanguage,
            [SessionField.CampaignLanguage] = s.CampaignLanguage,
            [SessionField.PreparationNotice] = s.PreparationNotice,
            [SessionField.AgentsAvailable] = s.AgentsAvailable, [SessionField.AgentNotice] = s.AgentNotice,
            [SessionField.OperationId] = s.OperationId, [SessionField.Operation] = s.Operation,
            [SessionField.Cancelling] = s.Cancelling, [SessionField.Stopping] = s.Stopping,
            [SessionField.Idle] = s.Idle, [SessionField.InMenu] = s.InMenu,
            [SessionField.CanCreate] = s.CanCreate, [SessionField.CanLoad] = s.CanLoad,
            [SessionField.CanAct] = s.CanAct, [SessionField.CanAdvise] = s.CanAdvise,
            [SessionField.CanPrepare] = s.CanPrepare, [SessionField.CanLeave] = s.CanLeave,
            [SessionField.CanCancel] = s.CanCancel, [SessionField.Cancellable] = s.Cancellable,
            [SessionField.CanClearAdvisor] = s.CanClearAdvisor, [SessionField.Status] = s.Status,
            [SessionField.NotesInUse] = s.Notes?.InUse, [SessionField.NotesPending] = s.Notes?.Pending,
            [SessionField.NotesError] = s.Notes?.Error, [SessionField.NotesStatus] = s.Notes?.Status,
            [SessionField.NotesRevision] = s.Notes?.Revision,
            [SessionField.CharacterName] = c?.CharacterName, [SessionField.SettingTitle] = c?.SettingTitle,
            [SessionField.Number] = c?.Number, [SessionField.Turn] = c?.Turn,
            [SessionField.Phase] = c?.Phase, [SessionField.NeedsPreparation] = c?.NeedsPreparation,
            [SessionField.LocationName] = scene?.LocationName, [SessionField.Day] = scene?.Day,
            [SessionField.Month] = scene?.Month, [SessionField.Year] = scene?.Year,
            [SessionField.Time] = scene?.Time, [SessionField.TemperatureC] = scene?.TemperatureC,
            [SessionField.Weather] = scene?.Weather
        };
    }
}
