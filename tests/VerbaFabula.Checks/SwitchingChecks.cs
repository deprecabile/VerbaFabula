using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using VerbaFabula.Agents;
using VerbaFabula.Core;

internal static class SwitchingChecks
{
    private const string Missing = "3a910d87-d4c2-42de-be37-88e05d00842a";
    private const string OtherSession = "ce228a09-c494-41e7-9cbd-1e231c580bfc";
    private const string WithSuffix = "a86b5f24-e26e-4128-8ba2-e7733ab53a7f";
    private const string Conflicting = "ac81545d-2ac0-42d2-b11b-81b55f27011c";
    private const string WithCanceledStatus = "187d02f0-a6ef-49c7-8cb9-443d106b4631";
    private const string WithInvalidStatus = "26af0263-9411-4467-a39b-eeb2a703274a";
    private const string WithChangedWiki = "75bec602-f97b-4557-9d6c-1c825963aaf4";
    private const string WithAuth = "671780bd-e2e1-4ce5-8136-ac0a043ebc8e";
    private const string StdoutOnly = "eef903ae-3b4b-4cdf-bf83-7797e9058a4e";
    private const string ArgumentConflict = "a32e25ad-4ea9-4d36-8067-c6cb23be6a13";
    private const string DifferentId = "e1a7253d-269f-4d5d-8927-d9689d0c7725";
    private const string CheckResume = "Controllo della ripresa";
    private const string Attempts = ".tentativi-cli";
    private const string FailedPage = "pubblica/prova-errore.md";
    private const string Advice = "«Il libro è sul tavolo.»\n\n- **Chiedi ad Ada** se l’ha già consultato.";

    private static string MissingLine(string id) => $"error: conversation \"{id}\" not found";

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    internal static async Task CheckLiveAsync(string root, string repo)
    {
        var runner = LiveAgents.Create(root, repo, CliProvider.Antigravity);
        const string schema = """{"type":"object","properties":{"text":{"type":"string"}},"required":["text"],"additionalProperties":false}""";
        AgentSession? previous = null;
        for (var turn = 0; turn < 2; turn++)
        {
            var view = Directory.CreateDirectory(Path.Combine(root, "vista"));
            var code = Guid.NewGuid().ToString("N");
            File.WriteAllText(Path.Combine(view.CreateSubdirectory("fonti").FullName, "prova.md"), code);
            var prompt = "Leggi fonti/prova.md nella cartella corrente e restituisci il suo contenuto nel campo text.";
            var request = new AgentRequest(AgentRole.GameMaster, "Sei il Game Master di una campagna sintetica.", prompt,
                schema, new(previous, prompt), view.FullName);
            var result = await runner.RunAsync(request, default);
            using var response = JsonDocument.Parse(result.Output);
            Require(response.RootElement.GetProperty("text").GetString()?.Trim() == code, "La CLI deve leggere dalla vista di questo turno.");
            Require(CliSession.Resume(CliProvider.Antigravity, result.Session, view.FullName) != null && (previous == null || result.Session == previous), "Sessione Hydrogen non ripresa.");
            previous = result.Session;
        }
        Console.WriteLine("OK Hydrogen reale: schema JSON, lettura nativa e ripresa con file aggiornati.");
    }

    private static string Effort(AgentRole role) => role switch
    {
        AgentRole.Author => "low", AgentRole.Advisor => "medium", AgentRole.WikiCurator => "medium", _ => "high"
    };

    internal static async Task<bool> TryRunFakeAsync(string[] args)
    {
        if (args is ["models"])
        {
            Console.WriteLine("gemini-4-neon-high\tGemini 4 Neon (High)\ngemini-4-neon-low\tGemini 4 Neon (Low)\nclaude-opus-5-5-high\tClaude Opus 5.5 (High)");
            return true;
        }
        if (args is ["debug", "models"])
        {
            Console.WriteLine("""{"models":[{"slug":"demo","display_name":"Demo","visibility":"list","supported_reasoning_levels":[{"effort":"medium"}]}]}""");
            return true;
        }
        string? Option(string name)
        {
            int index = Array.IndexOf(args, name);
            return index < 0 ? null : args[index + 1];
        }
        var model = Option("--model");
        if (model?.StartsWith("fixture-") != true) return false;
        Console.InputEncoding = new UTF8Encoding(false);
        Console.OutputEncoding = new UTF8Encoding(false);
        var agy = args.Contains("--agent");
        var provider = agy ? "antigravity" : "codex";
        var role = Enum.Parse<AgentRole>(model.Split('-').Last());
        Require(model == $"fixture-{provider}-{role}", "Instradamento errato.");
        var resume = Option(agy ? "--conversation" : "resume");
        var text = await Console.In.ReadToEndAsync();
        var view = Directory.GetCurrentDirectory();
        bool writer = role is AgentRole.GameMaster or AgentRole.WikiCurator;
        var schemaPath = Option(agy ? "--json-schema" : "--output-schema");
        Require(role == AgentRole.Advisor ? schemaPath == null :
            File.Exists(schemaPath) && Path.GetDirectoryName(schemaPath) != view, "Schema non isolato dai dati.");
        if (agy)
        {
            Require(Option("--effort") == Effort(role) &&
                Option("--output-format") == (role == AgentRole.Advisor ? "text" : "json"), "Opzioni di Antigravity errate.");
            var agent = File.ReadAllText(Path.Combine(view, ".agents", "agents", Option("--agent") + ".md"));
            using var config = JsonDocument.Parse(Option("--settings")!);
            var permissions = config.RootElement.GetProperty("permissions");
            var deny = permissions.GetProperty("deny").EnumerateArray().Select(item => item.GetString()).ToHashSet();
            var temp = Environment.GetEnvironmentVariable("TEMP");
            Require(config.RootElement.GetProperty("trustedWorkspaces").EnumerateArray().Single().GetString() == view &&
                temp != null && temp == Environment.GetEnvironmentVariable("TMP") && deny.Contains($"read_file({temp})") &&
                !view.StartsWith(temp + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                "Radice della vista o cartella temporanea errata.");
            Require(agent.Contains("read_file") && agent.Contains("write_file") == writer &&
                agent.Contains("edit_file") == writer && agent.Contains("commandExecutionPolicy: off") &&
                deny.Contains("command(*)") && deny.Contains("write_file(*)") != writer &&
                !config.RootElement.GetProperty("allowNonWorkspaceAccess").GetBoolean() &&
                !args.Contains("--dangerously-skip-permissions"), "Permessi del ruolo errati.");
            const string separator = "\n\nContesto della richiesta\n\n";
            Require(text.Contains(separator), "Istruzioni del ruolo assenti.");
            text = text.Split(separator, 2)[1];
        }
        else
        {
            Require(args.Contains($"model_reasoning_effort=\"{Effort(role)}\"") && Option("--cd") == view &&
                args.Single(arg => arg.StartsWith("permissions.verbafabula.filesystem=")).Contains("=\"write\"") == writer &&
                (role == AgentRole.GameMaster || args.Contains("--ephemeral")), "Opzioni di Codex errate.");
        }
        Require(!args.Contains("--add-dir") && Directory.Exists(Path.Combine(view, "wiki", "privata")) == (role != AgentRole.Advisor) &&
            File.Exists(Path.Combine(view, "fonti", "elenco-file.md")), "Vista di campagna non filtrata.");
        using var doc = JsonDocument.Parse(text);
        var context = doc.RootElement;
        if (context.GetProperty("world").GetString()!.StartsWith("Isolamento-", StringComparison.Ordinal))
            CampaignIsolationChecks.CheckProcess(view, text, role);
        var wiki = context.GetProperty("wiki");
        Require(!context.TryGetProperty("sheet", out _) && !File.Exists(Path.Combine(view, "fonti", "scheda.md")) &&
            wiki.GetProperty("characterIndex").GetString() == File.ReadAllText(CharacterFixture.Page(view, ProtagonistWiki.Index)) &&
            wiki.GetProperty("publicIndex").ValueKind == JsonValueKind.String &&
            wiki.GetProperty("locationPages").ValueKind == JsonValueKind.Array &&
            (wiki.TryGetProperty("privateIndex", out var privateIndex) && privateIndex.ValueKind != JsonValueKind.Null) ==
                (role != AgentRole.Advisor), "Riferimenti wiki non filtrati per il ruolo.");
        Require(context.GetProperty("calendar").GetString() == "gregorian" && context.GetProperty("startYear").GetInt32() == 6541 &&
            context.GetProperty("locationId").ValueKind == JsonValueKind.String && context.TryGetProperty("scene", out _),
            "Contesto della scena mancante.");
        var phase = context.TryGetProperty("phase", out var phaseValue) ? phaseValue.GetString() : null;
        Require(context.TryGetProperty("scenePlots", out _) == (role == AgentRole.GameMaster && phase == "scene"),
            "Trame correnti esposte al ruolo o alla fase sbagliata.");
        var opening = context.TryGetProperty("opening", out var openingValue) && openingValue.GetBoolean();
        var persistent = role == AgentRole.GameMaster;
        Require((persistent || resume == null) && (agy || args.Contains("--ephemeral") == !persistent),
            "Solo il GM usa una sessione.");
        if (opening)
            Require(resume != null, "La scena iniziale riprende la sessione di creazione.");
        object response;
        if (role == AgentRole.Author)
        {
            Require(context.GetProperty("characterName").GetString() == "Ada" &&
                File.ReadAllText(CharacterFixture.Page(view, CharacterFixture.Inventory)).Contains("Una borsa"),
                "L’Autore richiede una scheda già preparata.");
            if (phase == "ideation") response = new { premises = PremiseFixture.Ideas };
            else response = new { plots = new[] { "arc", "local", "local" }.Select(kind => new { kind, title = "Un libro", notes = "Trama segreta" }) };
        }
        else if (role == AgentRole.Advisor)
        {
            Console.Error.WriteLine("Diagnostica riservata del provider.");
            if (context.GetProperty("question").GetString() == "Errore di consulenza")
            {
                if (!agy) File.WriteAllText(Option("--output-last-message")!, "Risposta parziale da scartare.");
                Console.WriteLine("""{"status":"CANCELED","response":"Risposta parziale da scartare."}""");
                Environment.ExitCode = 7;
                return true;
            }
            if (agy) Console.WriteLine(Advice);
            else File.WriteAllText(Option("--output-last-message")!, Advice);
            return true;
        }
        else if (role == AgentRole.WikiCurator)
        {
            Require(resume == null, "Il Curatore ha ripreso una conversazione.");
            File.WriteAllText(Path.Combine(view, "wiki", "pubblica", "curatore.md"), provider);
            response = new { completed = true, removePages = Array.Empty<string>() };
        }
        else if (phase == "character")
        {
            Require(resume == null &&
                ((context.TryGetProperty("characterInput", out var input) && input.GetString() == "Ada") ||
                 (context.TryGetProperty("defaultProfile", out var profile) && profile.ValueKind != JsonValueKind.Null)),
                "Contesto della preparazione del personaggio mancante.");
            using var schema = JsonDocument.Parse(File.ReadAllText(Option(agy ? "--json-schema" : "--output-schema")!));
            Require(schema.RootElement.GetProperty("properties").EnumerateObject().Select(property => property.Name)
                .ToHashSet().SetEquals(["clarify", "question", "characterName"]), "Schema di creazione del protagonista.");
            CharacterFixture.Write(view, "Ada");
            response = new { clarify = false, question = "", characterName = "Ada" };
        }
        else
        {
            Require(phase == "scene", "Fase del Game Master sconosciuta.");
            using var schema = JsonDocument.Parse(File.ReadAllText(Option(agy ? "--json-schema" : "--output-schema")!));
            var properties = schema.RootElement.GetProperty("properties");
            var sceneTypes = properties.GetProperty("scene").GetProperty("anyOf").EnumerateArray().ToArray();
            var sceneFields = sceneTypes.Single(s => s.GetProperty("type").GetString() == "object")
                .GetProperty("required").EnumerateArray().Select(p => p.GetString()).ToHashSet();
            Require(!properties.TryGetProperty("sheet", out _) && !properties.TryGetProperty("worldTime", out _) && !properties.TryGetProperty("locationId", out _) &&
                !properties.TryGetProperty("locationName", out _) &&
                schema.RootElement.GetProperty("required").EnumerateArray().Any(p => p.GetString() == "scene") &&
                sceneTypes.Any(s => s.GetProperty("type").GetString() == "null") &&
                sceneFields.SetEquals(["locationId", "locationName", "day", "month", "year", "time", "temperatureC", "weather"]),
                "Schema della scena incompleto nel provider CLI.");
            var action = context.GetProperty("action").GetString();
            if (agy && action == CheckResume)
            {
                File.AppendAllText(view + Attempts, (resume ?? "nuova") + Environment.NewLine);
                if (resume is not null)
                {
                    if (resume == DifferentId)
                    {
                        Console.WriteLine(JsonSerializer.Serialize(new
                        {
                            status = "SUCCESS", conversation_id = Missing, structured_output = new { narration = "Bozza" }
                        }));
                        return true;
                    }
                    if (resume == WithChangedWiki)
                        File.WriteAllText(Path.Combine(view, "wiki", FailedPage), "Risposta parziale da scartare.");
                    if (resume == WithCanceledStatus)
                        Console.WriteLine("""{"status":"CANCELED","response":"Risposta parziale da scartare."}""");
                    if (resume == WithInvalidStatus)
                        Console.WriteLine("""{"status":"ERROR" """);
                    if (resume == StdoutOnly) Console.WriteLine(MissingLine(resume));
                    if (resume == WithAuth) Console.Error.WriteLine("""AGY_ERROR: {"status":"UNAUTHENTICATED"}""");
                    Console.Error.WriteLine(resume switch
                    {
                        Missing or WithCanceledStatus or WithInvalidStatus or WithChangedWiki or WithAuth or ArgumentConflict => MissingLine(resume),
                        StdoutOnly => "",
                        OtherSession => MissingLine(Missing),
                        WithSuffix => MissingLine(resume) + " Segreto di prova",
                        Conflicting => MissingLine(resume) + "\n" + MissingLine(Missing),
                        _ => "Error: HTTP 401 Unauthorized: token-di-prova"
                    });
                    Environment.ExitCode = resume == ArgumentConflict ? 2 : 1;
                    return true;
                }
            }
            if (action == "attendi") await Task.Delay(TimeSpan.FromMinutes(1));
            if (action == "errore")
            {
                File.WriteAllText(Path.Combine(view, "wiki", FailedPage), "Risposta parziale da scartare.");
                Console.WriteLine("""{"status":"ERROR","error":"model unavailable: Segreto di prova"}""");
                return true;
            }
            if (action == "accesso")
            {
                Console.Error.WriteLine("""AGY_ERROR: {"code_kind":"http","error_code":401,"short_error":"Segreto di prova"}""");
                Environment.ExitCode = 3;
                return true;
            }
            if (action == "argomenti")
            {
                Environment.ExitCode = 2;
                return true;
            }
            if (action == "JSON non valido")
            {
                Console.WriteLine("""{"status":"SUCCESS","structured_output":"Segreto di prova"}""");
                return true;
            }
            if (action == "JSON duplicato")
            {
                Console.WriteLine("""{"status":"ERROR","status":"SUCCESS","conversation_id":"ce228a09-c494-41e7-9cbd-1e231c580bfc","structured_output":{"narration":"Segreto di prova"}}""");
                return true;
            }
            if (action == "stato Unicode non valido")
            {
                Console.WriteLine("""{"status":"SUC\uD800CESS","structured_output":{}}""");
                return true;
            }
            if (action == "incompleta")
            {
                Console.WriteLine(JsonSerializer.Serialize(new { status = "SUCCESS", conversation_id = Guid.NewGuid(), structured_output = new { narration = "Incompleta" } }));
                return true;
            }
            var turn = context.GetProperty("turn").GetInt32();
            if (turn == 1)
                Require(resume == null, "La prima azione apre una sessione distinta dalla preparazione.");
            Require(context.GetProperty("scenePlots").GetArrayLength() == 3, "Trame perse.");
            var page = Path.Combine(view, "wiki", "pubblica", "turno.md");
            if (turn > 0)
            {
                var scene = context.GetProperty("scene");
                using var source = JsonDocument.Parse(File.ReadAllText(Path.Combine(view, "fonti", "scene.json")));
                Require(File.ReadAllText(CharacterFixture.Page(view, CharacterFixture.Inventory)).Contains("Una borsa") && context.GetProperty("characterName").GetString() == "Ada" &&
                    File.ReadAllText(page) == "Turno " + turn &&
                    scene.GetProperty("year").GetInt32() == 6541 && scene.GetProperty("time").GetString() == $"08:{turn - 1:D2}" &&
                    JsonElement.DeepEquals(source.RootElement.EnumerateArray().Last().GetProperty("scene"), scene) &&
                    context.GetProperty("calendar").GetString() == "gregorian", "Scheda, wiki o scena persa nel passaggio.");
                if (resume == null) Require(context.GetProperty("recentScenes").GetArrayLength() > 0, "Scene recenti mancanti.");
            }
            File.WriteAllText(page, "Turno " + (turn + 1));
            response = new { clarify = false, narration = "Biblioteca", characterName = "Ada",
                scene = new { locationId = context.GetProperty("locationId").GetString(), locationName = "Biblioteca",
                    day = 1, month = "gennaio", year = 6541, time = $"08:{turn:D2}", temperatureC = 15, weather = "Sereno" },
                importantLocation = false,
                journalEntry = "", removePages = Array.Empty<string>(), plotUpdates = Array.Empty<object>() };
        }
        var session = resume ?? Guid.NewGuid().ToString("D");
        if (agy) Console.WriteLine(JsonSerializer.Serialize(new { status = "SUCCESS", conversation_id = session, structured_output = response }));
        else
        {
            if (persistent)
                Console.WriteLine(JsonSerializer.Serialize(new { type = "thread.started", thread_id = session }));
            File.WriteAllText(Option("--output-last-message")!, JsonSerializer.Serialize(response));
        }
        return true;
    }

    internal static async Task RunAsync(string scratch, string repo)
    {
        var root = Directory.CreateDirectory(Path.Combine(scratch, "scambio")).FullName;
        var user = Path.Combine(root, "utente");
        var store = new AgentPreferencesStore(root, user);
        var executable = Path.ChangeExtension(typeof(SwitchingChecks).Assembly.Location, ".exe");
        var codex = Enum.GetValues<AgentRole>().ToDictionary(role => role,
            role => new RoleOptions(Model: $"fixture-codex-{role}", ReasoningEffort: Effort(role)));
        var agy = Enum.GetValues<AgentRole>().ToDictionary(role => role,
            role => new RoleOptions(Model: $"fixture-antigravity-{role}", ReasoningEffort: Effort(role)));
        store.Save(new(CliProvider.Codex, ImmutableDictionary<CliProvider, CliProfile>.Empty
            .Add(CliProvider.Codex, new(executable, 17, codex.ToImmutableDictionary()))
            .Add(CliProvider.Antigravity, new(executable, 15, agy.ToImmutableDictionary()))));
        var configured = store.Load();
        await CampaignIsolationChecks.RunAsync(root, store);
        Require(configured.Profile(CliProvider.Codex).Roles[AgentRole.WikiCurator] == codex[AgentRole.WikiCurator] &&
            configured.Profile(CliProvider.Antigravity).Roles[AgentRole.WikiCurator] == agy[AgentRole.WikiCurator],
            "Il profilo esplicito del Curatore non è stato conservato.");
        using (var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(user, "agenti.json"))))
        {
            foreach (var provider in new[] { "codex", "antigravity" })
            {
                var profile = json.RootElement.GetProperty(provider);
                Require(profile.GetProperty("executable").GetString() == executable &&
                    profile.GetProperty("roles").EnumerateObject().All(role => !role.Value.TryGetProperty("executable", out _)),
                    "L’eseguibile deve appartenere solo al profilo CLI.");
            }
        }
        var models = await store.ReadModelsAsync(CliProvider.Antigravity, default);
        Require(models.Single(m => m.Id == "gemini-4-neon") is { Name: "Gemini 4 Neon" } neon && neon.Efforts.SequenceEqual(["low", "high"]) &&
            models.Any(m => m.Id == "claude-opus-5-5" && m.Efforts.SequenceEqual(["high"])),
            "Catalogo Neon o effort errati.");
        Require((await store.ReadModelsAsync(CliProvider.Codex, default)).Single().Efforts.Single() == "medium", "Catalogo Codex errato.");

        CampaignStore Open() => new(Path.Combine(repo, "ambientazioni"), Path.Combine(root, "partite"));
        void CheckUnchanged(CampaignData before, CampaignData after)
        {
            Require(after.Revision == before.Revision && after.Turn == before.Turn && after.Scene == before.Scene &&
                after.GameMasterSession == before.GameMasterSession && !after.Wiki.ContainsKey(FailedPage),
                "Errore con effetti sullo stato salvato.");
        }
        var engineSettingsPath = Path.Combine(root, "motore.json");
        File.WriteAllText(engineSettingsPath, """{"wikiReviewIntervalTurns":1}""");
        var campaigns = Open();
        var engine = new GameEngine(campaigns, new ConfiguredAgentRunner(store), settingsPath: engineSettingsPath);
        var setting = campaigns.ListSettings().Single(s => s.Id == "fantasy");
        var game = await engine.CreateAsync(setting, "Ada", default);
        Require(game.Turn == 1, game.Notice ?? "Scena iniziale assente.");
        var path = game.Info.Path;
        string GameView(CampaignData data) => Path.Combine(Directory.EnumerateDirectories(
            Path.Combine(root, "workspace"), $"{data.CampaignId:N}-*").Single(), "game-master");
        var gameView = GameView(campaigns.Read(path));
        Require(campaigns.Read(path).Wiki.GetValueOrDefault("pubblica/curatore.md") == "codex",
            "La revisione iniziale del Curatore Codex non è stata salvata.");
        AgentSession? previous = campaigns.Read(path).GameMasterSession;
        Require(previous is null && campaigns.Read(path).PreparationSession is null,
            "La sessione di preparazione viene rimossa dopo l’apertura.");
        foreach (var (provider, reopen) in new[] { (CliProvider.Antigravity, true), (CliProvider.Antigravity, false),
                     (CliProvider.Codex, true), (CliProvider.Antigravity, false), (CliProvider.Codex, false) })
        {
            var loaded = store.Load();
            var profile = loaded.Profile(CliProvider.Codex) with
                { Executable = provider == CliProvider.Codex ? executable : Path.Combine(root, "codex-assente.exe") };
            store.Save(loaded.WithProfile(CliProvider.Codex, profile) with { Active = provider });
            if (reopen)
            {
                campaigns = Open();
                engine = new GameEngine(campaigns, new ConfiguredAgentRunner(new(root, user)), settingsPath: engineSettingsPath);
            }
            var turn = campaigns.LoadView(path).Turn;
            var scene = campaigns.LoadView(path).Scene;
            if (provider == CliProvider.Antigravity && CliSession.Resume(provider, previous, gameView) == null)
            {
                var before = campaigns.Read(path);
                await DiagnosticsChecks.ExpectFailureAsync<InvalidOperationException>("errore Antigravity con uscita zero",
                    "Antigravity non ha completato la richiesta.", () => engine.ActAsync(path, "errore", default));
                CheckUnchanged(before, campaigns.Read(path));
                await DiagnosticsChecks.ExpectFailureAsync<InvalidOperationException>("accesso Antigravity",
                    "Antigravity richiede l’accesso. Avvia agy nel terminale, accedi e riprova.",
                    () => engine.ActAsync(path, "accesso", default));
                CheckUnchanged(before, campaigns.Read(path));
                await DiagnosticsChecks.ExpectFailureAsync<InvalidOperationException>("argomenti Antigravity",
                    "Antigravity non ha accettato gli argomenti di avvio.",
                    () => engine.ActAsync(path, "argomenti", default));
                CheckUnchanged(before, campaigns.Read(path));
                await DiagnosticsChecks.ExpectFailureAsync<InvalidDataException>("risposta Antigravity non valida",
                    "Antigravity ha restituito una risposta di gioco non valida.",
                    () => engine.ActAsync(path, "JSON non valido", default));
                CheckUnchanged(before, campaigns.Read(path));
                await DiagnosticsChecks.ExpectFailureAsync<InvalidDataException>("risposta Antigravity con stato duplicato",
                    "Antigravity ha restituito una risposta di gioco non valida.",
                    () => engine.ActAsync(path, "JSON duplicato", default));
                await DiagnosticsChecks.ExpectFailureAsync<InvalidDataException>("stato Antigravity con Unicode non valido",
                    "Antigravity ha restituito una risposta di gioco non valida.",
                    () => engine.ActAsync(path, "stato Unicode non valido", default));
                CheckUnchanged(before, campaigns.Read(path));
                try { await engine.ActAsync(path, "incompleta", default); throw new Exception("Risposta incompleta accettata."); }
                catch (InvalidDataException e) when (e.Message.Contains("incompleta")) { }
                using var cancel = new CancellationTokenSource(250);
                try { await engine.ActAsync(path, "attendi", cancel.Token); throw new InvalidDataException("Annullamento ignorato."); }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
                CheckUnchanged(before, campaigns.Read(path));
            }
            if (reopen)
            {
                var before = campaigns.Read(path);
                await DiagnosticsChecks.ExpectFailureAsync<InvalidOperationException>("errore in consulenza",
                    $"{provider} non ha completato la richiesta (codice 7).",
                    () => engine.AdviseAsync(path, "Errore di consulenza", default));
                CheckUnchanged(before, campaigns.Read(path));
            }
            var advised = await engine.AdviseAsync(path, "Un indizio?", default);
            Require(advised.Turn == turn && advised.Scene == scene && advised.AdvisorChat.Last().Text == Advice,
                "Consiglio testuale con formattazione e senza effetti sul turno.");
            game = await engine.ActAsync(path, "Cerco il libro.", default);
            var next = campaigns.Read(path).GameMasterSession!;
            Require(game.Turn == turn + 1 && game.Scene?.Time == $"08:{turn:D2}" && CliSession.Resume(provider, next, gameView) != null &&
                (previous is null || (CliSession.Resume(provider, previous, gameView) != null) == (previous == next)), "Turno o conversazione errati dopo il cambio.");
            Require(campaigns.Read(path).Wiki.GetValueOrDefault("pubblica/curatore.md") == provider.ToString().ToLowerInvariant(),
                "La revisione del Curatore non ha seguito il cambio di provider.");
            previous = next;
        }
        store.Save(store.Load() with { Active = CliProvider.Antigravity });
        var newGame = await engine.CreateAsync(setting, null, default);
        Require(newGame.Turn == 1, newGame.Notice ?? "Creazione con il profilo predefinito Antigravity fallita.");
        Require(campaigns.Read(newGame.Info.Path) is { GameMasterSession: null, PreparationSession: null },
            "La sessione di preparazione Antigravity viene rimossa dopo l’apertura.");
        var firstAction = await engine.ActAsync(newGame.Info.Path, "Cerco il libro.", default);
        var saved = campaigns.Read(newGame.Info.Path);
        var nextView = GameView(saved);
        var savedId = CliSession.Resume(CliProvider.Antigravity, saved.GameMasterSession, nextView);
        Require(firstAction.Turn == 2 && savedId != null, "Prima azione persistente.");
        var preferences = store.Load();
        try
        {
            var timed = preferences.Profile(CliProvider.Antigravity) with { TimeoutSeconds = 1 };
            store.Save(preferences.WithProfile(CliProvider.Antigravity, timed));
            await DiagnosticsChecks.ExpectFailureAsync<TimeoutException>("scadenza Antigravity",
                "Antigravity ha superato il limite di 1 secondo.",
                () => engine.ActAsync(newGame.Info.Path, "attendi", default));
            CheckUnchanged(saved, campaigns.Read(newGame.Info.Path));
        }
        finally { store.Save(preferences); }
        var attempts = nextView + Attempts;
        async Task<CampaignData> SetUpResumeAsync(string id)
        {
            // Each rejected action invalidates the local receipt. Establish a new committed
            // conversation before substituting the provider ID for the next scenario.
            await engine.ActAsync(newGame.Info.Path, "Cerco il libro.", default);
            return campaigns.Save(campaigns.Read(newGame.Info.Path) with
            {
                GameMasterSession = CliSession.Create(CliProvider.Antigravity, Guid.Parse(id), nextView)
            });
        }
        const string genericFailure = "Antigravity non ha completato la richiesta (codice 1).";
        (string Id, string Expected)[] rejected =
        [
            (OtherSession, genericFailure),
            (WithSuffix, genericFailure),
            (Conflicting, genericFailure),
            (WithCanceledStatus, "Antigravity ha annullato la richiesta."),
            (WithInvalidStatus, genericFailure),
            (WithChangedWiki, genericFailure),
            (StdoutOnly, genericFailure),
            (ArgumentConflict, "Antigravity non ha completato la richiesta (codice 2)."),
            (WithAuth, "Antigravity richiede l’accesso. Avvia agy nel terminale, accedi e riprova."),
            (savedId!.Value.ToString("D"), genericFailure)
        ];
        foreach (var (id, expected) in rejected)
        {
            File.Delete(attempts);
            var before = await SetUpResumeAsync(id);
            await DiagnosticsChecks.ExpectFailureAsync<InvalidOperationException>("ripresa Antigravity rifiutata", expected,
                () => engine.ActAsync(newGame.Info.Path, CheckResume, default));
            Require(File.ReadAllLines(attempts).SequenceEqual([id]), "Tentativo Antigravity aggiuntivo dopo un errore di ripresa ambiguo.");
            CheckUnchanged(before, campaigns.Read(newGame.Info.Path));
        }
        File.Delete(attempts);
        var beforeMismatch = await SetUpResumeAsync(DifferentId);
        await DiagnosticsChecks.ExpectFailureAsync<InvalidDataException>("identificatore Antigravity inatteso",
            "Antigravity ha restituito una risposta di gioco non valida.",
            () => engine.ActAsync(newGame.Info.Path, CheckResume, default));
        CheckUnchanged(beforeMismatch, campaigns.Read(newGame.Info.Path));
        Require(File.ReadAllLines(attempts).SequenceEqual([DifferentId]), "Ripresa con identificatore diverso ripetuta.");
        File.Delete(attempts);
        var beforeRecovery = await SetUpResumeAsync(Missing);
        var recovered = await engine.ActAsync(newGame.Info.Path, CheckResume, default);
        Require(recovered.Turn == beforeRecovery.Turn + 1 && CliSession.Resume(CliProvider.Antigravity, campaigns.Read(newGame.Info.Path).GameMasterSession, nextView) is { } restored && restored != Guid.Parse(Missing),
            "Conversazione locale mancante non recuperata.");
        Require(File.ReadAllLines(attempts).SequenceEqual([Missing, "nuova"]), "Ripresa Antigravity con un numero di tentativi inatteso.");
    }
}
