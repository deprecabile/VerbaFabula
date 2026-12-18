using System.Text;
using System.Text.Json;
using VerbaFabula.Core;
using static ProviderScenarios;

internal static class ProviderCli
{
    private static string MissingLine(string id) =>
        $"Error: thread/resume: thread/resume failed: no rollout found for thread id {id} (code -32600)";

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
        bool translator = role == AgentRole.Translator;
        bool hasSchema = role != AgentRole.Advisor;
        var wiki = Path.Combine(workspace, "wiki");
        var readPermission = "\":minimal\"=\"read\", " + JsonSerializer.Serialize(workspace) + "=\"read\"";
        var writePermission = canWrite ? ", " + JsonSerializer.Serialize(wiki) + "=\"write\"" : "";
        var expectedContext = translator ? context == TranslationScenarios.Context :
            resume is not null ? context == ResumeContext : context is Context or CheckRecovery;
        var expectedSchema = translator ? TranslationScenarios.Schema : Schema;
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
                File.ReadAllText(Option("--output-schema")) != expectedSchema : args.Contains("--output-schema")))
            throw new InvalidOperationException("Contratto del sottoprocesso non rispettato.");

        if (translator)
        {
            if (Directory.Exists(wiki) || File.Exists(Path.Combine(workspace, "note.rtf")))
                throw new InvalidDataException("Traduttore fuori dalla vista isolata.");
            TranslationScenarios.CheckRequest(workspace, context);
            await File.WriteAllTextAsync(outputPath, TranslationScenarios.Response);
            return true;
        }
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
}
