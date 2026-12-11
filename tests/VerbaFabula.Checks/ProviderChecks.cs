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
    private static readonly Guid Missing = Guid.Parse("3a910d87-d4c2-42de-be37-88e05d00842a");

    // The test executable doubles as the CLI subprocess to check its native workspace contract.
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
        if (resume == Missing.ToString("D"))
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

        string Config(string name) => args.Single(arg => arg.StartsWith(name + "=", StringComparison.Ordinal))[(name.Length + 1)..];
        var workspace = Directory.GetCurrentDirectory();
        var instructionPath = JsonSerializer.Deserialize<string>(Config("model_instructions_file"))!;
        var outputPath = Option("--output-last-message");
        var runnerFiles = Path.GetDirectoryName(outputPath)!;
        var role = Enum.Parse<AgentRole>(File.ReadAllText(instructionPath));
        bool canWrite = role is AgentRole.GameMaster or AgentRole.WikiCurator;
        bool hasSchema = role != AgentRole.Advisor;
        var wiki = Path.Combine(workspace, "wiki");
        var readPermission = "\":minimal\"=\"read\", " + JsonSerializer.Serialize(workspace) + "=\"read\"";
        var writePermission = canWrite ? ", " + JsonSerializer.Serialize(wiki) + "=\"write\"" : "";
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
            context != (resume == null ? Context : ResumeContext) || args.Contains(context) ||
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
            .ToDictionary(role => role, _ => new RoleOptions("modello-di-prova", "high")));
        settings.Save(new(CliProvider.Codex, profile, profile));
        var runner = new ConfiguredAgentRunner(settings);
        var workspace = Path.Combine(root, "vista di prova");
        var wiki = Directory.CreateDirectory(Path.Combine(workspace, "wiki", "pubblica")).FullName;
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
        var missing = gm with { Conversation = new(CliSession.Create(CliProvider.Codex, Missing, workspace), ResumeContext) };
        var recovered = await runner.RunAsync(missing, default);
        var recoveredId = CliSession.Resume(CliProvider.Codex, recovered.Session, workspace);
        if (recoveredId is null || recoveredId == Missing)
            throw new InvalidDataException("Sessione mancante non sostituita.");
        var foreign = gm with { Conversation = new(CliSession.Create(CliProvider.Antigravity, firstId.Value, workspace), ResumeContext) };
        if ((await runner.RunAsync(foreign, default)).Session == first.Session)
            throw new InvalidDataException("Ripresa la sessione di un altro provider.");
        try
        {
            await runner.RunAsync(gm with { Conversation = new(first.Session, "errore") }, default);
            throw new InvalidDataException("Accettato un sottoprocesso terminato con un errore.");
        }
        catch (InvalidOperationException e) when (e.Message.Contains("codice 7") && !e.Message.Contains("Segreto")) { }
        using var cancel = new CancellationTokenSource(300);
        try
        {
            await runner.RunAsync(request with { Context = "attendi" }, cancel.Token);
            throw new InvalidDataException("Il sottoprocesso non ha rispettato l’annullamento.");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
    }
}
