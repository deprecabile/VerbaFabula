using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using VerbaFabula.Core;

internal sealed class ScriptedRunner : IAgentRunner
{
    private static readonly JsonSerializerOptions SceneJson = new(JsonSerializerDefaults.Web);

    private static void Check(bool success, string label)
    {
        if (!success) throw new InvalidOperationException("Verifica motore fallita: " + label);
    }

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
            CharacterFixture.Write(work, "Mira", nameLabel: (string)context["nameLabel"]!);
            return """{"clarify":true,"question":"Qual è la tua storia?","characterName":""}""";
        }
        CharacterFixture.Write(work, "Mira", IncompleteCharacterOnce, (string)context["nameLabel"]!);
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
                    $"{context["reasonLabel"]}: Registrata la seconda bussola ricevuta in scena.\n{context["sourcesLabel"]}: {source}\n");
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
            new SceneState(locationId, "Il molo", 1, "1", (int?)context["startYear"] ?? 6541, "08:00", 12, "Sereno");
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
