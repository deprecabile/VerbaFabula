using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using VerbaFabula.Core;

namespace VerbaFabula.Agents;

internal static class ClaudeCodeAgentRunner
{
    private const CliProvider Provider = CliProvider.ClaudeCode;
    private static readonly Version MinimumVersion = new(2, 1, 352);

    internal static async Task<AgentResult> RunAsync(CliProfile profile, AgentRequest request, CancellationToken ct,
        PermissionProbe? probe = null)
    {
        ct.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(profile.TimeoutSeconds));
        var token = timeout.Token;
        var work = Directory.CreateTempSubdirectory("verbafabula-claude-");
        try
        {
            var workspace = request.WorkspacePath is { } path ? Path.GetFullPath(path) :
                work.CreateSubdirectory("vista").FullName;
            var canWrite = request.WorkspacePath != null && request.Role is (AgentRole.GameMaster or AgentRole.WikiCurator);
            var conversation = request.Role == AgentRole.GameMaster && request.OutputSchema != null
                ? request.Conversation : null;
            var resume = CliSession.Resume(Provider, conversation?.Previous, workspace);
            var role = profile.Roles[request.Role];
            if (role.Model?.StartsWith('-') == true || role.ReasoningEffort?.StartsWith('-') == true)
                throw new AppException(CliDiagnostics.Failure(Provider, new(CliFailure.InvalidArguments)));
            await CheckAccessAsync(profile, workspace, token).ConfigureAwait(false);
            var instructions = Path.Combine(work.FullName, "ruolo.txt");
            await File.WriteAllTextAsync(instructions, request.Instructions, token).ConfigureAwait(false);

            Task<CliOutput> InvokeAsync(Guid? session)
            {
                var start = StartInfo(profile.Executable, workspace);
                var args = start.ArgumentList;
                void Option(string name, string? value)
                {
                    if (value == null) return;
                    args.Add(name);
                    args.Add(value);
                }
                args.Add("-p");
                Option("--permission-mode", "dontAsk");
                Option("--permission-prompts", "none");
                Option("--tools", request.WorkspacePath is null ? "" : canWrite ? "Read,Edit,Write" : "Read");
                // In Claude Code the Edit permission covers both Edit and Write.
                // A leading slash in a command-line rule is relative to the working directory.
                if (canWrite) Option("--allowedTools", "Edit(/wiki/**)");
                Option("--system-prompt-file", instructions);
                // The terminal result alone omits the reason for a usage rejection.
                Option("--output-format", "stream-json");
                args.Add("--verbose");
                Option("--json-schema", SchemaArgument(request));
                Option("--model", role.Model);
                Option("--effort", role.ReasoningEffort);
                if (conversation is null) args.Add("--no-session-persistence");
                Option("--resume", session?.ToString("D"));
                var context = session.HasValue ? conversation?.ResumeContext ?? request.Context : request.Context;
                return CliProcess.RunAsync(Provider, start, context, token);
            }

            var unchanged = resume.HasValue ? CliSession.CaptureWikiCheck(workspace) : null;
            var result = await InvokeAsync(resume).ConfigureAwait(false);
            // Verified with 2.1.352. Accept only the complete diagnostic on stderr and no other output.
            if (resume is { } id && result.ExitCode == 1 && string.IsNullOrWhiteSpace(result.Output) &&
                result.Error.TrimEnd('\r', '\n') == $"No conversation found with session ID: {id:D}" &&
                unchanged?.Invoke() == true)
            {
                resume = null;
                result = await InvokeAsync(null).ConfigureAwait(false);
            }
            var terminal = ClaudeCodeEvents.ReadResult(result, resume);
            if (probe != null)
                ClaudeCodePermissionProbe.ReadResult(result.Output, workspace, canWrite, probe);
            return ReadResponse(terminal, request.OutputSchema != null, conversation != null, resume, workspace,
                role.ResolvedModel);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AppException(CliDiagnostics.Timeout(Provider, profile.TimeoutSeconds));
        }
        catch (JsonException)
        {
            throw new AppException(new("agents.responseInvalidJson", ("provider", Provider.ToString())));
        }
        finally
        {
            try { work.Delete(recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    // Claude accepts the schema inline. Windows also counts the escaping of every
    // quote towards its command-line limit. Factor out repeated translation fields.
    private static string? SchemaArgument(AgentRequest request)
    {
        var schema = request.OutputSchema;
        if (request.Role != AgentRole.Translator || schema == null || schema.Length < 16_000)
            return schema;
        var root = JsonNode.Parse(schema);
        if (root?["properties"]?["documents"] is not JsonObject documents ||
            documents["properties"] is not JsonObject fields || documents["required"] is not JsonArray required ||
            documents["additionalProperties"]?.GetValue<bool>() != false || documents.ContainsKey("maxProperties") ||
            fields.Count != required.Count || !fields.Select(f => f.Key).SequenceEqual(required.Select(k => k?.GetValue<string>())))
            return schema;

        // All original keys are required, so the count bound still forbids extra keys.
        // Preserve the individual constraints on protected markers verbatim.
        var common = new JsonObject { ["type"] = "string", ["minLength"] = 1 };
        foreach (var field in fields.Where(f => JsonNode.DeepEquals(f.Value, common)).ToArray())
            fields.Remove(field.Key);
        documents["additionalProperties"] = common;
        documents["maxProperties"] = required.Count;
        return root.ToJsonString();
    }

    internal static ProcessStartInfo CleanStartInfo(string executable, string workspace)
    {
        var start = CliProcess.StartInfo(executable, workspace);
        // Avoid inherited routing, model overrides or IDE integrations. Keep the official CLI login on disk.
        foreach (var key in start.Environment.Keys.ToArray())
        {
            if (key.Equals("CLAUDE_CONFIG_DIR", StringComparison.OrdinalIgnoreCase))
            {
                if (!Path.IsPathFullyQualified(start.Environment[key] ?? ""))
                    throw new AppException(new("agents.claudeSubscriptionRequired"));
            }
            else if (key.StartsWith("ANTHROPIC_", StringComparison.OrdinalIgnoreCase) ||
                     key.StartsWith("CLAUDE_", StringComparison.OrdinalIgnoreCase))
                start.Environment.Remove(key);
        }
        return start;
    }

    internal static ProcessStartInfo StartInfo(string executable, string workspace)
    {
        var start = CleanStartInfo(executable, workspace);
        start.ArgumentList.Add("--restricted");
        start.ArgumentList.Add("--safe-mode");
        start.ArgumentList.Add("--strict-mcp-config");
        return start;
    }

    private static async Task CheckAccessAsync(CliProfile profile, string workspace, CancellationToken ct)
    {
        var version = await PermissionProbe.ReadVersionAsync(Provider, profile, workspace, ct).ConfigureAwait(false);
        if (!Version.TryParse(version, out var parsed) || parsed < MinimumVersion)
            throw new AppException(new("agents.claudeVersionUnsupported", ("version", MinimumVersion.ToString())));
        var start = StartInfo(profile.Executable, workspace);
        start.ArgumentList.Add("auth");
        start.ArgumentList.Add("status");
        start.ArgumentList.Add("--json");
        var status = await CliProcess.RunAsync(Provider, start, "", ct).ConfigureAwait(false);
        if (status.ExitCode == 1)
            throw new AppException(new("agents.claudeSubscriptionRequired"));
        if (status.ExitCode != 0)
            throw new AppException(CliDiagnostics.Failure(Provider, new(CliFailure.Unknown, status.ExitCode)));
        try
        {
            using var json = CliOutput.ParseJson(status.Output);
            var account = json.RootElement;
            if (account.ValueKind == JsonValueKind.Object &&
                account.TryGetProperty("loggedIn", out var login) && login.ValueKind == JsonValueKind.True)
            {
                var method = PermissionProbe.Field(account, "authMethod");
                var provider = PermissionProbe.Field(account, "apiProvider");
                if (method == "claude.ai" && provider == "firstParty" &&
                    PermissionProbe.Field(account, "subscriptionType") is "pro" or "max" or "ultra")
                    return;
                if (method == "api_key" || provider is "bedrock" or "vertex" or "foundry")
                    throw new AppException(new("agents.claudeSubscriptionRequired"));
            }
        }
        catch (JsonException) { /* An invalid status cannot establish subscription access. */ }
        throw new AppException(CliDiagnostics.Failure(Provider, new(CliFailure.Unknown)));
    }

    private static AgentResult ReadResponse(JsonElement root, bool structured, bool persistent, Guid? resume, string workspace,
        string? selectedModel)
    {
        if (PermissionProbe.Field(root, "type") != "result" ||
            !root.TryGetProperty("is_error", out var error) || error.ValueKind != JsonValueKind.False ||
            PermissionProbe.Field(root, "subtype") != "success")
            throw new AppException(CliDiagnostics.Failure(Provider, new(CliFailure.Unknown)));

        if (root.TryGetProperty("modelUsage", out var usage) &&
            (usage.ValueKind != JsonValueKind.Object ||
             selectedModel != null && !usage.TryGetProperty(selectedModel, out _)))
            throw new AppException(new("agents.responseInvalid", ("provider", Provider.ToString())));

        if (!structured)
        {
            var text = PermissionProbe.Field(root, "result");
            if (string.IsNullOrWhiteSpace(text))
                throw new AppException(new("agents.responseMissing", ("provider", Provider.ToString())));
            return new AgentResult(text);
        }
        if (!root.TryGetProperty("structured_output", out var output) || output.ValueKind != JsonValueKind.Object)
            throw new JsonException();
        AgentSession? next = null;
        if (persistent)
        {
            if (!Guid.TryParseExact(PermissionProbe.Field(root, "session_id"), "D", out var id) ||
                id == Guid.Empty || resume.HasValue && id != resume)
                throw new AppException(new("agents.sessionUnknown"));
            next = CliSession.Create(Provider, id, workspace);
        }
        return new AgentResult(output.GetRawText(), next);
    }
}
