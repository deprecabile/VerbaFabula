using System.Text.Json;
using System.Text.Json.Nodes;
using VerbaFabula.Core;

internal static class EngineChecks
{
    private static readonly JsonSerializerOptions SceneJson = new(JsonSerializerDefaults.Web);

    public static async Task RunAsync(string root, string settingsRoot)
    {
        var store = new CampaignStore(settingsRoot, Path.Combine(root, "engine-saves"));
        var setting = store.ListSettings().Single(s => s.Id == "fantasy");
        var runner = new ScriptedRunner();
        var settings = Path.Combine(root, "engine-settings.json");
        File.WriteAllText(settings, """{"wikiReviewIntervalTurns":25}""");
        var engine = new GameEngine(store, runner, settingsPath: settings);
        var ct = CancellationToken.None;
        const string description = "  # Mira, cartografa\r\n\r\nConosco le **città** del nord.  \r\n";
        var seededCampaign = store.Create(setting, description);
        runner.CustomProfile = description;
        string path = seededCampaign.Path;
        CheckPersonalProfile(seededCampaign, description);
        Check(File.Exists(Path.Combine(path, "stato", "campagna.json")) && seededCampaign.Phase == CampaignPhase.Character &&
            seededCampaign.Wiki.ContainsKey("pubblica/avventura/impegni.md") &&
            seededCampaign.Wiki.ContainsKey("privata/continuita-del-mondo.md") &&
            File.Exists(Path.Combine(path, "ambientazione", "wiki", "pubblica", "indice.md")),
            "campagna con wiki inizializzata e copia dell’ambientazione");
        const string privateNoteSentinel = "NOTE_PRIVATE_SENTINEL_7F3A";
        var privateNotes = System.Text.Encoding.UTF8.GetBytes("{\\rtf1\\ansi " + privateNoteSentinel + "}");
        await store.SaveNotesAsync(path, privateNotes);
        runner.PrivateNoteSentinel = privateNoteSentinel;
        var start = await engine.PrepareAsync(path, ct);
        Check(start.Turn == 1 && start.Info.CharacterName == "Mira" && !start.NeedsPreparation, start.Notice ?? "apertura");
        var openingScene = new SceneState(setting.StartLocation, "Il molo", 1, "Gennaio", 6541, "08:00", 12, "Sereno");
        Check(setting is { Calendar: "gregorian", StartYear: 6541 } && seededCampaign.Scene is null &&
            start.Scene == openingScene && store.Read(path).Scene == openingScene, "scena iniziale persistita nel 6541");
        Check(start.CharacterSections.Count == 10 &&
            start.CharacterSections.Single(section => section.Path == CharacterFixture.Inventory) is { HasContent: true } inventory &&
            inventory.Title.Length > 0 && inventory.Markdown.Contains("Una bussola") &&
            store.Read(path).Wiki["pubblica/registro.md"].Contains("Turno 0 · Creazione del personaggio · Game Master"),
            "dieci sezioni del protagonista e creazione registrata al turno zero");
        Check(store.Read(path) is { GameMasterSession: null, PreparationSession: null } &&
            runner.LastConversation?.Previous is not null,
            "creazione e prima scena condividono la sessione poi cancellata dal salvataggio");
        Check(store.Read(path).Plots.Count == 3 && runner.AuthorCalls == 1, "arco e trame locali");
        const string page = "pubblica/appunti/prova.md";
        Check(store.Read(path).Wiki[page] == "Apertura", "il GM crea una pagina nella scena iniziale");
        Check(!start.Journal.Contains("SEGRETO", StringComparison.Ordinal), "diario pubblico");
        const string question = "Cos’è successo?\nLo chiedo al molo.";
        var advice = await engine.AdviseAsync(path, question, ct);
        Check((await store.LoadNotesAsync(path))!.SequenceEqual(privateNotes),
            "appunti conservati dopo un consiglio");
        Check(runner.AdvisorIndex == store.Read(path).Wiki["pubblica/indice.md"], "il Consulente riceve l'indice pubblico");
        Check(advice.Turn == start.Turn && advice.AdvisorChat.Count == 2 && advice.Scene == start.Scene, "consiglio a tempo fermo");
        Check(advice.AdvisorChat[^1].Text == runner.AdvisorOutput, "testo formattato del Consulente");
        var beforeEmptyAdvice = store.Read(path);
        foreach (var empty in new[] { "", " \r\n\t" })
        {
            runner.AdvisorOutput = empty;
            try { await engine.AdviseAsync(path, "Consiglio vuoto?", ct); throw new Exception("Risposta vuota accettata."); }
            catch (InvalidDataException e) when (e.Message.Contains("risposta del Consulente")) { }
            var unchanged = store.Read(path);
            Check(unchanged.Revision == beforeEmptyAdvice.Revision && unchanged.AdvisorChat.SequenceEqual(advice.AdvisorChat),
                "risposta vuota del Consulente rifiutata senza salvare");
        }
        runner.AdvisorOutput = advice.AdvisorChat[^1].Text;
        engine = new GameEngine(new CampaignStore(settingsRoot, Path.Combine(root, "engine-saves")), runner, settingsPath: settings);
        await engine.ActAsync(path, "forse...", ct);
        var firstSession = store.Read(path).GameMasterSession;
        Check(firstSession != null && runner.LastConversation is { Previous: null },
            "il chiarimento della prima azione apre la sessione di gioco anche dopo la riapertura");
        Check(store.Read(path).Turn == 1 && store.Read(path).GameChat.Last().Text == "Quale sentiero?" &&
            store.Read(path).Scene == openingScene, "chiarimento");
        Check(store.Read(path).Wiki[page] == "Apertura" &&
            store.LoadView(path).CharacterSections.SequenceEqual(start.CharacterSections),
            "il chiarimento scarta le modifiche Markdown, anche nella scheda");
        bool missingDiaryRejected = false;
        try { await engine.ActAsync(path, "scoperta senza diario", ct); }
        catch (InvalidDataException) { missingDiaryRejected = true; }
        Check(missingDiaryRejected && store.Read(path).FollowedPlots.Count == 0 && store.Read(path).Wiki[page] == "Apertura",
            "una risposta non valida scarta sia le modifiche alle trame sia quelle alla wiki");
        using (var cancellation = new CancellationTokenSource())
        {
            runner.AfterWikiEditOnce = cancellation.Cancel;
            try
            {
                await engine.ActAsync(path, "parlo", cancellation.Token);
                throw new Exception("Il turno annullato è riuscito.");
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            Check(store.Read(path).Wiki[page] == "Apertura" && store.Read(path).Turn == 1 && store.Read(path).Scene == openingScene,
                "annullamento dopo una modifica wiki");
        }
        var clue = await engine.ActAsync(path, "parlo", ct);
        Check(runner.LastConversation?.Previous == null && store.Read(path).GameMasterSession != firstSession,
            "una scena scartata e un annullamento invalidano la conversazione");
        Check(clue.Scene == openingScene with { Weather = "Nebbia" }, "condizioni cambiate nello stesso minuto");
        Check((await store.LoadNotesAsync(path))!.SequenceEqual(privateNotes),
            "appunti conservati dopo un turno");
        Check(clue.Journal.Contains("traghettatore") && store.Read(path).FollowedPlots.Count == 1 && runner.AuthorCalls == 1, "scoperta");
        Check(store.Read(path).Wiki[page] == "parlo", "il nuovo tentativo pubblica una volta la scena e la wiki");
        var historyPath = Path.Combine(path, "stato", "storico.json");
        var transcript = File.ReadAllText(historyPath);
        var turns = JsonNode.Parse(transcript)!["turni"]!.AsArray();
        Check(turns[0]!["scene"].Deserialize<SceneState>(SceneJson) == start.Scene &&
            turns[1]!["scene"].Deserialize<SceneState>(SceneJson) == clue.Scene, "scena storica per ciascun turno");
        var first = turns[0]!["scambi"]!.AsArray();
        var second = turns[1]!["scambi"]!.AsArray();
        Check(turns.Count == 2 && (int)turns[0]!["turno"]! == 1 && (int)turns[1]!["turno"]! == 2 &&
            first.Count == 3 && first[0]!["messaggioGiocatore"] == null &&
            (string?)first[0]!["messaggioGm"] == start.GameChat[0].Text &&
            (string?)first[1]!["messaggioGiocatore"] == question &&
            (string?)first[1]!["messaggioConsulente"] == advice.AdvisorChat[^1].Text &&
            (string?)first[2]!["messaggioGiocatore"] == "forse..." && (string?)first[2]!["messaggioGm"] == "Quale sentiero?" &&
            second.Count == 1 && (string?)second[0]!["messaggioGiocatore"] == "parlo" &&
            (string?)second[0]!["messaggioGm"] == clue.GameChat[^1].Text, "scambi completi e ordinati per turno");
        Check(transcript.Contains("Cos’è successo?") && !transcript.Contains("SEGRETO"), "storico offline leggibile e pubblico");

        var reloaded = store.LoadView(path);
        Check(reloaded.GameChat.SequenceEqual(clue.GameChat) && reloaded.AdvisorChat.SequenceEqual(clue.AdvisorChat)
            && reloaded.Scene == clue.Scene && File.ReadAllText(historyPath) == transcript,
            "storico e chat dalla stessa copia confermata");
        var confirmedSession = store.Read(path).GameMasterSession;
        var gameplayPath = runner.LastWorkspace;
        File.WriteAllText(Path.Combine(gameplayPath!, "residuo.txt"), "bozza non confermata");
        clue = await new GameEngine(store, runner, settingsPath: settings).ActAsync(path, "attendo al molo", ct);
        Check(runner.LastWorkspace == gameplayPath && runner.LastConversation?.Previous == confirmedSession &&
            File.ReadAllText(historyPath).Contains("attendo al molo"), "workspace e conversazione stabili alla riapertura");

        runner.FailAuthorOnce = true;
        var arrival = await engine.ActAsync(path, "parto", ct);
        Check(arrival.Turn == clue.Turn + 1 && arrival.NeedsPreparation && arrival.Notice != null, "arrivo con autore offline");
        Check(arrival.Scene is { LocationId: "secondo-porto", LocationName: "Il secondo porto" }, "luogo cambiato nella scena");
        var ready = await new GameEngine(store, runner).PrepareAsync(path, ct);
        Check(ready.Turn == arrival.Turn && !ready.NeedsPreparation && store.Read(path).Plots.Count == 5, "ripresa dopo l'arrivo");
        Check(ready.Scene == arrival.Scene, "ripresa della preparazione senza modifiche alla scena");
        var back = await engine.ActAsync(path, "ritorno", ct);
        Check(!back.NeedsPreparation && store.Read(path).Plots.Count == 5 && runner.AuthorCalls == 3, "rientro senza duplicati");
        await engine.ActAsync(path, "chiudo arco", ct);
        var closed = store.Read(path);
        Check(closed.Plots.Count(p => p.Kind == "arc" && p.Status == "resolved") == 1
            && closed.Plots.Count(p => p.Kind == "arc" && p.Status == "active") == 1, "rinnovo arco");
        Check(runner.CheckedNoteRoles.SetEquals(Enum.GetValues<AgentRole>()), "note private escluse dalle fonti di tutti i ruoli");
        CheckPersonalProfile(closed, description);
        runner.CustomProfile = null;
        bool rejected = false;
        try { await engine.ActAsync(path, "risposta corrotta", ct); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected && store.Read(path).Revision == closed.Revision, "turno invalido senza effetti");

        await engine.AdviseAsync(path, "Quali indizi ho raccolto?", ct);
        Check(runner.AdvisorContextLines == 2 && runner.AdvisorSourceTurns == 1, "il Consulente ritrova il primo scambio");
        var cachedAdvice = Path.Combine(runner.LastWorkspace!, "fonti", "consulenze.json");
        Check(File.ReadAllText(cachedAdvice).Contains("successo"), "consulenze conservate tra le invocazioni");
        var abandoned = Directory.CreateDirectory(Path.Combine(runner.LastWorkspace! + "-1", "fonti"));
        var abandonedAdvice = Path.Combine(abandoned.FullName, "consulenze.json");
        File.Copy(cachedAdvice, abandonedAdvice);
        var partialAdvice = Path.Combine(abandoned.FullName, $".contenuto-{Guid.NewGuid():N}.tmp");
        File.Copy(cachedAdvice, partialAdvice);
        SceneState?[] ReadScenes() => JsonNode.Parse(File.ReadAllText(historyPath))!["turni"]!.AsArray()
            .Select(t => t!["scene"]?.Deserialize<SceneState>(SceneJson)).ToArray();
        var beforeClear = ReadScenes();
        store.ClearAdvisorChat(path, ct);
        Check(!File.Exists(cachedAdvice) && !File.Exists(abandonedAdvice) && !File.Exists(partialAdvice),
            "cancellazione immediata delle consulenze anche dalle viste precedenti");
        Check(beforeClear.All(s => s != null) && ReadScenes().SequenceEqual(beforeClear),
            "la pulizia delle consulenze conserva tutte le scene");
        Check((await store.LoadNotesAsync(path))!.SequenceEqual(privateNotes), "note conservate dopo la pulizia della chat");
        var cleared = store.LoadView(path);
        Check(cleared.AdvisorChat.Count == 0 && cleared.GameChat.SequenceEqual(closed.GameChat)
            && cleared.Turn == closed.Turn && cleared.Journal == closed.Journal
            && store.Read(path).GameMasterSession == closed.GameMasterSession, "pulizia persistente delle sole consulenze");
        const string freshQuestion = "Che cosa porto con me?";
        var fresh = await engine.AdviseAsync(path, freshQuestion, ct);
        Check(runner.AdvisorContextLines == 0 && runner.AdvisorSourceTurns == 0 &&
            fresh.AdvisorChat.Count == 2 && fresh.AdvisorChat[0].Text == freshQuestion, "nuova consulenza con contesto pulito");

        runner.FailAuthorOnce = true;
        var pending = await engine.CreateAsync(setting, null, ct);
        Check(pending.Turn == 0 && pending.NeedsPreparation && pending.Phase == CampaignPhase.Opening &&
            pending.CharacterSections.Count(section => section.HasContent) == 7 && store.Read(pending.Info.Path).Plots.Count == 0, "nuova partita riprendibile con scheda già salvata");
        var characterCalls = runner.CharacterCalls;
        var ideations = runner.IdeationCalls;
        var chosen = store.Read(pending.Info.Path).PendingPremise;
        Check(chosen != null && PremiseFixture.Ideas.Contains(chosen) &&
            PremiseFixture.Ideas.Count(idea => Directory.EnumerateFiles(pending.Info.Path, "*", SearchOption.AllDirectories)
                .Any(file => File.ReadAllText(file).Contains(idea, StringComparison.Ordinal))) == 1,
            "prima dello sviluppo viene conservata soltanto la premessa selezionata");
        var opened = await new GameEngine(store, runner).PrepareAsync(pending.Info.Path, ct);
        Check(opened.Turn == 1 && !opened.NeedsPreparation && runner.CharacterCalls == characterCalls &&
            runner.IdeationCalls == ideations && (string?)runner.LastAuthorContext?["premise"] == chosen &&
            store.Read(pending.Info.Path) is { PendingPremise: null, Plots.Count: 3 },
            "ripresa con la stessa premessa senza rigenerare la scheda o le sei proposte");

        foreach (var invalid in new[] { PremiseFixture.Ideas[..5], [.. PremiseFixture.Ideas, "settima"],
                     [.. PremiseFixture.Ideas[..5], "  "], [.. PremiseFixture.Ideas[..5], " " + PremiseFixture.Ideas[0].ToUpperInvariant()] })
        {
            runner.InvalidIdeasOnce = invalid;
            var callsBefore = runner.AuthorCalls;
            var openingsBefore = runner.OpeningCalls;
            var rejectedIdeas = await engine.CreateAsync(setting, null, ct);
            Check(rejectedIdeas is { NeedsPreparation: true, Turn: 0, Phase: CampaignPhase.Opening } &&
                rejectedIdeas.Notice?.Contains("premesse") == true && runner.AuthorCalls == callsBefore &&
                runner.OpeningCalls == openingsBefore && store.Read(rejectedIdeas.Info.Path) is { PendingPremise: null, Plots.Count: 0 },
                "ideazione non valida senza trame né effetto sull’apertura");
            var retried = await engine.PrepareAsync(rejectedIdeas.Info.Path, ct);
            Check(retried.Turn == 1 && retried.CharacterSections.SequenceEqual(rejectedIdeas.CharacterSections),
                "nuova ideazione alla ripresa senza rigenerare la scheda");
        }

        var authorCalls = runner.AuthorCalls;
        runner.CharacterQuestions = 2;
        var partial = await engine.CreateAsync(setting, "Una cartografa", ct);
        Check(partial.Turn == 0 && !partial.NeedsPreparation && partial.GameChat.Count == 1 &&
            partial.Scene is null && partial.Phase == CampaignPhase.AwaitingAnswer && authorCalls == runner.AuthorCalls &&
            store.Read(partial.Info.Path).Plots.Count == 0 && partial.CharacterSections.All(section => !section.HasContent),
            "domanda iniziale prima delle trame e modifiche alla scheda scartate");
        var openingTurns = JsonNode.Parse(File.ReadAllText(Path.Combine(partial.Info.Path, "stato", "storico.json")))!["turni"]!.AsArray();
        Check(openingTurns.Count == 1 && (int)openingTurns[0]!["turno"]! == 0 && openingTurns[0]!["scene"] is null &&
            (string?)openingTurns[0]!["scambi"]![0]!["messaggioGm"] == partial.GameChat[0].Text, "chiarimento al turno zero");
        var preparationSession = store.Read(partial.Info.Path).PreparationSession;
        Check(preparationSession != null && store.Read(partial.Info.Path).GameMasterSession is null &&
            runner.LastConversation is { Previous: null },
            "il primo chiarimento apre soltanto la sessione di preparazione");
        var resumedEngine = new GameEngine(store, runner, settingsPath: settings);
        // Simulate a saved setting copy that still carries the original preset.
        var snapshot = Path.Combine(partial.Info.Path, "ambientazione");
        foreach (var file in new[] { "ambientazione.json", "personaggio.md" })
            File.Copy(Path.Combine(setting.Path, file), Path.Combine(snapshot, file), overwrite: true);
        runner.CustomProfile = "Una cartografa";
        Check(store.Read(partial.Info.Path).Setting.DefaultCharacter is null, "profilo predefinito ignorato alla riapertura");
        var waiting = await resumedEngine.PrepareAsync(partial.Info.Path, ct);
        Check(waiting.GameChat.SequenceEqual(partial.GameChat) && waiting.Phase == CampaignPhase.AwaitingAnswer,
            "riapertura in attesa della risposta");
        var secondQuestion = await resumedEngine.ActAsync(partial.Info.Path, "Vengo dal porto", ct);
        Check(secondQuestion.Turn == 0 && secondQuestion.Phase == CampaignPhase.AwaitingAnswer &&
            store.Read(partial.Info.Path).Plots.Count == 0 && authorCalls == runner.AuthorCalls &&
            store.Read(partial.Info.Path) is { GameMasterSession: null } partialSave &&
            partialSave.PreparationSession == preparationSession && runner.LastConversation?.Previous == preparationSession &&
            runner.LastCharacterContext?["characterConversation"]?.ToJsonString().Contains("tua storia?", StringComparison.Ordinal) == true,
            "secondo chiarimento nella sessione di preparazione con la domanda precedente nel contesto");
        runner.IncompleteCharacterOnce = true;
        runner.RejectCharacterCorrection = true;
        var characterCallsBeforeFailure = runner.CharacterCalls;
        var beforeCharacterError = store.Read(partial.Info.Path);
        try
        {
            await resumedEngine.ActAsync(partial.Info.Path, "Mi chiamo Mira", ct);
            throw new InvalidOperationException("Scheda incompleta accettata.");
        }
        catch (InvalidDataException) { }
        Check(store.Read(partial.Info.Path).Revision == beforeCharacterError.Revision &&
            store.Read(partial.Info.Path).Wiki.OrderBy(page => page.Key).SequenceEqual(beforeCharacterError.Wiki.OrderBy(page => page.Key)) &&
            store.Read(partial.Info.Path).PreparationSession == preparationSession &&
            store.Read(partial.Info.Path).GameMasterSession is null &&
            authorCalls == runner.AuthorCalls && runner.CharacterCalls == characterCallsBeforeFailure + 2,
            "una sola richiesta di correzione fallita senza aggiornamenti o trame");
        runner.IncompleteCharacterOnce = true;
        runner.RejectCharacterCorrection = false;
        var characterCallsBeforeSuccess = runner.CharacterCalls;
        var complete = await resumedEngine.ActAsync(partial.Info.Path, "Mi chiamo Mira", ct);
        var authorHistory = runner.LastAuthorContext?["characterConversation"]?.AsArray();
        Check(complete.Turn == 1 && complete.Phase == CampaignPhase.Playing && complete.CharacterSections.Count(section => section.HasContent) == 7 &&
            runner.LastConversation?.Previous is { } regenerated && regenerated != preparationSession &&
            store.Read(partial.Info.Path) is { GameMasterSession: null, PreparationSession: null } &&
            runner.CharacterCalls == characterCallsBeforeSuccess + 2 && runner.AuthorCalls == authorCalls + 1 &&
            complete.GameChat.Count(line => line.Text == "Mi chiamo Mira") == 1 &&
            runner.LastAuthorContext?["recentScenes"]?.AsArray().Count == 0 &&
            authorHistory is { Count: 3 } &&
            authorHistory[2]!["messaggioGiocatore"]?.GetValue<string>() == "Mi chiamo Mira",
            "personaggio corretto nella sessione di preparazione e risposte consegnate una volta all’Autore");
        await resumedEngine.AdviseAsync(partial.Info.Path, "Dove mi trovo?", ct);
        var firstAction = await resumedEngine.ActAsync(partial.Info.Path, "parto", ct);
        var playSession = store.Read(partial.Info.Path).GameMasterSession;
        Check(firstAction.Turn == 2 && playSession is not null && playSession != preparationSession &&
            runner.LastConversation is { Previous: null } &&
            (runner.LastAuthorContext?["characterConversation"] is null ||
                runner.LastAuthorContext?["characterConversation"]?.AsArray().Count == 0),
            "la prima azione apre la sessione e l’Autore successivo riceve solo il gioco");
        runner.CustomProfile = null;

        var movedRoot = Path.Combine(root, "altro-pc");
        var movedParent = Directory.CreateDirectory(Path.Combine(movedRoot, setting.Id));
        var movedPath = Path.Combine(movedParent.FullName, Path.GetFileName(partial.Info.Path));
        var previousKey = File.ReadAllText(Path.Combine(partial.Info.Path, "workspace.txt"));
        Directory.Move(partial.Info.Path, movedPath);
        var movedStore = new CampaignStore(settingsRoot, movedRoot);
        var movedRunner = new ScriptedRunner { Unavailable = playSession };
        var movedEngine = new GameEngine(movedStore, movedRunner);
        var resumed = await movedEngine.ActAsync(movedPath, "proseguo", ct);
        var replacement = movedStore.Read(movedPath).GameMasterSession;
        var movedKey = File.ReadAllText(Path.Combine(movedPath, "workspace.txt"));
        Check(movedKey != previousKey && movedKey == Directory.GetParent(movedRunner.LastWorkspace!)!.Name,
            "il riferimento testuale segue il nuovo percorso della partita");
        Check(resumed.Turn == 3 && resumed.GameChat.Count == firstAction.GameChat.Count + 2 && resumed.Notice == null
            && resumed.Scene == firstAction.Scene && movedRunner.LastConversation?.Previous == null &&
            replacement != null && replacement != playSession,
            "campagna trasferita senza storico locale");
        await movedEngine.ActAsync(movedPath, "continuo", ct);
        Check(movedRunner.LastConversation?.Previous == replacement, "riuso della sessione sostitutiva");

        var otherRunner = new ScriptedRunner();
        movedRunner.BeforeSceneOnce = async () =>
        {
            try
            {
                await new GameEngine(movedStore, otherRunner).ActAsync(movedPath, "azione concorrente", ct);
                throw new Exception("Due azioni inviate insieme per la stessa campagna.");
            }
            catch (IOException) { }
        };
        var single = await movedEngine.ActAsync(movedPath, "azione accettata", ct);
        Check(otherRunner.LastConversation == null && single.GameChat.Count == resumed.GameChat.Count + 4
            && movedStore.Read(movedPath).Wiki[page] == "azione accettata",
            "solo il turno accettato raggiunge la conversazione");

        var concurrent = store.Create(setting, null);
        var competing = new ScriptedRunner();
        CampaignView? conflict = null;
        runner.BeforeAuthorOnce = async () =>
        {
            var other = new GameEngine(store, competing);
            conflict = await other.PrepareAsync(concurrent.Path, ct);
        };
        var firstPrepared = await engine.PrepareAsync(concurrent.Path, ct);
        Check(conflict?.Notice != null && competing.AuthorCalls == 0 && firstPrepared.Turn == 1 && firstPrepared.GameChat.Count == 1,
            "una sola richiesta all'Autore durante la preparazione concorrente");

        await CheckCharacterChangesAsync(root, store, setting);
        if (OperatingSystem.IsWindows()) await CheckOpenWikiAsync(root, settingsRoot, setting);
        await CheckWorkspaceRecoveryAsync(store, setting);
        await CheckTimelineAsync(root, store, setting);
        await CheckPromptsAsync(root, store, setting);
        await CheckWikiReviewsAsync(root, store, setting);
    }

    private static async Task CheckOpenWikiAsync(string root, string settingsRoot, SettingInfo setting)
    {
        var saves = Path.Combine(root, "editor", "campagne");
        var store = new CampaignStore(settingsRoot, saves);
        var path = store.Create(setting, null).Path;
        var state = Path.Combine(path, "stato");
        var transaction = Path.Combine(path, ".transazione");
        var page = CharacterFixture.Page(state, "pubblica/registro.md");
        var runner = new ScriptedRunner();
        FileStream? editor = null;
        runner.BeforeAuthorOnce = () =>
        {
            // The player opens a page after character creation, while the Author works.
            editor = File.Open(page, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Task.CompletedTask;
        };
        CampaignData latest;
        try
        {
            var opened = await new GameEngine(store, runner).PrepareAsync(path, default);
            Check(editor != null && opened is { Turn: 1, NeedsPreparation: false, Notice: null } &&
                runner is { CharacterCalls: 1, IdeationCalls: 1, AuthorCalls: 1, OpeningCalls: 1 },
                opened.Notice ?? "apertura senza ripetere le chiamate con una pagina Markdown aperta");
            var reopened = new CampaignStore(settingsRoot, saves);
            Check(reopened.ListCampaigns().Single() == opened.Info && reopened.Read(path).Plots.Count == 3,
                "il catalogo e la riapertura leggono la versione confermata");
            var turn = await new GameEngine(reopened, runner).ActAsync(path, "parlo", default);
            latest = reopened.Read(path);
            Check(turn.Turn == 2 && latest.Turn == 2 && latest.Wiki["pubblica/appunti/prova.md"] == "parlo" &&
                latest.Wiki["pubblica/registro.md"] != File.ReadAllText(page) &&
                File.Exists(Path.Combine(transaction, "confermata.json")) &&
                File.ReadAllText(CharacterFixture.Page(state, "pubblica/appunti/prova.md")) == "parlo" &&
                JsonNode.Parse(File.ReadAllText(Path.Combine(state, "campagna.json")))!["turn"]!.GetValue<int>() == 2,
                "un turno successivo aggiorna anche la pagina ancora aperta nella versione precedente");
        }
        finally { editor?.Dispose(); }

        var restored = store.Read(path);
        Check(restored.Revision == latest.Revision && restored.GameChat.SequenceEqual(latest.GameChat) &&
            File.ReadAllText(page) == latest.Wiki["pubblica/registro.md"] &&
            !Directory.Exists(transaction),
            "dopo la chiusura dell’editor lo stato torna al percorso abituale senza perdere il turno");
    }

    private static async Task CheckWorkspaceRecoveryAsync(CampaignStore store, SettingInfo setting)
    {
        var runner = new ScriptedRunner();
        var engine = new GameEngine(store, runner);
        var game = await engine.CreateAsync(setting, null, default);
        var path = game.Info.Path;
        await engine.ActAsync(path, "Esco", default);
        var session = store.Read(path).GameMasterSession;
        var oldView = runner.LastWorkspace!;
        var root = Directory.GetParent(oldView)!.FullName;
        File.WriteAllText(oldView + ".in-uso", "");
        File.WriteAllText(Path.Combine(root, "gm-in-corso"), "Richiesta interrotta");
        var orphan = Directory.CreateDirectory(Path.Combine(oldView, "wiki", "pubblica"));
        File.WriteAllText(Path.Combine(orphan.FullName, "tardiva.md"), "Scrittura del processo precedente");
        var reloaded = new GameEngine(store, runner);
        var next = await reloaded.ActAsync(path, "Rientro", default);
        var newView = runner.LastWorkspace!;
        Check(newView != oldView && runner.LastConversation?.Previous == null &&
            store.Read(path).GameMasterSession != session && !store.Read(path).Wiki.ContainsKey("pubblica/tardiva.md") &&
            !File.Exists(Path.Combine(root, "gm-in-corso")), "ripartenza isolata dalla CLI rimasta attiva");
        var current = store.Read(path);
        await reloaded.ActAsync(path, "Mi siedo", default);
        Check(runner.LastWorkspace == newView && runner.LastConversation?.Previous == current.GameMasterSession,
            "la nuova vista resta stabile dopo il recupero");

        const string page = "pubblica/appunti/prova.md";
        var confirmed = store.Read(path);
        var state = Path.Combine(path, "stato");
        var savedHistory = Path.Combine(state, "storico.json");
        var originalHistory = File.ReadAllBytes(savedHistory);
        File.WriteAllText(savedHistory, """{"turni":[]}""");
        try { store.Read(path); throw new Exception("Accettato uno storico senza i turni di gioco."); }
        catch (InvalidDataException) { }
        Check(File.ReadAllText(savedHistory) == """{"turni":[]}""", "uno storico incoerente resta intatto");
        File.WriteAllBytes(savedHistory, originalHistory);
        var plotFile = Directory.EnumerateFiles(Path.Combine(state, "trame")).First();
        var originalPlot = File.ReadAllBytes(plotFile);
        File.Delete(plotFile);
        try { store.Read(path); throw new Exception("Accettato uno stato privo di una trama."); }
        catch (InvalidDataException) { }
        Check(!File.Exists(plotFile), "nessuna trama ricreata implicitamente");
        File.WriteAllBytes(plotFile, originalPlot);
        foreach (var action in new[] { "rimozione diretta", "rimozione protetta", "rimozione esterna" })
        {
            try { await engine.ActAsync(path, action, default); throw new Exception("Rimozione non valida accettata."); }
            catch (InvalidDataException) { }
            Check(store.Read(path).Revision == confirmed.Revision && store.Read(path).Wiki.ContainsKey(page),
                "rimozione respinta senza effetti");
        }
        var removed = await engine.ActAsync(path, "rimuovi appunto", default);
        Check(!store.Read(path).Wiki.ContainsKey(page) && removed.Turn == next.Turn + 2,
            "rimozione dichiarata dal GM e pubblicata dal motore");

        var blocker = Path.Combine(path, ".transazione");
        File.WriteAllText(blocker, "percorso della transazione occupato");
        try
        {
            var last = runner.LastConversation;
            try { await engine.ActAsync(path, "Attendo", default); throw new Exception("Pubblicazione bloccata ignorata."); }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { }
            Check(ReferenceEquals(last, runner.LastConversation), "il blocco sul disco precede la chiamata al GM");
        }
        finally { File.Delete(blocker); }
        store.DeleteCampaign(store.LoadView(path).Info);
        Check(!Directory.Exists(root), "eliminazione delle viste di lavoro con la campagna");
    }

    private static async Task CheckCharacterChangesAsync(string root, CampaignStore store, SettingInfo setting)
    {
        var settings = Path.Combine(root, "character-review.json");
        File.WriteAllText(settings, """{"wikiReviewIntervalTurns":3}""");
        var runner = new ScriptedRunner();
        var engine = new GameEngine(store, runner, settingsPath: settings);
        var opened = await engine.CreateAsync(setting, null, default);
        var path = opened.Info.Path;
        var before = store.Read(path);
        foreach (var action in new[] { "elimino inventario", "spezzo indice", "svuoto inventario", "rinomino senza aggiornare anagrafica" })
        {
            try
            {
                await engine.ActAsync(path, action, default);
                throw new InvalidOperationException("Scheda manomessa accettata: " + action);
            }
            catch (InvalidDataException) { }
            var restored = store.Read(path);
            Check(restored.Revision == before.Revision && restored.Wiki.OrderBy(page => page.Key)
                .SequenceEqual(before.Wiki.OrderBy(page => page.Key)), "scheda preservata dopo " + action);
        }

        var purchased = await engine.ActAsync(path, "compro una corda", default);
        var purchaseWiki = store.Read(path).Wiki;
        var changed = purchaseWiki.Where(page => page.Value != before.Wiki[page.Key] && page.Key != "pubblica/registro.md")
            .Select(page => page.Key).ToHashSet();
        Check(purchased.Turn == 2 && changed.SetEquals([CharacterFixture.Inventory, CharacterFixture.Finances]) &&
            purchaseWiki[CharacterFixture.Inventory].Contains("Una corda") && purchaseWiki[CharacterFixture.Finances].Contains("Due monete"),
            "acquisto registrato solo nell’inventario e nelle finanze");
        var advised = await engine.AdviseAsync(path, "Che cosa ho comprato?", default);
        Check(advised.Turn == purchased.Turn && advised.Scene == purchased.Scene &&
            advised.CharacterSections.SequenceEqual(purchased.CharacterSections),
            "la consulenza conserva il turno, la scena e la scheda");

        runner.CharacterCorrection = true;
        var rejected = await engine.ActAsync(path, "ricevo una seconda bussola", default);
        const string evidence = "privata/revisioni/protagonista-turno-3.md";
        Check(rejected.Turn == 3 && rejected.PendingWikiReview &&
            rejected.CharacterSections.SequenceEqual(purchased.CharacterSections) && !store.Read(path).Wiki.ContainsKey(evidence),
            "correzione del Curatore senza fonti scartata");
        foreach (var invalidSource in new[] { "Turno 0", "fonti/scene.json.inesistente" })
        {
            runner.CharacterCorrectionSource = invalidSource;
            var invalid = await new GameEngine(store, runner, settingsPath: settings).PrepareAsync(path, default);
            Check(invalid.PendingWikiReview && invalid.CharacterSections.SequenceEqual(purchased.CharacterSections) &&
                !store.Read(path).Wiki.ContainsKey(evidence), "fonte inesistente rifiutata: " + invalidSource);
        }
        runner.CharacterCorrectionSource = "Turno 3";
        var reviewed = await new GameEngine(store, runner, settingsPath: settings).PrepareAsync(path, default);
        var wiki = store.Read(path).Wiki;
        Check(reviewed.Turn == rejected.Turn && !reviewed.PendingWikiReview &&
            reviewed.GameChat.SequenceEqual(rejected.GameChat) && reviewed.Scene == rejected.Scene &&
            wiki[CharacterFixture.Inventory].Contains("Una seconda bussola") && wiki.ContainsKey(evidence) &&
            wiki["privata/indice.md"].Contains("revisioni/protagonista-turno-3.md") &&
            !wiki["pubblica/indice.md"].Contains("protagonista-turno-3.md"),
            "correzione motivata registrata con le fonti riservate");
        try
        {
            await engine.ActAsync(path, "altero il resoconto", default);
            throw new InvalidOperationException("Modifica del resoconto del Curatore accettata.");
        }
        catch (InvalidDataException) { }
        Check(store.Read(path).Wiki[evidence] == wiki[evidence], "resoconto del Curatore già pubblicato protetto");
    }

    private static void CheckPersonalProfile(CampaignData campaign, string description)
    {
        var manifest = File.ReadAllText(Path.Combine(campaign.Setting.Path, "ambientazione.json"));
        var state = File.ReadAllText(Path.Combine(campaign.Path, "stato", "campagna.json"));
        Check(campaign.CharacterInput == description && campaign.Setting.DefaultCharacter is null &&
            File.ReadAllText(Path.Combine(campaign.Setting.Path, "personaggio.md")) == description &&
            !manifest.Contains("defaultCharacter") && !state.Contains("defaultCharacter") &&
            !JsonNode.Parse(state)!.AsObject().ContainsKey("sheet") &&
            !manifest.Contains("Iria del Guado") && !state.Contains("Iria del Guado"),
            "descrizione personale integrale e nessun profilo predefinito nel salvataggio");
    }

    private static async Task CheckWikiReviewsAsync(string root, CampaignStore store, SettingInfo setting)
    {
        const string page = "pubblica/appunti/curatela.md";
        const string register = "pubblica/registro.md";
        var settings = Path.Combine(root, "review-settings.json");
        File.WriteAllText(settings, """{"wikiReviewIntervalTurns":2}""");
        var runner = new ScriptedRunner();
        GameEngine NewEngine() => new(store, runner, settingsPath: settings);
        var engine = NewEngine();
        var opening = await engine.CreateAsync(setting, null, default);
        var path = opening.Info.Path;
        Check(opening.Turn == 1 && runner.ReviewCalls == 0, "nessuna revisione prima della scadenza");

        runner.RejectReviewOnce = true;
        var rejected = await engine.ActAsync(path, "scadenza di revisione", default);
        var pending = store.Read(path);
        Check(rejected.Turn == 2 && rejected.Notice?.Contains("Revisione della wiki rinviata") == true &&
            rejected.PendingWikiReview && pending.PendingWikiReview && pending.LastWikiReviewTurn == 0 &&
            !pending.Wiki.ContainsKey(page) && !pending.Wiki[register].Contains("Curatore") && runner.ReviewCalls == 1,
            "revisione incompleta isolata dal turno salvato");
        engine = NewEngine();
        var reviewed = await engine.PrepareAsync(path, default);
        var after = store.Read(path);
        Check(reviewed.Turn == pending.Turn && reviewed.GameChat.SequenceEqual(pending.GameChat) &&
            reviewed.Scene == pending.Scene && after.GameMasterSession == pending.GameMasterSession &&
            !after.PendingWikiReview && after.LastWikiReviewTurn == 2 && after.ReviewedArcIds.Count == 0 &&
            after.Wiki[page] == "Revisione 2" && after.Wiki[register].Contains("Turno 2") &&
            after.Wiki[register].Contains("Curatore") && runner.ReviewCalls == 2,
            "ripresa e registrazione della revisione senza avanzamento");

        using (var cancellation = new CancellationTokenSource())
        {
            runner.AfterReviewEditOnce = cancellation.Cancel;
            var canceled = await engine.ActAsync(path, "abbandono arco", cancellation.Token);
            var saved = store.Read(path);
            Check(canceled.Turn == 3 && canceled.Notice?.Contains("annullata") == true &&
                saved.PendingWikiReview && saved.LastWikiReviewTurn == 2 && saved.ReviewedArcIds.Count == 0 &&
                saved.Plots.Any(p => p.Kind == "arc" && p.Status == "abandoned") && saved.Wiki[page] == "Revisione 2",
                "revisione annullata dopo il salvataggio dell’arco abbandonato");
        }
        await NewEngine().PrepareAsync(path, default);
        var resumed = store.Read(path);
        var abandoned = resumed.Plots.Single(p => p.Kind == "arc" && p.Status == "abandoned");
        Check(resumed.Turn == 3 && !resumed.PendingWikiReview && resumed.LastWikiReviewTurn == 3 &&
            resumed.ReviewedArcIds.SequenceEqual([abandoned.Id]) && resumed.Wiki[page] == "Revisione 4" &&
            resumed.Plots.Count(p => p.Kind == "arc" && p.Status == "active") == 1,
            "revisione dell’arco abbandonato ripresa e registrata una sola volta");
        await engine.PrepareAsync(path, default);
        Check(runner.ReviewCalls == 4 && store.Read(path).Revision == resumed.Revision, "ripresa senza revisione duplicata");

        var coincident = await engine.ActAsync(path, "chiudo arco", default);
        var resolved = store.Read(path);
        Check(coincident.Turn == 4 && runner.ReviewCalls == 5 && resolved.LastWikiReviewTurn == 4 &&
            resolved.ReviewedArcIds.ToHashSet().SetEquals(resolved.Plots.Where(p => p.Kind == "arc" && p.Status != "active").Select(p => p.Id)),
            "coincidenza di scadenza e chiusura in una revisione");
        File.WriteAllText(settings, """{"wikiReviewIntervalTurns":5}""");
        await engine.ActAsync(path, "nuova scadenza", default);
        Check(store.Read(path).LastWikiReviewTurn == 5 && runner.ReviewCalls == 6, "intervallo riletto durante la campagna");

        File.WriteAllText(settings, """{"wikiReviewIntervalTurns":0}""");
        var fallback = await engine.ActAsync(path, "configurazione non valida", default);
        Check(fallback.Turn == 6 && fallback.Notice?.Contains("25") == true && runner.ReviewCalls == 6,
            "avviso e intervallo predefinito per configurazione non valida");
        for (int turn = 7; turn <= 25; turn++)
        {
            await engine.ActAsync(path, "attendo il controllo", default);
            Check(runner.ReviewCalls == (turn == 25 ? 7 : 6), "scadenza predefinita ai multipli di 25");
        }
        Check(store.Read(path).LastWikiReviewTurn == 25, "revisione periodica salvata al turno 25");
        runner.RejectReviewOnce = true;
        var authors = runner.AuthorCalls;
        var blocked = await engine.ActAsync(path, "chiudo arco", default);
        Check(blocked.PendingWikiReview && blocked.NeedsPreparation && runner.AuthorCalls == authors,
            "la revisione fallita a fine arco precede la preparazione dell'arco successivo");
        var continued = await NewEngine().PrepareAsync(path, default);
        Check(!continued.PendingWikiReview && !continued.NeedsPreparation && continued.Turn == 26 &&
            runner.AuthorCalls == authors + 1, "nuovo arco dopo la ripresa della revisione");
        runner.RejectReviewOnce = true;
        await engine.ActAsync(path, "abbandono arco", default);
        runner.RejectReviewOnce = true;
        var deferred = await NewEngine().PrepareAsync(path, default);
        Check(deferred.PendingWikiReview && !deferred.NeedsPreparation && deferred.Turn == 27 &&
            runner.AuthorCalls == authors + 2, "un secondo errore del Curatore non blocca il gioco");
        var recovered = await engine.ActAsync(path, "riparto", default);
        Check(!recovered.PendingWikiReview && store.Read(path).LastWikiReviewTurn == 28,
            "revisione rinviata al turno seguente");
    }

    private static async Task CheckPromptsAsync(string root, CampaignStore store, SettingInfo setting)
    {
        var directory = Directory.CreateDirectory(Path.Combine(root, "prompts")).FullName;
        string FileFor(string name) => Path.Combine(directory, name + ".md");
        File.WriteAllText(FileFor("comuni"), "# Regole comuni");
        File.WriteAllText(FileFor("wiki"), "# Regole wiki");
        File.WriteAllText(FileFor("autore"), "Solo autore");
        File.WriteAllText(FileFor("ideazione"), "Solo ideazione");
        File.WriteAllText(FileFor("game-master"), "Solo GM");
        File.WriteAllText(FileFor("creazione-personaggio"), "Solo creazione");
        File.WriteAllText(FileFor("consulente"), "Solo consulente");
        File.WriteAllText(FileFor("curatore"), "Solo curatore");
        var settings = Path.Combine(directory, "gioco.settings.json");
        File.WriteAllText(settings, """{"wikiReviewIntervalTurns":1}""");
        var runner = new ScriptedRunner();
        var engine = new GameEngine(store, runner, new NarrativeInstructions(directory), settings);
        var opening = await engine.CreateAsync(setting, null, default);
        var path = opening.Info.Path;
        await engine.AdviseAsync(path, "Dove sono?", default);
        const string shared = "# Regole comuni\n\n# Regole wiki\n\n";
        Check(runner.CharacterInstructions == shared + "Solo creazione" &&
            runner.IdeationPrompt == shared + "Solo ideazione" && runner.Instructions[AgentRole.Author] == shared + "Solo autore" &&
            runner.Instructions[AgentRole.GameMaster] == shared + "Solo GM" &&
            runner.Instructions[AgentRole.Advisor] == shared + "Solo consulente" &&
            runner.Instructions[AgentRole.WikiCurator] == shared + "Solo curatore",
            "ogni ruolo riceve i due Markdown comuni e il proprio");

        await engine.ActAsync(path, "Inizio", default);
        File.WriteAllText(FileFor("comuni"), "Regole aggiornate");
        File.WriteAllText(FileFor("game-master"), "Nuova regola del GM");
        await engine.ActAsync(path, "Osservo", default);
        Check(runner.LastConversation?.Previous != null &&
            runner.Instructions[AgentRole.GameMaster] == "Regole aggiornate\n\n# Regole wiki\n\nNuova regola del GM",
            "rilettura dei prompt nella stessa conversazione");

        var revision = store.Read(path).Revision;
        File.WriteAllText(FileFor("game-master"), " \n ");
        await RejectPromptAsync("game-master.md");
        File.Delete(FileFor("comuni"));
        await RejectPromptAsync("comuni.md");

        async Task RejectPromptAsync(string expectedFile)
        {
            runner.Instructions.Clear();
            try
            {
                await engine.ActAsync(path, "Attendo", default);
                throw new InvalidOperationException("Prompt mancante o vuoto accettato.");
            }
            catch (InvalidDataException ex) when (ex.Message.Contains(expectedFile)) { }
            Check(runner.Instructions.Count == 0 && store.Read(path).Revision == revision,
                "errore nel prompt senza chiamate al modello o modifiche al turno");
        }
    }

    private static async Task CheckTimelineAsync(string root, CampaignStore store, SettingInfo setting)
    {
        var runner = new ScriptedRunner();
        var engine = new GameEngine(store, runner);
        runner.NextScene = s => s with { Year = 6540 };
        var wrongYear = await engine.CreateAsync(setting, null, default);
        Check(wrongYear.Turn == 0 && wrongYear.Scene is null && wrongYear.Notice?.Contains("6541") == true,
            "anno iniziale diverso da quello dell'ambientazione");
        runner.NextScene = s => s with { LocationId = "altra-citta" };
        var wrongLocation = await engine.CreateAsync(setting, null, default);
        Check(wrongLocation.Turn == 0 && wrongLocation.Scene is null && wrongLocation.Notice?.Contains("luogo iniziale") == true,
            "luogo iniziale diverso da quello dell'ambientazione");
        var beforeRetry = store.Read(wrongLocation.Info.Path);
        var retry = await engine.PrepareAsync(wrongLocation.Info.Path, default);
        Check(retry.Turn == 1 && retry.GameChat.Count == 1 &&
            store.Read(wrongLocation.Info.Path).Plots.SequenceEqual(beforeRetry.Plots) &&
            beforeRetry.PreparationSession != null && runner.LastConversation?.Previous == null &&
            beforeRetry.GameMasterSession is null &&
            store.Read(wrongLocation.Info.Path) is { GameMasterSession: null, PreparationSession: null },
            "prima scena ripresa in una nuova sessione con le trame già salvate");
        var opening = await engine.CreateAsync(setting, null, default);
        var path = opening.Info.Path;
        var initial = opening.Scene ?? throw new InvalidDataException("Manca la scena iniziale della prova cronologica.");
        await RejectAsync(_ => null!, "scena mancante");
        await RejectAsync(s => s with { Time = "07:59" }, "regressione di un minuto");
        await RejectAsync(s => s with { Year = s.Year - 1, Month = "dicembre", Day = 31 }, "regressione d'anno");
        await RejectAsync(s => s with { Time = "24:00" }, "orario fuori intervallo");
        await RejectAsync(s => s with { Time = "8:00" }, "orario con formato diverso da HH:mm");
        await RejectAsync(s => s with { Weather = " " }, "meteo vuoto");
        await RejectAsync(s => s with { LocationId = "../molo" }, "identificativo del luogo non valido");
        await RejectAsync(s => s with { Day = 0 }, "giorno zero");
        await RejectAsync(s => s with { Month = "sconosciuto" }, "mese sconosciuto");
        await RejectAsync(s => s with { Month = "aprile", Day = 31 }, "giorno fuori dal mese");
        await RejectAsync(s => s with { Month = "febbraio", Day = 29 }, "29 febbraio in anno comune");
        var dates = new[]
        {
            initial with { Day = 2, Time = "00:00", TemperatureC = -3 },
            initial with { Day = 31, Time = "23:59" },
            initial with { Day = 1, Month = "Febbraio", Time = "00:00" },
            initial with { Day = 31, Month = "Dicembre", Time = "23:59" },
            initial with { Year = 6542, Time = "00:00" },
            initial with { Day = 29, Month = "Febbraio", Year = 6544 }
        };
        foreach (var date in dates)
        {
            runner.NextScene = _ => date;
            var result = await engine.ActAsync(path, "Passa del tempo", default);
            Check(result.Scene == date && store.LoadView(path).Scene == date, "transizione cronologica persistita");
        }

        var catalog = Path.Combine(root, "ambientazione-calendario");
        var package = Path.Combine(catalog, "lune");
        TestSetting.Create(package, "Le lune", "molo", "Mira", "Il primo mese si chiama Prima Luna.", "lunare", 410);
        var lunarStore = new CampaignStore(catalog, Path.Combine(root, "campagne-lunari"));
        var lunar = lunarStore.ListSettings().Single();
        runner.NextScene = s => s with { Month = "Prima Luna", Year = 410 };
        var lunarOpening = await new GameEngine(lunarStore, runner).CreateAsync(lunar, null, default);
        Check(lunar is { Calendar: "lunare", StartYear: 410 } &&
            lunarOpening.Scene is { Month: "Prima Luna", Year: 410 }, "mese di un calendario alternativo");

        async Task RejectAsync(Func<SceneState, SceneState> invalidScene, string label)
        {
            var before = store.Read(path);
            runner.NextScene = invalidScene;
            try
            {
                await engine.ActAsync(path, "Attendo", default);
                throw new InvalidOperationException("Scena non valida accettata: " + label);
            }
            catch (InvalidDataException) { }
            var after = store.Read(path);
            Check(after.Revision == before.Revision && after.Scene == before.Scene, "scena preservata dopo " + label);
        }
    }

    private static void Check(bool success, string label)
    {
        if (!success) throw new InvalidOperationException("Verifica motore fallita: " + label);
    }

    internal sealed class ScriptedRunner : IAgentRunner
    {
        public Dictionary<AgentRole, string> Instructions { get; } = [];
        public int AuthorCalls { get; private set; }
        public int OpeningCalls { get; private set; }
        public bool FailAuthorOnce { get; set; }
        public string[]? InvalidIdeasOnce { get; set; }
        public int IdeationCalls { get; private set; }
        public string? LastWorkspace { get; private set; }
        public string? IdeationPrompt { get; private set; }
        public string? AdvisorIndex { get; private set; }
        public string AdvisorOutput { get; set; } = "«La lanterna è ancora accesa.»\n\n- **Chiedi al traghettatore** del passaggio.";
        public int AdvisorContextLines { get; private set; }
        public int AdvisorSourceTurns { get; private set; }
        public string? PrivateNoteSentinel { get; set; }
        public string? CustomProfile { get; set; }
        public HashSet<AgentRole> CheckedNoteRoles { get; } = [];
        public AgentConversation? LastConversation { get; private set; }
        public AgentSession? Unavailable { get; init; }
        public int CharacterQuestions { get; set; }
        public int CharacterCalls { get; private set; }
        public bool IncompleteCharacterOnce { get; set; }
        public bool RejectCharacterCorrection { get; set; }
        public JsonObject? LastCharacterContext { get; private set; }
        public string? CharacterInstructions { get; private set; }
        private string? incompleteWorkspace;
        private string? savedInventory;
        private AgentSession? validationSession;
        public JsonObject? LastAuthorContext { get; private set; }
        public int ReviewCalls { get; private set; }
        public Action? AfterReviewEditOnce { get; set; }
        public bool RejectReviewOnce { get; set; }
        public bool CharacterCorrection { get; set; }
        public string? CharacterCorrectionSource { get; set; }
        public Func<Task>? BeforeAuthorOnce { get; set; }
        public Func<Task>? BeforeSceneOnce { get; set; }
        public Action? AfterWikiEditOnce { get; set; }
        public Func<SceneState, SceneState>? NextScene { get; set; }
        private string startArea = "";

        public async Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
        {
            Instructions[request.Role] = request.Instructions;
            var context = JsonNode.Parse(request.Context)!.AsObject();
            var work = request.WorkspacePath ?? throw new Exception("Vista della campagna mancante.");
            LastWorkspace = work;
            Check(!File.Exists(Path.Combine(work, "residuo.txt")), "il workspace viene ripulito anche dopo un arresto");
            Check(!File.Exists(Path.Combine(work, "campagna.json")) && !File.Exists(Path.Combine(work, "note.rtf")),
                "il workspace esclude metadati e note");
            if (CustomProfile is { } profile)
            {
                Check(!context.ContainsKey("defaultProfile") && !JsonSerializer.Serialize(request).Contains("Iria del Guado") &&
                    !Directory.EnumerateFiles(work, "*", SearchOption.AllDirectories)
                        .Any(file => File.ReadAllText(file).Contains("Iria del Guado")),
                    $"profilo predefinito assente dalla richiesta e dai file di {request.Role}");
                var snapshot = Path.Combine(work, "ambientazione");
                if (request.Role == AgentRole.Advisor)
                    Check(!Directory.Exists(snapshot), "il Consulente conserva solo le fonti pubbliche");
                else
                    Check(File.ReadAllText(Path.Combine(snapshot, "personaggio.md")) == profile &&
                        !File.ReadAllText(Path.Combine(snapshot, "ambientazione.json")).Contains("defaultCharacter"),
                        $"profilo personale nelle fonti di {request.Role}");
                if ((string?)context["phase"] == "character")
                    Check((string?)context["characterInput"] == profile, "descrizione originale nel prompt del GM");
            }
            if (PrivateNoteSentinel is { } sentinel)
            {
                Check(!JsonSerializer.Serialize(request).Contains(sentinel, StringComparison.Ordinal),
                    "note escluse dall'intera richiesta al modello");
                if (CheckedNoteRoles.Add(request.Role))
                {
                    foreach (var file in Directory.EnumerateFiles(work, "*", SearchOption.AllDirectories))
                        Check(!Path.GetFileName(file).Equals("note.rtf", StringComparison.OrdinalIgnoreCase) &&
                            !File.ReadAllText(file).Contains(sentinel, StringComparison.Ordinal), "note assenti dai file del ruolo");
                }
            }
            var privateWiki = Path.Combine(work, "wiki", "privata");
            Check(Directory.Exists(privateWiki) == (request.Role != AgentRole.Advisor), "wiki filtrata per ruolo");
            Check(File.Exists(Path.Combine(work, "fonti", "trame.json")) == (request.Role != AgentRole.Advisor),
                "fonti filtrate per ruolo");
            var wiki = context["wiki"]!.AsObject();
            Check(wiki["characterIndex"]?.GetValue<string>() == File.ReadAllText(CharacterFixture.Page(work, ProtagonistWiki.Index)) &&
                !context.ContainsKey("sheet") && !File.Exists(Path.Combine(work, "fonti", "scheda.md")) &&
                (request.Role == AgentRole.Advisor ? request.OutputSchema is null : request.OutputSchema is not null &&
                    !JsonNode.Parse(request.OutputSchema)!["properties"]!.AsObject().ContainsKey("sheet")),
                "indice del protagonista in ogni ruolo e nessuna copia della scheda");
            if (request.Conversation?.ResumeContext is { } resumeContext)
            {
                var resume = JsonNode.Parse(resumeContext)!.AsObject();
                Check(JsonNode.DeepEquals(resume["wiki"], wiki) && !resume.ContainsKey("sheet"),
                    "indice aggiornato anche nel contesto di ripresa");
            }
            var location = context["locationId"]?.GetValue<string>();
            var locations = Directory.EnumerateFiles(Path.Combine(work, "wiki"), "*.md", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(work, file).Replace('\\', '/'))
                .Where(relative => relative.EndsWith($"/{location}.md", StringComparison.OrdinalIgnoreCase) ||
                    relative.EndsWith($"/{location}/indice.md", StringComparison.OrdinalIgnoreCase))
                .ToHashSet(StringComparer.Ordinal);
            Check(wiki["publicIndex"]?.GetValue<string>() == File.ReadAllText(Path.Combine(work, "wiki", "pubblica", "indice.md")) &&
                wiki.ContainsKey("privateIndex") == (request.Role != AgentRole.Advisor) &&
                locations.SetEquals(wiki["locationPages"]!.AsArray().Select(page => page!.GetValue<string>())) &&
                !context.ContainsKey("lore") && !context.ContainsKey("publicLore") && !context.ContainsKey("worldTime"),
                "contesto wiki filtrato per ruolo");
            if (request.Role != AgentRole.Advisor)
                Check(wiki["privateIndex"]?.GetValue<string>() == File.ReadAllText(Path.Combine(privateWiki, "indice.md")),
                    "indice privato disponibile ai ruoli autorizzati");
            if (request.Role == AgentRole.Author && BeforeAuthorOnce is { } callback)
            {
                BeforeAuthorOnce = null;
                await callback();
            }
            var opening = (bool?)context["opening"] == true;
            var defining = request.Role == AgentRole.GameMaster && (string?)context["phase"] == "character";
            var conversation = request.Conversation;
            Check((request.Role == AgentRole.GameMaster) == (conversation != null),
                "sessione riservata al Game Master");
            if (!defining)
            {
                var sceneSource = File.ReadAllText(Path.Combine(work, "fonti", "scene.json"));
                Check(JsonNode.Parse(sceneSource)!.AsArray().All(turn => (int?)turn!["turno"] > 0) &&
                    !sceneSource.Contains("Vengo dal porto", StringComparison.Ordinal),
                    "il file delle scene esclude il turno zero");
                if (request.Role != AgentRole.Author || (int?)context["turn"] > 0)
                    Check(!request.Context.Contains("Vengo dal porto", StringComparison.Ordinal) &&
                        !request.Context.Contains("Mi chiamo Mira", StringComparison.Ordinal) &&
                        !request.Context.Contains("Qual è la tua storia?", StringComparison.Ordinal),
                        "i contesti di gioco escludono gli scambi di creazione");
            }
            if (request.Role == AgentRole.GameMaster)
            {
                LastConversation = conversation;
                var previous = conversation?.Previous == Unavailable ? null : conversation?.Previous;
                var session = previous ?? new AgentSession(Guid.NewGuid().ToString());
                if (defining)
                {
                    Check(conversation is { ResumeContext: null }, "contesto completo anche alla ripresa della creazione");
                    CharacterInstructions = request.Instructions;
                    return new AgentResult(DefineCharacter(context, work, conversation!.Previous, session), session);
                }
                if (opening)
                {
                    OpeningCalls++;

                }
                Check((string?)context["phase"] == "scene", "fase di gioco esplicita");
                if (BeforeSceneOnce is { } beforeScene)
                {
                    BeforeSceneOnce = null;
                    await beforeScene();
                }
                Check(context["recentScenes"] is JsonArray, "contesto per una nuova sessione");
                if ((int?)context["turn"] == 1 && conversation?.Previous is null)
                    Check(context["recentScenes"]!.AsArray().Any(line => (string?)line!["text"] == "Il vento soffia sul porto."),
                        "la prima azione riceve la scena iniziale");
                var sceneSource = Path.Combine(work, "fonti", "scene.json");
                if (context["scene"] is { } currentScene)
                {
                    var sourceTurns = JsonNode.Parse(File.ReadAllText(sceneSource))!.AsArray();
                    Check(JsonNode.DeepEquals(sourceTurns[^1]!["scene"], currentScene), "scena corrente disponibile nei file del GM");
                }
                if (previous != null)
                {
                    var fullContext = context;
                    context = JsonNode.Parse(conversation!.ResumeContext!)!.AsObject();
                    Check(context["recentScenes"] == null && JsonNode.DeepEquals(context["wiki"], fullContext["wiki"]),
                        "indici correnti e cronologia esclusa dalla richiesta alla sessione ripresa");
                    Check(JsonNode.DeepEquals(context["scene"], fullContext["scene"]) &&
                        JsonNode.DeepEquals(context["calendar"], fullContext["calendar"]) &&
                        JsonNode.DeepEquals(context["startYear"], fullContext["startYear"]),
                        "calendario e scena corrente nella sessione ripresa");
                }
                var wikiNotes = Path.Combine(work, "wiki", "pubblica", "appunti");
                Directory.CreateDirectory(wikiNotes);
                var page = Path.Combine(wikiNotes, "prova.md");
                if (context["action"]?.GetValue<string>() == "parlo")
                    Check(File.ReadAllText(page) == "Apertura", "il tentativo riparte dalla revisione confermata");
                var action = (string?)context["action"];
                var inventory = CharacterFixture.Page(work, CharacterFixture.Inventory);
                switch (action)
                {
                    case "rimozione diretta":
                        File.Delete(page);
                        break;
                    case "compro una corda":
                        CharacterFixture.Append(work, CharacterFixture.Inventory, "- Una corda");
                        var finances = CharacterFixture.Page(work, CharacterFixture.Finances);
                        File.WriteAllText(finances, File.ReadAllText(finances).Replace("Tre monete.", "Due monete."));
                        break;
                    case "elimino inventario":
                        File.Delete(inventory);
                        break;
                    case "spezzo indice":
                        File.WriteAllText(CharacterFixture.Page(work, ProtagonistWiki.Index), "# Indice senza sezioni");
                        break;
                    case "svuoto inventario":
                        File.WriteAllText(inventory, File.ReadLines(inventory).First() + "\n<!-- Una bussola -->");
                        break;
                    case "altero il resoconto":
                        File.WriteAllText(CharacterFixture.Page(work, "privata/revisioni/protagonista-turno-3.md"), "# Modificato");
                        break;
                    case "forse...":
                        CharacterFixture.Append(work, CharacterFixture.Inventory, "- Un oggetto immaginario");
                        goto default;
                    default:
                        File.WriteAllText(page, action ?? "Apertura");
                        break;
                }
                AfterWikiEditOnce?.Invoke();
                AfterWikiEditOnce = null;
                return new AgentResult(Play(context), session);
            }
            return new AgentResult(request.Role switch
            {
                AgentRole.Author => WritePlots(context, request),
                AgentRole.Advisor => Advise(request.Context, work),
                AgentRole.WikiCurator => Review(context, work),
                _ => throw new ArgumentOutOfRangeException()
            });
        }

        private string DefineCharacter(JsonObject context, string work, AgentSession? previous, AgentSession session)
        {
            CharacterCalls++;
            LastCharacterContext = context;
            if (context["validationErrors"] is JsonArray errors)
            {
                Check(work == incompleteWorkspace && previous != null && previous == validationSession &&
                    File.ReadAllText(CharacterFixture.Page(work, CharacterFixture.Inventory)) == savedInventory &&
                    errors.Any(error => ((string?)error)?.Contains("capacita.md") == true) &&
                    errors.Any(error => ((string?)error)?.Contains("condizioni.md") == true),
                    "correzione nello stesso spazio di lavoro con tutti i file mancanti e le pagine completate");
                if (!RejectCharacterCorrection)
                    CharacterFixture.Complete(work);
                incompleteWorkspace = null;
                savedInventory = null;
                return """{"clarify":false,"question":"","characterName":"Mira"}""";
            }
            Check(!context.ContainsKey("scenePlots") && context["scene"] is null &&
                context["characterConversation"] is JsonArray, "creazione della scheda prima di scene e trame");
            if (context["characterInput"] is null)
                Check(!string.IsNullOrWhiteSpace((string?)context["defaultProfile"]), "profilo predefinito disponibile al GM");
            else
                Check(context["defaultProfile"] is null, "profilo personalizzato affidato al GM");
            if (CharacterQuestions > 0)
            {
                CharacterQuestions--;
                CharacterFixture.Write(work, "Mira");
                return """{"clarify":true,"question":"Qual è la tua storia?","characterName":""}""";
            }
            CharacterFixture.Write(work, "Mira", incomplete: IncompleteCharacterOnce);
            if (IncompleteCharacterOnce)
            {
                incompleteWorkspace = work;
                savedInventory = File.ReadAllText(CharacterFixture.Page(work, CharacterFixture.Inventory));
                validationSession = session;
                IncompleteCharacterOnce = false;
            }
            return """{"clarify":false,"question":"","characterName":"Mira"}""";
        }

        private string WritePlots(JsonObject context, AgentRequest request)
        {
            if ((string?)context["phase"] == "ideation")
            {
                IdeationCalls++;
                IdeationPrompt = request.Instructions;
                var ideas = InvalidIdeasOnce ?? PremiseFixture.Ideas;
                InvalidIdeasOnce = null;
                Check((int?)context["turn"] == 0 && context["premise"] == null && request.Conversation == null,
                    "ideazione separata all’apertura");
                return JsonSerializer.Serialize(new { premises = ideas });
            }
            Check((string?)context["phase"] == "plots" &&
                ((int?)context["turn"] == 0 && (bool)context["generateArc"]!
                    ? PremiseFixture.Ideas.Contains((string?)context["premise"]) &&
                        PremiseFixture.Ideas.Count(idea => request.Context.Contains(idea, StringComparison.Ordinal)) == 1
                    : context["premise"] == null), "solo la scelta estratta raggiunge lo sviluppo iniziale");
            AuthorCalls++;
            LastAuthorContext = context;
            Check(!context.ContainsKey("ideaIndex") && Guid.TryParse((string?)context["campaignId"], out _),
                "identità della campagna senza una premessa preselezionata");
            Check((string?)context["characterName"] == "Mira", "l'Autore riceve il nome del protagonista");
            if (FailAuthorOnce)
            {
                FailAuthorOnce = false;
                throw new IOException("Provider offline");
            }
            var plots = new List<object>();
            if ((bool)context["generateArc"]!)
            {
                var notes = (string?)context["premise"] ?? "SEGRETO movente";
                plots.Add(new { kind = "arc", title = "SEGRETO arco", notes });
            }
            if ((bool)context["generateLocal"]!)
            {
                plots.Add(new { kind = "local", title = "SEGRETO porto", notes = "SEGRETO indizio" });
                plots.Add(new { kind = "local", title = "SEGRETO mercato", notes = "SEGRETO identità" });
            }
            return JsonSerializer.Serialize(new { plots });
        }

        private string Advise(string context, string work)
        {
            var prompt = JsonNode.Parse(context)!;
            AdvisorIndex = (string)prompt["wiki"]!["publicIndex"]!;
            AdvisorContextLines = prompt["conversation"]!.AsArray().Count;
            AdvisorSourceTurns = JsonNode.Parse(File.ReadAllText(Path.Combine(work, "fonti", "consulenze.json")))!.AsArray().Count;
            var sourceTurns = JsonNode.Parse(File.ReadAllText(Path.Combine(work, "fonti", "scene.json")))!.AsArray();
            Check(JsonNode.DeepEquals(sourceTurns[^1]!["scene"], prompt["scene"]), "scena corrente disponibile al Consulente");
            Check(!context.Contains("SEGRETO") && !context.Contains("plotIndex")
                && !context.Contains("scenePlots"), "isolamento Consulente");
            return AdvisorOutput;
        }

        private string Review(JsonObject context, string work)
        {
            ReviewCalls++;
            var sources = Path.Combine(work, "fonti");
            var sceneTurns = JsonNode.Parse(File.ReadAllText(Path.Combine(sources, "scene.json")))!.AsArray();
            var plots = JsonNode.Parse(File.ReadAllText(Path.Combine(sources, "trame.json")))!.AsArray();
            Check(File.ReadAllText(CharacterFixture.Page(work, CharacterFixture.Inventory)).Contains("Una bussola") &&
                File.Exists(Path.Combine(sources, "diario.md")) &&
                File.Exists(Path.Combine(work, "ambientazione", "wiki", "privata", "indice.md")) &&
                !File.Exists(Path.Combine(sources, "consulenze.json")) &&
                JsonNode.DeepEquals(sceneTurns[^1]!["scene"], context["scene"]) &&
                JsonNode.DeepEquals(sceneTurns[^1]!["turno"], context["turn"]) &&
                context["recentScenes"] is JsonArray && context["issues"] is JsonArray &&
                context["closedArcs"]!.AsArray().All(id => plots.Any(plot => JsonNode.DeepEquals(plot!["id"], id) &&
                    (string?)plot["kind"] == "arc" && (string?)plot["status"] != "active")),
                "il Curatore riceve le fonti della campagna e la scena confermata");
            var notes = Directory.CreateDirectory(Path.Combine(work, "wiki", "pubblica", "appunti")).FullName;
            File.WriteAllText(Path.Combine(notes, "curatela.md"), $"Revisione {ReviewCalls}");
            if (CharacterCorrection)
            {
                CharacterFixture.Append(work, CharacterFixture.Inventory, "- Una seconda bussola");
                if (CharacterCorrectionSource is { } source)
                {
                    var path = CharacterFixture.Page(work, $"privata/revisioni/protagonista-turno-{(int)context["turn"]!}.md");
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllText(path, "# Correzione della scheda\n\n## inventario.md\n" +
                        $"Motivazione: Registrata la seconda bussola ricevuta in scena.\nFonti: {source}\n");
                }
            }
            var callback = AfterReviewEditOnce;
            AfterReviewEditOnce = null;
            callback?.Invoke();
            bool accepted = !RejectReviewOnce;
            RejectReviewOnce = false;
            return JsonSerializer.Serialize(new { completed = accepted, removePages = Array.Empty<string>() });
        }

        private string Play(JsonObject context)
        {
            string? action = (string?)context["action"];
            string locationId = (string)context["locationId"]!;
            var updates = new List<object>();
            string journalEntry = "";
            bool opening = (bool)context["opening"]!;
            if (opening) startArea = locationId;
            bool clarify = action == "forse...";
            switch (action)
            {
                case "risposta corrotta": return "{}";
                case "parlo":
                case "scoperta senza diario":
                case "chiudo arco":
                case "abbandono arco":
                    var targetKind = action is "chiudo arco" or "abbandono arco" ? "arc" : "local";
                    var plot = context["scenePlots"]!.AsArray().First(p => (string?)p!["kind"] == targetKind)!;
                    var status = action == "chiudo arco" ? "resolved" : action == "abbandono arco" ? "abandoned" : "active";
                    updates.Add(new { id = (string)plot["id"]!, status, notes = "", discovered = true });
                    journalEntry = action == "scoperta senza diario" ? "" : "Manca un traghettatore.";
                    break;
                case "parto": locationId = "secondo-porto"; break;
                case "ritorno":
                    Check(context["scenePlots"]!.AsArray().Any(p => (string?)p!["kind"] == "local" &&
                        (string?)p["locationId"] == startArea), "missione seguita lontano dal luogo");
                    locationId = startArea;
                    break;
            }
            var scene = context["scene"]?.Deserialize<SceneState>(SceneJson) ??
                new SceneState(locationId, "Il molo", 1, "gennaio", (int?)context["startYear"] ?? 6541, "08:00", 12, "Sereno");
            scene = scene with { LocationId = locationId, LocationName = locationId == "secondo-porto" ? "Il secondo porto" : "Il molo" };
            if (action == "parlo") scene = scene with { Weather = "Nebbia" };
            if (NextScene is { } nextScene)
            {
                NextScene = null;
                scene = nextScene(scene);
            }
            return JsonSerializer.Serialize(new
            {
                clarify,
                narration = action switch
                {
                    "ricevo una seconda bussola" => "Ricevi una seconda bussola.",
                    _ => clarify ? "Quale sentiero?" : "Il vento soffia sul porto."
                },
                characterName = action == "rinomino senza aggiornare anagrafica" ? "Ada" : "Mira",
                scene = clarify ? null : scene,
                importantLocation = true, journalEntry,
                removePages = action switch
                {
                    "rimozione protetta" => new[] { "wiki/pubblica/registro.md" },
                    "rimozione esterna" => new[] { "wiki/../stato/campagna.json" },
                    "rimuovi appunto" => new[] { "wiki/pubblica/appunti/prova.md" },
                    _ => Array.Empty<string>()
                },
                plotUpdates = updates
            }, SceneJson);
        }
    }
}
