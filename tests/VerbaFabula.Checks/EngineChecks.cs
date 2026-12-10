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
        var engine = new GameEngine(store, runner);
        var ct = CancellationToken.None;
        var seededCampaign = store.Create(setting, "Mira, cartografa");
        string path = seededCampaign.Path;
        const string privateNoteSentinel = "NOTE_PRIVATE_SENTINEL_7F3A";
        var privateNotes = System.Text.Encoding.UTF8.GetBytes("{\\rtf1\\ansi " + privateNoteSentinel + "}");
        await store.SaveNotesAsync(path, privateNotes);
        runner.PrivateNoteSentinel = privateNoteSentinel;
        var start = await engine.PrepareAsync(path, ct);
        Check(start.Turn == 1 && start.Info.CharacterName == "Mira" && !start.NeedsPreparation, "apertura");
        var openingScene = new SceneState(setting.StartLocation, "Il molo", 1, "Gennaio", 6541, "08:00", 12, "Sereno");
        Check(setting is { Calendar: "gregorian", StartYear: 6541 } && seededCampaign.Scene is null &&
            start.Scene == openingScene && store.Read(path).Scene == openingScene, "scena iniziale persistita nel 6541");
        var firstSession = store.Read(path).GameMasterSession;
        Check(firstSession != null && runner.LastConversation?.Previous == null, "sessione creata con la prima scena");
        Check(store.Read(path).Plots.Count == 3 && runner.AuthorCalls == 1, "arco e trame locali");
        const string page = "pubblica/appunti/prova.md";
        Check(store.Read(path).Wiki[page] == "Apertura", "il GM crea una pagina nella scena iniziale");
        Check(!start.Journal.Contains("SEGRETO", StringComparison.Ordinal), "diario pubblico");
        const string question = "Cos’è successo?\nLo chiedo al molo.";
        var advice = await engine.AdviseAsync(path, question, ct);
        Check(runner.CheckedNoteRoles.SetEquals(Enum.GetValues<AgentRole>()), "note private verificate per tutti i ruoli");
        Check((await store.LoadNotesAsync(path))!.SequenceEqual(privateNotes),
            "appunti conservati dopo un consiglio");
        Check(runner.AdvisorLore == store.ReadLore(store.Read(path), false), "il Consulente legge solo documenti pubblici");
        Check(advice.Turn == start.Turn && advice.AdvisorChat.Count == 2 && advice.Scene == start.Scene, "consiglio a tempo fermo");
        engine = new GameEngine(new CampaignStore(settingsRoot, Path.Combine(root, "engine-saves")), runner);
        await engine.ActAsync(path, "forse...", ct);
        Check(runner.LastConversation?.Previous == firstSession && store.Read(path).GameMasterSession == firstSession,
            "sessione recuperata dal salvataggio dopo la riapertura");
        Check(store.Read(path).Turn == 1 && store.Read(path).GameChat.Last().Text == "Quale sentiero?" &&
            store.Read(path).Scene == openingScene, "chiarimento");
        Check(store.Read(path).Wiki[page] == "Apertura", "il chiarimento scarta le modifiche Markdown");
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
        Check(clue.Scene == openingScene with { Weather = "Nebbia" }, "condizioni cambiate nello stesso minuto");
        Check((await store.LoadNotesAsync(path))!.SequenceEqual(privateNotes),
            "appunti conservati dopo un turno");
        Check(clue.Journal.Contains("traghettatore") && store.Read(path).FollowedPlots.Count == 1 && runner.AuthorCalls == 1, "scoperta");
        Check(store.Read(path).Wiki[page] == "parlo", "il nuovo tentativo pubblica una volta la scena e la wiki");
        var historyPath = Path.Combine(path, "storico.json");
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

        // Simulate interruption between the pointer commit and the publication of the transcript.
        var head = JsonNode.Parse(File.ReadAllText(Path.Combine(path, "campagna.json")))!;
        File.Move(historyPath, Path.Combine(path, (string)head["folder"]!, "storico.json"));
        File.WriteAllText(historyPath, """{"turni":[]}""");
        var reloaded = store.LoadView(path);
        Check(reloaded.GameChat.SequenceEqual(clue.GameChat) && reloaded.AdvisorChat.SequenceEqual(clue.AdvisorChat)
            && reloaded.Scene == clue.Scene && File.ReadAllText(historyPath) == transcript,
            "ripristino dello storico e delle chat dopo interruzione");

        if (OperatingSystem.IsWindows())
        {
            using (var openInEditor = new FileStream(historyPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var accepted = await engine.ActAsync(path, "attendo al molo", ct);
                Check(accepted.Turn == clue.Turn + 1 && store.LoadView(path).Turn == accepted.Turn
                    && store.Read(path).Wiki[page] == "attendo al molo", "turno leggibile anche con storico aperto in un editor");
                clue = accepted;
            }
            store.LoadView(path);
            Check(File.ReadAllText(historyPath).Contains("attendo al molo"), "storico pubblicato dopo la chiusura dell'editor");
        }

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
        bool rejected = false;
        try { await engine.ActAsync(path, "risposta corrotta", ct); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected && store.Read(path).Revision == closed.Revision, "turno invalido senza effetti");

        await engine.AdviseAsync(path, "Quali indizi ho raccolto?", ct);
        Check(runner.AdvisorContextLines == 2 && runner.AdvisorSourceTurns == 1, "il Consulente ritrova il primo scambio");
        SceneState?[] ReadScenes() => JsonNode.Parse(File.ReadAllText(historyPath))!["turni"]!.AsArray()
            .Select(t => t!["scene"]?.Deserialize<SceneState>(SceneJson)).ToArray();
        var beforeClear = ReadScenes();
        store.ClearAdvisorChat(path, ct);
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
        Check(pending.Turn == 0 && pending.NeedsPreparation, "nuova partita riprendibile");
        var opened = await engine.PrepareAsync(pending.Info.Path, ct);
        Check(opened.Turn == 1 && !opened.NeedsPreparation, "apertura dopo errore iniziale");

        runner.ClarifyOpeningOnce = true;
        var partial = await engine.CreateAsync(setting, "Una cartografa", ct);
        Check(partial.Turn == 0 && !partial.NeedsPreparation && partial.GameChat.Count == 1 &&
            partial.Scene is null, "domanda iniziale");
        var openingTurns = JsonNode.Parse(File.ReadAllText(Path.Combine(partial.Info.Path, "storico.json")))!["turni"]!.AsArray();
        Check(openingTurns.Count == 1 && (int)openingTurns[0]!["turno"]! == 0 && openingTurns[0]!["scene"] is null &&
            (string?)openingTurns[0]!["scambi"]![0]!["messaggioGm"] == partial.GameChat[0].Text, "chiarimento al turno zero");
        var partialSession = store.Read(partial.Info.Path).GameMasterSession;
        Check(partialSession != null && partialSession != firstSession && runner.LastConversation?.Previous == null,
            "sessione distinta salvata anche per il primo chiarimento");
        var complete = await engine.ActAsync(partial.Info.Path, "Mi chiamo Mira", ct);
        Check(complete.Turn == 1 && complete.Sheet.Length > 0 && runner.LastConversation?.Previous == partialSession,
            "personaggio completato nella stessa sessione");

        var movedRoot = Path.Combine(root, "altro-pc");
        var movedParent = Directory.CreateDirectory(Path.Combine(movedRoot, setting.Id));
        var movedPath = Path.Combine(movedParent.FullName, Path.GetFileName(partial.Info.Path));
        Directory.Move(partial.Info.Path, movedPath);
        var movedStore = new CampaignStore(settingsRoot, movedRoot);
        var movedRunner = new ScriptedRunner { Unavailable = partialSession };
        var movedEngine = new GameEngine(movedStore, movedRunner);
        var resumed = await movedEngine.ActAsync(movedPath, "proseguo", ct);
        var replacement = movedStore.Read(movedPath).GameMasterSession;
        Check(resumed.Turn == 2 && resumed.GameChat.Count == complete.GameChat.Count + 2 && resumed.Notice == null
            && resumed.Scene == complete.Scene && movedRunner.LastConversation?.Previous == partialSession &&
            replacement != null && replacement != partialSession,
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
        runner.BeforeAuthorOnce = async () =>
        {
            var other = new GameEngine(store, new ScriptedRunner());
            await other.PrepareAsync(concurrent.Path, ct);
        };
        var conflict = await engine.ActAsync(concurrent.Path, "azione durante la preparazione", ct);
        Check(conflict.Notice != null && conflict.Turn == 1 && conflict.GameChat.Count == 1,
            "conflitto in preparazione senza ripetere l'azione");

        await CheckTimelineAsync(root, store, setting);
        await CheckPromptsAsync(root, store, setting);
    }

    private static async Task CheckPromptsAsync(string root, CampaignStore store, SettingInfo setting)
    {
        var directory = Directory.CreateDirectory(Path.Combine(root, "prompts")).FullName;
        string FileFor(string name) => Path.Combine(directory, name + ".md");
        File.WriteAllText(FileFor("comuni"), "# Regole comuni");
        File.WriteAllText(FileFor("autore"), "Solo autore");
        File.WriteAllText(FileFor("game-master"), "Solo GM");
        File.WriteAllText(FileFor("consulente"), "Solo consulente");
        var runner = new ScriptedRunner();
        var engine = new GameEngine(store, runner, new NarrativeInstructions(directory));
        var opening = await engine.CreateAsync(setting, null, default);
        var path = opening.Info.Path;
        await engine.AdviseAsync(path, "Dove sono?", default);
        Check(runner.Instructions[AgentRole.Author] == "# Regole comuni\n\nSolo autore" &&
            runner.Instructions[AgentRole.GameMaster] == "# Regole comuni\n\nSolo GM" &&
            runner.Instructions[AgentRole.Advisor] == "# Regole comuni\n\nSolo consulente",
            "ogni ruolo riceve solo il Markdown comune e il proprio");

        File.WriteAllText(FileFor("comuni"), "Regole aggiornate");
        File.WriteAllText(FileFor("game-master"), "Nuova regola del GM");
        await engine.ActAsync(path, "Osservo", default);
        Check(runner.LastConversation?.Previous != null &&
            runner.Instructions[AgentRole.GameMaster] == "Regole aggiornate\n\nNuova regola del GM",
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

        var revision = JsonNode.Parse(File.ReadAllText(Path.Combine(path, "campagna.json")))!;
        var statePath = Path.Combine(path, (string)revision["folder"]!, "stato.json");
        var state = JsonNode.Parse(File.ReadAllText(statePath))!.AsObject();
        state.Remove("scene");
        state["worldTime"] = "Dopo il tramonto";
        state["locationId"] = setting.StartLocation;
        state["locationName"] = "Vecchio molo";
        File.WriteAllText(statePath, state.ToJsonString());
        var snapshotPath = Path.Combine(path, "ambientazione", "ambientazione.json");
        var snapshot = JsonNode.Parse(File.ReadAllText(snapshotPath))!.AsObject();
        snapshot.Remove("calendar");
        snapshot.Remove("startYear");
        File.WriteAllText(snapshotPath, snapshot.ToJsonString());
        var historyPath = Path.Combine(path, "storico.json");
        var history = JsonNode.Parse(File.ReadAllText(historyPath))!;
        var turns = history["turni"]!.AsArray();
        foreach (var turn in turns) turn!.AsObject().Remove("scene");
        File.WriteAllText(historyPath, history.ToJsonString());
        var old = store.Read(path);
        Check(old.Scene is null && old.Setting is { Calendar: null, StartYear: null } &&
            old.LocationId == setting.StartLocation && old.LocationName == "Vecchio molo" &&
            old.WorldTime == "Dopo il tramonto" && old.Turn == turns.Count, "salvataggio precedente con tempo descrittivo");
        var advised = await engine.AdviseAsync(path, "Che ora è?", default);
        Check(advised.Scene is null && advised.WorldTime == old.WorldTime && store.Read(path).LocationName == old.LocationName,
            "una consulenza conserva il luogo e il tempo del vecchio salvataggio");
        runner.NextScene = _ => dates[^1];
        var upgraded = await engine.ActAsync(path, "Proseguo dal vecchio salvataggio", default);
        var newHead = JsonNode.Parse(File.ReadAllText(Path.Combine(path, "campagna.json")))!;
        var saved = JsonNode.Parse(File.ReadAllText(Path.Combine(path, (string)newHead["folder"]!, "stato.json")))!.AsObject();
        Check(!saved.ContainsKey("worldTime") && !saved.ContainsKey("locationId") && !saved.ContainsKey("locationName") &&
            saved["scene"]?.Deserialize<SceneState>(SceneJson) == upgraded.Scene, "unica fonte della scena nello stato aggiornato");
        turns = JsonNode.Parse(File.ReadAllText(historyPath))!["turni"]!.AsArray();
        Check(upgraded.Scene == dates[^1] && turns[0]!["scene"] is null &&
            turns[^1]!["scene"]?.Deserialize<SceneState>(SceneJson) == dates[^1], "prima scena strutturata dopo un salvataggio precedente");

        var catalog = Path.Combine(root, "ambientazione-calendario");
        var package = Directory.CreateDirectory(Path.Combine(catalog, "lune")).FullName;
        File.WriteAllText(Path.Combine(package, "ambientazione.json"), """
            {"title":"Le lune","description":"Calendario di prova","startLocation":"molo","defaultCharacter":"Mira",
             "calendar":"lunare","startYear":410,"publicDocuments":["lune.md"],"privateDocuments":[]}
            """);
        File.WriteAllText(Path.Combine(package, "lune.md"), "Il primo mese si chiama Prima Luna.");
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

    private sealed class ScriptedRunner : IAgentRunner
    {
        public Dictionary<AgentRole, string> Instructions { get; } = [];
        public int AuthorCalls { get; private set; }
        public bool FailAuthorOnce { get; set; }
        public string? AdvisorLore { get; private set; }
        public int AdvisorContextLines { get; private set; }
        public int AdvisorSourceTurns { get; private set; }
        public string? PrivateNoteSentinel { get; set; }
        public HashSet<AgentRole> CheckedNoteRoles { get; } = [];
        public AgentConversation? LastConversation { get; private set; }
        public AgentSession? Unavailable { get; init; }
        public bool ClarifyOpeningOnce { get; set; }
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
            if (request.Role == AgentRole.Author && BeforeAuthorOnce is { } callback)
            {
                BeforeAuthorOnce = null;
                await callback();
            }
            Check((request.Role == AgentRole.GameMaster) == (request.Conversation != null), "persistenza riservata al GM");
            if (request.Conversation is { } conversation)
            {
                LastConversation = conversation;
                if (BeforeSceneOnce is { } beforeScene)
                {
                    BeforeSceneOnce = null;
                    await beforeScene();
                }
                Check(context["lore"] != null && context["recentScenes"] != null, "contesto per una nuova sessione");
                var previous = conversation.Previous == Unavailable ? null : conversation.Previous;
                var sceneSource = Path.Combine(work, "fonti", "scene.json");
                if (context["scene"] is { } currentScene)
                {
                    var sourceTurns = JsonNode.Parse(File.ReadAllText(sceneSource))!.AsArray();
                    Check(JsonNode.DeepEquals(sourceTurns[^1]!["scene"], currentScene), "scena corrente disponibile nei file del GM");
                }
                if (previous != null)
                {
                    var fullContext = context;
                    context = JsonNode.Parse(conversation.ResumeContext!)!.AsObject();
                    Check(context["lore"] == null && context["recentScenes"] == null,
                        "nessun messaggio precedente o ambientazione reinviati nella sessione ripresa");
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
                File.WriteAllText(page, (string?)context["action"] ?? "Apertura");
                AfterWikiEditOnce?.Invoke();
                AfterWikiEditOnce = null;
                return new AgentResult(Play(context), previous ?? new AgentSession("simulato", Guid.NewGuid().ToString()));
            }
            return new AgentResult(request.Role switch
            {
                AgentRole.Author => WritePlots(context),
                AgentRole.Advisor => Advise(request.Context, work),
                _ => throw new ArgumentOutOfRangeException()
            });
        }

        private string WritePlots(JsonObject context)
        {
            AuthorCalls++;
            if (FailAuthorOnce)
            {
                FailAuthorOnce = false;
                throw new IOException("Provider offline");
            }
            var plots = new List<object>();
            if ((bool)context["generateArc"]!)
                plots.Add(new { kind = "arc", title = "SEGRETO arco", notes = "SEGRETO movente" });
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
            AdvisorLore = (string)prompt["publicLore"]!;
            AdvisorContextLines = prompt["conversation"]!.AsArray().Count;
            AdvisorSourceTurns = JsonNode.Parse(File.ReadAllText(Path.Combine(work, "fonti", "consulenze.json")))!.AsArray().Count;
            var sourceTurns = JsonNode.Parse(File.ReadAllText(Path.Combine(work, "fonti", "scene.json")))!.AsArray();
            Check(JsonNode.DeepEquals(sourceTurns[^1]!["scene"], prompt["scene"]), "scena corrente disponibile al Consulente");
            Check(!context.Contains("SEGRETO") && !context.Contains("plotIndex")
                && !context.Contains("scenePlots"), "isolamento Consulente");
            return """{"reply":"Potresti chiedere al molo."}""";
        }

        private string Play(JsonObject context)
        {
            string? action = (string?)context["action"];
            string locationId = (string)context["locationId"]!;
            var updates = new List<object>();
            string journalEntry = "";
            bool opening = (bool)context["opening"]!;
            if (opening) startArea = locationId;
            bool clarify = action == "forse..." || (opening && ClarifyOpeningOnce);
            ClarifyOpeningOnce = false;
            switch (action)
            {
                case "risposta corrotta": return "{}";
                case "Proseguo dal vecchio salvataggio":
                    Check(context["scene"] is null && (string?)context["worldTime"] == "Dopo il tramonto" &&
                        (string?)context["locationName"] == "Vecchio molo", "contesto per la prima scena dopo un vecchio salvataggio");
                    break;
                case "Mi chiamo Mira":
                    Check(opening, "il GM sta ancora creando il personaggio");
                    break;
                case "parlo":
                case "scoperta senza diario":
                case "chiudo arco":
                    var targetKind = action == "chiudo arco" ? "arc" : "local";
                    var plot = context["scenePlots"]!.AsArray().First(p => (string?)p!["kind"] == targetKind)!;
                    updates.Add(new { id = (string)plot["id"]!, status = action == "chiudo arco" ? "resolved" : "active", notes = "", discovered = true });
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
                clarify, narration = clarify ? "Quale sentiero?" : "Il vento soffia sul porto.",
                characterName = "Mira", scene = clarify ? null : scene,
                importantLocation = true, sheet = "Mira | 1 bussola", journalEntry,
                plotUpdates = updates
            }, SceneJson);
        }
    }
}
