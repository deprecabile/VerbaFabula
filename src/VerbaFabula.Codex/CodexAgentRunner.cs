using System.Diagnostics;
using System.Text;
using System.Text.Json;
using VerbaFabula.Core;

namespace VerbaFabula.Codex;

public sealed class CodexAgentRunner(string configPath) : IAgentRunner
{
    private const string Provider = "codex";
    private static readonly UTF8Encoding Utf8 = new(false);
    private readonly string _configPath = Path.GetFullPath(configPath);

    public Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct) =>
        RunAsync(CliProfile.LoadLegacy(_configPath), request, ct);

    internal static async Task<AgentResult> RunAsync(CliProfile options, AgentRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var work = Directory.CreateTempSubdirectory("verbafabula-");
        try
        {
            string? schema = null;
            if (request.OutputSchema is { } outputSchema)
            {
                schema = Path.Combine(work.FullName, "schema.json");
                await File.WriteAllTextAsync(schema, outputSchema, Utf8, ct).ConfigureAwait(false);
            }
            var instructions = Path.Combine(work.FullName, "ruolo.txt");
            var response = Path.Combine(work.FullName, schema is null ? "risposta.txt" : "risposta.json");
            await File.WriteAllTextAsync(instructions, request.Instructions, Utf8, ct).ConfigureAwait(false);

            var conversation = schema is null ? null : request.Conversation;
            var previous = conversation?.Previous;
            Guid? resume = previous?.Provider == Provider && Guid.TryParseExact(previous.Id, "D", out var id) ? id : null;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
            try
            {
                Task<string?> InvokeAsync(Guid? session)
                {
                    var start = BuildStartInfo(work.FullName, options, request, instructions, schema, response, session);
                    var context = session.HasValue ? conversation?.ResumeContext ?? request.Context : request.Context;
                    return ExecuteAsync(start, context, session, timeout.Token);
                }
                var events = await InvokeAsync(resume).ConfigureAwait(false);
                if (events is null)
                {
                    resume = null;
                    events = await InvokeAsync(null).ConfigureAwait(false);
                }
                var session = conversation is null ? null : ReadSession(events!, resume);
                var result = await File.ReadAllTextAsync(response, Utf8, timeout.Token).ConfigureAwait(false);
                if (schema is null)
                {
                    if (string.IsNullOrWhiteSpace(result))
                        throw new InvalidOperationException("Codex ha terminato senza una risposta. Riprova il messaggio.");
                    return new AgentResult(result);
                }
                using var document = JsonDocument.Parse(result);
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    throw new JsonException();
                return new AgentResult(result, session);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException($"Codex ha superato il limite di {options.TimeoutSeconds} secondi. Puoi riprovare o modificare timeoutSeconds nella configurazione.");
            }
            catch (Exception e) when (e is FileNotFoundException or JsonException)
            {
                var message = schema is null
                    ? "Codex ha terminato senza una risposta. Riprova il messaggio."
                    : "Codex ha terminato senza una risposta JSON valida. Riprova il messaggio.";
                throw new InvalidOperationException(message, e);
            }
        }
        finally
        {
            // Only this invocation's fresh, private temporary directory is owned by the runner.
            try { work.Delete(recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static AgentSession ReadSession(string events, Guid? expected)
    {
        using var lines = new StringReader(events);
        while (lines.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var json = JsonDocument.Parse(line);
            var root = json.RootElement;
            if (!root.TryGetProperty("type", out var type) || type.GetString() != "thread.started") continue;
            if (root.TryGetProperty("thread_id", out var value) && value.TryGetGuid(out var id) &&
                (!expected.HasValue || expected.Value == id))
                return new AgentSession(Provider, id.ToString("D"));
            break;
        }
        throw new InvalidDataException("Impossibile identificare la sessione del Game Master.");
    }

    private static ProcessStartInfo BuildStartInfo(string work, CliProfile options, AgentRequest request,
        string instructions, string? schema, string response, Guid? resume)
    {
        var settings = options.Roles[request.Role];
        var start = CliProcess.StartInfo(options.Executable, work);
        void Add(params string[] values)
        {
            foreach (var value in values)
                start.ArgumentList.Add(value);
        }

        Add("--no-daemon", "-a", "never", "exec");
        if (schema is null || request.Conversation is null) Add("--ephemeral");
        Add("--ignore-user-config",
            "--skip-git-repo-check", "--cd", work, "--json", "--color", "never",
            "--output-last-message", response);
        if (schema is not null) Add("--output-schema", schema);
        // The CLI's own files live here. Campaign tools use a separate role-filtered
        // directory and launch afresh for this invocation, including after resume.
        Add("-c", "default_permissions=\"verbafabula\"", "-c", "permissions.verbafabula.filesystem={\":workspace_roots\"=\"read\"}",
            "-c", "permissions.verbafabula.network.enabled=false", "-c", "project_doc_max_bytes=0",
            "-c", "web_search=\"disabled\"", "-c", "memories.use_memories=false",
            "-c", "model_instructions_file=" + JsonSerializer.Serialize(instructions));
        foreach (var feature in new[] { "shell_tool", "unified_exec", "view_image", "apps", "plugins", "hooks",
                     "browser_use", "computer_use", "in_app_browser", "multi_agent", "multi_agent_v2", "image_generation", "code_mode" })
            Add("--disable", feature);
        Add("--enable", "skip_host_skill_discovery");
        if (request.WorkspacePath is { } view)
        {
            var (host, serverArgs) = CliProcess.CampaignServer();
            serverArgs.AddRange(["--campaign-files", Path.GetFullPath(view), request.Role.ToString()]);
            Add("-c", "mcp_servers.campagna.command=" + JsonSerializer.Serialize(host),
                "-c", "mcp_servers.campagna.args=" + JsonSerializer.Serialize(serverArgs),
                "-c", "mcp_servers.campagna.required=true",
                "-c", "mcp_servers.campagna.default_tools_approval_mode=\"approve\"");
        }
        if (!string.IsNullOrWhiteSpace(settings.Model))
            Add("--model", settings.Model);
        if (!string.IsNullOrWhiteSpace(settings.ReasoningEffort))
            Add("-c", "model_reasoning_effort=" + JsonSerializer.Serialize(settings.ReasoningEffort));
        if (resume.HasValue) Add("resume", resume.Value.ToString("D"));
        Add("-");
        return start;
    }

    private static async Task<string?> ExecuteAsync(ProcessStartInfo start, string context, Guid? resume, CancellationToken ct)
    {
        var result = await CliProcess.RunAsync(start, context, ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            var error = result.Error;
            // Only a failed lookup of this exact ID is safe to retry as a new conversation.
            if (resume.HasValue && error.Split('\n').Any(line => line.StartsWith("Error: thread/resume:", StringComparison.Ordinal)
                && line.Contains($"no rollout found for thread id {resume:D}", StringComparison.OrdinalIgnoreCase)))
                return null;
            var diagnostic = result.Output + error;
            throw new InvalidOperationException(DescribeFailure(result.ExitCode, diagnostic));
        }
        return result.Output;
    }

    private static string DescribeFailure(int exitCode, string diagnostic)
    {
        // CLI output can contain the complete private prompt; expose only known diagnostic categories.
        bool Has(string value) => diagnostic.Contains(value, StringComparison.OrdinalIgnoreCase);
        if (Has("401") || Has("unauthorized") || Has("not logged in") || Has("authentication required"))
            return "Codex richiede l’accesso. Esegui codex login e riprova.";
        if (Has("429") || Has("usage limit") || Has("rate limit"))
            return "Codex ha raggiunto il limite di utilizzo. Riprova più tardi.";
        if (Has("stream disconnected") || Has("error sending request") || Has("connection refused"))
            return "Codex non riesce a raggiungere il servizio. Verifica la connessione e riprova.";
        if (Has("invalid schema") || Has("response_format"))
            return "Il servizio Codex ha rifiutato lo schema della risposta di gioco.";
        if (Has("unexpected argument") || Has("unknown feature"))
            return "La CLI Codex installata non supporta le opzioni richieste. Controlla la versione di codex.exe.";
        return $"Codex si è interrotto (codice {exitCode}). Verifica l’accesso con codex login status e le impostazioni del modello.";
    }
}
