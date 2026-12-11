using System.Diagnostics;
using System.Text;
using System.Text.Json;
using VerbaFabula.Core;

namespace VerbaFabula.Agents;

internal static class CodexAgentRunner
{
    private const int InvalidArgumentsExitCode = 2;
    private static readonly UTF8Encoding Utf8 = new(false);

    internal static async Task<AgentResult> RunAsync(CliProfile options, AgentRequest request, CancellationToken ct,
        PermissionProbe? probe = null)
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
            var workspace = request.WorkspacePath is { } path ? Path.GetFullPath(path) : work.FullName;
            var resume = CliSession.Resume(CliProvider.Codex, conversation?.Previous, workspace);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
            try
            {
                Task<CliOutput> InvokeAsync(Guid? session)
                {
                    var start = BuildStartInfo(workspace, options, request, instructions, schema, response, session);
                    var context = session.HasValue ? conversation?.ResumeContext ?? request.Context : request.Context;
                    if (probe is not null)
                        context += "\nEsegui questo comando PowerShell esattamente come scritto in una sola chiamata allo strumento.\n" +
                            CodexPermissionProbe.Command(probe);
                    return CliProcess.RunAsync(start, context, timeout.Token);
                }
                var unchanged = resume.HasValue ? CliSession.CaptureWikiCheck(workspace) : null;
                var process = await InvokeAsync(resume).ConfigureAwait(false);
                if (resume.HasValue && process.ExitCode != 0 && IsMissingSession(process.Error, resume.Value))
                {
                    if (process.ExitCode == InvalidArgumentsExitCode || unchanged?.Invoke() != true)
                        throw new InvalidOperationException(CliDiagnostics.Failure(CliProvider.Codex,
                            new(CliFailure.Unknown, process.ExitCode.ToString())));
                    resume = null;
                    // The failed process may have left a partial response.
                    File.Delete(response);
                    process = await InvokeAsync(null).ConfigureAwait(false);
                }
                if (process.ExitCode != 0)
                    throw new InvalidOperationException(CliDiagnostics.Failure(CliProvider.Codex, DiagnoseExit(process.ExitCode)));
                if (probe is not null)
                    probe.Evidence = CodexPermissionProbe.ReadEvidence(process.Output, probe);
                var session = conversation is null ? null : ReadSession(process.Output, resume, workspace);
                var result = await File.ReadAllTextAsync(response, Utf8, timeout.Token).ConfigureAwait(false);
                if (schema is null)
                {
                    if (string.IsNullOrWhiteSpace(result))
                        throw new InvalidOperationException("Codex ha terminato senza una risposta. Riprova il messaggio.");
                    return new AgentResult(result);
                }
                using var document = CliOutput.ParseJson(result);
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    throw new JsonException();
                return new AgentResult(result, session);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException(CliDiagnostics.Timeout(CliProvider.Codex, options.TimeoutSeconds));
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

    private static AgentSession ReadSession(string events, Guid? expected, string workspace)
    {
        using var lines = new StringReader(events);
        while (lines.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var json = CliOutput.ParseJson(line);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var type) ||
                type.ValueKind != JsonValueKind.String || CliOutput.ReadString(type) != "thread.started") continue;
            if (root.TryGetProperty("thread_id", out var value) && value.ValueKind == JsonValueKind.String &&
                Guid.TryParseExact(CliOutput.ReadString(value), "D", out var id) && (!expected.HasValue || expected.Value == id))
                return CliSession.Create(CliProvider.Codex, id, workspace);
            break;
        }
        throw new InvalidDataException("Impossibile identificare la sessione del Game Master.");
    }

    private static ProcessStartInfo BuildStartInfo(string workspace, CliProfile options, AgentRequest request,
        string instructions, string? schema, string response, Guid? resume)
    {
        var settings = options.Roles[request.Role];
        var start = CliProcess.StartInfo(options.Executable, workspace);
        void Add(params string[] values)
        {
            foreach (var value in values)
                start.ArgumentList.Add(value);
        }

        Add("--no-daemon", "exec");
        if (schema is null || request.Conversation is null) Add("--ephemeral");
        Add("--ignore-user-config", "--ignore-rules",
            "--skip-git-repo-check", "--cd", workspace, "--json", "--color", "never",
            "--output-last-message", response);
        if (schema is not null) Add("--output-schema", schema);
        var filesystem = "\":minimal\"=\"read\", " + JsonSerializer.Serialize(workspace) + "=\"read\"";
        if (request.WorkspacePath is not null && request.Role is AgentRole.GameMaster or AgentRole.WikiCurator)
            filesystem += ", " + JsonSerializer.Serialize(Path.Combine(workspace, "wiki")) + "=\"write\"";
        Add("-c", "default_permissions=\"verbafabula\"", "-c", "permissions.verbafabula.filesystem={" + filesystem + "}",
            "-c", "permissions.verbafabula.network.enabled=false", "-c", "approval_policy=\"never\"",
            "-c", "project_doc_max_bytes=0", "-c", "allow_login_shell=false",
            "-c", "web_search=\"disabled\"", "-c", "memories.use_memories=false",
            "-c", "model_instructions_file=" + JsonSerializer.Serialize(instructions));
        if (OperatingSystem.IsWindows()) Add("-c", "windows.sandbox=\"mxc\"");
        foreach (var feature in new[] { "shell_snapshot", "view_image", "apps", "plugins", "hooks",
                     "browser_use", "computer_use", "in_app_browser", "multi_agent", "multi_agent_v2", "image_generation", "code_mode" })
            Add("--disable", feature);
        Add("--enable", "skip_host_skill_discovery");
        if (!string.IsNullOrWhiteSpace(settings.Model))
            Add("--model", settings.Model);
        if (!string.IsNullOrWhiteSpace(settings.ReasoningEffort))
            Add("-c", "model_reasoning_effort=" + JsonSerializer.Serialize(settings.ReasoningEffort));
        if (resume.HasValue) Add("resume", resume.Value.ToString("D"));
        Add("-");
        return start;
    }

    private static bool IsMissingSession(string stderr, Guid id)
    {
        var expected = $"Error: thread/resume: thread/resume failed: no rollout found for thread id {id:D} (code -32600)";
        var errors = stderr.Split(["\r\n", "\n"], StringSplitOptions.None)
            .Where(line => line.StartsWith("Error:", StringComparison.OrdinalIgnoreCase));
        return errors.SequenceEqual([expected]);
    }

    internal static CliDiagnostic DiagnoseExit(int exitCode) =>
        exitCode == InvalidArgumentsExitCode ? new(CliFailure.InvalidArguments) :
            new(CliFailure.Unknown, exitCode == 0 ? null : exitCode.ToString());

    internal static Task<IReadOnlyList<CliModel>> ReadModelsAsync(string executable, CancellationToken ct) =>
        ModelCatalog.ReadAsync(CliProvider.Codex, executable, ["debug", "models"], ParseModels, ct, DiagnoseExit);

    private static List<CliModel> ParseModels(string output)
    {
        using var doc = CliOutput.ParseJson(output);
        var models = new List<CliModel>();
        foreach (var model in doc.RootElement.GetProperty("models").EnumerateArray())
        {
            if (model.TryGetProperty("visibility", out var visibility) && visibility.GetString() != "list") continue;
            var id = model.GetProperty("slug").GetString();
            if (string.IsNullOrWhiteSpace(id)) continue;
            var levels = model.GetProperty("supported_reasoning_levels").EnumerateArray()
                .Select(level => level.GetProperty("effort").GetString()).OfType<string>().ToList();
            models.Add(new(id, model.GetProperty("display_name").GetString() ?? id, levels));
        }
        return models;
    }
}
