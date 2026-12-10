using System.Text.Json;
using VerbaFabula.Core;

namespace VerbaFabula.Codex;

internal static class AntigravityAgentRunner
{
    internal const string WorkspaceVariable = "VERBAFABULA_CAMPAIGN_VIEW";
    internal static string ResolveExecutable(string executable)
    {
        if (!executable.Equals("agy.exe", StringComparison.OrdinalIgnoreCase)) return executable;
        if ((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Any(dir => File.Exists(Path.Combine(dir.Trim('"'), executable)))) return executable;
        var bundled = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "bin", executable);
        return File.Exists(bundled) ? bundled : executable;
    }

    internal static async Task<AgentResult> RunAsync(CliProfile profile, AgentRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var work = Directory.CreateTempSubdirectory("verbafabula-agy-");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(profile.TimeoutSeconds));
        try
        {
            var token = timeout.Token;
            var options = profile.Roles[request.Role];
            var roleName = "verbafabula-" + request.Role.ToString().ToLowerInvariant();
            var agents = work.CreateSubdirectory(".agents");
            string? schema = null;
            if (request.OutputSchema is { } outputSchema)
            {
                schema = Path.Combine(work.FullName, "schema.json");
                await File.WriteAllTextAsync(schema, outputSchema, token);
            }
            // A resumed conversation may retain the server command from its first turn.
            // Resolve the detached view from this process's environment on every launch.
            var (host, arguments) = CliProcess.CampaignServer();
            arguments.AddRange(["--campaign-files-current", request.Role.ToString()]);
            var hasWorkspace = request.WorkspacePath != null;
            var servers = hasWorkspace ? JsonSerializer.Serialize(new[] { new { name = "campagna", command = host, args = arguments } }) : "[]";
            var definition = $"""
                ---
                name: {roleName}
                description: Ruolo narrativo di VerbaFabula
                mainAgent: true
                subagent: false
                tools: [finish]
                commandExecutionPolicy: off
                inheritCustomizations: false
                inheritMcp: false
                mcpServers: {servers}
                ---
                {request.Instructions}
                """;
            await File.WriteAllTextAsync(Path.Combine(agents.CreateSubdirectory("agents").FullName, roleName + ".md"), definition, token);
            var settings = new
            {
                agentMode = "", toolPermission = "request-review", allowNonWorkspaceAccess = false,
                trustedWorkspaces = new[] { work.FullName },
                permissions = new
                {
                    allow = hasWorkspace ? new[] { "mcp(campagna/*)" } : [],
                    deny = new[] { "command(*)", "read_file(*)", "write_file(*)", "read_url(*)", "execute_url(*)" }
                }
            };
            var conversation = schema is null ? null : request.Conversation;
            var previous = conversation?.Previous;
            Guid? resume = previous?.Provider == "antigravity" && Guid.TryParseExact(previous.Id, "D", out var id) ? id : null;
            async Task<CliOutput> InvokeAsync(Guid? session)
            {
                var start = CliProcess.StartInfo(ResolveExecutable(profile.Executable), work.FullName);
                if (hasWorkspace) start.Environment[WorkspaceVariable] = Path.GetFullPath(request.WorkspacePath!);
                else start.Environment.Remove(WorkspaceVariable);
                foreach (var arg in new[] { "--agent", roleName, "--settings", JsonSerializer.Serialize(settings),
                    "--disable-slash-commands", "--output-format", schema is null ? "text" : "json" })
                    start.ArgumentList.Add(arg);
                void Option(string flag, string? value)
                {
                    if (string.IsNullOrWhiteSpace(value)) return;
                    start.ArgumentList.Add(flag);
                    start.ArgumentList.Add(value);
                }
                Option("--json-schema", schema);
                Option("--model", options.Model);
                Option("--effort", options.ReasoningEffort);
                Option("--conversation", session?.ToString("D"));
                // Redirected stdin selects headless mode. --print would take its prompt from argv instead.
                var context = session.HasValue ? conversation?.ResumeContext ?? request.Context : request.Context;
                return await CliProcess.RunAsync(start, context, token);
            }

            var result = await InvokeAsync(resume);
            if (resume.HasValue && result.ExitCode != 0 && result.Error.Split('\n').Any(line =>
                line.Trim().Equals($"error: conversation \"{resume:D}\" not found", StringComparison.OrdinalIgnoreCase)))
            {
                resume = null;
                result = await InvokeAsync(null);
            }
            if (result.ExitCode != 0) throw Failure(result);
            if (schema is null)
            {
                var text = result.Output;
                if (string.IsNullOrWhiteSpace(text))
                    throw new InvalidDataException("Antigravity ha terminato senza una risposta. Riprova il messaggio.");
                // Text mode prints the response followed by one line ending.
                if (text.EndsWith("\r\n", StringComparison.Ordinal)) text = text[..^2];
                else if (text.EndsWith('\n')) text = text[..^1];
                return new AgentResult(text);
            }
            using var json = JsonDocument.Parse(result.Output);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.GetProperty("status").ValueKind != JsonValueKind.String)
                throw new JsonException();
            if (root.GetProperty("status").GetString() != "SUCCESS") throw Failure(result);
            var response = root.GetProperty("structured_output");
            if (response.ValueKind != JsonValueKind.Object) throw new JsonException();
            AgentSession? next = null;
            if (conversation is not null)
            {
                var sessionId = root.GetProperty("conversation_id");
                if (sessionId.ValueKind != JsonValueKind.String || !sessionId.TryGetGuid(out var nextId) || resume.HasValue && nextId != resume)
                    throw new JsonException();
                next = new("antigravity", nextId.ToString("D"));
            }
            return new(response.GetRawText(), next);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"Antigravity ha superato il limite di {profile.TimeoutSeconds} secondi.");
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException)
        {
            throw new InvalidDataException("Antigravity ha restituito una risposta di gioco non valida.", e);
        }
        finally
        {
            try { work.Delete(recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static Exception Failure(CliOutput result)
    {
        var detail = result.Error + result.Output;
        bool Has(string value) => detail.Contains(value, StringComparison.OrdinalIgnoreCase);
        if (Has("flag needs an argument") || Has("flag provided but not defined"))
            return new InvalidOperationException("La CLI Antigravity ha rifiutato le opzioni richieste. Verifica la versione di agy.");
        if (Has("authentication") || Has("not logged") || Has("sign in") || Has("login") || Has("401"))
            return new InvalidOperationException("Antigravity richiede l’accesso. Avvia agy nel terminale, accedi e riprova.");
        if (Has("quota exceeded") || Has("resource_exhausted") || Has("429") || Has("rate limit"))
            return new InvalidOperationException("Antigravity ha raggiunto il limite di utilizzo. Riprova più tardi.");
        if (Has("model") || Has("effort"))
            return new InvalidOperationException("Antigravity ha rifiutato il modello o il livello di ragionamento. Controlla le Impostazioni IA.");
        return new InvalidOperationException($"Antigravity non ha completato la richiesta (codice {result.ExitCode}). Verifica l’accesso con agy e le Impostazioni IA.");
    }
}
