using System.Text.Json;
using System.Text.RegularExpressions;
using VerbaFabula.Core;

namespace VerbaFabula.Agents;

internal static class AntigravityAgentRunner
{
    internal static async Task<AgentResult> RunAsync(CliProfile profile, AgentRequest request, CancellationToken ct,
        PermissionProbe? probe = null)
    {
        ct.ThrowIfCancellationRequested();
        var work = Directory.CreateTempSubdirectory("verbafabula-agy-");
        string? definitionPath = null;
        var createdDirectories = new Stack<string>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(profile.TimeoutSeconds));
        try
        {
            var token = timeout.Token;
            var options = profile.Roles[request.Role];
            var roleName = "verbafabula-" + request.Role.ToString().ToLowerInvariant();
            var hasWorkspace = request.WorkspacePath is not null;
            var workspace = hasWorkspace ? Path.GetFullPath(request.WorkspacePath!) : work.CreateSubdirectory("workspace").FullName;
            var canWrite = hasWorkspace && request.Role is AgentRole.GameMaster or AgentRole.WikiCurator;
            string? schema = null;
            if (request.OutputSchema is { } outputSchema)
            {
                schema = Path.Combine(work.FullName, "schema.json");
                await File.WriteAllTextAsync(schema, outputSchema, token);
            }
            var tools = hasWorkspace ? "finish, read_file" : "finish";
            if (canWrite)
                tools += ", write_file, edit_file";
            var fileInstructions = hasWorkspace
                ? $"Per gli strumenti sui file usa percorsi assoluti a partire da `{workspace.Replace('\\', '/')}`."
                : "";
            var definition = $"""
                ---
                name: {roleName}
                description: Ruolo narrativo di VerbaFabula
                mainAgent: true
                subagent: false
                tools: [{tools}]
                commandExecutionPolicy: off
                inheritCustomizations: false
                inheritMcp: false
                excludeDefaultComponents: true
                ---
                Segui le istruzioni del ruolo fornite all’inizio della richiesta corrente.
                {fileInstructions}
                """;
            // The CLI discovers custom agents in the working directory. Deny model access to this definition.
            var customizations = Path.Combine(workspace, ".agents");
            var definitions = Path.Combine(customizations, "agents");
            foreach (var directory in new[] { customizations, definitions })
            {
                if (Directory.Exists(directory)) continue;
                Directory.CreateDirectory(directory);
                createdDirectories.Push(directory);
            }
            var path = Path.Combine(definitions, roleName + ".md");
            await using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            {
                definitionPath = path;
                await using var writer = new StreamWriter(stream);
                await writer.WriteAsync(definition.AsMemory(), token);
            }

            var deny = new List<string>
            {
                "command(*)", "read_url(*)", "execute_url(*)",
                $"read_file({customizations})", $"read_file({work.FullName})"
            };
            if (canWrite)
            {
                foreach (var source in new[] { "ambientazione", "fonti" })
                    deny.Add($"write_file({Path.Combine(workspace, source)})");
            }
            else
            {
                deny.Add("write_file(*)");
            }
            var settings = new
            {
                agentMode = "", toolPermission = "request-review", allowNonWorkspaceAccess = false,
                trustedWorkspaces = new[] { workspace },
                permissions = new
                {
                    allow = canWrite ? new[] { $"write_file({Path.Combine(workspace, "wiki")})" } : [],
                    ask = Array.Empty<string>(),
                    deny
                }
            };
            var conversation = CliSession.Conversation(request);
            // A standalone availability check needs the terminal status even for a plain-text answer.
            var jsonResponse = schema != null || !hasWorkspace;
            var resume = CliSession.Resume(CliProvider.Antigravity, conversation?.Previous, workspace, request.Role);
            async Task<CliOutput> InvokeAsync(Guid? session)
            {
                var start = CliProcess.StartInfo(profile.Executable, workspace);
                // The CLI can implicitly read its system temp directory, including sibling
                // workspaces when the game runs in a temporary location.
                start.Environment["TEMP"] = work.FullName;
                start.Environment["TMP"] = work.FullName;
                foreach (var arg in new[] { "--agent", roleName, "--settings", JsonSerializer.Serialize(settings),
                    "--disable-slash-commands", "--output-format", probe is not null ? "stream-json" : jsonResponse ? "json" : "text" })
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
                // Supply current instructions even when the CLI resumes a conversation with saved instructions.
                var prompt = $"Istruzioni del ruolo per questa richiesta\n\n{request.Instructions}\n\nContesto della richiesta\n\n{context}";
                return await CliProcess.RunAsync(CliProvider.Antigravity, start, prompt, token);
            }

            var unchanged = resume.HasValue ? CliSession.CaptureWikiCheck(workspace, request.Role) : null;
            var result = await InvokeAsync(resume);
            if (resume.HasValue && result.ExitCode != 0 && IsMissingSession(result, resume.Value))
            {
                if (result.ExitCode == InvalidArgumentsExitCode || unchanged?.Invoke() != true)
                    throw new AppException(CliDiagnostics.Failure(CliProvider.Antigravity,
                        new(CliFailure.Unknown, result.ExitCode)));
                resume = null;
                result = await InvokeAsync(null);
            }
            if (result.ExitCode != 0)
                throw new AppException(DescribeFailure(result, jsonResponse));
            if (probe is not null)
            {
                var terminal = AntigravityPermissionProbe.ReadResult(result.Output, workspace, canWrite, probe);
                result = result with { Output = terminal.GetRawText() };
                if (schema is null)
                {
                    if (PermissionProbe.Field(terminal, "status") != "SUCCESS")
                        throw new AppException(DescribeFailure(result, structuredOutput: true));
                    return new AgentResult(PermissionProbe.Field(terminal, "response") ?? "");
                }
            }
            if (!jsonResponse)
            {
                var text = result.Output;
                if (string.IsNullOrWhiteSpace(text))
                    throw new AppException(new("agents.responseMissing", ("provider", "Antigravity")));
                // Text mode prints the response followed by one line ending.
                if (text.EndsWith("\r\n", StringComparison.Ordinal)) text = text[..^2];
                else if (text.EndsWith('\n')) text = text[..^1];
                return new AgentResult(text);
            }
            using var json = CliOutput.ParseJson(result.Output);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new JsonException();
            if (CliOutput.ReadString(root.GetProperty("status")) != "SUCCESS")
                throw new AppException(DescribeFailure(result, structuredOutput: true));
            if (schema is null)
            {
                var text = CliOutput.ReadString(root.GetProperty("response"));
                if (string.IsNullOrWhiteSpace(text))
                    throw new AppException(new("agents.responseMissing", ("provider", "Antigravity")));
                return new AgentResult(text);
            }
            var response = root.GetProperty("structured_output");
            if (response.ValueKind != JsonValueKind.Object) throw new JsonException();
            AgentSession? next = null;
            if (conversation is not null)
            {
                var sessionId = root.GetProperty("conversation_id");
                if (!Guid.TryParseExact(CliOutput.ReadString(sessionId), "D", out var nextId) || resume.HasValue && nextId != resume)
                    throw new JsonException();
                next = CliSession.Create(CliProvider.Antigravity, nextId, workspace, request.Role);
            }
            return new(response.GetRawText(), next);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AppException(CliDiagnostics.Timeout(CliProvider.Antigravity, profile.TimeoutSeconds));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException)
        {
            throw new AppException(new("agents.responseInvalid", ("provider", "Antigravity")), e);
        }
        finally
        {
            if (definitionPath is not null)
                TryCleanup(() => File.Delete(definitionPath));
            foreach (var directory in createdDirectories)
                TryCleanup(() => Directory.Delete(directory));
            TryCleanup(() => work.Delete(recursive: true));
        }
    }

    private static void TryCleanup(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private const string ErrorPrefix = "AGY_ERROR:";
    // Verified for headless requests only. The models command has different exit semantics.
    private const int InvalidArgumentsExitCode = 2;

    private static bool IsMissingSession(CliOutput result, Guid id)
    {
        var errors = result.Error.Split(["\r\n", "\n"], StringSplitOptions.None)
            .Where(line => line.StartsWith("error:", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith(ErrorPrefix, StringComparison.Ordinal));
        return errors.SequenceEqual([$"error: conversation \"{id:D}\" not found"]) &&
            ReadTerminalStatus(result.Output) is null;
    }

    internal static AppMessage DescribeFailure(CliOutput result, bool structuredOutput)
    {
        CliFailure kind;
        try { kind = ReadFailure(result, structuredOutput); }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { kind = CliFailure.Unknown; }
        if (kind == CliFailure.Authentication)
            return new("agents.antigravityAuthentication", ("provider", "Antigravity"));
        int? reference = kind == CliFailure.Unknown && result.ExitCode != 0 ? result.ExitCode : null;
        return CliDiagnostics.Failure(CliProvider.Antigravity, new(kind, reference));
    }

    private static CliFailure ReadFailure(CliOutput result, bool structuredOutput)
    {
        CliFailure? failure = structuredOutput ? ReadTerminalStatus(result.Output) : null;
        if (result.ExitCode == InvalidArgumentsExitCode)
            failure = Combine(failure, CliFailure.InvalidArguments);
        using var lines = new StringReader(result.Error);
        while (lines.ReadLine() is { } line)
        {
            if (!line.StartsWith(ErrorPrefix, StringComparison.Ordinal)) continue;
            using var error = CliOutput.ParseJson(line[ErrorPrefix.Length..]);
            failure = Combine(failure, ReadError(error.RootElement));
            if (failure == CliFailure.Unknown) return CliFailure.Unknown;
        }
        return failure ?? CliFailure.Unknown;
    }

    // Only an absent envelope or a generic error leaves the cause open.
    private static CliFailure? ReadTerminalStatus(string output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        try
        {
            using var envelope = CliOutput.ParseJson(output);
            var root = envelope.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("status", out var status) ||
                status.ValueKind != JsonValueKind.String) return CliFailure.Unknown;
            if (status.ValueEquals("ERROR") || status.ValueEquals("FAILED") || status.ValueEquals("FAILURE")) return null;
            if (status.ValueEquals("CANCELED")) return CliFailure.Canceled;
            if (status.ValueEquals("INTERRUPTED")) return CliFailure.Interrupted;
            return CliFailure.Unknown;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return CliFailure.Unknown; }
    }

    private static CliFailure ReadError(JsonElement error)
    {
        if (error.ValueKind != JsonValueKind.Object) return CliFailure.Unknown;
        CliFailure? named = null;
        if (error.TryGetProperty("status", out var status))
        {
            if (status.ValueKind != JsonValueKind.String) return CliFailure.Unknown;
            if (status.ValueEquals("UNAUTHENTICATED")) named = CliFailure.Authentication;
            else if (status.ValueEquals("RESOURCE_EXHAUSTED")) named = CliFailure.Resources;
            else return CliFailure.Unknown;
        }
        var hasKind = error.TryGetProperty("code_kind", out var kind);
        var hasCode = error.TryGetProperty("error_code", out var code);
        if (!hasKind && !hasCode) return named ?? CliFailure.Unknown;
        if (kind.ValueKind != JsonValueKind.String || code.ValueKind != JsonValueKind.Number ||
            !code.TryGetInt32(out var number)) return CliFailure.Unknown;
        var numeric = number switch
        {
            401 when kind.ValueEquals("http") => CliFailure.Authentication,
            429 when kind.ValueEquals("http") => CliFailure.RequestLimit,
            16 when kind.ValueEquals("grpc") => CliFailure.Authentication,
            8 when kind.ValueEquals("grpc") => CliFailure.Resources,
            _ => CliFailure.Unknown
        };
        return Combine(named, numeric);
    }

    private static CliFailure Combine(CliFailure? previous, CliFailure current) => (previous, current) switch
    {
        (CliFailure.Resources, CliFailure.RequestLimit) or (CliFailure.RequestLimit, CliFailure.Resources) => CliFailure.RequestLimit,
        _ => previous is null || previous == current ? current : CliFailure.Unknown
    };

    internal static Task<IReadOnlyList<CliModel>> ReadModelsAsync(string executable, CancellationToken ct)
    {
        string[] levels = [];
        return ModelCatalog.ReadAsync(CliProvider.Antigravity, executable, ["models"],
            output => ParseModels(output, levels), ct, prepare: async (folder, token) =>
            {
                var start = CliProcess.StartInfo(executable, folder);
                start.ArgumentList.Add("--help");
                var help = await CliProcess.RunAsync(CliProvider.Antigravity, start, "", token).ConfigureAwait(false);
                // agy 1.6 writes help to stderr. If the option format changes, keep the full model IDs.
                if (help.ExitCode != 0) return;
                var match = Regex.Match(help.Output + "\n" + help.Error,
                    @"(?m)^[ \t]*--effort[ \t]+[^\r\n]*\(([a-zA-Z0-9_-]+(?:\|[a-zA-Z0-9_-]+)+)\)[ \t]*\r?$");
                if (match.Success) levels = match.Groups[1].Value.Split('|').Distinct().ToArray();
            });
    }

    private static List<CliModel> ParseModels(string output, string[] levels)
    {
        var models = new Dictionary<string, CliModel>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Trim().Split('\t', 2, StringSplitOptions.TrimEntries);
            if (fields.Length != 2 || fields.Any(string.IsNullOrWhiteSpace)) continue;
            var id = fields[0];
            var name = fields[1];
            var effort = levels.FirstOrDefault(level => id.EndsWith("-" + level, StringComparison.OrdinalIgnoreCase) &&
                name.EndsWith("(" + level + ")", StringComparison.OrdinalIgnoreCase));
            if (effort != null)
            {
                id = id[..^(effort.Length + 1)];
                name = name[..^(effort.Length + 2)].TrimEnd();
            }
            var supported = models.TryGetValue(id, out var existing) ? existing.Efforts : [];
            if (effort != null) supported = levels.Where(level => level == effort || supported.Contains(level)).ToArray();
            models[id] = new(id, name, supported);
        }
        return models.Values.ToList();
    }
}
