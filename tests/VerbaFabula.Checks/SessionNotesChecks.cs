using System.Text;
using VerbaFabula.Application;
using VerbaFabula.Core;

internal static class SessionNotesChecks
{
    public static async Task RunAsync(string root, string settings)
    {
        var store = new CampaignStore(settings, Path.Combine(root, "session-notes"));
        var campaign = store.Create(store.ListSettings().Single(s => s.Id == "high_fantasy"), null);
        IGameSessionHost session = new GameSessionManager(store, new ScriptedRunner());
        session.SetAgentAvailability(false);
        await session.RefreshCatalogAsync();
        await session.LoadCampaignAsync(session.Current.Catalog.Campaigns.Single().Selection);
        var notes = session.Notes!;
        var first = new Editor();
        var other = new Editor();
        Check(await notes.OpenAsync(first) == NotesAccess.Editing && !first.ReadOnly, "prima apertura");
        first.Edit("testo privato");
        Check(session.Current.Notes is { InUse: true, Pending: true, Status.Code: "notes.dirty" } && await notes.FlushAsync(first) &&
            session.Current.Notes is { InUse: true, Pending: false, Revision: 1, Status.Code: "notes.saved" },
            "la perdita di focus salva senza cedere l’editor");
        Check(await notes.OpenAsync(other) == NotesAccess.ReadOnly && other.ReadOnly &&
            other.Text == first.Text && !await notes.ReleaseAsync(other), "seconda interfaccia in sola lettura");
        first.Edit("ultima modifica");
        Check(await notes.ReleaseAsync(first) && first.ReadOnly && session.Current.Notes is { InUse: false, Revision: 2 } &&
            await notes.OpenAsync(other) == NotesAccess.Editing && other.Text == first.Text, "passaggio dell’editor");
        other.Edit("modifica in sospeso");
        other.FailCapture = true;
        Check(!await notes.ReleaseAsync(other) && session.Current.Notes is { InUse: true, Error: true, Pending: true } &&
            await notes.OpenAsync(first) == NotesAccess.ReadOnly && first.Text == "ultima modifica",
            "il rilascio fallito conserva l’esclusiva e il file");
        Check(await notes.OpenAsync(other) == NotesAccess.Editing && !other.ReadOnly &&
            other.Text == "modifica in sospeso", "riapertura senza perdere modifiche");
        var id = session.Current.Campaign!.SessionId;
        other.Decision = NotesDecision.Stay;
        Check((await session.LeaveCampaignAsync(id)) is { Outcome: CommandOutcome.Cancelled, Message.Code: "session.closeCancelled" } &&
            session.Current.CanLeave && !other.ReadOnly &&
            other.SaveError is { Code: "failure.io", Arguments.Count: 0 }, "annullamento uscita e dettagli sicuri");
        Check((await session.ShutdownAsync()).Outcome == CommandOutcome.Cancelled &&
            session.Current.CanLeave && !other.ReadOnly, "arresto annullato e sessione ancora utilizzabile");
        other.Decision = NotesDecision.Retry;
        Check((await session.LeaveCampaignAsync(id)).Outcome == CommandOutcome.Completed &&
            await notes.OpenAsync(first) == NotesAccess.Unavailable && session.Notes is null, "riprova e chiusura definitiva");
        await session.LoadCampaignAsync(session.Current.Catalog.Campaigns.Single().Selection);
        notes = session.Notes!;
        Check(await notes.OpenAsync(first) == NotesAccess.Editing && first.Text == "modifica in sospeso", "recupero dopo nuovo tentativo");
        first.Edit("da scartare");
        first.FailCapture = true;
        first.Decision = NotesDecision.Discard;
        Check((await session.ShutdownAsync()).Outcome == CommandOutcome.Completed &&
            Encoding.UTF8.GetString((await store.LoadNotesAsync(campaign.Path))!) == "modifica in sospeso", "scarto esplicito");

        var unreadable = new GameSessionManager(store, new ScriptedRunner());
        await unreadable.RefreshCatalogAsync();
        await unreadable.LoadCampaignAsync(unreadable.Current.Catalog.Campaigns.Single().Selection);
        var bad = new Editor { FailImport = true };
        Check(await unreadable.Notes!.OpenAsync(bad) == NotesAccess.Unavailable &&
            unreadable.Current.Notes is { Error: true, InUse: false } && !await unreadable.Notes.FlushAsync(bad),
            "importazione fallita senza salvataggio automatico");
        await unreadable.ShutdownAsync();
        Check(Encoding.UTF8.GetString((await store.LoadNotesAsync(campaign.Path))!) == "modifica in sospeso",
            "originale protetto");
        Console.WriteLine("OK note condivise, esclusiva, errori e chiusura.");
    }

    private sealed class Editor : INotesEditor
    {
        public event EventHandler? Changed;
        public string Text { get; private set; } = "";
        public bool ReadOnly { get; private set; }
        public bool FailCapture { get; set; }
        public bool FailImport { get; init; }
        public NotesDecision Decision { get; set; }
        public AppMessage? SaveError { get; private set; }

        public Task InvokeAsync(Func<Task> action) => action();
        public void SetReadOnly(bool value) => ReadOnly = value;
        public void LoadDocument(byte[]? rtf) => Text = FailImport ? throw new InvalidDataException() :
            rtf is null ? "" : Encoding.UTF8.GetString(rtf);
        public byte[] CaptureDocument() => FailCapture ? throw new IOException("Errore di prova") : Encoding.UTF8.GetBytes(Text);
        public NotesDecision ResolveSaveError(AppMessage? details)
        {
            SaveError = details;
            if (Decision == NotesDecision.Retry) FailCapture = false;
            return Decision;
        }

        public void Edit(string value)
        {
            Check(!ReadOnly, "editor attivo");
            Text = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private static void Check(bool condition, string scenario)
    {
        if (!condition) throw new InvalidOperationException($"Note di sessione: {scenario}");
    }
}
