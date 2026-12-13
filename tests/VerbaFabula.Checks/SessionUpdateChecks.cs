using System.Text.Json;
using VerbaFabula.Application;
using VerbaFabula.Core;
using VerbaFabula.Web;

internal static class SessionUpdateChecks
{
    internal static void Run()
    {
        var feed = new SessionUpdates();
        var state = new GameSessionState();
        void Publish(PlayingCampaign? campaign, NotesState? notes = null)
        {
            var next = state with { Campaign = campaign, Version = state.Version + 1, Notes = notes };
            var revision = campaign == null || ReferenceEquals(campaign, state.Campaign)
                ? null : CampaignRevision.Compare(state.Campaign, campaign);
            feed.Record(state, next, revision);
            state = next;
        }
        SessionUpdate Read(Guid? cursor = null) => feed.Read(state, cursor);
        static byte[] Encode(SessionUpdate update) =>
            JsonSerializer.SerializeToUtf8Bytes(StateUpdates.Project(update), JsonSerializerOptions.Web);

        var campaign = new PlayingCampaign(Guid.NewGuid(), "Isola", 1, "Ada", 500, CampaignPhase.Playing, false,
            new("porto", "Porto", 1, "Giugno", 1243, "18:35", 12, "Pioggia"),
            "Diario precedente 📖", [.. Enumerable.Range(1, 500).SelectMany(i => new ChatLine[]
            {
                new("Giocatore", $"Osservo il porto al turno {i}."),
                new("Game Master", $"Sul molo della città arriva la nave numero {i}.")
            })], [new("Consulente", "Parere iniziale")],
            [new("riservato-1", "Biografia", "Una corriera.", true), new("riservato-2", "Borsa", "Una moneta.", true)]);
        Publish(campaign, new());
        var initial = Read();
        Check(initial.IsFull && Read(initial.Cursor).GameChat == default, "prima lettura e stato immutato");
        var next = campaign with
        {
            Turn = 501,
            Scene = campaign.Scene! with { Time = "18:36" },
            Journal = campaign.Journal + "\n\nIl molo è chiuso.",
            GameChat = [.. campaign.GameChat, new("Giocatore", "Cerco Lia."), new("Game Master", "Lia è sul molo.")],
            AdvisorChat = [.. campaign.AdvisorChat],
            CharacterSections = [campaign.CharacterSections[0], campaign.CharacterSections[1] with { Markdown = "Due monete." }]
        };
        Publish(next, new());
        var update = Read(initial.Cursor);
        Check(update.ChangedFields.SetEquals([SessionField.Turn, SessionField.Time]) &&
            update.GameChat.AppendFrom == 1000 && !update.AdvisorChat.Changed &&
            update.Journal.AppendFrom == campaign.Journal.Length && !update.ReplaceSections &&
            update.ChangedSections.SequenceEqual([1]), "turno, ora, coda del diario e sola sezione cambiata");
        var small = Encode(update);
        var full = Encode(Read());
        var json = JsonSerializer.Deserialize<JsonElement>(small);
        var changes = json.GetProperty("campaign");
        Check(small.Length * 50 < full.Length && !json.ToString().Contains("riservato-") &&
            !json.ToString().Contains("corriera") && !json.ToString().Contains("Diario precedente") &&
            changes.GetProperty("scene").EnumerateObject().Single().Name == "time" &&
            changes.GetProperty("sectionChanges").GetArrayLength() == 1 &&
            changes.GetProperty("gameChatAppend").GetProperty("items").GetArrayLength() == 2,
            "payload proporzionale ai soli dati nuovi");
        Console.WriteLine($"OK 500 turni simulati, JSON completo {full.Length} byte, incrementale {small.Length} byte.");

        Publish(next, new(Revision: 1));
        var note = Read(update.Cursor);
        Check(note.ChangedFields.SetEquals([SessionField.NotesRevision]) &&
            !note.SectionsChanged && !note.GameChat.Changed && !note.Journal.Changed, "solo revisione note");
        var cleared = next with { AdvisorChat = [] };
        Publish(cleared);
        var replaced = cleared with { AdvisorChat = [new("Consulente", "Nuovo parere")],
            Journal = "Diario riscritto", Scene = null, CharacterSections = [] };
        Publish(replaced);
        var after = Read(update.Cursor);
        Check(after.AdvisorChat == new SequenceChange(true) && !after.GameChat.Changed &&
            after.Journal == new SequenceChange(true) && after.ReplaceSections, "reset seguito da ricrescita");
        var patch = JsonSerializer.Deserialize<JsonElement>(Encode(after)).GetProperty("campaign");
        Check(patch.GetProperty("scene").ValueKind == JsonValueKind.Null &&
            patch.GetProperty("advisorChat")[0].GetProperty("text").GetString() == "Nuovo parere" &&
            !patch.TryGetProperty("advisorChatAppend", out _), "sostituzione e azzeramento esplicito");
        Publish(replaced with { GameChat = replaced.GameChat.SetItem(0, new("Giocatore", "Correzione")) });
        Check(Read(after.Cursor).GameChat == new SequenceChange(true), "correzione a parità di lunghezza");
        for (int i = 0; i < SessionUpdates.Capacity; i++) Publish(state.Campaign, new(Revision: i));
        Check(Read(after.Cursor).IsFull && Read(Guid.NewGuid()).IsFull, "cursori scaduti e sconosciuti");
        var old = Read();
        Publish(replaced with { SessionId = Guid.NewGuid() });
        Check(Read(old.Cursor).IsFull, "nuova apertura della campagna");
        var reopened = Read();
        Publish(null);
        Check(Read(reopened.Cursor).IsFull && Read().State.Campaign == null, "uscita al menu");
    }

    private static void Check(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException("Variazioni della sessione: " + scenario);
    }
}
