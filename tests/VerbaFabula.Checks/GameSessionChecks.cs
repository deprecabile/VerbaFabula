using System.Collections.Concurrent;
using System.Text.Json;
using VerbaFabula.Application;
using VerbaFabula.Core;

internal static class GameSessionChecks
{
    public static async Task RunAsync(string root, string settings)
    {
        var store = new CampaignStore(settings, Path.Combine(root, "session-saves"));
        var runner = new ScriptedRunner { CharacterQuestions = 1 };
        IGameSessionHost session = new GameSessionManager(store, runner);
        var changes = new ConcurrentQueue<GameSessionState>();
        session.StateChanged += changes.Enqueue;
        var initial = session.ReadUpdate();
        Check(initial.State is { UiLanguage: "eng", CampaignLanguage.Code: "eng" }, "lingua iniziale");
        session.SetLanguages("es", new("it"));
        var localized = session.ReadUpdate(initial.Cursor);
        session.SetLanguages("spa", new("ita"));
        Check(localized.State is { UiLanguage: "spa", CampaignLanguage.Code: "ita" } &&
            localized.ChangedFields.SetEquals([SessionField.UiLanguage, SessionField.CampaignLanguage]) &&
            session.ReadUpdate().Cursor == localized.Cursor, "delta della lingua pubblicato una sola volta per codici equivalenti");
        await session.RefreshCatalogAsync();
        Check(session.Current is { CanCreate: true, CanLoad: false } &&
            (await session.CreateCampaignAsync("high_fantasy", " ")).Outcome == CommandOutcome.Rejected, "catalogo e scelta personaggio");
        var unavailable = new AppMessage("agents.providerUnavailable", ("provider", "OpenAI Codex"));
        session.SetAgentAvailability(false, unavailable);
        Check(!session.Current.CanCreate && session.Current.AgentNotice == unavailable &&
            (await session.CreateCampaignAsync("high_fantasy", null)) is
                { Outcome: CommandOutcome.Rejected, Message.Code: "session.commandUnavailable" } &&
            store.ListCampaigns().Count == 0 && session.Current.InMenu, "creazione senza CLI bloccata prima della scrittura");
        session.SetAgentAvailability(true);
        var created = await session.CreateCampaignAsync("high_fantasy", null);
        Check(created.Outcome == CommandOutcome.Completed &&
            session.Current is { CanAct: true, CanAdvise: false, Campaign.Phase: CampaignPhase.AwaitingAnswer },
            "chiarimento iniziale");
        var id = session.Current.Campaign!.SessionId;
        Check((await session.AdviseAsync(id, "Consiglio?")).Outcome == CommandOutcome.Rejected, "fase non valida");
        runner.FailAuthorOnce = true;
        var partial = await session.ActAsync(id, "Vengo dal porto");
        Check(partial is { Outcome: CommandOutcome.Failed, MessageRecorded: true } &&
            session.Current is { CanPrepare: true, CanAct: false, PreparationNotice: not null } &&
            session.Current.PreparationNotice == partial.Message, "risposta salvata prima del fallimento dell’Autore");
        session.SetAgentAvailability(false);
        Check(!session.Current.CanPrepare &&
            (await session.RetryPreparationAsync(id)).Outcome == CommandOutcome.Rejected, "ripresa senza CLI");
        session.SetAgentAvailability(true);
        Check((await session.RetryPreparationAsync(id)).Outcome == CommandOutcome.Completed &&
            session.Current is { CanPrepare: false, CanAct: true, CanAdvise: true, Campaign.Turn: 1, PreparationNotice: null }, "ripresa della preparazione");

        var selected = store.ListCampaigns().Single();
        try
        {
            store.DeleteCampaign(selected);
            throw new InvalidOperationException("Campagna aperta eliminata.");
        }
        catch (InvalidOperationException ex) when (AppMessage.FromException(ex).Code == "save.inUse") { }

        var first = new TaskCompletionSource<GameSessionState>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<GameSessionState>(TaskCreationOptions.RunContinuationsAsynchronously);
        void First(GameSessionState state)
        {
            if (state is { Idle: true, Campaign.Turn: 2 }) first.TrySetResult(state);
        }
        void Second(GameSessionState state)
        {
            if (state is { Idle: true, Campaign.Turn: 2 }) second.TrySetResult(state);
        }
        session.StateChanged += First;
        session.StateChanged += Second;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.BeforeSceneOnce = () => { started.SetResult(); return resume.Task; };
        var action = session.ActAsync(id, "parlo");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        session.StateChanged -= Second;
        var running = session.Current;
        Check(running is { Operation: GameOperation.Act, CanCancel: true, CanAct: false, Campaign.Turn: 1 } &&
            (await session.ActAsync(id, "duplicato")).Outcome == CommandOutcome.Rejected &&
            (await session.AdviseAsync(id, "domanda")).Outcome == CommandOutcome.Rejected &&
            (await session.LeaveCampaignAsync(id)).Outcome == CommandOutcome.Rejected, "comandi concorrenti respinti");
        session.StateChanged += Second;
        resume.SetResult();
        Check(await action is { Outcome: CommandOutcome.Completed, MessageRecorded: true }, "azione acquisita una volta");
        await Task.WhenAll(first.Task, second.Task).WaitAsync(TimeSpan.FromSeconds(10));
        Check(first.Task.Result == second.Task.Result && running.Campaign!.Turn == 1 &&
            session.Current.Campaign!.GameChat.Count(line => line.Text == "parlo") == 1, "osservatori e snapshot immutabili");
        session.StateChanged -= First;
        session.StateChanged -= Second;

        var advice = await session.AdviseAsync(id, "Che cosa so?");
        Check(advice.MessageRecorded && session.Current is { CanClearAdvisor: true, Campaign.Turn: 2 }, "consulenza");
        await session.ClearAdvisorChatAsync(id);
        Check(!session.Current.CanClearAdvisor && session.Current.Campaign!.AdvisorChat.IsEmpty, "pulizia consulenze");

        var invalid = await session.ActAsync(id, "risposta corrotta");
        Check(invalid is { Outcome: CommandOutcome.Failed, MessageRecorded: false } &&
            session.Current.Campaign!.Turn == 2, "bozza conservata dopo errore");
        bool cancelled = false;
        runner.AfterWikiEditOnce = () =>
        {
            if (!session.CancelCurrentOperation(running.OperationId))
                cancelled = session.CancelCurrentOperation(session.Current.OperationId);
        };
        var aborted = await session.ActAsync(id, "annulla");
        Check(cancelled && aborted is { Outcome: CommandOutcome.Cancelled, MessageRecorded: false } &&
            session.Current.Campaign!.Turn == 2, "annullamento indirizzato alla richiesta corretta");

        PlayingCampaign? intermediate = null;
        runner.AfterReviewEditOnce = () =>
        {
            intermediate = session.Current.Campaign;
            session.CancelCurrentOperation(session.Current.OperationId);
        };
        var review = await session.ActAsync(id, "chiudo arco");
        Check(review is { Outcome: CommandOutcome.Cancelled, MessageRecorded: true } && intermediate?.Turn == 3 &&
            store.Read(selected.Path).PendingWikiReview, "turno già confermato durante la revisione");
        var snapshot = JsonSerializer.Serialize(session.Current);
        Check(!snapshot.Contains("SEGRETO") && !snapshot.Contains("session-saves") &&
            !snapshot.Contains("WorkspacePath") && !snapshot.Contains("GameMasterSession"), "proiezione pubblica");
        await session.LeaveCampaignAsync(id);
        var selection = session.Current.Catalog.Campaigns.Single().Selection;
        Check(session.Current.InMenu && session.Notes is null, "ritorno al catalogo");
        session.SetAgentAvailability(false);
        await session.LoadCampaignAsync(selection);
        var browsing = session.Current.Campaign!.SessionId;
        Check(session.Current is { CanAct: false, CanAdvise: false, CanPrepare: false, CanLeave: true } &&
            (await session.ActAsync(browsing, "azione")).Outcome == CommandOutcome.Rejected &&
            (await session.AdviseAsync(browsing, "domanda")).Outcome == CommandOutcome.Rejected &&
            store.Read(selected.Path).PendingWikiReview, "consultazione senza CLI con revisione rinviata");
        await session.LeaveCampaignAsync(browsing);
        Check(session.Current.CanDelete, "eliminazione disponibile senza CLI");
        session.SetAgentAvailability(true);
        await session.LoadCampaignAsync(selection);
        Check(session.Current.Campaign is { Turn: 3 } reopened && reopened.SessionId != id &&
            !store.Read(selected.Path).PendingWikiReview &&
            (await session.ActAsync(id, "vecchia azione")).Outcome == CommandOutcome.Rejected, "nuova apertura e revisione pendente");
        await session.LeaveCampaignAsync(session.Current.Campaign!.SessionId);
        var current = session.Current.Catalog.Campaigns.Single().Selection;
        Check((await session.DeleteCampaignAsync(selection)).Outcome == CommandOutcome.Rejected &&
            (await session.DeleteCampaignAsync(current)).Outcome == CommandOutcome.Completed &&
            !session.Current.CanLoad, "selezione obsoleta e rilascio del blocco");

        await session.CreateCampaignAsync("high_fantasy", null);
        Task<CommandResult>? shutdown = null;
        runner.AfterWikiEditOnce = () => shutdown = session.ShutdownAsync();
        var pending = await session.ActAsync(session.Current.Campaign!.SessionId, "chiusura");
        Check(pending.Outcome == CommandOutcome.Cancelled && shutdown is not null &&
            (await shutdown).Outcome == CommandOutcome.Completed && session.Current is { Stopping: true, Campaign: null } &&
            (await session.RefreshCatalogAsync()).Outcome == CommandOutcome.Rejected, "arresto durante il turno");
        store.DeleteCampaign(store.ListCampaigns().Single());
        var versions = changes.Select(change => change.Version).ToArray();
        Check(versions.Length > 0 && versions.Zip(versions.Skip(1)).All(pair => pair.Second > pair.First), "notifiche ordinate");
        Console.WriteLine("OK sessione condivisa, comandi concorrenti, ripresa e arresto.");
    }

    private static void Check(bool condition, string scenario)
    {
        if (!condition) throw new InvalidOperationException($"Sessione: {scenario}");
    }
}
