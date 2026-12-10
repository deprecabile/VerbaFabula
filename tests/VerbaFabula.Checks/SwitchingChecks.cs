using System.Text;
using System.Text.Json;
using VerbaFabula.Codex;
using VerbaFabula.Core;

internal static class SwitchingChecks
{
    private const string Missing = "3a910d87-d4c2-42de-be37-88e05d00842a";
    private const string Advice = "«Il libro è sul tavolo.»\n\n- **Chiedi ad Ada** se l’ha già consultato.";
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }

    internal static async Task CheckLiveAsync(string root, string repo)
    {
        var settings = new AgentPreferencesStore(repo, root);
        var preferences = settings.Load();
        preferences.Antigravity.Roles[AgentRole.GameMaster] = new(Model: "gemini-4-neon", ReasoningEffort: "low");
        settings.Save(preferences with { Active = CliProvider.Antigravity });
        var runner = new ConfiguredAgentRunner(settings);
        const string schema = """{"type":"object","properties":{"text":{"type":"string"}},"required":["text"],"additionalProperties":false}""";
        AgentSession? previous = null;
        for (var turn = 0; turn < 2; turn++)
        {
            var view = Directory.CreateDirectory(Path.Combine(root, "vista-" + turn));
            var code = Guid.NewGuid().ToString("N");
            File.WriteAllText(Path.Combine(view.FullName, "prova.md"), code);
            var prompt = "Leggi prova.md con il server campagna e restituisci il suo contenuto nel campo text.";
            var request = new AgentRequest(AgentRole.GameMaster, "Sei il Game Master di una campagna sintetica.", prompt,
                schema, new(previous, prompt), view.FullName);
            var result = await runner.RunAsync(request, default);
            using var response = JsonDocument.Parse(result.Output);
            Require(response.RootElement.GetProperty("text").GetString()?.Trim() == code, "La CLI deve leggere dalla vista di questo turno.");
            Require(result.Session?.Provider == "antigravity" && (previous == null || result.Session == previous), "Sessione Neon non ripresa.");
            previous = result.Session;
        }
        Console.WriteLine("OK Neon reale: schema JSON, server campagna e ripresa con una nuova vista.");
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
        if (agy && resume == Missing)
        {
            Console.Error.WriteLine($"error: conversation \"{Missing}\" not found");
            Environment.ExitCode = 1;
            return true;
        }
        var work = Directory.GetCurrentDirectory();
        Require(File.Exists(Path.Combine(work, "schema.json")) == (role != AgentRole.Advisor),
            "File dello schema inatteso o mancante.");
        string view;
        if (agy)
        {
            Require(Option("--effort") == Effort(role) &&
                Option("--output-format") == (role == AgentRole.Advisor ? "text" : "json") &&
                (role == AgentRole.Advisor ? Option("--json-schema") is null : File.Exists(Option("--json-schema"))), "Opzioni di Antigravity errate.");
            var agent = File.ReadAllText(Path.Combine(work, ".agents", "agents", Option("--agent") + ".md"));
            Require(agent.Contains("inheritMcp: false") && agent.Contains("tools: [finish]"), "Permessi dell’agente non limitati.");
            const string serversKey = "mcpServers: ";
            using var config = JsonDocument.Parse(agent.Split('\n').Single(line => line.StartsWith(serversKey))[serversKey.Length..]);
            var launch = config.RootElement[0];
            Require(launch.GetProperty("args").EnumerateArray().Last().GetString() == role.ToString(), "Ruolo MCP errato.");
            await ProviderChecks.CheckServerAsync(launch.GetProperty("command").GetString()!,
                launch.GetProperty("args").Deserialize<string[]>()!, null);
            view = Environment.GetEnvironmentVariable("VERBAFABULA_CAMPAIGN_VIEW")!;
        }
        else
        {
            Require(args.Contains($"model_reasoning_effort=\"{Effort(role)}\"") &&
                (role == AgentRole.Advisor ? !args.Contains("--output-schema") : args.Contains("--output-schema")) &&
                (role == AgentRole.GameMaster || args.Contains("--ephemeral")), "Opzioni di Codex errate.");
            string Config(string key) => args.Single(a => a.StartsWith(key + "=", StringComparison.Ordinal)).Split('=', 2)[1];
            var serverArgs = JsonSerializer.Deserialize<string[]>(Config("mcp_servers.campagna.args"))!;
            Require(serverArgs[^1] == role.ToString(), "Ruolo MCP Codex errato.");
            await ProviderChecks.CheckServerAsync(JsonSerializer.Deserialize<string>(Config("mcp_servers.campagna.command"))!,
                serverArgs, null);
            view = serverArgs[^2];
        }
        Require(work != view && Directory.Exists(Path.Combine(view, "wiki", "privata")) == (role != AgentRole.Advisor),
            "Vista di campagna non filtrata.");
        using var doc = JsonDocument.Parse(text);
        var context = doc.RootElement;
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
            response = new { plots = new[] { "arc", "local", "local" }.Select(kind => new { kind, title = "Un libro", notes = "Trama segreta" }) };
        }
        else if (role == AgentRole.Advisor)
        {
            Console.Error.WriteLine("Diagnostica riservata del provider.");
            if (context.GetProperty("question").GetString() == "Errore di consulenza")
            {
                Console.WriteLine("Risposta parziale da scartare.");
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
            response = new { completed = true };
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
            if (action == "attendi") await Task.Delay(TimeSpan.FromMinutes(1));
            if (action == "errore")
            {
                Console.WriteLine("""{"status":"ERROR","error":"model unavailable: Segreto di prova"}""");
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
                journalEntry = "", plotUpdates = Array.Empty<object>() };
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
        var legacy = new
        {
            executable = Path.GetRelativePath(root, executable),
            timeoutSeconds = 17,
            roles = codex.Where(pair => pair.Key != AgentRole.WikiCurator).ToDictionary(pair => pair.Key.ToString(), pair => new
            {
                executable = pair.Key == AgentRole.Author ? "obsoleto.exe" : null,
                pair.Value.Model, pair.Value.ReasoningEffort
            })
        };
        File.Copy(Path.Combine(repo, "codex.settings.json"), Path.Combine(root, "codex.settings.json"));
        File.WriteAllText(Path.Combine(root, "codex.settings.local.json"), JsonSerializer.Serialize(legacy));
        var preferences = store.Load();
        Require(preferences.Active == CliProvider.Codex && preferences.Codex.TimeoutSeconds == 17 &&
            preferences.Codex.Executable == executable && preferences.Codex.Roles[AgentRole.Author] == codex[AgentRole.Author] &&
            preferences.Codex.Roles[AgentRole.WikiCurator] == codex[AgentRole.Author] &&
            !ReferenceEquals(preferences.Codex.Roles[AgentRole.WikiCurator], preferences.Codex.Roles[AgentRole.Author]) &&
            preferences.Antigravity.Roles.Count == codex.Count && preferences.Antigravity.Roles.Values.All(r => r.Model == null),
            "Importazione delle preferenze errata.");
        var agy = Enum.GetValues<AgentRole>().ToDictionary(role => role,
            role => new RoleOptions(Model: $"fixture-antigravity-{role}", ReasoningEffort: Effort(role)));
        var personalPath = Path.Combine(user, "agenti.json");
        Directory.CreateDirectory(user);
        object OldProfile(Dictionary<AgentRole, RoleOptions> roles) => new
        {
            executable,
            timeoutSeconds = 15,
            roles = roles.Where(pair => pair.Key != AgentRole.WikiCurator)
                .ToDictionary(pair => pair.Key.ToString(), pair => pair.Value)
        };
        File.WriteAllText(personalPath, JsonSerializer.Serialize(new
        {
            active = "Codex", codex = OldProfile(codex), antigravity = OldProfile(agy)
        }));
        var migrated = store.Load();
        foreach (var provider in Enum.GetValues<CliProvider>())
        {
            var roles = migrated.Profile(provider).Roles;
            var author = roles[AgentRole.Author];
            Require(roles[AgentRole.WikiCurator] == author && !ReferenceEquals(roles[AgentRole.WikiCurator], author),
                "Preferenze personali del Curatore mancanti.");
            roles[AgentRole.Author] = author with { Model = "autore-indipendente" };
            Require(roles[AgentRole.WikiCurator] == author, "Il modello del Curatore segue ancora l’Autore.");
        }
        store.Save(preferences with { Codex = preferences.Codex with { Roles = codex }, Antigravity = new(executable, 15, agy) });
        var configured = store.Load();
        Require(configured.Codex.Roles[AgentRole.WikiCurator] == codex[AgentRole.WikiCurator] &&
            configured.Antigravity.Roles[AgentRole.WikiCurator] == agy[AgentRole.WikiCurator],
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
        var models = await ModelCatalog.ReadAsync(CliProvider.Antigravity, executable, default);
        Require(models.Single(m => m.Id == "gemini-4-neon") is { Name: "Gemini 4 Neon" } neon && neon.Efforts.SequenceEqual(["low", "high"]) &&
            models.Any(m => m.Id == "claude-opus-5-5" && m.Efforts.SequenceEqual(["high"])),
            "Catalogo Neon o effort errati.");
        Require((await ModelCatalog.ReadAsync(CliProvider.Codex, executable, default)).Single().Efforts.Single() == "medium", "Catalogo Codex errato.");

        CampaignStore Open() => new(Path.Combine(repo, "ambientazioni"), Path.Combine(root, "partite"));
        var engineSettingsPath = Path.Combine(root, "motore.json");
        File.WriteAllText(engineSettingsPath, """{"wikiReviewIntervalTurns":1}""");
        var campaigns = Open();
        var engine = new GameEngine(campaigns, new ConfiguredAgentRunner(store), settingsPath: engineSettingsPath);
        var setting = campaigns.ListSettings().Single(s => s.Id == "fantasy");
        var game = await engine.CreateAsync(setting, "Ada", default);
        Require(game.Turn == 1, game.Notice ?? "Scena iniziale assente.");
        var path = game.Info.Path;
        Require(campaigns.Read(path).Wiki.GetValueOrDefault("pubblica/curatore.md") == "codex",
            "La revisione iniziale del Curatore Codex non è stata salvata.");
        AgentSession? previous = campaigns.Read(path).GameMasterSession;
        Require(previous is null && campaigns.Read(path).PreparationSession is null,
            "La sessione di preparazione viene rimossa dopo l’apertura.");
        foreach (var (provider, reopen) in new[] { (CliProvider.Antigravity, true), (CliProvider.Antigravity, false),
                     (CliProvider.Codex, true), (CliProvider.Antigravity, false), (CliProvider.Codex, false) })
        {
            var loaded = store.Load();
            store.Save(loaded with { Active = provider, Codex = loaded.Codex with
                { Executable = provider == CliProvider.Codex ? executable : Path.Combine(root, "codex-assente.exe") } });
            if (reopen)
            {
                campaigns = Open();
                engine = new GameEngine(campaigns, new ConfiguredAgentRunner(new(root, user)), settingsPath: engineSettingsPath);
            }
            var turn = campaigns.LoadView(path).Turn;
            var scene = campaigns.LoadView(path).Scene;
            if (provider == CliProvider.Antigravity && previous?.Provider != "antigravity")
            {
                try { await engine.ActAsync(path, "errore", default); throw new InvalidDataException("Accettato un errore CLI."); }
                catch (Exception e) when (e.Message.Contains("rifiutato il modello") && !e.Message.Contains("Segreto")) { }
                try { await engine.ActAsync(path, "incompleta", default); throw new Exception("Risposta incompleta accettata."); }
                catch (InvalidDataException e) when (e.Message.Contains("incompleta")) { }
                using var cancel = new CancellationTokenSource(250);
                try { await engine.ActAsync(path, "attendi", cancel.Token); throw new InvalidDataException("Annullamento ignorato."); }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
                Require(campaigns.Read(path).GameMasterSession == previous && campaigns.Read(path).Turn == turn &&
                    campaigns.Read(path).Scene == scene, "Errore con effetti sul turno.");
            }
            if (reopen)
            {
                var revision = campaigns.Read(path).Revision;
                try
                {
                    await engine.AdviseAsync(path, "Errore di consulenza", default);
                    throw new InvalidDataException("Salvata una risposta parziale del Consulente.");
                }
                catch (InvalidOperationException e) when (e.Message.Contains("codice 7") &&
                    !e.Message.Contains("Diagnostica") && !e.Message.Contains("Risposta parziale")) { }
                Require(campaigns.Read(path).Revision == revision, "Consulenza fallita con effetti sul salvataggio.");
            }
            var advised = await engine.AdviseAsync(path, "Un indizio?", default);
            Require(advised.Turn == turn && advised.Scene == scene && advised.AdvisorChat.Last().Text == Advice,
                "Consiglio testuale con formattazione e senza effetti sul turno.");
            game = await engine.ActAsync(path, "Cerco il libro.", default);
            var next = campaigns.Read(path).GameMasterSession!;
            Require(game.Turn == turn + 1 && game.Scene?.Time == $"08:{turn:D2}" && next.Provider == provider.ToString().ToLowerInvariant() &&
                (previous is null || (previous.Provider == next.Provider) == (previous.Id == next.Id)), "Turno o conversazione errati dopo il cambio.");
            Require(campaigns.Read(path).Wiki.GetValueOrDefault("pubblica/curatore.md") == next.Provider,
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
        Require(firstAction.Turn == 2 && saved.GameMasterSession is { Provider: "antigravity" }, "Prima azione persistente.");
        campaigns.Save(saved with { GameMasterSession = new("antigravity", Missing) });
        var recovered = await engine.ActAsync(newGame.Info.Path, "Cerco il libro.", default);
        Require(recovered.Turn == 3 && campaigns.Read(newGame.Info.Path).GameMasterSession!.Id != Missing,
            "Conversazione locale mancante non recuperata.");
    }
}
