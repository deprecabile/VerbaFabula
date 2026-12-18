using System.Text;
using System.Text.Json;
using VerbaFabula.Core;
using static SwitchingScenarios;

internal static class SwitchingCli
{
    private static string MissingLine(string id) => $"error: conversation \"{id}\" not found";

    internal static async Task<bool> TryRunFakeAsync(string[] args)
    {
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
        var claude = args.Contains("-p") && args.Contains("--restricted");
        var provider = agy ? "antigravity" : claude ? "claudecode" : "codex";
        var role = Enum.Parse<AgentRole>(model.Split('-').Last());
        Require(model == $"fixture-{provider}-{role}", "Instradamento errato.");
        var resume = Option(agy ? "--conversation" : claude ? "--resume" : "resume");
        var text = await Console.In.ReadToEndAsync();
        var view = Directory.GetCurrentDirectory();
        var translator = role == AgentRole.Translator;
        var writer = role is AgentRole.GameMaster or AgentRole.WikiCurator;
        var schemaOption = Option(agy || claude ? "--json-schema" : "--output-schema");
        Require(role == AgentRole.Advisor ? schemaOption == null : claude ? schemaOption is not null :
            File.Exists(schemaOption) && Path.GetDirectoryName(schemaOption) != view, "Schema non isolato dai dati.");
        var schemaText = schemaOption is null || claude ? schemaOption : File.ReadAllText(schemaOption);
        void ClaudeResponse(string? result, object? structured = null) => Console.WriteLine(JsonSerializer.Serialize(new
        {
            type = "result", subtype = "success", is_error = false, result, structured_output = structured,
            session_id = resume ?? Guid.NewGuid().ToString("D")
        }));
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
            if (translator)
            {
                var customizations = Path.Combine(view, ".agents");
                Require(permissions.GetProperty("allow").GetArrayLength() == 0 &&
                    deny.Contains($"read_file({customizations})"), "Permessi di sola lettura del Traduttore in Antigravity.");
            }
            const string separator = "\n\nContesto della richiesta\n\n";
            Require(text.Contains(separator), "Istruzioni del ruolo assenti.");
            text = text.Split(separator, 2)[1];
        }
        else if (claude)
        {
            var promptPath = Option("--system-prompt-file");
            Require(Option("--effort") == Effort(role) && Option("--output-format") == "stream-json" && args.Contains("--verbose") &&
                Option("--tools") == (writer ? "Read,Edit,Write" : "Read") &&
                Option("--permission-mode") == "dontAsk" && args.Contains("--safe-mode") &&
                args.Contains("--strict-mcp-config") && File.Exists(promptPath) && Path.GetDirectoryName(promptPath) != view,
                "Opzioni di Claude Code errate.");
        }
        else
        {
            var filesystem = args.Single(arg => arg.StartsWith("permissions.verbafabula.filesystem=", StringComparison.Ordinal));
            Require(args.Contains($"model_reasoning_effort=\"{Effort(role)}\"") && Option("--cd") == view &&
                filesystem.Contains("=\"write\"") == writer &&
                (role == AgentRole.GameMaster || args.Contains("--ephemeral")), "Opzioni di Codex errate.");
            if (translator)
            {
                var policy = "permissions.verbafabula.filesystem={\":minimal\"=\"read\", " +
                    JsonSerializer.Serialize(view) + "=\"read\"}";
                Require(filesystem == policy, "Permessi di sola lettura del Traduttore in Codex.");
            }
        }
        if (translator)
        {
            Require(resume is null && !args.Contains("--add-dir") && !Directory.Exists(Path.Combine(view, "wiki")) &&
                !File.Exists(Path.Combine(view, "note.rtf")), "Traduttore fuori dalla vista isolata.");
            Require(schemaText == TranslationScenarios.Schema, "Schema dei documenti del Traduttore.");
            TranslationScenarios.CheckRequest(view, text);
            if (claude) ClaudeResponse(null, JsonSerializer.Deserialize<JsonElement>(TranslationScenarios.Response));
            else if (agy) Console.WriteLine("{\"status\":\"SUCCESS\",\"structured_output\":" + TranslationScenarios.Response + "}");
            else File.WriteAllText(Option("--output-last-message")!, TranslationScenarios.Response);
            return true;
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
        Require((persistent || resume == null) && (agy || args.Contains(claude ? "--no-session-persistence" : "--ephemeral") == !persistent),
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
                if (claude) ClaudeResponse("Risposta parziale da scartare.");
                else
                {
                    if (!agy) File.WriteAllText(Option("--output-last-message")!, "Risposta parziale da scartare.");
                    Console.WriteLine("""{"status":"CANCELED","response":"Risposta parziale da scartare."}""");
                }
                Environment.ExitCode = 7;
                return true;
            }
            if (claude) ClaudeResponse(Advice);
            else if (agy) Console.WriteLine(Advice);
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
            using var schema = JsonDocument.Parse(schemaText!);
            Require(schema.RootElement.GetProperty("properties").EnumerateObject().Select(property => property.Name)
                .ToHashSet().SetEquals(["clarify", "question", "characterName"]), "Schema di creazione del protagonista.");
            CharacterFixture.Write(view, "Ada");
            response = new { clarify = false, question = "", characterName = "Ada" };
        }
        else
        {
            Require(phase == "scene", "Fase del Game Master sconosciuta.");
            using var schema = JsonDocument.Parse(schemaText!);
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
                    day = 1, month = "1", year = 6541, time = $"08:{turn:D2}", temperatureC = 15, weather = "Sereno" },
                importantLocation = false,
                journalEntry = "", removePages = Array.Empty<string>(), plotUpdates = Array.Empty<object>() };
        }
        var session = resume ?? Guid.NewGuid().ToString("D");
        if (claude) ClaudeResponse(null, response);
        else if (agy) Console.WriteLine(JsonSerializer.Serialize(new { status = "SUCCESS", conversation_id = session, structured_output = response }));
        else
        {
            if (persistent)
                Console.WriteLine(JsonSerializer.Serialize(new { type = "thread.started", thread_id = session }));
            File.WriteAllText(Option("--output-last-message")!, JsonSerializer.Serialize(response));
        }
        return true;
    }
}
