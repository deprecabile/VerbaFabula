using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using VerbaFabula.Agents;
using VerbaFabula.Core;

internal static class ProviderChecks
{
    private const string Schema = """{"type":"object","properties":{"text":{"type":"string"}},"required":["text"],"additionalProperties":false}""";
    private const string Context = "Conosco l’erborista.\nChe cosa chiederle? «È tornata?»";
    private const string ResumeContext = "Azione con stato aggiornato.";
    private const string Advice = "«La porta è socchiusa.»\n\n**Bussa piano** e ascolta.";
    private const string CheckResume = "Controllo della ripresa";
    private const string CheckRecovery = "Contesto completo per una nuova sessione";
    private const string CheckStaleResponse = "Contesto completo senza una nuova risposta";
    private const string Attempts = ".tentativi-cli";
    private static readonly Guid Missing = Guid.Parse("3a910d87-d4c2-42de-be37-88e05d00842a");
    private static readonly Guid OtherSession = Guid.Parse("ce228a09-c494-41e7-9cbd-1e231c580bfc");
    private static readonly Guid WithSuffix = Guid.Parse("a86b5f24-e26e-4128-8ba2-e7733ab53a7f");
    private static readonly Guid Conflicting = Guid.Parse("ac81545d-2ac0-42d2-b11b-81b55f27011c");
    private static readonly Guid StaleResponse = Guid.Parse("56d5271a-c403-4eaf-8a4c-a711f594bd13");
    private static readonly Guid ChangedWiki = Guid.Parse("75bec602-f97b-4557-9d6c-1c825963aaf4");
    private static readonly Guid StdoutOnly = Guid.Parse("eef903ae-3b4b-4cdf-bf83-7797e9058a4e");
    private static readonly Guid ArgumentConflict = Guid.Parse("a32e25ad-4ea9-4d36-8067-c6cb23be6a13");
    private static readonly Dictionary<string, CliOutput> Failures = new()
    {
        ["dati del thread"] = new(7, """
            {"type":"thread.started","thread_id":"019f2401-9429-7000-8000-0123456789ab"}
            {"type":"item.completed","item":{"type":"agent_message","text":"Anno 2401. Il segreto è nel pozzo. Login, quota exceeded e response_format."}}
            {"type":"item.completed","item":{"type":"command_execution","aggregated_output":"HTTP 401 Unauthorized"}}
            {"type":"turn.completed","usage":{"input_tokens":401,"output_tokens":429}}
            """, "model: gpt-demo-401\nreasoning effort: high"),
        ["JSONL malformato o inatteso"] = new(7, """
            {"type":"error","message":"HTTP 401 Unauthorized"
            {"type":401,"message":"HTTP 401 Unauthorized"}
            {"type":"unknown","error":{"message":"usage limit exceeded"}}
            {"type":"turn.failed","error":[429]}
            """, "Error: motivo privato"),
        ["errore di accesso"] = new(1, """{"type":"error","message":"unexpected status 401 Unauthorized: token-di-prova e richiesta segreta"}""",
            "ERROR: HTTP/1.1 401 Unauthorized: token-di-prova. Esegui codex login."),
        ["errore di quota"] = new(3, """
            {"type":"error","message":"You've hit your usage limit. Progetto riservato."}
            {"type":"turn.failed","error":{"message":"exceeded retry limit, last status: 429 Too Many Requests: richiesta segreta"}}
            """, "Error: HTTP 429 Too Many Requests: progetto riservato"),
        ["errore di connessione"] = new(7, "", "Error: stream disconnected before completion: indirizzo privato"),
        ["errore di schema"] = new(7, """{"type":"turn.failed","error":{"message":"Invalid schema for response_format 'verbafabula': dati privati"}}""", ""),
        ["testo sulle opzioni"] = new(1, "", "error: unexpected argument '--opzione-riservata' found"),
        ["percorso riservato"] = new(7, """{"type":"turn.failed","error":{"message":"Percorso privato C:\\Campagna\\Segreti\\429\\model.json"}}""",
            "Error: Anno 2401")
    };

    private static string MissingLine(string id) =>
        $"Error: thread/resume: thread/resume failed: no rollout found for thread id {id} (code -32600)";

    // The test executable doubles as the CLI subprocess to check its native workspace contract.
    internal static async Task<bool> TryRunFakeAsync(string[] args)
    {
        if (!args.Contains("exec") || !args.Contains("--output-last-message"))
            return false;
        Console.InputEncoding = new UTF8Encoding(false);
        Console.OutputEncoding = new UTF8Encoding(false);
        string Option(string name) => args[Array.IndexOf(args, name) + 1];
        var context = await Console.In.ReadToEndAsync();
        bool persistent = !args.Contains("--ephemeral");
        string? resume = args.Contains("resume") ? Option("resume") : null;
        if (args.Contains("--last") || resume != null && (!persistent || context == Context))
            throw new InvalidOperationException("Ripresa della sessione non valida.");
        var workspace = Directory.GetCurrentDirectory();
        var outputPath = Option("--output-last-message");
        if (context is CheckResume or CheckRecovery or CheckStaleResponse)
        {
            if ((context == CheckResume) != (resume is not null))
                throw new InvalidDataException("La nuova sessione richiede il contesto completo.");
            File.AppendAllText(workspace + Attempts, (resume ?? "nuova") + Environment.NewLine);
            if (resume is not null)
            {
                var previous = Guid.Parse(resume);
                if (previous == ChangedWiki)
                    File.WriteAllText(Path.Combine(workspace, "wiki", "pubblica", "prova.md"), "Modifica parziale");
                if (previous == StdoutOnly)
                    Console.WriteLine(MissingLine(resume));
                Console.Error.WriteLine(previous switch
                {
                    var id when id == Missing || id == StaleResponse || id == ChangedWiki || id == ArgumentConflict => MissingLine(resume),
                    var id when id == StdoutOnly => "",
                    var id when id == OtherSession => MissingLine(Missing.ToString("D")),
                    var id when id == WithSuffix => MissingLine(resume) + " Segreto di prova",
                    var id when id == Conflicting => MissingLine(resume) + "\n" + MissingLine(Missing.ToString("D")),
                    _ => "Error: HTTP 401 Unauthorized: token-di-prova"
                });
                await File.WriteAllTextAsync(outputPath, """{"text":"Risposta parziale da scartare."}""");
                Environment.ExitCode = previous == ArgumentConflict ? 2 : 1;
                return true;
            }
            if (context == CheckStaleResponse)
            {
                Console.WriteLine(JsonSerializer.Serialize(new { type = "thread.started", thread_id = Guid.NewGuid() }));
                return true;
            }
        }
        if (context == "attendi")
        {
            using var held = File.Open(Path.Combine(workspace, ".in-attesa"), FileMode.Create, FileAccess.Write, FileShare.None);
            await Task.Delay(TimeSpan.FromMinutes(1));
            return true;
        }
        if (context == "argomenti senza diagnostica")
        {
            Environment.ExitCode = 2;
            return true;
        }
        if (Failures.TryGetValue(context, out var failure))
        {
            Console.WriteLine(failure.Output);
            Console.Error.WriteLine(failure.Error);
            await File.WriteAllTextAsync(outputPath, """{"text":"Risposta parziale da scartare."}""");
            Environment.ExitCode = failure.ExitCode;
            return true;
        }
        if (context == "risposta JSON non valida")
        {
            Console.Error.WriteLine("Error: HTTP 401 Unauthorized: token-di-prova");
            await File.WriteAllTextAsync(outputPath, """{"text":"Segreto di prova" """);
            return true;
        }
        if (context is "sessione duplicata" or "evento malformato" or "sessione differente")
        {
            Console.WriteLine(context switch
            {
                "evento malformato" => """{"type":"thread.st\uD800arted"}""",
                "sessione differente" => """{"type":"thread.started","thread_id":"ce228a09-c494-41e7-9cbd-1e231c580bfc"}""",
                _ => """{"type":"thread.started","thread_id":"3a910d87-d4c2-42de-be37-88e05d00842a","thread_id":"ce228a09-c494-41e7-9cbd-1e231c580bfc"}"""
            });
            await File.WriteAllTextAsync(outputPath, """{"text":"Segreto di prova"}""");
            return true;
        }
        if (context == "risposta vuota")
        {
            await File.WriteAllTextAsync(outputPath, " ");
            return true;
        }

        string Config(string name) => args.Single(arg => arg.StartsWith(name + "=", StringComparison.Ordinal))[(name.Length + 1)..];
        var instructionPath = JsonSerializer.Deserialize<string>(Config("model_instructions_file"))!;
        var runnerFiles = Path.GetDirectoryName(outputPath)!;
        var role = Enum.Parse<AgentRole>(File.ReadAllText(instructionPath));
        bool canWrite = role is AgentRole.GameMaster or AgentRole.WikiCurator;
        bool hasSchema = role != AgentRole.Advisor;
        var wiki = Path.Combine(workspace, "wiki");
        var readPermission = "\":minimal\"=\"read\", " + JsonSerializer.Serialize(workspace) + "=\"read\"";
        var writePermission = canWrite ? ", " + JsonSerializer.Serialize(wiki) + "=\"write\"" : "";
        var expectedContext = resume is not null ? context == ResumeContext : context is Context or CheckRecovery;
        if (!args.Contains("--ignore-user-config") || !args.Contains("--ignore-rules") ||
            Config("default_permissions") != "\"verbafabula\"" ||
            Config("approval_policy") != "\"never\"" ||
            Config("permissions.verbafabula.filesystem") != "{" + readPermission + writePermission + "}" ||
            Config("permissions.verbafabula.network.enabled") != "false" ||
            OperatingSystem.IsWindows() && Config("windows.sandbox") != "\"mxc\"" ||
            args.Any(arg => arg.StartsWith("mcp_servers", StringComparison.Ordinal) ||
                arg is "shell_tool" or "unified_exec" or "--dangerously-bypass-approvals-and-sandbox" or "--trust" or "--add-dir") ||
            Option("--model") != "modello-di-prova" || Config("model_reasoning_effort") != "\"high\"" ||
            Option("--cd") != workspace || workspace == runnerFiles || Path.GetDirectoryName(instructionPath) != runnerFiles ||
            !expectedContext || args.Contains(context) ||
            persistent != (role == AgentRole.GameMaster) ||
            (hasSchema ? Path.GetDirectoryName(Option("--output-schema")) != runnerFiles ||
                File.ReadAllText(Option("--output-schema")) != Schema : args.Contains("--output-schema")))
            throw new InvalidOperationException("Contratto del sottoprocesso non rispettato.");

        var title = File.ReadAllText(Path.Combine(workspace, "fonti", "indizio.md"));
        if (title != (resume == null ? "prima vista" : "seconda vista"))
            throw new InvalidDataException("La CLI non ha letto la vista aggiornata dal suo workspace.");
        if (canWrite)
            File.WriteAllText(Path.Combine(wiki, "pubblica", "prova.md"), title);
        if (persistent)
            Console.WriteLine(JsonSerializer.Serialize(new { type = "thread.started", thread_id = resume ?? Guid.NewGuid().ToString("D") }));
        await File.WriteAllTextAsync(outputPath, hasSchema ? JsonSerializer.Serialize(new { text = runnerFiles }) : Advice);
        return true;
    }

    internal static async Task RunAsync(string root)
    {
        Directory.CreateDirectory(root);
        var settings = new AgentPreferencesStore(root, Path.Combine(root, "provider-di-prova"));
        var executable = Path.ChangeExtension(typeof(ProviderChecks).Assembly.Location, ".exe");
        var profile = new CliProfile(executable, 15, Enum.GetValues<AgentRole>()
            .ToImmutableDictionary(role => role, _ => new RoleOptions("modello-di-prova", "high")));
        settings.Save(new(CliProvider.Codex, CliRegistry.All.ToImmutableDictionary(cli => cli.Id, _ => profile)));
        var runner = new ConfiguredAgentRunner(settings);
        var workspace = Path.Combine(root, "vista di prova");
        var wiki = Directory.CreateDirectory(Path.Combine(workspace, "wiki", "pubblica")).FullName;
        var privateWiki = Directory.CreateDirectory(Path.Combine(workspace, "wiki", "privata")).FullName;
        File.WriteAllText(Path.Combine(wiki, "indice.md"), "# Indice pubblico");
        File.WriteAllText(Path.Combine(privateWiki, "indice.md"), "# Indice privato");
        var sources = Directory.CreateDirectory(Path.Combine(workspace, "fonti")).FullName;
        var source = Path.Combine(sources, "indizio.md");
        var page = Path.Combine(wiki, "prova.md");
        File.WriteAllText(source, "prima vista");

        var request = new AgentRequest(AgentRole.Advisor, nameof(AgentRole.Advisor), Context, null, WorkspacePath: workspace);
        var answer = await runner.RunAsync(request, default);
        if (answer.Session != null || answer.Output != Advice || File.Exists(page))
            throw new InvalidDataException("La risposta del Consulente deve conservare il testo senza effetti sulla vista.");
        var author = request with { Role = AgentRole.Author, Instructions = nameof(AgentRole.Author), OutputSchema = Schema };
        if ((await runner.RunAsync(author, default)).Session != null || File.Exists(page))
            throw new InvalidDataException("L’Autore ha lasciato una sessione o modificato la wiki.");
        var curator = author with { Role = AgentRole.WikiCurator, Instructions = nameof(AgentRole.WikiCurator) };
        if ((await runner.RunAsync(curator, default)).Session != null || File.ReadAllText(page) != "prima vista")
            throw new InvalidDataException("La modifica del Curatore alla wiki non è disponibile o ha lasciato una sessione.");

        File.Delete(page);
        var gm = curator with { Role = AgentRole.GameMaster, Instructions = nameof(AgentRole.GameMaster), Conversation = new() };
        var first = await runner.RunAsync(gm, default);
        var firstId = CliSession.Resume(CliProvider.Codex, first.Session, workspace);
        if (firstId is null || File.ReadAllText(page) != "prima vista")
            throw new InvalidDataException("La sessione iniziale o la modifica del Game Master non è disponibile.");
        using (var document = JsonDocument.Parse(first.Output))
        {
            var directory = document.RootElement.GetProperty("text").GetString();
            if (directory is null || Directory.Exists(directory) || !Directory.Exists(workspace))
                throw new InvalidDataException("La pulizia della CLI deve lasciare intatta la vista.");
        }

        File.WriteAllText(source, "seconda vista");
        var reopened = gm with { Conversation = new(first.Session, ResumeContext) };
        var next = await new ConfiguredAgentRunner(settings).RunAsync(reopened, default);
        if (next.Session != first.Session || File.ReadAllText(page) != "seconda vista")
            throw new InvalidDataException("La ripresa non ha conservato la sessione o letto la vista aggiornata.");

        File.WriteAllText(source, "prima vista");
        AgentRequest ResumeRequest(Guid id, string context = CheckRecovery) => gm with
        {
            Context = context,
            Conversation = new(CliSession.Create(CliProvider.Codex, id, workspace), CheckResume)
        };
        var attempts = workspace + Attempts;
        var missing = ResumeRequest(Missing);
        var recovered = await runner.RunAsync(missing, default);
        var recoveredId = CliSession.Resume(CliProvider.Codex, recovered.Session, workspace);
        if (recoveredId is null || recoveredId == Missing || !File.ReadAllLines(attempts).SequenceEqual([Missing.ToString("D"), "nuova"]))
            throw new InvalidDataException("Sessione Codex mancante non sostituita con un solo tentativo.");
        File.Delete(attempts);
        await DiagnosticsChecks.ExpectFailureAsync<InvalidOperationException>("ripresa Codex senza una nuova risposta",
            "Codex ha terminato senza una risposta JSON valida. Riprova il messaggio.",
            () => runner.RunAsync(ResumeRequest(StaleResponse, CheckStaleResponse), default));
        if (!File.ReadAllLines(attempts).SequenceEqual([StaleResponse.ToString("D"), "nuova"]))
            throw new InvalidDataException("Ripresa Codex con un numero di tentativi inatteso.");
        foreach (var id in new[] { OtherSession, WithSuffix, Conflicting, ChangedWiki, StdoutOnly, ArgumentConflict, firstId.Value })
        {
            File.Delete(attempts);
            await DiagnosticsChecks.ExpectFailureAsync<InvalidOperationException>("ripresa Codex rifiutata",
                id == ArgumentConflict ? "Codex non ha completato la richiesta (codice 2)." :
                    "Codex non ha completato la richiesta (codice 1).", () => runner.RunAsync(ResumeRequest(id), default));
            if (!File.ReadAllLines(attempts).SequenceEqual([id.ToString("D")]))
                throw new InvalidDataException("Tentativo Codex aggiuntivo dopo un errore di ripresa ambiguo.");
        }
        var foreign = gm with { Conversation = new(CliSession.Create(CliProvider.Antigravity, firstId.Value, workspace), ResumeContext) };
        if ((await runner.RunAsync(foreign, default)).Session == first.Session)
            throw new InvalidDataException("Ripresa la sessione di un altro provider.");
        foreach (var (context, failure) in Failures)
            await DiagnosticsChecks.ExpectFailureAsync<InvalidOperationException>(context,
                $"Codex non ha completato la richiesta (codice {failure.ExitCode}).",
                () => runner.RunAsync(gm with { Conversation = new(first.Session, context) }, default));
        await DiagnosticsChecks.ExpectFailureAsync<InvalidOperationException>("argomenti Codex non accettati",
            "Codex non ha accettato gli argomenti di avvio.",
            () => runner.RunAsync(gm with { Conversation = new(first.Session, "argomenti senza diagnostica") }, default));
        await DiagnosticsChecks.ExpectFailureAsync<InvalidOperationException>("risposta JSON locale Codex non valida",
            "Codex ha terminato senza una risposta JSON valida. Riprova il messaggio.",
            () => runner.RunAsync(author with { Context = "risposta JSON non valida" }, default));
        await DiagnosticsChecks.ExpectFailureAsync<InvalidOperationException>("risposta Codex con sessione duplicata",
            "Codex ha terminato senza una risposta JSON valida. Riprova il messaggio.",
            () => runner.RunAsync(gm with { Context = "sessione duplicata" }, default));
        await DiagnosticsChecks.ExpectFailureAsync<InvalidOperationException>("evento Codex con Unicode non valido",
            "Codex ha terminato senza una risposta JSON valida. Riprova il messaggio.",
            () => runner.RunAsync(gm with { Context = "evento malformato" }, default));
        await DiagnosticsChecks.ExpectFailureAsync<InvalidDataException>("identificatore Codex inatteso",
            "Impossibile identificare la sessione del Game Master.",
            () => runner.RunAsync(gm with { Conversation = new(first.Session, "sessione differente") }, default));
        await DiagnosticsChecks.ExpectFailureAsync<InvalidOperationException>("risposta testuale Codex vuota",
            "Codex ha terminato senza una risposta. Riprova il messaggio.",
            () => runner.RunAsync(request with { Context = "risposta vuota" }, default));
        await DiagnosticsChecks.ExpectFailureAsync<TimeoutException>("scadenza Codex",
            "Codex ha superato il limite di 1 secondo.",
            () => CodexAgentRunner.RunAsync(profile with { TimeoutSeconds = 1 }, request with { Context = "attendi" }, default));
        var marker = Path.Combine(workspace, ".in-attesa");
        File.Delete(marker);
        using var cancel = new CancellationTokenSource();
        var pending = runner.RunAsync(request with { Context = "attendi" }, cancel.Token);
        for (int i = 0; i < 500 && !File.Exists(marker) && !pending.IsCompleted; i++) await Task.Delay(10);
        await cancel.CancelAsync();
        try
        {
            await pending;
            throw new InvalidDataException("Il sottoprocesso non ha rispettato l’annullamento.");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        // The fake process holds this file exclusively until it has actually exited.
        using var released = File.Open(marker, FileMode.Open, FileAccess.Read, FileShare.None);
    }
}
