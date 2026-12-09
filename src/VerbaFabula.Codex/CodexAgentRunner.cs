using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using VerbaFabula.Core;

namespace VerbaFabula.Codex;

public sealed class CodexAgentRunner(string configPath) : IAgentRunner
{
    private const string Provider = "codex";
    private static readonly UTF8Encoding Utf8 = new(false);
    private readonly string _configPath = Path.GetFullPath(configPath);

    public async Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var options = CodexOptions.Load(_configPath);
        var work = Directory.CreateTempSubdirectory("verbafabula-");
        try
        {
            var schema = Path.Combine(work.FullName, "schema.json");
            var instructions = Path.Combine(work.FullName, "ruolo.txt");
            var response = Path.Combine(work.FullName, "risposta.json");
            await File.WriteAllTextAsync(schema, request.OutputSchema, Utf8, ct).ConfigureAwait(false);
            await File.WriteAllTextAsync(instructions, request.Instructions, Utf8, ct).ConfigureAwait(false);

            var previous = request.Conversation?.Previous;
            Guid? resume = previous?.Provider == Provider && Guid.TryParseExact(previous.Id, "D", out var id) ? id : null;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
            try
            {
                Task<string?> InvokeAsync(Guid? session)
                {
                    var start = BuildStartInfo(work.FullName, options, request, instructions, schema, response, session);
                    var context = session.HasValue ? request.Conversation?.ResumeContext ?? request.Context : request.Context;
                    return ExecuteAsync(start, context, session, timeout.Token);
                }
                var events = await InvokeAsync(resume).ConfigureAwait(false);
                if (events is null)
                {
                    resume = null;
                    events = await InvokeAsync(null).ConfigureAwait(false);
                }
                var session = request.Conversation is null ? null : ReadSession(events!, resume);
                var result = await File.ReadAllTextAsync(response, Utf8, timeout.Token).ConfigureAwait(false);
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
                throw new InvalidOperationException("Codex ha terminato senza una risposta JSON valida. Riprova il messaggio.", e);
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

    private ProcessStartInfo BuildStartInfo(string work, CodexOptions options, AgentRequest request,
        string instructions, string schema, string response, Guid? resume)
    {
        var settings = options.Roles[request.Role];
        var executable = settings.Executable ?? options.Executable;
        if (executable.IndexOfAny(['/', '\\']) >= 0)
            executable = Path.GetFullPath(executable, Path.GetDirectoryName(_configPath)!);
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = work,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8
        };
        void Add(params string[] values)
        {
            foreach (var value in values)
                start.ArgumentList.Add(value);
        }

        Add("--no-daemon", "-a", "never", "exec");
        if (request.Conversation is null) Add("--ephemeral");
        Add("--ignore-user-config",
            "--skip-git-repo-check", "--cd", work, "--json", "--color", "never",
            "--output-schema", schema, "--output-last-message", response);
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
            var host = Environment.ProcessPath ?? throw new InvalidOperationException("Eseguibile del gioco non disponibile.");
            var serverArgs = new List<string>();
            if (Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                serverArgs.Add(Assembly.GetEntryAssembly()!.Location);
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
        using var process = new Process { StartInfo = start };
        try { process.Start(); }
        catch (Win32Exception error)
        {
            throw new InvalidOperationException($"Impossibile avviare {start.FileName}. Controlla il percorso dell’eseguibile in codex.settings.json.", error);
        }
        using var cancellation = ct.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
        });
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            try
            {
                await process.StandardInput.WriteAsync(context.AsMemory(), ct).ConfigureAwait(false);
                await process.StandardInput.FlushAsync(ct).ConfigureAwait(false);
            }
            catch (IOException) { /* An early CLI exit is diagnosed below using its exit code. */ }
            finally
            {
                try { process.StandardInput.Close(); } catch (IOException) { }
            }
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            // Drain both streams before disposing the process, including after cancellation.
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        }
        ct.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
        {
            var error = await stderr.ConfigureAwait(false);
            // Only a failed lookup of this exact ID is safe to retry as a new conversation.
            if (resume.HasValue && error.Split('\n').Any(line => line.StartsWith("Error: thread/resume:", StringComparison.Ordinal)
                && line.Contains($"no rollout found for thread id {resume:D}", StringComparison.OrdinalIgnoreCase)))
                return null;
            var diagnostic = (await stdout.ConfigureAwait(false)) + error;
            throw new InvalidOperationException(DescribeFailure(process.ExitCode, diagnostic));
        }
        return await stdout.ConfigureAwait(false);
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
