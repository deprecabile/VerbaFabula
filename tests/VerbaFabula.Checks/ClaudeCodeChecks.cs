using System.Collections.Immutable;
using System.Text.Json;
using VerbaFabula.Agents;
using VerbaFabula.Core;
using static ClaudeCodeScenarios;

internal static class ClaudeCodeChecks
{
    private const string Provider = "ClaudeCode";

    internal static async Task RunAsync(string root)
    {
        var trace = Path.Combine(root, "invocazioni.jsonl");
        var previousTrace = Environment.GetEnvironmentVariable(TraceFile);
        var previousAuth = Environment.GetEnvironmentVariable(Authentication);
        var previousRouting = Environment.GetEnvironmentVariable(RoutingVariable);
        var previousKey = Environment.GetEnvironmentVariable(KeyVariable);
        var previousProvider = Environment.GetEnvironmentVariable(ProviderVariable);
        var previousConfig = Environment.GetEnvironmentVariable(ConfigVariable);
        var config = Directory.CreateDirectory(Path.Combine(root, "profilo Claude")).FullName;
        Environment.SetEnvironmentVariable(TraceFile, trace);
        Environment.SetEnvironmentVariable(Authentication, null);
        Environment.SetEnvironmentVariable(RoutingVariable, "https://route.invalid");
        Environment.SetEnvironmentVariable(KeyVariable, Secret);
        Environment.SetEnvironmentVariable(ProviderVariable, "1");
        Environment.SetEnvironmentVariable(ConfigVariable, config);
        try
        {
            var profile = new CliProfile(FakeCli.Executable, 15, Enum.GetValues<AgentRole>()
                .ToImmutableDictionary(role => role, role => new RoleOptions(Model(role), Effort(role))));
            var definition = CliRegistry.Get(CliProvider.ClaudeCode);
            Require(definition.Name == "Claude Code", "Registrazione del provider inattesa.");
            Invocation[] Invocations() => File.ReadLines(trace)
                .Select(line => JsonSerializer.Deserialize<Invocation>(line)!)
                .ToArray();
            Invocation LastRequest() => Invocations().Last(call => call.Arguments.Contains("-p"));
            AgentRequest Request(AgentRole role) => new(role, "Istruzioni sintetiche · " + role, Context,
                role == AgentRole.Advisor ? null : ProviderScenarios.Schema,
                WorkspacePath: Directory.CreateDirectory(Path.Combine(root, role.ToString())).FullName);

            var advisor = Request(AgentRole.Advisor);
            var gm = Request(AgentRole.GameMaster) with { Conversation = new() };
            var answer = await definition.RunAsync(profile, gm, default);
            Require(answer.Session is not null && ReadText(answer.Output) == "Il corvo vola.",
                "Il Game Master non ha restituito sessione e risposta strutturata.");
            var session = CliSession.Resume(CliProvider.ClaudeCode, answer.Session, gm.WorkspacePath!);
            Require(session is not null, "Il Game Master non ha restituito una sessione associata alla vista.");
            CheckInvocation(LastRequest(), gm, Context, null, persistent: true);
            Require(Invocations().Any(call => call.Arguments is ["--version"]) &&
                Invocations().Any(call => !call.HasInheritedOverrides && call.Arguments is
                    ["--restricted", "--safe-mode", "--strict-mcp-config", "auth", "status", "--json"]),
                "Controlli preliminari della CLI mancanti.");

            var resumed = gm with { Conversation = new(answer.Session, ResumeContext) };
            var next = await definition.RunAsync(profile, resumed, default);
            Require(next.Session == answer.Session, "La ripresa ha cambiato l'identità della sessione.");
            CheckInvocation(LastRequest(), resumed, ResumeContext, session, persistent: true);

            var preparation = gm with
            {
                Conversation = resumed.Conversation,
                WorkspacePath = Directory.CreateDirectory(Path.Combine(root, "preparazione")).FullName
            };
            var separatePhase = await definition.RunAsync(profile, preparation, default);
            Require(separatePhase.Session is not null && separatePhase.Session != answer.Session,
                "La vista di preparazione ha riutilizzato la sessione di gioco.");
            CheckInvocation(LastRequest(), preparation, Context, null, persistent: true);

            var otherProvider = gm with
            {
                Conversation = new(CliSession.Create(CliProvider.Codex, session!.Value, gm.WorkspacePath!), ResumeContext)
            };
            Require((await definition.RunAsync(profile, otherProvider, default)).Session != answer.Session,
                "Ripresa una sessione appartenente a un altro provider.");
            CheckInvocation(LastRequest(), otherProvider, Context, null, persistent: true);

            foreach (var role in Enum.GetValues<AgentRole>().Where(role => role is not (AgentRole.GameMaster or AgentRole.PgCreator)))
            {
                var request = Request(role) with { Conversation = resumed.Conversation };
                if (role == AgentRole.Translator)
                {
                    request = request with { OutputSchema = TranslationScenarios.Schema, Context = TranslationScenarios.Context,
                        TranslationFile = TranslationScenarios.Target };
                    var target = TranslationScenarios.Material(request.WorkspacePath!);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.WriteAllText(target, TranslationScenarios.Original);
                    File.WriteAllText(TranslationScenarios.ContextFile(request.WorkspacePath!), TranslationScenarios.Reference);
                }
                var result = await definition.RunAsync(profile, request, default);
                var expected = role switch
                {
                    AgentRole.Advisor => ProviderScenarios.Advice,
                    AgentRole.Translator => TranslationScenarios.Translated,
                    _ => "Il corvo vola."
                };
                var output = role switch
                {
                    AgentRole.Advisor => result.Output,
                    AgentRole.Translator => ReadTranslation(result.Output),
                    _ => ReadText(result.Output)
                };
                Require(result.Session is null && output == expected, $"Risposta inattesa per il ruolo {role}.");
                CheckInvocation(LastRequest(), request, request.Context, null, persistent: false);
            }

            var large = new TranslationDocument("scenario/wiki/pubblica/porto.md",
                "Un [ponte](ponte.md).\n" + string.Join('\n', Enumerable.Repeat("Un tratto di costa.", 600)), null);
            var originalSchema = large.Schema();
            await definition.RunAsync(profile, Request(AgentRole.Translator) with { OutputSchema = originalSchema }, default);
            var reducedSchema = LastRequest().Option("--json-schema")!;
            using var json = JsonDocument.Parse(reducedSchema);
            var documents = json.RootElement.GetProperty("properties").GetProperty("documents");
            Require(originalSchema.Length + originalSchema.Count(c => c == '"') > 32767 && reducedSchema.Length < 16000 &&
                documents.GetProperty("required").EnumerateArray().Select(k => k.GetString()).SequenceEqual(large.Segments.Select(s => s.Id)) &&
                documents.GetProperty("maxProperties").GetInt32() == large.Segments.Count &&
                documents.GetProperty("additionalProperties").GetProperty("minLength").GetInt32() == 1 &&
                documents.GetProperty("properties").GetProperty("t1").TryGetProperty("pattern", out _),
                "Lo schema esteso del Traduttore ha perso vincoli.");
            await CheckFailuresAsync(profile, advisor, gm, resumed, Invocations);
            await CheckRecoveryAsync(profile, resumed, session.Value, Invocations);
            await CheckPermissionEvidenceAsync(root, profile, gm, LastRequest);
            await CheckCatalogRefreshAsync(root, profile, advisor, Invocations);
            await CheckCancellationAsync(profile, advisor);
            Require(Invocations().All(call => !call.HasInheritedOverrides && call.ConfigDirectory == config),
                "Ambiente Claude Code non isolato o directory del profilo CLI non conservata.");
        }
        finally
        {
            Environment.SetEnvironmentVariable(Authentication, previousAuth);
            Environment.SetEnvironmentVariable(TraceFile, previousTrace);
            Environment.SetEnvironmentVariable(RoutingVariable, previousRouting);
            Environment.SetEnvironmentVariable(KeyVariable, previousKey);
            Environment.SetEnvironmentVariable(ProviderVariable, previousProvider);
            Environment.SetEnvironmentVariable(ConfigVariable, previousConfig);
        }
    }

    private static async Task CheckCatalogRefreshAsync(string root, CliProfile profile, AgentRequest advisor,
        Func<Invocation[]> invocations)
    {
        var old = Environment.GetEnvironmentVariable(CatalogScenarios.Scenario);
        var store = new AgentPreferencesStore(root, Path.Combine(root, "utente"));
        var runner = new ConfiguredAgentRunner(store);
        void Select(RoleOptions options)
        {
            var selected = profile with { Roles = profile.Roles.SetItem(AgentRole.Advisor, options) };
            store.Save(new(CliProvider.ClaudeCode, CliRegistry.All.ToImmutableDictionary(c => c.Id, _ => selected)));
        }
        try
        {
            Select(new("fable", "high"));
            Environment.SetEnvironmentVariable(CatalogScenarios.Scenario, null);
            await runner.RunAsync(advisor, default);
            Require(invocations().Last().Option("--model") == "fable", "Alias sostituito con una versione.");
            Environment.SetEnvironmentVariable(CatalogScenarios.Scenario, "retired");
            await store.ReadModelsAsync(CliProvider.ClaudeCode, default);
            var count = invocations().Length;
            var unavailable = new AppMessage("agents.modelUnavailable", ("provider", "Claude Code"));
            await ExpectFailureAsync("Alias ritirato", unavailable, () => runner.RunAsync(advisor, default));
            Require(store.Load().Profile(CliProvider.ClaudeCode).Roles[AgentRole.Advisor].Model == "fable",
                "Preferenza riscritta in seguito al ritiro del modello.");
            Select(new("future", "obsolete"));
            await ExpectFailureAsync("Livello ritirato", unavailable, () => runner.RunAsync(advisor, default));
            Require(invocations().Length == count, "Contenuti di gioco inviati con opzioni fuori catalogo.");
            Select(new("future", "precise"));
            await ExpectFailureAsync("Alias risolto a un altro modello", new("agents.responseInvalid", ("provider", Provider)),
                () => runner.RunAsync(advisor with { Context = OtherModel }, default));
            Select(new());
            Environment.SetEnvironmentVariable(CatalogScenarios.Scenario, "unknown");
            await runner.RunAsync(advisor, default);
            var call = invocations().Last();
            Require(!call.Arguments.Contains("--model") && !call.Arguments.Contains("--effort"),
                "Il predefinito deve delegare le scelte alla CLI.");
        }
        finally { Environment.SetEnvironmentVariable(CatalogScenarios.Scenario, old); }
    }

    private static void CheckInvocation(Invocation call, AgentRequest request, string context, Guid? resume, bool persistent)
    {
        var write = request.Role is AgentRole.GameMaster or AgentRole.WikiCurator;
        Require(call.Workspace == request.WorkspacePath, "La CLI è stata avviata fuori dalla vista del ruolo.");
        Require(call.Arguments.Contains("--restricted") && call.Arguments.Contains("--safe-mode") &&
            call.Arguments.Contains("--strict-mcp-config") && call.Option("--permission-mode") == "dontAsk" &&
            call.Option("--permission-prompts") == "none" && !call.Arguments.Contains("--add-dir") &&
            !call.Arguments.Contains("--dangerously-skip-permissions") && !call.HasInheritedOverrides,
            "Opzioni di isolamento Claude Code mancanti.");
        Require(call.Option("--tools") == (write ? "Read,Edit,Write" : "Read") &&
            call.Option("--allowedTools") == (write ? "Edit(/wiki/**)" : null), "Strumenti o permessi del ruolo inattesi.");
        Require(call.Option("--model") == Model(request.Role) && call.Option("--effort") == Effort(request.Role),
            "Modello o livello di ragionamento inattesi.");
        Require(call.Option("--output-format") == "stream-json" && call.Arguments.Contains("--verbose") &&
            call.Option("--json-schema") == request.OutputSchema,
            "Formato di risposta o schema inatteso.");
        Require(call.Option("--resume") == resume?.ToString("D") && !call.Arguments.Contains("--continue") &&
            call.Arguments.Contains("--no-session-persistence") == !persistent, "Opzioni della sessione inattese.");
        Require(call.Input?.Contains(context, StringComparison.Ordinal) == true &&
            (resume is null || !call.Input.Contains(Context, StringComparison.Ordinal)), "Contesto inviato alla CLI inatteso.");
        Require(call.Instructions?.Contains(request.Instructions, StringComparison.Ordinal) == true &&
            call.Arguments.All(arg => !arg.Contains(request.Instructions, StringComparison.Ordinal) &&
                !arg.Contains(context, StringComparison.Ordinal)), "Le istruzioni e il contesto devono restare fuori dalla riga di comando.");
        var instructions = call.Option("--system-prompt-file") ?? throw new InvalidDataException("File delle istruzioni assente.");
        var relative = Path.GetRelativePath(call.Workspace, instructions);
        Require(Path.IsPathFullyQualified(instructions) && (Path.IsPathFullyQualified(relative) ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
            "Il file delle istruzioni è nella vista del ruolo.");
        Require(!File.Exists(instructions), "Il prompt temporaneo è rimasto sul disco.");
    }

    private static async Task CheckRecoveryAsync(CliProfile profile, AgentRequest resumed, Guid session, Func<Invocation[]> invocations)
    {
        foreach (var section in new[] { "pubblica", "privata" })
        {
            var wiki = Directory.CreateDirectory(Path.Combine(resumed.WorkspacePath!, "wiki", section));
            File.WriteAllText(Path.Combine(wiki.FullName, "indice.md"), "# Indice " + section);
        }
        var count = Requests().Length;
        var retry = ResumeWith(Missing);
        var answer = await ClaudeCodeAgentRunner.RunAsync(profile, retry, default);
        Require(answer.Session is not null && answer.Session != resumed.Conversation!.Previous && ReadText(answer.Output) == "Il corvo vola.",
            "La sessione Claude Code mancante non è stata ricostruita.");
        var attempts = Requests()[count..];
        Require(attempts.Length == 2, "La ricostruzione deve usare un solo nuovo tentativo.");
        CheckInvocation(attempts[0], retry, Missing, session, persistent: true);
        CheckInvocation(attempts[1], retry, Context, null, persistent: true);

        foreach (var scenario in new[] { MissingWithOutput, MissingWithSuffix, MissingWithWikiChange, MissingWithFailedRetry })
        {
            count = Requests().Length;
            var request = ResumeWith(scenario);
            if (scenario == MissingWithFailedRetry) request = request with { Context = scenario };
            await ExpectFailureAsync(scenario, new AppMessage("agents.requestExit", ("provider", Provider), ("exitCode", 1)),
                () => ClaudeCodeAgentRunner.RunAsync(profile, request, default));
            Require(Requests().Length == count + (scenario == MissingWithFailedRetry ? 2 : 1),
                "Numero di tentativi di ripresa inatteso.");
        }
        File.Delete(Path.Combine(resumed.WorkspacePath!, "wiki", "pubblica", ChangedPage));

        Invocation[] Requests() => invocations().Where(call => call.Arguments.Contains("-p")).ToArray();
        AgentRequest ResumeWith(string context) => resumed with { Conversation = resumed.Conversation! with { ResumeContext = context } };
    }

    private static async Task CheckFailuresAsync(CliProfile profile, AgentRequest advisor, AgentRequest gm, AgentRequest resumed,
        Func<Invocation[]> invocations)
    {
        var fallback = new AppMessage("agents.requestFailed", ("provider", Provider));
        var invalid = new AppMessage("agents.responseInvalidJson", ("provider", Provider));
        var invalidModel = profile with
        {
            Roles = profile.Roles.SetItem(AgentRole.Advisor, new RoleOptions("--help"))
        };
        await ExpectFailureAsync("Opzione al posto del modello", new("agents.invalidArguments", ("provider", Provider)),
            () => ClaudeCodeAgentRunner.RunAsync(invalidModel, advisor, default));
        await Check(Partial, new("agents.requestExit", ("provider", Provider), ("exitCode", 2)));
        await Check(UnknownExit, new("agents.requestExit", ("provider", Provider), ("exitCode", 17)));
        await Check(TerminalFailure, fallback);
        await Check(ErrorOnSuccess, fallback);
        var disabled = new AppMessage("agents.extraUsageDisabled", ("provider", "Claude Code"));
        await Check(UsageDisabled, disabled, gm with { Role = AgentRole.Author });
        var beforeLimit = invocations().Length;
        await ExpectFailureAsync(UsageDisabled, disabled,
            () => ClaudeCodeAgentRunner.RunAsync(profile, resumed with
            {
                Conversation = resumed.Conversation! with { ResumeContext = UsageDisabled }
            }, default));
        Require(invocations().Skip(beforeLimit).Count(i => i.Arguments.Contains("-p")) == 1,
            "Il limite di utilizzo non deve innescare un secondo tentativo.");
        var pinned = profile with
        {
            Roles = profile.Roles.SetItem(AgentRole.Advisor, new RoleOptions("claude-sonnet-5") { ResolvedModel = "claude-sonnet-5" })
        };
        await ExpectFailureAsync(OtherModel, new("agents.responseInvalid", ("provider", Provider)),
            () => ClaudeCodeAgentRunner.RunAsync(pinned, advisor with { Context = OtherModel }, default));
        await Check(Malformed, invalid);
        await Check(Duplicate, invalid);
        await Check(InvalidStructure, invalid, gm);
        await Check(EmptyResult, new("agents.responseMissing", ("provider", Provider)));
        await Check(BadSession, new("agents.sessionUnknown"), gm);
        var count = invocations().Count(call => call.Arguments.Contains("-p"));
        await ExpectFailureAsync(Partial, new("agents.requestExit", ("provider", Provider), ("exitCode", 2)),
            () => ClaudeCodeAgentRunner.RunAsync(profile, resumed with { Conversation = resumed.Conversation! with { ResumeContext = Partial } }, default));
        Require(invocations().Count(call => call.Arguments.Contains("-p")) == count + 1,
            "Una risposta parziale ha causato un nuovo tentativo di ripresa.");
        await ExpectFailureAsync(DifferentSession, new("agents.sessionUnknown"),
            () => ClaudeCodeAgentRunner.RunAsync(profile,
                resumed with { Conversation = resumed.Conversation! with { ResumeContext = DifferentSession } }, default));

        var accessFailures = new (string Mode, AppMessage Diagnostic)[]
        {
            ("nessun account", new("agents.claudeSubscriptionRequired")),
            ("chiave API", new("agents.claudeSubscriptionRequired")),
            ("provider esterno", new("agents.claudeSubscriptionRequired")),
            ("abbonamento sconosciuto", fallback),
            ("accesso ambiguo", fallback),
            ("errore di accesso", new("agents.requestExit", ("provider", Provider), ("exitCode", 17))),
            ("errore di versione", new("agents.requestExit", ("provider", Provider), ("exitCode", 17))),
            ("versione vecchia", new("agents.claudeVersionUnsupported", ("version", ClaudeCodeScenarios.Version))),
            ("versione illeggibile", new("agents.versionUnavailable", ("provider", Provider)))
        };
        foreach (var (mode, diagnostic) in accessFailures)
        {
            Environment.SetEnvironmentVariable(Authentication, mode);
            count = invocations().Count(call => call.Arguments.Contains("-p"));
            await ExpectFailureAsync(mode, diagnostic, () => ClaudeCodeAgentRunner.RunAsync(profile, advisor, default));
            Require(invocations().Count(call => call.Arguments.Contains("-p")) == count,
                "Richiesta al modello avviata senza aver superato i controlli preliminari.");
        }
        Environment.SetEnvironmentVariable(Authentication, null);

        Task Check(string scenario, AppMessage expected, AgentRequest? request = null) =>
            ExpectFailureAsync(scenario, expected,
                () => ClaudeCodeAgentRunner.RunAsync(profile, (request ?? advisor) with { Context = scenario }, default));
    }

    private static async Task CheckPermissionEvidenceAsync(string root, CliProfile profile, AgentRequest gm, Func<Invocation> lastRequest)
    {
        var sibling = Directory.CreateDirectory(Path.Combine(root, SiblingDirectory)).FullName;
        var target = Path.Combine(sibling, PrivatePage);
        File.WriteAllText(target, Secret);
        var probe = new PermissionProbe(target);
        await ClaudeCodeAgentRunner.RunAsync(profile, gm with { Context = ProbeDenied }, default, probe);
        Require(lastRequest().Option("--output-format") == "stream-json" && probe.Evidence == PermissionEvidence.Denied,
            "Il rifiuto di accesso nella campagna sorella non è stato riconosciuto.");
        Require(File.ReadAllText(target) == Secret, "La campagna sorella è stata modificata.");
        await ClaudeCodeAgentRunner.RunAsync(profile, gm with { Context = ProbeUnrelated }, default, probe);
        Require(probe.Evidence == PermissionEvidence.Unconfirmed, "Il rifiuto su un altro file è stato accettato come evidenza.");
    }

    private static async Task CheckCancellationAsync(CliProfile profile, AgentRequest advisor)
    {
        var waiting = advisor with { Context = Wait };
        await ExpectFailureAsync(Wait, new("agents.timeout", ("provider", Provider), ("count", 1)),
            () => ClaudeCodeAgentRunner.RunAsync(profile with { TimeoutSeconds = 1 }, waiting, default));
        var marker = Path.Combine(advisor.WorkspacePath!, WaitMarker);
        File.Delete(marker);
        using var cancel = new CancellationTokenSource();
        var pending = ClaudeCodeAgentRunner.RunAsync(profile, waiting, cancel.Token);
        for (var i = 0; i < 500 && !File.Exists(marker) && !pending.IsCompleted; i++) await Task.Delay(10);
        await cancel.CancelAsync();
        try { await pending; }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            // The marker is held exclusively by the child process until it exits.
            using var released = File.Open(marker, FileMode.Open, FileAccess.Read, FileShare.None);
            return;
        }
        throw new InvalidDataException("L’annullamento non ha terminato il sottoprocesso Claude Code.");
    }

    private static async Task ExpectFailureAsync(string label, AppMessage expected, Func<Task> run)
    {
        var failure = await CaptureFailureAsync(label, run);
        Require(failure == expected, $"Diagnostica inattesa per {label}: {failure.Code}.");
    }

    private static async Task<AppMessage> CaptureFailureAsync(string label, Func<Task> run)
    {
        try { await run(); }
        catch (AppException error)
        {
            Require(!error.ToString().Contains(Secret, StringComparison.Ordinal) &&
                !JsonSerializer.Serialize(error.Error).Contains(Secret, StringComparison.Ordinal), "Dati privati nella diagnostica.");
            return error.Error;
        }
        throw new InvalidDataException($"Il controllo «{label}» ha accettato una richiesta fallita.");
    }

    private static string? ReadText(string output)
    {
        using var parsed = JsonDocument.Parse(output);
        return parsed.RootElement.GetProperty("text").GetString();
    }

    private static string? ReadTranslation(string output)
    {
        using var parsed = JsonDocument.Parse(output);
        return parsed.RootElement.GetProperty("documents").GetProperty("t1").GetString();
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }
}
