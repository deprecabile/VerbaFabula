using System.Diagnostics;
using System.Text;
using System.Text.Json;
using VerbaFabula.Codex;
using VerbaFabula.Core;

internal static class ProviderChecks
{
    private const string Schema = """{"type":"object","properties":{"text":{"type":"string"}},"required":["text"],"additionalProperties":false}""";
    private const string Instructions = "Sei il Consulente. Rispondi in italiano.";
    private const string Context = "Conosco l’erborista.\nChe cosa chiederle? «È tornata?»";
    private const string ResumeContext = "Azione con stato aggiornato.";
    private const string Missing = "3a910d87-d4c2-42de-be37-88e05d00842a";

    // The test executable doubles as a subprocess with the same argument/stdin contract as codex.exe.
    internal static async Task<bool> TryRunFakeAsync(string[] args)
    {
        if (!args.Contains("exec") || !args.Contains("--output-last-message"))
            return false;
        Console.InputEncoding = new UTF8Encoding(false);
        string Option(string name) => args[Array.IndexOf(args, name) + 1];
        var context = await Console.In.ReadToEndAsync();
        bool persistent = !args.Contains("--ephemeral");
        string? resume = args.Contains("resume") ? Option("resume") : null;
        if (args.Contains("--last") || resume != null && (!persistent || context == Context))
            throw new InvalidOperationException("Ripresa della sessione non valida.");
        if (resume == Missing)
        {
            Console.Error.WriteLine($"Error: thread/resume: thread/resume failed: no rollout found for thread id {resume} (code -32600)");
            Environment.ExitCode = 1;
            return true;
        }
        if (context == "attendi")
        {
            await Task.Delay(TimeSpan.FromMinutes(1));
            return true;
        }
        if (context == "errore")
        {
            Console.Error.WriteLine("Segreto di prova da non mostrare.");
            Environment.ExitCode = 7;
            return true;
        }
        var work = Directory.GetCurrentDirectory();
        var roleFile = args.Single(x => x.StartsWith("model_instructions_file=", StringComparison.Ordinal));
        var instructionPath = JsonSerializer.Deserialize<string>(roleFile[(roleFile.IndexOf('=') + 1)..])!;
        var instructions = File.ReadAllText(instructionPath);
        if (!args.Contains("--ignore-user-config") ||
            !args.Contains("default_permissions=\"verbafabula\"") || !args.Contains("shell_tool") ||
            Option("--model") != "modello-di-prova" || Option("--cd") != work ||
            context != (resume == null ? Context : ResumeContext) || args.Contains(context) ||
            (persistent ? File.ReadAllText(Option("--output-schema")) != Schema : args.Contains("--output-schema")) ||
            instructions != (persistent ? "Sei il Game Master." : Instructions))
            throw new InvalidOperationException("Contratto del sottoprocesso non rispettato.");
        await CheckFileToolsAsync(args, resume != null);
        if (persistent)
            Console.WriteLine(JsonSerializer.Serialize(new { type = "thread.started", thread_id = resume ?? Guid.NewGuid().ToString() }));
        await File.WriteAllTextAsync(Option("--output-last-message"), persistent
            ? JsonSerializer.Serialize(new { text = work })
            : "«La porta è socchiusa.»\n\n**Bussa piano** e ascolta.");
        return true;
    }

    // Exercise the same executable and stdio transport the real CLI launches.
    private static async Task CheckFileToolsAsync(string[] args, bool resumed)
    {
        string Config(string key) => args.Single(a => a.StartsWith(key + "=", StringComparison.Ordinal))[(key.Length + 1)..];
        var host = JsonSerializer.Deserialize<string>(Config("mcp_servers.campagna.command"))!;
        var serverArgs = JsonSerializer.Deserialize<string[]>(Config("mcp_servers.campagna.args"))!;
        var view = serverArgs[^2];
        if (view == Directory.GetCurrentDirectory() || !args.Contains("mcp_servers.campagna.required=true") ||
            serverArgs[^3] != "--campaign-files") throw new Exception("Vista CLI non isolata.");
        await CheckServerAsync(host, serverArgs, resumed);
    }

    internal static async Task CheckServerAsync(string host, string[] serverArgs, bool? resumed)
    {
        var start = new ProcessStartInfo(host)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, StandardInputEncoding = new UTF8Encoding(false)
        };
        foreach (var arg in serverArgs) start.ArgumentList.Add(arg);
        using var server = Process.Start(start)!;
        var id = 0;
        async Task<JsonElement> Request(string method, object parameters)
        {
            await server.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = ++id, method, @params = parameters }));
            var answer = await server.StandardOutput.ReadLineAsync() ?? throw new Exception("Nessuna risposta dal server della campagna.");
            using var response = JsonDocument.Parse(answer);
            return response.RootElement.GetProperty("result").Clone();
        }
        Task<JsonElement> Call(string name, object arguments) => Request("tools/call", new { name, arguments });
        static string Text(JsonElement result) => result.GetProperty("content")[0].GetProperty("text").GetString()!;
        static bool Error(JsonElement result) => result.GetProperty("isError").GetBoolean();
        await Request("initialize", new { protocolVersion = "2025-03-26" });
        var toolList = await Request("tools/list", new { });
        var role = Enum.Parse<AgentRole>(serverArgs[^1]);
        bool canWrite = role is AgentRole.GameMaster or AgentRole.WikiCurator;
        var mutationTools = toolList.GetProperty("tools").EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString())
            .Count(name => name is "write_page" or "remove_page");
        if (mutationTools != (canWrite ? 2 : 0))
            throw new Exception("Catalogo degli strumenti errato per il ruolo.");
        bool author = role == AgentRole.Author;
        if (toolList.GetProperty("tools").EnumerateArray().Any(t => t.GetProperty("name").GetString() == "draw_premise") != author)
            throw new Exception("Estrazione delle premesse esposta al ruolo errato.");
        if (!Error(await Call("draw_premise", new { premises = Enumerable.Repeat("ripetuta", 6) })))
            throw new Exception("Premesse duplicate accettate.");
        var premises = Enumerable.Range(1, 6).Select(i => $"Proposta {i}").ToArray();
        var choice = await Call("draw_premise", new { premises });
        if (Error(choice) == author || author && (!premises.Contains(Text(choice)) ||
            Text(await Call("draw_premise", new { premises = premises.Reverse() })) != Text(choice)))
            throw new Exception("Estrazione delle premesse non valida o ripetuta.");
        var index = new { path = "wiki/pubblica/indice.md" };
        var info = await Call("read_file", index);
        if (Error(info) || !Error(await Call("read_file", new { path = "../esterno.md" })))
            throw new Exception("Lettura della vista errata.");
        var newPage = "wiki/pubblica/pagine/appunti.md";
        const string notes = "wiki/pubblica/registro.md";
        if (resumed.HasValue && (Text(info) != (resumed.Value ? "seconda vista" : "prima vista") ||
            !Text(await Call("search_files", new { query = "vista" })).Contains(index.path) ||
            !Text(await Call("search_files", new { path = notes, query = "giorno" })).Contains("offset=40") ||
            !Text(await Call("search_files", new { path = notes, query = "giorno", offset = 40 })).Contains("giorno 41") ||
            Text(await Call("read_file", new { path = notes, line = 41 })) != "giorno 41"))
            throw new Exception("Le corrispondenze successive alla prima pagina devono essere leggibili.");
        var privateIndex = new { path = "wiki/privata/indice.md" };
        if (!resumed.HasValue && Error(await Call("read_file", privateIndex)) != (role == AgentRole.Advisor))
            throw new Exception("Visibilità della wiki privata errata.");
        var write = await Call("write_page", new { path = newPage, text = "# Appunti" });
        if (Error(write) == canWrite || !Error(await Call("write_page", new { path = "stato.json", text = "{}" })))
            throw new Exception("Scrittura imprevista.");
        if (canWrite && (Text(await Call("read_file", new { path = newPage })) != "# Appunti" ||
            Error(await Call("remove_page", new { path = newPage })) ||
            !Error(await Call("remove_page", index)) || !Error(await Call("remove_page", privateIndex))))
            throw new Exception("Gestione pagine fallita.");
        var privatePage = "wiki/privata/pagine/appunti.md";
        if (Error(await Call("write_page", new { path = privatePage, text = "# Appunti riservati" })) == canWrite ||
            Error(await Call("remove_page", new { path = privatePage })) == canWrite)
            throw new Exception("Permessi imprevisti per le pagine private.");
        if (canWrite && !Error(await Call("write_page", new
            { path = newPage, text = "[Indice privato](../../privata/indice.md)" })))
            throw new Exception("Collegamento pubblico a una pagina privata accettato.");
        var characterIndex = new { path = "wiki/" + ProtagonistWiki.Index };
        var inventory = new { path = "wiki/" + CharacterFixture.Inventory };
        if (resumed.HasValue || File.Exists(CharacterFixture.Page(serverArgs[^2], ProtagonistWiki.Index)))
        {
            if (Error(await Call("read_file", characterIndex)) ||
                !Error(await Call("remove_page", characterIndex)) ||
                !Error(await Call("remove_page", inventory)))
                throw new Exception("Le pagine principali del protagonista devono restare disponibili.");
            if (!Error(await Call("write_page", new { inventory.path, text = "# Sostituzione" })))
                throw new Exception("Inventario aggiornato prima della lettura.");
            var extra = new { path = "wiki/" + ProtagonistWiki.Prefix + "contatti.md" };
            if (canWrite)
            {
                if (Error(await Call("write_page", new { extra.path, text = "# Contatti" })) ||
                    !Error(await Call("remove_page", extra)) || Error(await Call("read_file", extra)) ||
                    Error(await Call("remove_page", extra)))
                    throw new Exception("Le sezioni aggiuntive richiedono la lettura prima della rimozione.");
            }
            var current = await Call("read_file", inventory);
            if (Error(current) ||
                Error(await Call("write_page", new { inventory.path, text = Text(current) })) == canWrite)
                throw new Exception("Scrittura dell’inventario dopo la lettura non coerente con il ruolo.");
        }
        var report = new { path = "wiki/privata/revisioni/protagonista-turno-1.md" };
        if (!Error(await Call("remove_page", report)) || role != AgentRole.WikiCurator &&
            !Error(await Call("write_page", new { report.path, text = "# Correzione" })))
            throw new Exception("Il resoconto privato è protetto dalla rimozione e dalle scritture degli altri ruoli.");
        foreach (var register in new[] { notes, "wiki/privata/registro.md", "wiki/pubblica/REGISTRO.md" })
        {
            if (!Error(await Call("write_page", new { path = register, text = "# Sostituzione" })) ||
                !Error(await Call("remove_page", new { path = register })))
                throw new Exception("Il registro deve essere di sola lettura.");
        }
        server.StandardInput.Close();
        await server.WaitForExitAsync();
        if (server.ExitCode != 0) throw new Exception("Errore di chiusura del server MCP.");
    }

    internal static async Task RunAsync(string root)
    {
        Directory.CreateDirectory(root);
        var configPath = Path.Combine(root, "codex-di-prova.json");
        var executable = Path.ChangeExtension(typeof(ProviderChecks).Assembly.Location, ".exe");
        var role = new { model = "modello-di-prova", reasoningEffort = "high" };
        var config = new { executable, timeoutSeconds = 15, roles = new { GameMaster = role, Advisor = role, Author = role } };
        await File.WriteAllTextAsync(configPath, JsonSerializer.Serialize(config));
        var runner = new CodexAgentRunner(configPath);
        string MakeView(string label)
        {
            var path = Path.Combine(root, label);
            var wiki = Directory.CreateDirectory(Path.Combine(path, "wiki", "pubblica"));
            File.WriteAllText(Path.Combine(wiki.FullName, "indice.md"), label);
            var protagonist = Directory.CreateDirectory(Path.Combine(wiki.FullName, "protagonista"));
            File.WriteAllText(Path.Combine(protagonist.FullName, "indice.md"), "# Protagonista");
            File.WriteAllText(Path.Combine(protagonist.FullName, "inventario.md"), "# Inventario\n\n- Una borsa");
            File.WriteAllText(Path.Combine(wiki.FullName, "registro.md"), string.Join('\n', Enumerable.Range(1, 41).Select(i => $"giorno {i}")));
            return path;
        }
        var request = new AgentRequest(AgentRole.Advisor, Instructions, Context, null) { WorkspacePath = MakeView("prima vista") };
        var answer = await runner.RunAsync(request, CancellationToken.None);
        if (answer.Session != null) throw new Exception("Sessione inattesa per il Consulente.");
        if (answer.Output != "«La porta è socchiusa.»\n\n**Bussa piano** e ascolta.")
            throw new Exception("Il testo del Consulente è stato alterato.");
        var gm = request with { Role = AgentRole.GameMaster, Instructions = "Sei il Game Master.", OutputSchema = Schema, Conversation = new() };
        var first = await runner.RunAsync(gm, default);
        if (first.Session?.Provider != "codex") throw new Exception("Sessione iniziale non registrata.");
        using (var document = JsonDocument.Parse(first.Output))
        {
            var work = document.RootElement.GetProperty("text").GetString();
            if (work is null || Directory.Exists(work))
                throw new Exception("La directory temporanea è rimasta dopo la chiamata JSON.");
        }
        var reopened = gm with { Conversation = new(first.Session, ResumeContext), WorkspacePath = MakeView("seconda vista") };
        var next = await new CodexAgentRunner(configPath).RunAsync(reopened, default);
        if (next.Session != first.Session) throw new Exception("Sessione diversa dopo la riapertura.");
        var missing = gm with { Conversation = new(new AgentSession("codex", Missing), ResumeContext) };
        var recovered = await runner.RunAsync(missing, default);
        if (recovered.Session == null || recovered.Session.Id == Missing)
            throw new Exception("Sessione mancante non sostituita.");
        var foreign = gm with { Conversation = new(new AgentSession("altro", first.Session.Id), ResumeContext) };
        if ((await runner.RunAsync(foreign, default)).Session == first.Session)
            throw new Exception("Ripresa la sessione di un altro provider.");
        try
        {
            await runner.RunAsync(gm with { Conversation = new(first.Session, "errore") }, CancellationToken.None);
            throw new Exception("Accettato un sottoprocesso terminato con un errore.");
        }
        catch (InvalidOperationException e) when (e.Message.Contains("codice 7") && !e.Message.Contains("Segreto")) { }
        using var cancel = new CancellationTokenSource(300);
        try
        {
            await runner.RunAsync(request with { Context = "attendi" }, cancel.Token);
            throw new Exception("Il sottoprocesso non ha rispettato l’annullamento.");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
    }
}
