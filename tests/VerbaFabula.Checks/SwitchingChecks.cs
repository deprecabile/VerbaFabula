using System.Text;
using System.Text.Json;
using VerbaFabula.Codex;
using VerbaFabula.Core;

internal static class SwitchingChecks
{
    private const string Missing = "3a910d87-d4c2-42de-be37-88e05d00842a";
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
        AgentRole.Author => "low", AgentRole.Advisor => "medium", _ => "high"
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
        var agy = args.Contains("--json-schema");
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
        string view;
        if (agy)
        {
            Require(Option("--effort") == Effort(role) && Option("--output-format") == "json" &&
                File.Exists(Option("--json-schema")), "Opzioni di Antigravity errate.");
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
            Require(args.Contains($"model_reasoning_effort=\"{Effort(role)}\""), "Effort Codex errato.");
            var config = args.Single(a => a.StartsWith("mcp_servers.campagna.args=")).Split('=', 2)[1];
            view = JsonSerializer.Deserialize<string[]>(config)![^2];
        }
        Require(work != view && Directory.Exists(Path.Combine(view, "wiki", "privata")) == (role != AgentRole.Advisor),
            "Vista di campagna non filtrata.");
        using var doc = JsonDocument.Parse(text);
        var context = doc.RootElement;
        object response;
        if (role == AgentRole.Author)
        {
            response = new { plots = new[] { "arc", "local", "local" }.Select(kind => new { kind, title = "Un libro", notes = "Trama segreta" }) };
        }
        else if (role == AgentRole.Advisor) response = new { reply = "Cerca il libro." };
        else
        {
            using var schema = JsonDocument.Parse(File.ReadAllText(Option(agy ? "--json-schema" : "--output-schema")!));
            var properties = schema.RootElement.GetProperty("properties");
            var sceneTypes = properties.GetProperty("scene").GetProperty("anyOf").EnumerateArray().ToArray();
            var sceneFields = sceneTypes.Single(s => s.GetProperty("type").GetString() == "object")
                .GetProperty("required").EnumerateArray().Select(p => p.GetString()).ToHashSet();
            Require(!properties.TryGetProperty("worldTime", out _) && !properties.TryGetProperty("locationId", out _) &&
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
            Require((resume == null) == (context.GetProperty("lore").ValueKind != JsonValueKind.Null), "Contesto errato per il passaggio CLI.");
            Require(context.GetProperty("scenePlots").GetArrayLength() == 3, "Trame perse.");
            var page = Path.Combine(view, "wiki", "pubblica", "turno.md");
            if (turn > 0)
            {
                var scene = context.GetProperty("scene");
                using var source = JsonDocument.Parse(File.ReadAllText(Path.Combine(view, "fonti", "scene.json")));
                Require(context.GetProperty("sheet").GetString() == "Borsa" && context.GetProperty("characterName").GetString() == "Ada" &&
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
                sheet = "Borsa", journalEntry = "", plotUpdates = Array.Empty<object>() };
        }
        var session = resume ?? Guid.NewGuid().ToString("D");
        if (agy) Console.WriteLine(JsonSerializer.Serialize(new { status = "SUCCESS", conversation_id = session, structured_output = response }));
        else
        {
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
            roles = codex.ToDictionary(pair => pair.Key.ToString(), pair => new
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
            preferences.Antigravity.Roles.Values.All(r => r.Model == null),
            "Importazione delle preferenze errata.");
        var agy = Enum.GetValues<AgentRole>().ToDictionary(role => role,
            role => new RoleOptions(Model: $"fixture-antigravity-{role}", ReasoningEffort: Effort(role)));
        store.Save(preferences with { Antigravity = new(executable, 15, agy) });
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
        var campaigns = Open();
        var engine = new GameEngine(campaigns, new ConfiguredAgentRunner(store));
        var setting = campaigns.ListSettings().Single(s => s.Id == "fantasy");
        var game = await engine.CreateAsync(setting, "Ada", default);
        Require(game.Turn == 1, game.Notice ?? "Scena iniziale assente.");
        var path = game.Info.Path;
        var previous = campaigns.Read(path).GameMasterSession!;
        foreach (var (provider, reopen) in new[] { (CliProvider.Antigravity, true), (CliProvider.Antigravity, false),
                     (CliProvider.Codex, true), (CliProvider.Antigravity, false), (CliProvider.Codex, false) })
        {
            var loaded = store.Load();
            store.Save(loaded with { Active = provider, Codex = loaded.Codex with
                { Executable = provider == CliProvider.Codex ? executable : Path.Combine(root, "codex-assente.exe") } });
            if (reopen)
            {
                campaigns = Open();
                engine = new GameEngine(campaigns, new ConfiguredAgentRunner(new(root, user)));
            }
            var turn = campaigns.LoadView(path).Turn;
            var scene = campaigns.LoadView(path).Scene;
            if (provider == CliProvider.Antigravity && previous.Provider == "codex")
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
            var advised = await engine.AdviseAsync(path, "Un indizio?", default);
            Require(advised.Turn == turn && advised.Scene == scene, "Consiglio con effetti sul turno.");
            game = await engine.ActAsync(path, "Cerco il libro.", default);
            var next = campaigns.Read(path).GameMasterSession!;
            Require(game.Turn == turn + 1 && game.Scene?.Time == $"08:{turn:D2}" && next.Provider == provider.ToString().ToLowerInvariant() &&
                ((previous.Provider == next.Provider) == (previous.Id == next.Id)), "Turno o conversazione errati dopo il cambio.");
            previous = next;
        }
        store.Save(store.Load() with { Active = CliProvider.Antigravity });
        var newGame = await engine.CreateAsync(setting, "Ada", default);
        Require(newGame.Turn == 1, newGame.Notice ?? "Creazione con Autore Antigravity fallita.");
        var saved = campaigns.Read(newGame.Info.Path);
        campaigns.Save(saved with { GameMasterSession = new("antigravity", Missing) });
        var recovered = await engine.ActAsync(newGame.Info.Path, "Cerco il libro.", default);
        Require(recovered.Turn == 2 && campaigns.Read(newGame.Info.Path).GameMasterSession!.Id != Missing,
            "Conversazione locale mancante non recuperata.");
    }
}
