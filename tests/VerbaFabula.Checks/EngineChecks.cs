using System.Text.Json;
using System.Text.Json.Nodes;
using VerbaFabula.Core;

[TestClass, TestCategory("Engine")]
public sealed class EngineChecks : CheckFixture
{
    private static readonly JsonSerializerOptions SceneJson = new(JsonSerializerDefaults.Web);

    private (CampaignStore Store, SettingInfo Setting) CreateStore()
    {
        var store = new CampaignStore(Settings, Path.Combine(Scratch, "engine-saves"));
        return (store, store.ListSettings().Single(s => s.Id == "high_fantasy"));
    }

    private (GameEngine Engine, CampaignStore Store, SettingInfo Setting, ScriptedRunner Runner, string SettingsPath) CreateEngine()
    {
        var (store, setting) = CreateStore();
        var runner = new ScriptedRunner();
        var settings = Path.Combine(Scratch, "engine-settings.json");
        File.WriteAllText(settings, """{"wikiReviewIntervalTurns":25}""");
        var engine = new GameEngine(store, runner, settingsPath: settings);
        return (engine, store, setting, runner, settings);
    }

    [TestMethod]
    public async Task CampaignLifecycleAsync()
    {
        var (engine, store, setting, runner, settings) = CreateEngine();
        var ct = CancellationToken.None;
        const string description = "  # Mira, cartografa\r\n\r\nConosco le **città** del nord.  \r\n";
        var seededCampaign = store.Create(setting, description);
        runner.CustomProfile = description;
        string path = seededCampaign.Path;
        CheckPersonalProfile(seededCampaign, description);
        Assert.IsTrue(File.Exists(Path.Combine(path, "stato", "campagna.json")) && seededCampaign.Phase == CampaignPhase.Character &&
            seededCampaign.Wiki.ContainsKey("pubblica/avventura/impegni.md") &&
            seededCampaign.Wiki.ContainsKey("privata/continuita-del-mondo.md") &&
            File.Exists(Path.Combine(path, "ambientazione", "wiki", "pubblica", "indice.md")),
            "campagna con wiki inizializzata e copia dell’ambientazione");
        const string privateNoteSentinel = "NOTE_PRIVATE_SENTINEL_7F3A";
        var privateNotes = System.Text.Encoding.UTF8.GetBytes("{\\rtf1\\ansi " + privateNoteSentinel + "}");
        await store.SaveNotesAsync(path, privateNotes);
        runner.PrivateNoteSentinel = privateNoteSentinel;
        var start = await engine.PrepareAsync(path, ct);
        Assert.IsTrue(start.Turn == 1 && start.Info.CharacterName == "Mira" && !start.NeedsPreparation, start.Notice?.Code ?? "apertura");
        var openingScene = new SceneState(setting.StartLocation, "Il molo", 1, "1", 6541, "08:00", 12, "Sereno");
        Assert.IsTrue(setting is { Calendar: "gregorian", StartYear: 6541 } && seededCampaign.Scene is null &&
            start.Scene == openingScene && store.Read(path).Scene == openingScene, "scena iniziale persistita nel 6541");
        Assert.IsTrue(start.CharacterSections.Count == 10 &&
            start.CharacterSections.Single(section => section.Path == CharacterFixture.Inventory) is { HasContent: true } inventory &&
            inventory.Title.Length > 0 && inventory.Markdown.Contains("Una bussola") &&
            store.Read(path).Wiki["pubblica/registro.md"].Contains("Turno 0 · Creazione del personaggio · Game Master"),
            "dieci sezioni del protagonista e creazione registrata al turno zero");
        Assert.IsTrue(store.Read(path) is { GameMasterSession: null, PreparationSession: null } &&
            runner.LastConversation?.Previous is not null,
            "creazione e prima scena condividono la sessione poi cancellata dal salvataggio");
        Assert.IsTrue(store.Read(path).Plots.Count == 3 && runner.AuthorCalls == 1, "arco e trame locali");
        const string page = "pubblica/appunti/prova.md";
        Assert.IsTrue(store.Read(path).Wiki[page] == "Apertura", "il GM crea una pagina nella scena iniziale");
        Assert.IsTrue(!start.Journal.Contains("SEGRETO", StringComparison.Ordinal), "diario pubblico");
        const string question = "Cos’è successo?\nLo chiedo al molo.";
        var advice = await engine.AdviseAsync(path, question, ct);
        Assert.IsTrue((await store.LoadNotesAsync(path))!.SequenceEqual(privateNotes),
            "appunti conservati dopo un consiglio");
        Assert.IsTrue(runner.AdvisorIndex == store.Read(path).Wiki["pubblica/indice.md"], "il Consulente riceve l'indice pubblico");
        Assert.IsTrue(advice.Turn == start.Turn && advice.AdvisorChat.Count == 2 && advice.Scene == start.Scene, "consiglio a tempo fermo");
        Assert.IsTrue(advice.AdvisorChat[^1].Text == runner.AdvisorOutput, "testo formattato del Consulente");
        var beforeEmptyAdvice = store.Read(path);
        foreach (var empty in new[] { "", " \r\n\t" })
        {
            runner.AdvisorOutput = empty;
            var error = await Assert.ThrowsAsync<InvalidDataException>(
                () => engine.AdviseAsync(path, "Consiglio vuoto?", ct), "Risposta vuota accettata.");
            Assert.AreEqual("engine.response", AppMessage.FromException(error).Code);
            var unchanged = store.Read(path);
            Assert.IsTrue(unchanged.Revision == beforeEmptyAdvice.Revision && unchanged.AdvisorChat.SequenceEqual(advice.AdvisorChat),
                "risposta vuota del Consulente rifiutata senza salvare");
        }
        runner.AdvisorOutput = advice.AdvisorChat[^1].Text;
        engine = new GameEngine(new CampaignStore(Settings, Path.Combine(Scratch, "engine-saves")), runner, settingsPath: settings);
        await engine.ActAsync(path, "forse...", ct);
        var firstSession = store.Read(path).GameMasterSession;
        Assert.IsTrue(firstSession != null && runner.LastConversation is { Previous: null },
            "il chiarimento della prima azione apre la sessione di gioco anche dopo la riapertura");
        Assert.IsTrue(store.Read(path).Turn == 1 && store.Read(path).GameChat.Last().Text == "Quale sentiero?" &&
            store.Read(path).Scene == openingScene, "chiarimento");
        Assert.IsTrue(store.Read(path).Wiki[page] == "Apertura" &&
            store.LoadView(path).CharacterSections.SequenceEqual(start.CharacterSections),
            "il chiarimento scarta le modifiche Markdown, anche nella scheda");
        await Assert.ThrowsAsync<InvalidDataException>(() => engine.ActAsync(path, "scoperta senza diario", ct));
        Assert.IsTrue(store.Read(path).FollowedPlots.Count == 0 && store.Read(path).Wiki[page] == "Apertura",
            "una risposta non valida scarta sia le modifiche alle trame sia quelle alla wiki");
        using (var cancellation = new CancellationTokenSource())
        {
            runner.AfterWikiEditOnce = cancellation.Cancel;
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => engine.ActAsync(path, "parlo", cancellation.Token), "Il turno annullato è riuscito.");
            Assert.IsTrue(cancellation.IsCancellationRequested);
            Assert.IsTrue(store.Read(path).Wiki[page] == "Apertura" && store.Read(path).Turn == 1 && store.Read(path).Scene == openingScene,
                "annullamento dopo una modifica wiki");
        }
        var clue = await engine.ActAsync(path, "parlo", ct);
        Assert.IsTrue(runner.LastConversation?.Previous == null && store.Read(path).GameMasterSession != firstSession,
            "una scena scartata e un annullamento invalidano la conversazione");
        Assert.IsTrue(clue.Scene == openingScene with { Weather = "Nebbia" }, "condizioni cambiate nello stesso minuto");
        Assert.IsTrue((await store.LoadNotesAsync(path))!.SequenceEqual(privateNotes),
            "appunti conservati dopo un turno");
        Assert.IsTrue(clue.Journal.Contains("traghettatore") && store.Read(path).FollowedPlots.Count == 1 && runner.AuthorCalls == 1, "scoperta");
        Assert.IsTrue(store.Read(path).Wiki[page] == "parlo", "il nuovo tentativo pubblica una volta la scena e la wiki");
        var historyPath = Path.Combine(path, "stato", "storico.json");
        var transcript = File.ReadAllText(historyPath);
        var turns = JsonNode.Parse(transcript)!["turni"]!.AsArray();
        Assert.IsTrue(turns[0]!["scene"].Deserialize<SceneState>(SceneJson) == start.Scene &&
            turns[1]!["scene"].Deserialize<SceneState>(SceneJson) == clue.Scene, "scena storica per ciascun turno");
        var first = turns[0]!["scambi"]!.AsArray();
        var second = turns[1]!["scambi"]!.AsArray();
        Assert.IsTrue(turns.Count == 2 && (int)turns[0]!["turno"]! == 1 && (int)turns[1]!["turno"]! == 2 &&
            first.Count == 3 && first[0]!["messaggioGiocatore"] == null &&
            (string?)first[0]!["messaggioGm"] == start.GameChat[0].Text &&
            (string?)first[1]!["messaggioGiocatore"] == question &&
            (string?)first[1]!["messaggioConsulente"] == advice.AdvisorChat[^1].Text &&
            (string?)first[2]!["messaggioGiocatore"] == "forse..." && (string?)first[2]!["messaggioGm"] == "Quale sentiero?" &&
            second.Count == 1 && (string?)second[0]!["messaggioGiocatore"] == "parlo" &&
            (string?)second[0]!["messaggioGm"] == clue.GameChat[^1].Text, "scambi completi e ordinati per turno");
        Assert.IsTrue(transcript.Contains("Cos’è successo?") && !transcript.Contains("SEGRETO"), "storico offline leggibile e pubblico");

        var reloaded = store.LoadView(path);
        Assert.IsTrue(reloaded.GameChat.SequenceEqual(clue.GameChat) && reloaded.AdvisorChat.SequenceEqual(clue.AdvisorChat)
            && reloaded.Scene == clue.Scene && File.ReadAllText(historyPath) == transcript,
            "storico e chat dalla stessa copia confermata");
        var confirmedSession = store.Read(path).GameMasterSession;
        var gameplayPath = runner.LastWorkspace;
        File.WriteAllText(Path.Combine(gameplayPath!, "residuo.txt"), "bozza non confermata");
        clue = await new GameEngine(store, runner, settingsPath: settings).ActAsync(path, "attendo al molo", ct);
        Assert.IsTrue(runner.LastWorkspace == gameplayPath && runner.LastConversation?.Previous == confirmedSession &&
            File.ReadAllText(historyPath).Contains("attendo al molo"), "workspace e conversazione stabili alla riapertura");

        runner.FailAuthorOnce = true;
        var arrival = await engine.ActAsync(path, "parto", ct);
        Assert.IsTrue(arrival.Turn == clue.Turn + 1 && arrival.NeedsPreparation && arrival.Notice != null, "arrivo con autore offline");
        Assert.IsTrue(arrival.Scene is { LocationId: "secondo-porto", LocationName: "Il secondo porto" }, "luogo cambiato nella scena");
        var ready = await new GameEngine(store, runner).PrepareAsync(path, ct);
        Assert.IsTrue(ready.Turn == arrival.Turn && !ready.NeedsPreparation && store.Read(path).Plots.Count == 5, "ripresa dopo l'arrivo");
        Assert.IsTrue(ready.Scene == arrival.Scene, "ripresa della preparazione senza modifiche alla scena");
        var back = await engine.ActAsync(path, "ritorno", ct);
        Assert.IsTrue(!back.NeedsPreparation && store.Read(path).Plots.Count == 5 && runner.AuthorCalls == 3, "rientro senza duplicati");
        await engine.ActAsync(path, "chiudo arco", ct);
        var closed = store.Read(path);
        Assert.IsTrue(closed.Plots.Count(p => p.Kind == "arc" && p.Status == "resolved") == 1
            && closed.Plots.Count(p => p.Kind == "arc" && p.Status == "active") == 1, "rinnovo arco");
        Assert.IsTrue(runner.CheckedNoteRoles.SetEquals(Enum.GetValues<AgentRole>().Except([AgentRole.Translator, AgentRole.PgCreator])), "note private escluse dalle fonti di tutti i ruoli");
        CheckPersonalProfile(closed, description);
        runner.CustomProfile = null;
        await Assert.ThrowsAsync<InvalidDataException>(() => engine.ActAsync(path, "risposta corrotta", ct));
        Assert.IsTrue(store.Read(path).Revision == closed.Revision, "turno invalido senza effetti");

        await engine.AdviseAsync(path, "Quali indizi ho raccolto?", ct);
        Assert.IsTrue(runner.AdvisorContextLines == 2 && runner.AdvisorSourceTurns == 1, "il Consulente ritrova il primo scambio");
        var cachedAdvice = Path.Combine(runner.LastWorkspace!, "fonti", "consulenze.json");
        Assert.IsTrue(File.ReadAllText(cachedAdvice).Contains("successo"), "consulenze conservate tra le invocazioni");
        var abandoned = Directory.CreateDirectory(Path.Combine(runner.LastWorkspace! + "-1", "fonti"));
        var abandonedAdvice = Path.Combine(abandoned.FullName, "consulenze.json");
        File.Copy(cachedAdvice, abandonedAdvice);
        var partialAdvice = Path.Combine(abandoned.FullName, $".contenuto-{Guid.NewGuid():N}.tmp");
        File.Copy(cachedAdvice, partialAdvice);
        SceneState?[] ReadScenes() => JsonNode.Parse(File.ReadAllText(historyPath))!["turni"]!.AsArray()
            .Select(t => t!["scene"]?.Deserialize<SceneState>(SceneJson)).ToArray();
        var beforeClear = ReadScenes();
        store.ClearAdvisorChat(path, ct);
        Assert.IsTrue(!File.Exists(cachedAdvice) && !File.Exists(abandonedAdvice) && !File.Exists(partialAdvice),
            "cancellazione immediata delle consulenze anche dalle viste precedenti");
        Assert.IsTrue(beforeClear.All(s => s != null) && ReadScenes().SequenceEqual(beforeClear),
            "la pulizia delle consulenze conserva tutte le scene");
        Assert.IsTrue((await store.LoadNotesAsync(path))!.SequenceEqual(privateNotes), "note conservate dopo la pulizia della chat");
        var cleared = store.LoadView(path);
        Assert.IsTrue(cleared.AdvisorChat.Count == 0 && cleared.GameChat.SequenceEqual(closed.GameChat)
            && cleared.Turn == closed.Turn && cleared.Journal == closed.Journal
            && store.Read(path).GameMasterSession == closed.GameMasterSession, "pulizia persistente delle sole consulenze");
        const string freshQuestion = "Che cosa porto con me?";
        var fresh = await engine.AdviseAsync(path, freshQuestion, ct);
        Assert.IsTrue(runner.AdvisorContextLines == 0 && runner.AdvisorSourceTurns == 0 &&
            fresh.AdvisorChat.Count == 2 && fresh.AdvisorChat[0].Text == freshQuestion, "nuova consulenza con contesto pulito");
    }

    [TestMethod]
    public async Task PendingPremiseAsync()
    {
        var (engine, store, setting, runner, _) = CreateEngine();
        var ct = CancellationToken.None;
        runner.FailAuthorOnce = true;
        var pending = await engine.CreateAsync(setting, null, ct);
        Assert.IsTrue(pending.Turn == 0 && pending.NeedsPreparation && pending.Phase == CampaignPhase.Opening &&
            pending.CharacterSections.Count(section => section.HasContent) == 7 && store.Read(pending.Info.Path).Plots.Count == 0, "nuova partita riprendibile con scheda già salvata");
        var characterCalls = runner.CharacterCalls;
        var ideations = runner.IdeationCalls;
        var chosen = store.Read(pending.Info.Path).PendingPremise;
        Assert.IsTrue(chosen != null && PremiseFixture.Ideas.Contains(chosen) &&
            PremiseFixture.Ideas.Count(idea => Directory.EnumerateFiles(pending.Info.Path, "*", SearchOption.AllDirectories)
                .Any(file => File.ReadAllText(file).Contains(idea, StringComparison.Ordinal))) == 1,
            "prima dello sviluppo viene conservata soltanto la premessa selezionata");
        var opened = await new GameEngine(store, runner).PrepareAsync(pending.Info.Path, ct);
        Assert.IsTrue(opened.Turn == 1 && !opened.NeedsPreparation && runner.CharacterCalls == characterCalls &&
            runner.IdeationCalls == ideations && (string?)runner.LastAuthorContext?["premise"] == chosen &&
            store.Read(pending.Info.Path) is { PendingPremise: null, Plots.Count: 3 },
            "ripresa con la stessa premessa senza rigenerare la scheda o le sei proposte");
    }

    [TestMethod]
    public async Task InvalidPremisesAsync()
    {
        var (engine, store, setting, runner, _) = CreateEngine();
        var ct = CancellationToken.None;
        foreach (var invalid in new[] { PremiseFixture.Ideas[..5], [.. PremiseFixture.Ideas, "settima"],
                     [.. PremiseFixture.Ideas[..5], "  "], [.. PremiseFixture.Ideas[..5], " " + PremiseFixture.Ideas[0].ToUpperInvariant()] })
        {
            runner.InvalidIdeasOnce = invalid;
            var callsBefore = runner.AuthorCalls;
            var openingsBefore = runner.OpeningCalls;
            var rejectedIdeas = await engine.CreateAsync(setting, null, ct);
            Assert.IsTrue(rejectedIdeas is { NeedsPreparation: true, Turn: 0, Phase: CampaignPhase.Opening } &&
                rejectedIdeas.Notice?.HasCode("engine.premises") == true && runner.AuthorCalls == callsBefore &&
                runner.OpeningCalls == openingsBefore && store.Read(rejectedIdeas.Info.Path) is { PendingPremise: null, Plots.Count: 0 },
                "ideazione non valida senza trame né effetto sull’apertura");
            var retried = await engine.PrepareAsync(rejectedIdeas.Info.Path, ct);
            Assert.IsTrue(retried.Turn == 1 && retried.CharacterSections.SequenceEqual(rejectedIdeas.CharacterSections),
                "nuova ideazione alla ripresa senza rigenerare la scheda");
        }
    }

    [TestMethod]
    public async Task CharacterPreparationAndTransferAsync()
    {
        var (engine, store, setting, runner, settings) = CreateEngine();
        var ct = CancellationToken.None;
        var authorCalls = runner.AuthorCalls;
        runner.CharacterQuestions = 2;
        var partial = await engine.CreateAsync(setting, "Una cartografa", ct);
        Assert.IsTrue(partial.Turn == 0 && !partial.NeedsPreparation && partial.GameChat.Count == 1 &&
            partial.Scene is null && partial.Phase == CampaignPhase.AwaitingAnswer && authorCalls == runner.AuthorCalls &&
            store.Read(partial.Info.Path).Plots.Count == 0 && partial.CharacterSections.All(section => !section.HasContent),
            "domanda iniziale prima delle trame e modifiche alla scheda scartate");
        var openingTurns = JsonNode.Parse(File.ReadAllText(Path.Combine(partial.Info.Path, "stato", "storico.json")))!["turni"]!.AsArray();
        Assert.IsTrue(openingTurns.Count == 1 && (int)openingTurns[0]!["turno"]! == 0 && openingTurns[0]!["scene"] is null &&
            (string?)openingTurns[0]!["scambi"]![0]!["messaggioGm"] == partial.GameChat[0].Text, "chiarimento al turno zero");
        var preparationSession = store.Read(partial.Info.Path).PreparationSession;
        Assert.IsTrue(preparationSession != null && store.Read(partial.Info.Path).GameMasterSession is null &&
            runner.LastConversation is { Previous: null },
            "il primo chiarimento apre soltanto la sessione di preparazione");
        var resumedEngine = new GameEngine(store, runner, settingsPath: settings);
        // Simulate a saved setting copy that still carries the original preset.
        var snapshot = Path.Combine(partial.Info.Path, "ambientazione");
        foreach (var file in new[] { "ambientazione.json", "personaggio.md" })
            File.Copy(Path.Combine(setting.Path, "ita", file), Path.Combine(snapshot, file), overwrite: true);
        runner.CustomProfile = "Una cartografa";
        Assert.IsTrue(store.Read(partial.Info.Path).Setting.DefaultCharacter is null, "profilo predefinito ignorato alla riapertura");
        var waiting = await resumedEngine.PrepareAsync(partial.Info.Path, ct);
        Assert.IsTrue(waiting.GameChat.SequenceEqual(partial.GameChat) && waiting.Phase == CampaignPhase.AwaitingAnswer,
            "riapertura in attesa della risposta");
        var secondQuestion = await resumedEngine.ActAsync(partial.Info.Path, "Vengo dal porto", ct);
        Assert.IsTrue(secondQuestion.Turn == 0 && secondQuestion.Phase == CampaignPhase.AwaitingAnswer &&
            store.Read(partial.Info.Path).Plots.Count == 0 && authorCalls == runner.AuthorCalls &&
            store.Read(partial.Info.Path) is { GameMasterSession: null } partialSave &&
            partialSave.PreparationSession == preparationSession && runner.LastConversation?.Previous == preparationSession &&
            runner.LastCharacterContext?["characterConversation"]?.ToJsonString().Contains("tua storia?", StringComparison.Ordinal) == true,
            "secondo chiarimento nella sessione di preparazione con la domanda precedente nel contesto");
        runner.IncompleteCharacterOnce = true;
        runner.RejectCharacterCorrection = true;
        var characterCallsBeforeFailure = runner.CharacterCalls;
        var beforeCharacterError = store.Read(partial.Info.Path);
        await Assert.ThrowsAsync<InvalidDataException>(
            () => resumedEngine.ActAsync(partial.Info.Path, "Mi chiamo Mira", ct), "Scheda incompleta accettata.");
        Assert.IsTrue(store.Read(partial.Info.Path).Revision == beforeCharacterError.Revision &&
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
        Assert.IsTrue(complete.Turn == 1 && complete.Phase == CampaignPhase.Playing && complete.CharacterSections.Count(section => section.HasContent) == 7 &&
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
        Assert.IsTrue(firstAction.Turn == 2 && playSession is not null && playSession != preparationSession &&
            runner.LastConversation is { Previous: null } &&
            (runner.LastAuthorContext?["characterConversation"] is null ||
                runner.LastAuthorContext?["characterConversation"]?.AsArray().Count == 0),
            "la prima azione apre la sessione e l’Autore successivo riceve solo il gioco");
        runner.CustomProfile = null;

        var movedRoot = Path.Combine(Scratch, "altro-pc");
        var movedParent = Directory.CreateDirectory(Path.Combine(movedRoot, setting.Id));
        var movedPath = Path.Combine(movedParent.FullName, Path.GetFileName(partial.Info.Path));
        var previousKey = File.ReadAllText(Path.Combine(partial.Info.Path, "workspace.txt"));
        Directory.Move(partial.Info.Path, movedPath);
        var movedStore = new CampaignStore(Settings, movedRoot);
        var movedRunner = new ScriptedRunner { Unavailable = playSession };
        var movedEngine = new GameEngine(movedStore, movedRunner);
        var resumed = await movedEngine.ActAsync(movedPath, "proseguo", ct);
        var replacement = movedStore.Read(movedPath).GameMasterSession;
        var movedKey = File.ReadAllText(Path.Combine(movedPath, "workspace.txt"));
        Assert.IsTrue(movedKey != previousKey && movedKey == Directory.GetParent(movedRunner.LastWorkspace!)!.Name,
            "il riferimento testuale segue il nuovo percorso della partita");
        Assert.IsTrue(resumed.Turn == 3 && resumed.GameChat.Count == firstAction.GameChat.Count + 2 && resumed.Notice == null
            && resumed.Scene == firstAction.Scene && movedRunner.LastConversation?.Previous == null &&
            replacement != null && replacement != playSession,
            "campagna trasferita senza storico locale");
        await movedEngine.ActAsync(movedPath, "continuo", ct);
        Assert.IsTrue(movedRunner.LastConversation?.Previous == replacement, "riuso della sessione sostitutiva");

        var otherRunner = new ScriptedRunner();
        movedRunner.BeforeSceneOnce = async () =>
        {
            await Assert.ThrowsAsync<IOException>(
                () => new GameEngine(movedStore, otherRunner).ActAsync(movedPath, "azione concorrente", ct), "Due azioni inviate insieme per la stessa campagna.");
        };
        var single = await movedEngine.ActAsync(movedPath, "azione accettata", ct);
        Assert.IsTrue(otherRunner.LastConversation == null && single.GameChat.Count == resumed.GameChat.Count + 4
            && movedStore.Read(movedPath).Wiki["pubblica/appunti/prova.md"] == "azione accettata",
            "solo il turno accettato raggiunge la conversazione");
    }

    [TestMethod]
    public async Task ConcurrentPreparationAsync()
    {
        var (engine, store, setting, runner, _) = CreateEngine();
        var ct = CancellationToken.None;
        var concurrent = store.Create(setting, null);
        var competing = new ScriptedRunner();
        CampaignView? conflict = null;
        runner.BeforeAuthorOnce = async () =>
        {
            var other = new GameEngine(store, competing);
            conflict = await other.PrepareAsync(concurrent.Path, ct);
        };
        var firstPrepared = await engine.PrepareAsync(concurrent.Path, ct);
        Assert.IsTrue(conflict?.Notice != null && competing.AuthorCalls == 0 && firstPrepared.Turn == 1 && firstPrepared.GameChat.Count == 1,
            "una sola richiesta all'Autore durante la preparazione concorrente");
    }

    [TestMethod, OSCondition(OperatingSystems.Windows)]
    public async Task OpenWikiAsync()
    {
        var saves = Path.Combine(Scratch, "editor", "campagne");
        var store = new CampaignStore(Settings, saves);
        var setting = store.ListSettings().Single(s => s.Id == "high_fantasy");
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
            Assert.IsTrue(editor != null && opened is { Turn: 1, NeedsPreparation: false, Notice: null } &&
                runner is { CharacterCalls: 1, IdeationCalls: 1, AuthorCalls: 1, OpeningCalls: 1 },
                opened.Notice?.Code ?? "apertura senza ripetere le chiamate con una pagina Markdown aperta");
            var reopened = new CampaignStore(Settings, saves);
            Assert.IsTrue(reopened.ListCampaigns().Single() == opened.Info && reopened.Read(path).Plots.Count == 3,
                "il catalogo e la riapertura leggono la versione confermata");
            var turn = await new GameEngine(reopened, runner).ActAsync(path, "parlo", default);
            latest = reopened.Read(path);
            Assert.IsTrue(turn.Turn == 2 && latest.Turn == 2 && latest.Wiki["pubblica/appunti/prova.md"] == "parlo" &&
                latest.Wiki["pubblica/registro.md"] != File.ReadAllText(page) &&
                File.Exists(Path.Combine(transaction, "confermata.json")) &&
                File.ReadAllText(CharacterFixture.Page(state, "pubblica/appunti/prova.md")) == "parlo" &&
                JsonNode.Parse(File.ReadAllText(Path.Combine(state, "campagna.json")))!["turn"]!.GetValue<int>() == 2,
                "un turno successivo aggiorna anche la pagina ancora aperta nella versione precedente");
        }
        finally { editor?.Dispose(); }

        var restored = store.Read(path);
        Assert.IsTrue(restored.Revision == latest.Revision && restored.GameChat.SequenceEqual(latest.GameChat) &&
            File.ReadAllText(page) == latest.Wiki["pubblica/registro.md"] &&
            !Directory.Exists(transaction),
            "dopo la chiusura dell’editor lo stato torna al percorso abituale senza perdere il turno");
    }

    [TestMethod]
    public async Task WorkspaceRecoveryAsync()
    {
        var (store, setting) = CreateStore();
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
        Assert.IsTrue(newView != oldView && runner.LastConversation?.Previous == null &&
            store.Read(path).GameMasterSession != session && !store.Read(path).Wiki.ContainsKey("pubblica/tardiva.md") &&
            !File.Exists(Path.Combine(root, "gm-in-corso")), "ripartenza isolata dalla CLI rimasta attiva");
        var current = store.Read(path);
        await reloaded.ActAsync(path, "Mi siedo", default);
        Assert.IsTrue(runner.LastWorkspace == newView && runner.LastConversation?.Previous == current.GameMasterSession,
            "la nuova vista resta stabile dopo il recupero");

        const string page = "pubblica/appunti/prova.md";
        var confirmed = store.Read(path);
        var state = Path.Combine(path, "stato");
        var savedHistory = Path.Combine(state, "storico.json");
        var originalHistory = File.ReadAllBytes(savedHistory);
        File.WriteAllText(savedHistory, """{"turni":[]}""");
        Assert.Throws<InvalidDataException>(() => store.Read(path), "Accettato uno storico senza i turni di gioco.");
        Assert.IsTrue(File.ReadAllText(savedHistory) == """{"turni":[]}""", "uno storico incoerente resta intatto");
        File.WriteAllBytes(savedHistory, originalHistory);
        var plotFile = Directory.EnumerateFiles(Path.Combine(state, "trame")).First();
        var originalPlot = File.ReadAllBytes(plotFile);
        File.Delete(plotFile);
        Assert.Throws<InvalidDataException>(() => store.Read(path), "Accettato uno stato privo di una trama.");
        Assert.IsTrue(!File.Exists(plotFile), "nessuna trama ricreata implicitamente");
        File.WriteAllBytes(plotFile, originalPlot);
        foreach (var action in new[] { "rimozione diretta", "rimozione protetta", "rimozione esterna" })
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => engine.ActAsync(path, action, default), "Rimozione non valida accettata.");
            Assert.IsTrue(store.Read(path).Revision == confirmed.Revision && store.Read(path).Wiki.ContainsKey(page),
                "rimozione respinta senza effetti");
        }
        var removed = await engine.ActAsync(path, "rimuovi appunto", default);
        Assert.IsTrue(!store.Read(path).Wiki.ContainsKey(page) && removed.Turn == next.Turn + 2,
            "rimozione dichiarata dal GM e pubblicata dal motore");

        var blocker = Path.Combine(path, ".transazione");
        File.WriteAllText(blocker, "percorso della transazione occupato");
        try
        {
            var last = runner.LastConversation;
            var error = await Assert.ThrowsAsync<Exception>(
                () => engine.ActAsync(path, "Attendo", default), "Pubblicazione bloccata ignorata.");
            Assert.IsTrue(error is IOException or InvalidDataException, error.Message);
            Assert.IsTrue(ReferenceEquals(last, runner.LastConversation), "il blocco sul disco precede la chiamata al GM");
        }
        finally { File.Delete(blocker); }
        store.DeleteCampaign(store.LoadView(path).Info);
        Assert.IsTrue(!Directory.Exists(root), "eliminazione delle viste di lavoro con la campagna");
    }

    [TestMethod]
    public async Task CharacterChangesAsync()
    {
        var (store, setting) = CreateStore();
        var settings = Path.Combine(Scratch, "character-review.json");
        File.WriteAllText(settings, """{"wikiReviewIntervalTurns":3}""");
        var runner = new ScriptedRunner();
        var engine = new GameEngine(store, runner, settingsPath: settings);
        var opened = await engine.CreateAsync(setting, null, default);
        var path = opened.Info.Path;
        var before = store.Read(path);
        foreach (var action in new[] { "elimino inventario", "spezzo indice", "svuoto inventario", "rinomino senza aggiornare anagrafica" })
        {
            await Assert.ThrowsAsync<InvalidDataException>(
                () => engine.ActAsync(path, action, default), "Scheda manomessa accettata: " + action);
            var restored = store.Read(path);
            Assert.IsTrue(restored.Revision == before.Revision && restored.Wiki.OrderBy(page => page.Key)
                .SequenceEqual(before.Wiki.OrderBy(page => page.Key)), "scheda preservata dopo " + action);
        }

        var purchased = await engine.ActAsync(path, "compro una corda", default);
        var purchaseWiki = store.Read(path).Wiki;
        var changed = purchaseWiki.Where(page => page.Value != before.Wiki[page.Key] && page.Key != "pubblica/registro.md")
            .Select(page => page.Key).ToHashSet();
        Assert.IsTrue(purchased.Turn == 2 && changed.SetEquals([CharacterFixture.Inventory, CharacterFixture.Finances]) &&
            purchaseWiki[CharacterFixture.Inventory].Contains("Una corda") && purchaseWiki[CharacterFixture.Finances].Contains("Due monete"),
            "acquisto registrato solo nell’inventario e nelle finanze");
        var advised = await engine.AdviseAsync(path, "Che cosa ho comprato?", default);
        Assert.IsTrue(advised.Turn == purchased.Turn && advised.Scene == purchased.Scene &&
            advised.CharacterSections.SequenceEqual(purchased.CharacterSections),
            "la consulenza conserva il turno, la scena e la scheda");

        runner.CharacterCorrection = true;
        var rejected = await engine.ActAsync(path, "ricevo una seconda bussola", default);
        const string evidence = "privata/revisioni/protagonista-turno-3.md";
        Assert.IsTrue(rejected.Turn == 3 && rejected.PendingWikiReview &&
            rejected.CharacterSections.SequenceEqual(purchased.CharacterSections) && !store.Read(path).Wiki.ContainsKey(evidence),
            "correzione del Curatore senza fonti scartata");
        foreach (var invalidSource in new[] { "Turno 0", "fonti/scene.json.inesistente" })
        {
            runner.CharacterCorrectionSource = invalidSource;
            var invalid = await new GameEngine(store, runner, settingsPath: settings).PrepareAsync(path, default);
            Assert.IsTrue(invalid.PendingWikiReview && invalid.CharacterSections.SequenceEqual(purchased.CharacterSections) &&
                !store.Read(path).Wiki.ContainsKey(evidence), "fonte inesistente rifiutata: " + invalidSource);
        }
        runner.CharacterCorrectionSource = "Turno 3";
        var reviewed = await new GameEngine(store, runner, settingsPath: settings).PrepareAsync(path, default);
        var wiki = store.Read(path).Wiki;
        Assert.IsTrue(reviewed.Turn == rejected.Turn && !reviewed.PendingWikiReview &&
            reviewed.GameChat.SequenceEqual(rejected.GameChat) && reviewed.Scene == rejected.Scene &&
            wiki[CharacterFixture.Inventory].Contains("Una seconda bussola") && wiki.ContainsKey(evidence) &&
            wiki["privata/indice.md"].Contains("revisioni/protagonista-turno-3.md") &&
            !wiki["pubblica/indice.md"].Contains("protagonista-turno-3.md"),
            "correzione motivata registrata con le fonti riservate");
        await Assert.ThrowsAsync<InvalidDataException>(
            () => engine.ActAsync(path, "altero il resoconto", default), "Modifica del resoconto del Curatore accettata.");
        Assert.IsTrue(store.Read(path).Wiki[evidence] == wiki[evidence], "resoconto del Curatore già pubblicato protetto");
    }

    private static void CheckPersonalProfile(CampaignData campaign, string description)
    {
        var manifest = File.ReadAllText(Path.Combine(campaign.Setting.Path, "ambientazione.json"));
        var state = File.ReadAllText(Path.Combine(campaign.Path, "stato", "campagna.json"));
        Assert.IsTrue(campaign.CharacterInput == description && campaign.Setting.DefaultCharacter is null &&
            File.ReadAllText(Path.Combine(campaign.Setting.Path, "personaggio.md")) == description &&
            !manifest.Contains("defaultCharacter") && !state.Contains("defaultCharacter") &&
            !JsonNode.Parse(state)!.AsObject().ContainsKey("sheet") &&
            !manifest.Contains("Iria del Guado") && !state.Contains("Iria del Guado"),
            "descrizione personale integrale e nessun profilo predefinito nel salvataggio");
    }

    [TestMethod]
    public async Task WikiReviewsAsync()
    {
        var (store, setting) = CreateStore();
        const string page = "pubblica/appunti/curatela.md";
        const string register = "pubblica/registro.md";
        var settings = Path.Combine(Scratch, "review-settings.json");
        File.WriteAllText(settings, """{"wikiReviewIntervalTurns":2}""");
        var runner = new ScriptedRunner();
        GameEngine NewEngine() => new(store, runner, settingsPath: settings);
        var engine = NewEngine();
        var opening = await engine.CreateAsync(setting, null, default);
        var path = opening.Info.Path;
        Assert.IsTrue(opening.Turn == 1 && runner.ReviewCalls == 0, "nessuna revisione prima della scadenza");

        runner.RejectReviewOnce = true;
        var rejected = await engine.ActAsync(path, "scadenza di revisione", default);
        var pending = store.Read(path);
        Assert.IsTrue(rejected.Turn == 2 && rejected.Notice?.HasCode("engine.deferred") == true &&
            rejected.PendingWikiReview && pending.PendingWikiReview && pending.LastWikiReviewTurn == 0 &&
            !pending.Wiki.ContainsKey(page) && !pending.Wiki[register].Contains("Curatore") && runner.ReviewCalls == 1,
            "revisione incompleta isolata dal turno salvato");
        engine = NewEngine();
        var reviewed = await engine.PrepareAsync(path, default);
        var after = store.Read(path);
        Assert.IsTrue(reviewed.Turn == pending.Turn && reviewed.GameChat.SequenceEqual(pending.GameChat) &&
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
            Assert.IsTrue(canceled.Turn == 3 && canceled.Notice?.HasCode("failure.cancelled") == true &&
                saved.PendingWikiReview && saved.LastWikiReviewTurn == 2 && saved.ReviewedArcIds.Count == 0 &&
                saved.Plots.Any(p => p.Kind == "arc" && p.Status == "abandoned") && saved.Wiki[page] == "Revisione 2",
                "revisione annullata dopo il salvataggio dell’arco abbandonato");
        }
        await NewEngine().PrepareAsync(path, default);
        var resumed = store.Read(path);
        var abandoned = resumed.Plots.Single(p => p.Kind == "arc" && p.Status == "abandoned");
        Assert.IsTrue(resumed.Turn == 3 && !resumed.PendingWikiReview && resumed.LastWikiReviewTurn == 3 &&
            resumed.ReviewedArcIds.SequenceEqual([abandoned.Id]) && resumed.Wiki[page] == "Revisione 4" &&
            resumed.Plots.Count(p => p.Kind == "arc" && p.Status == "active") == 1,
            "revisione dell’arco abbandonato ripresa e registrata una sola volta");
        await engine.PrepareAsync(path, default);
        Assert.IsTrue(runner.ReviewCalls == 4 && store.Read(path).Revision == resumed.Revision, "ripresa senza revisione duplicata");

        var coincident = await engine.ActAsync(path, "chiudo arco", default);
        var resolved = store.Read(path);
        Assert.IsTrue(coincident.Turn == 4 && runner.ReviewCalls == 5 && resolved.LastWikiReviewTurn == 4 &&
            resolved.ReviewedArcIds.ToHashSet().SetEquals(resolved.Plots.Where(p => p.Kind == "arc" && p.Status != "active").Select(p => p.Id)),
            "coincidenza di scadenza e chiusura in una revisione");
        File.WriteAllText(settings, """{"wikiReviewIntervalTurns":5}""");
        await engine.ActAsync(path, "nuova scadenza", default);
        Assert.IsTrue(store.Read(path).LastWikiReviewTurn == 5 && runner.ReviewCalls == 6, "intervallo riletto durante la campagna");

        File.WriteAllText(settings, """{"wikiReviewIntervalTurns":0}""");
        var fallback = await engine.ActAsync(path, "configurazione non valida", default);
        Assert.IsTrue(fallback.Turn == 6 && fallback.Notice?.HasCode("engine.interval") == true && runner.ReviewCalls == 6,
            "avviso e intervallo predefinito per configurazione non valida");
        for (int turn = 7; turn <= 25; turn++)
        {
            await engine.ActAsync(path, "attendo il controllo", default);
            Assert.IsTrue(runner.ReviewCalls == (turn == 25 ? 7 : 6), "scadenza predefinita ai multipli di 25");
        }
        Assert.IsTrue(store.Read(path).LastWikiReviewTurn == 25, "revisione periodica salvata al turno 25");
        runner.RejectReviewOnce = true;
        var authors = runner.AuthorCalls;
        var blocked = await engine.ActAsync(path, "chiudo arco", default);
        Assert.IsTrue(blocked.PendingWikiReview && blocked.NeedsPreparation && runner.AuthorCalls == authors,
            "la revisione fallita a fine arco precede la preparazione dell'arco successivo");
        var continued = await NewEngine().PrepareAsync(path, default);
        Assert.IsTrue(!continued.PendingWikiReview && !continued.NeedsPreparation && continued.Turn == 26 &&
            runner.AuthorCalls == authors + 1, "nuovo arco dopo la ripresa della revisione");
        runner.RejectReviewOnce = true;
        await engine.ActAsync(path, "abbandono arco", default);
        runner.RejectReviewOnce = true;
        var deferred = await NewEngine().PrepareAsync(path, default);
        Assert.IsTrue(deferred.PendingWikiReview && !deferred.NeedsPreparation && deferred.Turn == 27 &&
            runner.AuthorCalls == authors + 2, "un secondo errore del Curatore non blocca il gioco");
        var recovered = await engine.ActAsync(path, "riparto", default);
        Assert.IsTrue(!recovered.PendingWikiReview && store.Read(path).LastWikiReviewTurn == 28,
            "revisione rinviata al turno seguente");
    }

    [TestMethod]
    public async Task PromptsAsync()
    {
        var (store, setting) = CreateStore();
        var promptRoot = Directory.CreateDirectory(Path.Combine(Scratch, "prompts")).FullName;
        var directory = Directory.CreateDirectory(Path.Combine(promptRoot, "ita")).FullName;
        string FileFor(string name) => Path.Combine(directory, name + ".md");
        File.WriteAllText(FileFor("comuni"), "# Regole comuni");
        File.WriteAllText(FileFor("wiki"), "# Regole wiki");
        File.WriteAllText(FileFor("autore"), "Solo autore");
        File.WriteAllText(FileFor("ideazione"), "Solo ideazione");
        File.WriteAllText(FileFor("game-master"), "Solo GM");
        File.WriteAllText(FileFor("creazione-personaggio"), "Solo creazione");
        File.WriteAllText(FileFor("consulente"), "Solo consulente");
        File.WriteAllText(FileFor("curatore"), "Solo curatore");
        File.WriteAllText(FileFor("pg-creator"), "Solo Biografo");
        File.Copy(Path.Combine(Repo, "prompts", "ita", "terms.json"), Path.Combine(directory, "terms.json"));
        var settings = Path.Combine(Scratch, "gioco.settings.json");
        File.WriteAllText(settings, """{"wikiReviewIntervalTurns":1}""");
        var runner = new ScriptedRunner();
        var engine = new GameEngine(store, runner, new NarrativeInstructions(promptRoot), settings);
        var opening = await engine.CreateAsync(setting, null, default);
        var path = opening.Info.Path;
        await engine.AdviseAsync(path, "Dove sono?", default);
        const string shared = "# Regole comuni\n\n# Regole wiki\n\n";
        Assert.IsTrue(runner.CharacterInstructions == shared + "Solo creazione" &&
            runner.IdeationPrompt == shared + "Solo ideazione" && runner.Instructions[AgentRole.Author] == shared + "Solo autore" &&
            runner.Instructions[AgentRole.GameMaster] == shared + "Solo GM" &&
            runner.Instructions[AgentRole.Advisor] == shared + "Solo consulente" &&
            runner.Instructions[AgentRole.WikiCurator] == shared + "Solo curatore",
            "ogni ruolo riceve i due Markdown comuni e il proprio");

        await engine.ActAsync(path, "Inizio", default);
        File.WriteAllText(FileFor("comuni"), "Modifica globale");
        directory = Path.Combine(path, "prompts");
        Assert.AreEqual("Solo Biografo", File.ReadAllText(FileFor("pg-creator")));
        // Existing campaigns without the pre-game prompt can still resume play.
        File.Delete(FileFor("pg-creator"));
        Assert.AreEqual("# Regole comuni", File.ReadAllText(FileFor("comuni")));
        File.WriteAllText(FileFor("comuni"), "Regole aggiornate");
        File.WriteAllText(FileFor("game-master"), "Nuova regola del GM");
        await engine.ActAsync(path, "Osservo", default);
        Assert.IsTrue(runner.LastConversation?.Previous != null &&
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
            var error = await Assert.ThrowsAsync<InvalidDataException>(
                () => engine.ActAsync(path, "Attendo", default), "Prompt mancante o vuoto accettato.");
            Assert.AreEqual(expectedFile, AppMessage.FromException(error).Arguments["file"]);
            Assert.IsTrue(runner.Instructions.Count == 0 && store.Read(path).Revision == revision,
                "errore nel prompt senza chiamate al modello o modifiche al turno");
        }
    }

    [TestMethod]
    public async Task TimelineAsync()
    {
        var (store, setting) = CreateStore();
        var runner = new ScriptedRunner();
        var engine = new GameEngine(store, runner);
        runner.NextScene = s => s with { Year = 6540 };
        var wrongYear = await engine.CreateAsync(setting, null, default);
        Assert.IsTrue(wrongYear.Turn == 0 && wrongYear.Scene is null && wrongYear.Notice?.HasCode("scene.year") == true,
            "anno iniziale diverso da quello dell'ambientazione");
        runner.NextScene = s => s with { LocationId = "altra-citta" };
        var wrongLocation = await engine.CreateAsync(setting, null, default);
        Assert.IsTrue(wrongLocation.Turn == 0 && wrongLocation.Scene is null && wrongLocation.Notice?.HasCode("scene.start") == true,
            "luogo iniziale diverso da quello dell'ambientazione");
        var beforeRetry = store.Read(wrongLocation.Info.Path);
        var retry = await engine.PrepareAsync(wrongLocation.Info.Path, default);
        Assert.IsTrue(retry.Turn == 1 && retry.GameChat.Count == 1 &&
            store.Read(wrongLocation.Info.Path).Plots.SequenceEqual(beforeRetry.Plots) &&
            beforeRetry.PreparationSession != null && runner.LastConversation?.Previous == null &&
            beforeRetry.GameMasterSession is null &&
            store.Read(wrongLocation.Info.Path) is { GameMasterSession: null, PreparationSession: null },
            "prima scena ripresa in una nuova sessione con le trame già salvate");
        var opening = await engine.CreateAsync(setting, null, default);
        var path = opening.Info.Path;
        var initial = opening.Scene;
        Assert.IsNotNull(initial, "Manca la scena iniziale della prova cronologica.");
        await RejectAsync(_ => null!, "scena mancante");
        await RejectAsync(s => s with { Time = "07:59" }, "regressione di un minuto");
        await RejectAsync(s => s with { Year = s.Year - 1, Month = "12", Day = 31 }, "regressione d'anno");
        await RejectAsync(s => s with { Time = "24:00" }, "orario fuori intervallo");
        await RejectAsync(s => s with { Time = "8:00" }, "orario con formato diverso da HH:mm");
        await RejectAsync(s => s with { Weather = " " }, "meteo vuoto");
        await RejectAsync(s => s with { LocationId = "../molo" }, "identificativo del luogo non valido");
        await RejectAsync(s => s with { Day = 0 }, "giorno zero");
        foreach (var invalid in new[] { "gennaio", "January", "1 ", "01", "0", "13" })
            await RejectAsync(s => s with { Month = invalid }, "mese gregoriano non valido");
        await RejectAsync(s => s with { Month = "4", Day = 31 }, "giorno fuori dal mese");
        await RejectAsync(s => s with { Month = "2", Day = 29 }, "29 febbraio in anno comune");
        var dates = new[]
        {
            initial with { Day = 2, Time = "00:00", TemperatureC = -3 },
            initial with { Day = 31, Time = "23:59" },
            initial with { Day = 1, Month = "2", Time = "00:00" },
            initial with { Day = 31, Month = "12", Time = "23:59" },
            initial with { Year = 6542, Time = "00:00" },
            initial with { Day = 29, Month = "2", Year = 6544 }
        };
        foreach (var date in dates)
        {
            runner.NextScene = _ => date;
            var result = await engine.ActAsync(path, "Passa del tempo", default);
            Assert.IsTrue(result.Scene == date && store.LoadView(path).Scene == date, "transizione cronologica persistita");
        }
        await RejectAsync(s => s with { Month = "1" }, "regressione del mese");

        var catalog = Path.Combine(Scratch, "ambientazione-calendario");
        var package = Path.Combine(catalog, "lune");
        TestSetting.Create(package, "Le lune", "molo", "Mira", "Il primo mese si chiama Prima Luna.", "lunare", 410);
        var lunarStore = new CampaignStore(catalog, Path.Combine(Scratch, "campagne-lunari"));
        var lunar = lunarStore.ListSettings().Single();
        runner.NextScene = s => s with { Month = "Prima Luna", Year = 410 };
        var lunarOpening = await new GameEngine(lunarStore, runner).CreateAsync(lunar, null, default);
        Assert.IsTrue(lunar is { Calendar: "lunare", StartYear: 410 } &&
            lunarOpening.Scene is { Month: "Prima Luna", Year: 410 } &&
            lunarStore.Read(lunarOpening.Info.Path).Wiki["pubblica/registro.md"].Contains("1 Prima Luna 410"),
            "mese di un calendario alternativo");

        async Task RejectAsync(Func<SceneState, SceneState> invalidScene, string label)
        {
            var before = store.Read(path);
            runner.NextScene = invalidScene;
            await Assert.ThrowsAsync<InvalidDataException>(
                () => engine.ActAsync(path, "Attendo", default), "Scena non valida accettata: " + label);
            var after = store.Read(path);
            Assert.IsTrue(after.Revision == before.Revision && after.Scene == before.Scene, "scena preservata dopo " + label);
        }
    }
}
