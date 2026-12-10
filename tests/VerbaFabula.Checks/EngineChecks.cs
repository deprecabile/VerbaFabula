using System.Text.Json;
using System.Text.Json.Nodes;
using VerbaFabula.Core;

internal static class EngineChecks
{
    public static async Task RunAsync(string root, string settingsRoot)
    {
        var store = new CampaignStore(settingsRoot, Path.Combine(root, "engine-saves"));
        var setting = store.ListSettings().First();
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
        Check(advice.Turn == start.Turn && advice.AdvisorChat.Count == 2 && advice.WorldTime == start.WorldTime, "consiglio a tempo fermo");
        engine = new GameEngine(new CampaignStore(settingsRoot, Path.Combine(root, "engine-saves")), runner);
        await engine.ActAsync(path, "forse...", ct);
        Check(runner.LastConversation?.Previous == firstSession && store.Read(path).GameMasterSession == firstSession,
            "sessione recuperata dal salvataggio dopo la riapertura");
        Check(store.Read(path).Turn == 1 && store.Read(path).GameChat.Last().Text == "Quale sentiero?", "chiarimento");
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
            Check(store.Read(path).Wiki[page] == "Apertura" && store.Read(path).Turn == 1,
                "annullamento dopo una modifica wiki");
        }
        var clue = await engine.ActAsync(path, "parlo", ct);
        Check((await store.LoadNotesAsync(path))!.SequenceEqual(privateNotes),
            "appunti conservati dopo un turno");
        Check(clue.Journal.Contains("traghettatore") && store.Read(path).FollowedPlots.Count == 1 && runner.AuthorCalls == 1, "scoperta");
        Check(store.Read(path).Wiki[page] == "parlo", "il nuovo tentativo pubblica una volta la scena e la wiki");
        var historyPath = Path.Combine(path, "storico.json");
        var transcript = File.ReadAllText(historyPath);
        var turns = JsonNode.Parse(transcript)!["turni"]!.AsArray();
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
            && File.ReadAllText(historyPath) == transcript, "ripristino dello storico e delle chat dopo interruzione");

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
        var ready = await new GameEngine(store, runner).PrepareAsync(path, ct);
        Check(ready.Turn == arrival.Turn && !ready.NeedsPreparation && store.Read(path).Plots.Count == 5, "ripresa dopo l'arrivo");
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
        store.ClearAdvisorChat(path, ct);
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
        Check(partial.Turn == 0 && !partial.NeedsPreparation && partial.GameChat.Count == 1, "domanda iniziale");
        var openingTurns = JsonNode.Parse(File.ReadAllText(Path.Combine(partial.Info.Path, "storico.json")))!["turni"]!.AsArray();
        Check(openingTurns.Count == 1 && (int)openingTurns[0]!["turno"]! == 0 &&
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
            && movedRunner.LastConversation?.Previous == partialSession && replacement != null && replacement != partialSession,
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
    }

    private static void Check(bool success, string label)
    {
        if (!success) throw new InvalidOperationException("Verifica motore fallita: " + label);
    }

    private sealed class ScriptedRunner : IAgentRunner
    {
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
        private string startArea = "";

        public async Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
        {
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
                if (previous != null)
                {
                    context = JsonNode.Parse(conversation.ResumeContext!)!.AsObject();
                    Check(context["lore"] == null && context["recentScenes"] == null,
                        "nessun messaggio precedente o ambientazione reinviati nella sessione ripresa");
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
            return JsonSerializer.Serialize(new
            {
                clarify, narration = clarify ? "Quale sentiero?" : "Il vento soffia sul porto.",
                characterName = "Mira", worldTime = "Mattina", locationId, locationName = "Il molo",
                importantLocation = true, sheet = "Mira | 1 bussola", journalEntry,
                plotUpdates = updates
            });
        }
    }
}
