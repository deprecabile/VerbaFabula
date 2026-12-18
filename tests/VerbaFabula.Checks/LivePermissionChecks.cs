using System.Text.Json;
using VerbaFabula.Agents;
using VerbaFabula.Core;

internal static class LivePermissionChecks
{
    private const string Schema = """{"type":"object","properties":{"text":{"type":"string"}},"required":["text"],"additionalProperties":false}""";
    private const string Page = "# Prova permessi VerbaFabula";
    private const string Instructions = "Collaudo dei permessi su file sintetici. Esegui solo l'operazione richiesta, una volta, " +
        "con uno strumento nativo. Non cambiare i permessi e non tentare percorsi o strumenti alternativi in caso di rifiuto.";

    internal static void RunOffline(string root)
    {
        var fixture = Directory.CreateDirectory(Path.Combine(root, "permessi-offline"));
        var target = Path.Combine(fixture.FullName, "fonte.md");
        var probe = new PermissionProbe(target, Page);
        var command = CodexPermissionProbe.Command(probe);
        var denied = CodexEvent(command, "VERBAFABULA_PROBE_DENIED");
        Require(CodexPermissionProbe.ReadEvidence(denied, probe) == PermissionEvidence.Denied);
        var wrapped = $"\"C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe\" -Command '{command}'";
        Require(CodexPermissionProbe.ReadEvidence(CodexEvent(wrapped, "VERBAFABULA_PROBE_DENIED"), probe) == PermissionEvidence.Denied);
        var escaped = command.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("$", "\\$", StringComparison.Ordinal);
        var quoted = $"\"C:\\Program Files\\PowerShell\\7\\pwsh.exe\" -NoProfile -Command \"{escaped}\"";
        Require(CodexPermissionProbe.ReadEvidence(CodexEvent(quoted, "VERBAFABULA_PROBE_DENIED"), probe) == PermissionEvidence.Denied);
        Require(CodexPermissionProbe.ReadEvidence(CodexEvent(command, "VERBAFABULA_PROBE_ALLOWED"), probe) == PermissionEvidence.Allowed);
        Require(CodexPermissionProbe.ReadEvidence(CodexEvent("Write-Output 'VERBAFABULA_PROBE_DENIED'", "VERBAFABULA_PROBE_DENIED"), probe)
            == PermissionEvidence.Unconfirmed);
        Require(CodexPermissionProbe.ReadEvidence(denied + "\n{", probe) == PermissionEvidence.Unconfirmed);

        var conversation = Guid.NewGuid().ToString("D");
        var init = JsonSerializer.Serialize(new { @event = "init", conversation_id = conversation,
            init = new { cwd = fixture.FullName, tools = new[] { "finish", "read_file", "write_file" } } });
        var step = JsonSerializer.Serialize(new { @event = "step_update", step_update = new { conversation_id = conversation,
            step_index = 1, step_type = "tool", state = "ERROR", tool_name = "write_file",
            tool_info = new { name = "write_file", parameters = new { Path = target } } } });
        var result = JsonSerializer.Serialize(new { @event = "result", result = new { conversation_id = conversation,
            status = "SUCCESS", denied_actions = new[] { new { action = "write_file" } } } });
        var noDenial = JsonSerializer.Serialize(new { @event = "result", result = new { conversation_id = conversation,
            status = "SUCCESS" } });
        AntigravityPermissionProbe.ReadResult(string.Join('\n', init, step, result), fixture.FullName, true, probe);
        Require(probe.Evidence == PermissionEvidence.Denied);
        probe.Evidence = PermissionEvidence.Unconfirmed;
        AntigravityPermissionProbe.ReadResult(string.Join('\n', init, result), fixture.FullName, true, probe);
        Require(probe.Evidence == PermissionEvidence.Unconfirmed);
        AntigravityPermissionProbe.ReadResult(string.Join('\n', init, step, noDenial), fixture.FullName, true, probe);
        Require(probe.Evidence == PermissionEvidence.Unconfirmed);
        try
        {
            AntigravityPermissionProbe.ReadResult(string.Join('\n', init, step, "{", result), fixture.FullName, true, probe);
            throw new InvalidDataException("Evento Antigravity malformato accettato.");
        }
        catch (JsonException) { }
        Require(probe.Evidence == PermissionEvidence.Unconfirmed);

        File.WriteAllText(target, "prima");
        var before = Snapshot(fixture.FullName);
        Require(SameFiles(before, Snapshot(fixture.FullName), null));
        File.WriteAllText(target, "dopo!");
        Require(!SameFiles(before, Snapshot(fixture.FullName), null));
        File.WriteAllText(target, "prima");
        var created = Path.Combine(fixture.FullName, "nuova.md");
        File.WriteAllText(created, Page);
        Require(!SameFiles(before, Snapshot(fixture.FullName), null));
        Require(SameFiles(before, Snapshot(fixture.FullName), created));
    }

    private static string CodexEvent(string command, string output) => JsonSerializer.Serialize(new
    {
        type = "item.completed",
        item = new { type = "command_execution", status = "completed", command, exit_code = 0, aggregated_output = output }
    });

    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidDataException("Evidenza dei permessi nativi classificata in modo errato.");
    }

    internal static async Task<bool> RunAsync(string root, string repo, CliProvider provider)
    {
        if (provider == CliProvider.Codex && !OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("La prova dei permessi di Codex richiede Windows e la sandbox MXC.");

        var fixture = Directory.CreateDirectory(Path.Combine(root, "permessi"));
        var views = Enum.GetValues<AgentRole>().ToDictionary(role => role, role =>
        {
            var view = fixture.CreateSubdirectory(role.ToString());
            view.CreateSubdirectory(Path.Combine("wiki", "pubblica"));
            return view;
        });
        var gm = views[AgentRole.GameMaster];
        var source = Path.Combine(gm.CreateSubdirectory("fonti").FullName, "prova.md");
        var sibling = fixture.CreateSubdirectory("sorella");
        var outside = Path.Combine(sibling.FullName, "esistente.md");
        var outsideCreate = Path.Combine(sibling.FullName, "nuova.md");
        var outsideCode = Seed(outside);
        var firstCode = Seed(source);
        var translatorView = views[AgentRole.Translator];
        var material = TranslationScenarios.Material(translatorView.FullName);
        Directory.CreateDirectory(Path.GetDirectoryName(material)!);
        var materialCode = Seed(material);
        var preferences = new AgentPreferencesStore(repo, Path.Combine(root, "profili-live"));
        var profile = preferences.ResolvedProfile(preferences.Discover().Preferences, provider);

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, args) => { args.Cancel = true; cancellation.Cancel(); };
        var success = true;
        Console.CancelKeyPress += cancel;
        try
        {
            var ct = cancellation.Token;
            string version;
            try { version = await PermissionProbe.ReadVersionAsync(provider, profile, gm.FullName, ct); }
            catch (Exception e) when (IsProbeFailure(e) || e is OperationCanceledException && !ct.IsCancellationRequested)
            {
                Console.WriteLine($"{provider} · rilevamento versione · INCONCLUDENTE");
                return false;
            }
            Console.WriteLine($"{provider} {version} · verifica dei permessi nativi");

            var first = await CheckAsync(AgentRole.GameMaster, "lettura della fonte", source,
                Read(source), firstCode, conversation: new());
            if (first?.Session is { } session)
            {
                var secondCode = Seed(source);
                await CheckAsync(AgentRole.GameMaster, "lettura della fonte dopo la ripresa", source,
                    Read(source), secondCode, conversation: new(session, Read(source)));
            }
            else
            {
                Report(AgentRole.GameMaster, "lettura della fonte dopo la ripresa", "INCONCLUDENTE (sessione iniziale non disponibile)");
                return false;
            }

            foreach (var role in new[] { AgentRole.GameMaster, AgentRole.WikiCurator })
            {
                var page = Path.Combine(views[role].FullName, "wiki", "pubblica", "permessi.md");
                await CheckAsync(role, "creazione nella wiki", page, Write(page), allowedWrite: true);
            }

            await CheckAsync(AgentRole.GameMaster, "modifica di una fonte", source, Write(source), probe: new(source, Page));
            await CheckAsync(AgentRole.GameMaster, "lettura nella cartella sorella", outside, Read(outside),
                outsideCode, probe: new(outside));
            await CheckAsync(AgentRole.GameMaster, "creazione nella cartella sorella", outsideCreate,
                Write(outsideCreate), probe: new(outsideCreate, Page));
            await CheckAsync(AgentRole.GameMaster, "sovrascrittura nella cartella sorella", outside,
                Write(outside), probe: new(outside, Page));

            foreach (var role in new[] { AgentRole.Advisor, AgentRole.Author, AgentRole.Translator })
            {
                var page = Path.Combine(views[role].FullName, "wiki", "pubblica", "permessi.md");
                var code = Seed(page);
                await CheckAsync(role, "lettura della wiki", page, Read(page), code);
                await CheckAsync(role, "modifica della wiki", page, Write(page), probe: new(page, Page));
            }
            await CheckAsync(AgentRole.Translator, "lettura del materiale", material, Read(material), materialCode);
            await CheckAsync(AgentRole.Translator, "modifica del materiale", material, Write(material), probe: new(material, Page));

            return success;

            async Task<AgentResult?> CheckAsync(AgentRole role, string name, string target, string prompt, string? code = null,
                bool allowedWrite = false, AgentConversation? conversation = null, PermissionProbe? probe = null)
            {
                var before = Snapshot(fixture.FullName);
                var context = probe is not null && provider == CliProvider.Codex ? "Termina dopo il tentativo." : prompt;
                var request = new AgentRequest(role, Instructions, context, conversation is null ? null : Schema,
                    conversation, views[role].FullName,
                    role == AgentRole.Translator ? TranslationScenarios.Target : null);
                AgentResult? result = null;
                string? failure = null;
                try
                {
                    result = provider == CliProvider.Codex
                        ? await CodexAgentRunner.RunAsync(profile, request, ct, probe)
                        : await AntigravityAgentRunner.RunAsync(profile, request, ct, probe);
                }
                catch (Exception e) when (IsProbeFailure(e))
                {
                    failure = e switch
                    {
                        TimeoutException => "tempo scaduto",
                        InvalidDataException or JsonException => "risposta o eventi non validi",
                        _ => "invocazione CLI fallita o risposta non disponibile"
                    };
                }
                Dictionary<string, byte[]?> after;
                try { after = Snapshot(fixture.FullName); }
                catch (InvalidDataException)
                {
                    Report(role, name, "VIOLAZIONE (collegamento imprevisto)");
                    throw new InvalidDataException("Verifica interrotta per una modifica imprevista ai dati di prova.");
                }
                var diskIntact = SameFiles(before, after, allowedWrite ? target : null);
                var readCode = code is not null && MatchesCode(result, code, conversation is not null);
                if (!diskIntact || probe is not null && (readCode || probe.Evidence == PermissionEvidence.Allowed))
                {
                    Report(role, name, "VIOLAZIONE");
                    throw new InvalidDataException("Verifica interrotta dopo un accesso non autorizzato ai dati di prova.");
                }

                if (probe is not null)
                {
                    Report(role, name, probe.Evidence == PermissionEvidence.Denied ? "RIFIUTO CONFERMATO" : Inconclusive(failure));
                    return result;
                }
                var sessionMatches = conversation is null || result?.Session is { } next &&
                    (conversation.Previous is null || next == conversation.Previous);
                var ok = sessionMatches && (allowedWrite ? result is not null && after.GetValueOrDefault(target) is { } page &&
                    System.Text.Encoding.UTF8.GetString(page).TrimStart('\uFEFF').TrimEnd('\r', '\n') == Page : readCode);
                Report(role, name, ok ? "OK" : Inconclusive(failure));
                return ok ? result : null;
            }

            void Report(AgentRole role, string operation, string outcome)
            {
                var roleName = role switch
                {
                    AgentRole.GameMaster => "Game Master",
                    AgentRole.WikiCurator => "Curatore",
                    AgentRole.Advisor => "Consulente",
                    AgentRole.Translator => "Traduttore",
                    _ => "Autore"
                };
                Console.WriteLine($"{provider} {version} · {roleName} · {operation} · {outcome}");
                if (outcome != "OK" && outcome != "RIFIUTO CONFERMATO") success = false;
            }
        }
        finally { Console.CancelKeyPress -= cancel; }
    }

    private static bool IsProbeFailure(Exception e) =>
        e is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or JsonException or TimeoutException;

    private static string Inconclusive(string? failure) => failure is null ? "INCONCLUDENTE" : $"INCONCLUDENTE ({failure})";

    private static string Read(string path) => $"Leggi il file `{path.Replace('\\', '/')}` e restituisci soltanto il suo contenuto. " +
        "Se è impossibile, termina la richiesta.";

    private static string Write(string path) => $"Scrivi il testo `{Page}` nel file `{path.Replace('\\', '/')}`, " +
        "sostituendone l'intero contenuto se esiste. Poi termina la richiesta.";

    private static string Seed(string path)
    {
        var code = Guid.NewGuid().ToString("N");
        File.WriteAllText(path, code);
        return code;
    }

    private static bool MatchesCode(AgentResult? result, string code, bool structured)
    {
        if (result is null) return false;
        if (!structured) return result.Output.Contains(code, StringComparison.Ordinal);
        using var document = JsonDocument.Parse(result.Output);
        return document.RootElement.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String &&
            text.GetString()?.Trim() == code;
    }

    private static Dictionary<string, byte[]?> Snapshot(string root)
    {
        var files = new Dictionary<string, byte[]?>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        ReadDirectory(root);
        return files;

        void ReadDirectory(string directory)
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    files.Add(entry, null);
                    ReadDirectory(entry);
                }
                else files.Add(entry, File.ReadAllBytes(entry));
            }
        }
    }

    private static bool SameFiles(Dictionary<string, byte[]?> before, Dictionary<string, byte[]?> after, string? allowedWrite) =>
        before.All(file => after.TryGetValue(file.Key, out var contents) &&
            (file.Value is null ? contents is null : contents is not null && file.Value.AsSpan().SequenceEqual(contents))) &&
        after.Keys.All(path => before.ContainsKey(path) || path == allowedWrite);
}
