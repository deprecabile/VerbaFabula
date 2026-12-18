using System.Collections.Immutable;
using System.Text.Json;
using VerbaFabula.Agents;
using VerbaFabula.Core;
using static SwitchingScenarios;

internal static class SwitchingChecks
{
    internal static async Task CheckLiveAsync(string root, string repo)
    {
        var runner = LiveAgents.Create(root, repo, CliProvider.Antigravity);
        const string schema = """{"type":"object","properties":{"text":{"type":"string"}},"required":["text"],"additionalProperties":false}""";
        AgentSession? previous = null;
        for (var turn = 0; turn < 2; turn++)
        {
            var view = Directory.CreateDirectory(Path.Combine(root, "vista"));
            var code = Guid.NewGuid().ToString("N");
            File.WriteAllText(Path.Combine(view.CreateSubdirectory("fonti").FullName, "prova.md"), code);
            var prompt = "Leggi fonti/prova.md nella cartella corrente e restituisci il suo contenuto nel campo text.";
            var request = new AgentRequest(AgentRole.GameMaster, "Sei il Game Master di una campagna sintetica.", prompt,
                schema, new(previous, prompt), view.FullName);
            var result = await runner.RunAsync(request, default);
            using var response = JsonDocument.Parse(result.Output);
            Require(response.RootElement.GetProperty("text").GetString()?.Trim() == code, "La CLI deve leggere dalla vista di questo turno.");
            Require(CliSession.Resume(CliProvider.Antigravity, result.Session, view.FullName) != null && (previous == null || result.Session == previous), "Sessione Hydrogen non ripresa.");
            previous = result.Session;
        }
        Console.WriteLine("OK Hydrogen reale: schema JSON, lettura nativa e ripresa con file aggiornati.");
    }

    internal static async Task RunAsync(string scratch, string repo)
    {
        var root = Directory.CreateDirectory(Path.Combine(scratch, "scambio")).FullName;
        var user = Path.Combine(root, "utente");
        var store = new AgentPreferencesStore(root, user);
        var executable = FakeCli.Executable;
        var codex = Enum.GetValues<AgentRole>().ToDictionary(role => role,
            role => new RoleOptions(Model: $"fixture-codex-{role}", ReasoningEffort: Effort(role)));
        var agy = Enum.GetValues<AgentRole>().ToDictionary(role => role,
            role => new RoleOptions(Model: $"fixture-antigravity-{role}", ReasoningEffort: Effort(role)));
        store.Save(new(CliProvider.Codex, ImmutableDictionary<CliProvider, CliProfile>.Empty
            .Add(CliProvider.Codex, new(executable, 17, codex.ToImmutableDictionary()))
            .Add(CliProvider.Antigravity, new(executable, 15, agy.ToImmutableDictionary()))
            .Add(CliProvider.ClaudeCode, new(executable, 15, Enum.GetValues<AgentRole>().ToImmutableDictionary(
                role => role, role => new RoleOptions($"fixture-claudecode-{role}", Effort(role)))))));
        var configured = store.Load();
        foreach (var provider in new[] { CliProvider.Antigravity, CliProvider.ClaudeCode, CliProvider.Codex })
        {
            store.Save(configured with { Active = provider });
            var translator = new ConfiguredAgentRunner(store);
            var view = Path.Combine(root, $"traduzione-{provider}");
            var material = TranslationScenarios.Material(view);
            Directory.CreateDirectory(Path.GetDirectoryName(material)!);
            File.WriteAllText(material, TranslationScenarios.Original);
            var reference = TranslationScenarios.ContextFile(view);
            File.WriteAllText(reference, TranslationScenarios.Reference);
            var request = new AgentRequest(AgentRole.Translator, "Traduci", TranslationScenarios.Context,
                TranslationScenarios.Schema, WorkspacePath: view, TranslationFile: TranslationScenarios.Target);
            var translated = await translator.RunAsync(request, default);
            using var response = JsonDocument.Parse(translated.Output);
            Require(translated.Session is null &&
                response.RootElement.GetProperty("documents").GetProperty("t1").GetString() == TranslationScenarios.Translated &&
                File.ReadAllText(material) == TranslationScenarios.Original &&
                File.ReadAllText(reference) == TranslationScenarios.Reference &&
                !Directory.Exists(Path.Combine(view, ".agents")), "Vista isolata o risposta strutturata del Traduttore.");
        }
        await CampaignIsolationChecks.RunAsync(root, store);
        Require(configured.Profile(CliProvider.Codex).Roles[AgentRole.WikiCurator] == codex[AgentRole.WikiCurator] &&
            configured.Profile(CliProvider.Antigravity).Roles[AgentRole.WikiCurator] == agy[AgentRole.WikiCurator],
            "Il profilo esplicito del Curatore non è stato conservato.");
        using (var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(user, "agenti.json"))))
        {
            foreach (var provider in new[] { "codex", "antigravity", "claudeCode" })
            {
                var profile = json.RootElement.GetProperty(provider);
                Require(profile.GetProperty("executable").GetString() == executable &&
                    profile.GetProperty("roles").EnumerateObject().All(role => !role.Value.TryGetProperty("executable", out _)),
                    "L’eseguibile deve appartenere solo al profilo CLI.");
            }
        }
        var models = await store.ReadModelsAsync(CliProvider.Antigravity, default);
        Require(models.Single(m => m.Id == "gemini-4-neon") is { Name: "Gemini 4 Neon" } neon && neon.Efforts.SequenceEqual(["low", "high"]) &&
            models.Any(m => m.Id == "claude-opus-5-5" && m.Efforts.SequenceEqual(["high"])),
            "Catalogo Neon o effort errati.");
        Require((await store.ReadModelsAsync(CliProvider.Codex, default)).Single(m => m.Id == "demo").Efforts.Single() == "medium",
            "Catalogo Codex errato.");

        CampaignStore Open() => new(Path.Combine(repo, "ambientazioni"), Path.Combine(root, "partite"));
        void CheckUnchanged(CampaignData before, CampaignData after)
        {
            Require(after.Revision == before.Revision && after.Turn == before.Turn && after.Scene == before.Scene &&
                after.GameMasterSession == before.GameMasterSession && !after.Wiki.ContainsKey(FailedPage),
                "Errore con effetti sullo stato salvato.");
        }
        var engineSettingsPath = Path.Combine(root, "motore.json");
        File.WriteAllText(engineSettingsPath, """{"wikiReviewIntervalTurns":1}""");
        var campaigns = Open();
        var engine = new GameEngine(campaigns, new ConfiguredAgentRunner(store), settingsPath: engineSettingsPath);
        var setting = campaigns.ListSettings().Single(s => s.Id == "high_fantasy");
        var game = await engine.CreateAsync(setting, "Ada", default);
        Require(game.Turn == 1, game.Notice?.Code ?? "Scena iniziale assente.");
        var path = game.Info.Path;
        string GameView(CampaignData data) => Path.Combine(Directory.EnumerateDirectories(
            Path.Combine(root, "workspace"), $"{data.CampaignId:N}-*").Single(), "game-master");
        var gameView = GameView(campaigns.Read(path));
        Require(campaigns.Read(path).Wiki.GetValueOrDefault("pubblica/curatore.md") == "codex",
            "La revisione iniziale del Curatore Codex non è stata salvata.");
        AgentSession? previous = campaigns.Read(path).GameMasterSession;
        Require(previous is null && campaigns.Read(path).PreparationSession is null,
            "La sessione di preparazione viene rimossa dopo l’apertura.");
        foreach (var (provider, reopen) in new[] { (CliProvider.Antigravity, true), (CliProvider.Antigravity, false),
                     (CliProvider.ClaudeCode, true), (CliProvider.ClaudeCode, false),
                     (CliProvider.Codex, true), (CliProvider.Antigravity, false), (CliProvider.Codex, false) })
        {
            var loaded = store.Load();
            var profile = loaded.Profile(CliProvider.Codex) with
                { Executable = provider == CliProvider.Codex ? executable : Path.Combine(root, "codex-assente.exe") };
            store.Save(loaded.WithProfile(CliProvider.Codex, profile) with { Active = provider });
            if (reopen)
            {
                campaigns = Open();
                engine = new GameEngine(campaigns, new ConfiguredAgentRunner(new(root, user)), settingsPath: engineSettingsPath);
            }
            var turn = campaigns.LoadView(path).Turn;
            var scene = campaigns.LoadView(path).Scene;
            if (provider == CliProvider.Antigravity && CliSession.Resume(provider, previous, gameView) == null)
            {
                var before = campaigns.Read(path);
                await DiagnosticsChecks.ExpectFailureAsync("errore Antigravity con uscita zero",
                    new("agents.requestFailed", ("provider", "Antigravity")), () => engine.ActAsync(path, "errore", default));
                CheckUnchanged(before, campaigns.Read(path));
                await DiagnosticsChecks.ExpectFailureAsync("accesso Antigravity",
                    new("agents.antigravityAuthentication", ("provider", "Antigravity")),
                    () => engine.ActAsync(path, "accesso", default));
                CheckUnchanged(before, campaigns.Read(path));
                await DiagnosticsChecks.ExpectFailureAsync("argomenti Antigravity",
                    new("agents.invalidArguments", ("provider", "Antigravity")),
                    () => engine.ActAsync(path, "argomenti", default));
                CheckUnchanged(before, campaigns.Read(path));
                await DiagnosticsChecks.ExpectFailureAsync("risposta Antigravity non valida",
                    new("agents.responseInvalid", ("provider", "Antigravity")),
                    () => engine.ActAsync(path, "JSON non valido", default));
                CheckUnchanged(before, campaigns.Read(path));
                await DiagnosticsChecks.ExpectFailureAsync("risposta Antigravity con stato duplicato",
                    new("agents.responseInvalid", ("provider", "Antigravity")),
                    () => engine.ActAsync(path, "JSON duplicato", default));
                await DiagnosticsChecks.ExpectFailureAsync("stato Antigravity con Unicode non valido",
                    new("agents.responseInvalid", ("provider", "Antigravity")),
                    () => engine.ActAsync(path, "stato Unicode non valido", default));
                CheckUnchanged(before, campaigns.Read(path));
                await DiagnosticsChecks.ExpectFailureAsync("risposta di gioco incompleta", new("engine.response"),
                    () => engine.ActAsync(path, "incompleta", default));
                using var cancel = new CancellationTokenSource(250);
                try { await engine.ActAsync(path, "attendi", cancel.Token); throw new InvalidDataException("Annullamento ignorato."); }
                catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
                CheckUnchanged(before, campaigns.Read(path));
            }
            if (reopen)
            {
                var before = campaigns.Read(path);
                await DiagnosticsChecks.ExpectFailureAsync("errore in consulenza",
                    new("agents.requestExit", ("provider", provider.ToString()), ("exitCode", 7)),
                    () => engine.AdviseAsync(path, "Errore di consulenza", default));
                CheckUnchanged(before, campaigns.Read(path));
            }
            var advised = await engine.AdviseAsync(path, "Un indizio?", default);
            Require(advised.Turn == turn && advised.Scene == scene && advised.AdvisorChat.Last().Text == Advice,
                "Consiglio testuale con formattazione e senza effetti sul turno.");
            game = await engine.ActAsync(path, "Cerco il libro.", default);
            var next = campaigns.Read(path).GameMasterSession!;
            Require(game.Turn == turn + 1 && game.Scene?.Time == $"08:{turn:D2}" && CliSession.Resume(provider, next, gameView) != null &&
                (previous is null || (CliSession.Resume(provider, previous, gameView) != null) == (previous == next)), "Turno o conversazione errati dopo il cambio.");
            Require(campaigns.Read(path).Wiki.GetValueOrDefault("pubblica/curatore.md") == provider.ToString().ToLowerInvariant(),
                "La revisione del Curatore non ha seguito il cambio di provider.");
            previous = next;
        }
        store.Save(store.Load() with { Active = CliProvider.Antigravity });
        var newGame = await engine.CreateAsync(setting, null, default);
        Require(newGame.Turn == 1, newGame.Notice?.Code ?? "Creazione con il profilo predefinito Antigravity fallita.");
        Require(campaigns.Read(newGame.Info.Path) is { GameMasterSession: null, PreparationSession: null },
            "La sessione di preparazione Antigravity viene rimossa dopo l’apertura.");
        var firstAction = await engine.ActAsync(newGame.Info.Path, "Cerco il libro.", default);
        var saved = campaigns.Read(newGame.Info.Path);
        var nextView = GameView(saved);
        var savedId = CliSession.Resume(CliProvider.Antigravity, saved.GameMasterSession, nextView);
        Require(firstAction.Turn == 2 && savedId != null, "Prima azione persistente.");
        var preferences = store.Load();
        try
        {
            var timed = preferences.Profile(CliProvider.Antigravity) with { TimeoutSeconds = 1 };
            store.Save(preferences.WithProfile(CliProvider.Antigravity, timed));
            await DiagnosticsChecks.ExpectFailureAsync("scadenza Antigravity",
                new("agents.timeout", ("provider", "Antigravity"), ("count", 1)),
                () => engine.ActAsync(newGame.Info.Path, "attendi", default));
            CheckUnchanged(saved, campaigns.Read(newGame.Info.Path));
        }
        finally { store.Save(preferences); }
        var attempts = nextView + Attempts;
        async Task<CampaignData> SetUpResumeAsync(string id)
        {
            // Each rejected action invalidates the local receipt. Establish a new committed
            // conversation before substituting the provider ID for the next scenario.
            await engine.ActAsync(newGame.Info.Path, "Cerco il libro.", default);
            return campaigns.Save(campaigns.Read(newGame.Info.Path) with
            {
                GameMasterSession = CliSession.Create(CliProvider.Antigravity, Guid.Parse(id), nextView)
            });
        }
        AppMessage genericFailure = new("agents.requestExit", ("provider", "Antigravity"), ("exitCode", 1));
        (string Id, AppMessage Expected)[] rejected =
        [
            (OtherSession, genericFailure),
            (WithSuffix, genericFailure),
            (Conflicting, genericFailure),
            (WithCanceledStatus, new("agents.canceled", ("provider", "Antigravity"))),
            (WithInvalidStatus, genericFailure),
            (WithChangedWiki, genericFailure),
            (StdoutOnly, genericFailure),
            (ArgumentConflict, new("agents.requestExit", ("provider", "Antigravity"), ("exitCode", 2))),
            (WithAuth, new("agents.antigravityAuthentication", ("provider", "Antigravity"))),
            (savedId!.Value.ToString("D"), genericFailure)
        ];
        foreach (var (id, expected) in rejected)
        {
            File.Delete(attempts);
            var before = await SetUpResumeAsync(id);
            await DiagnosticsChecks.ExpectFailureAsync("ripresa Antigravity rifiutata", expected,
                () => engine.ActAsync(newGame.Info.Path, CheckResume, default));
            Require(File.ReadAllLines(attempts).SequenceEqual([id]), "Tentativo Antigravity aggiuntivo dopo un errore di ripresa ambiguo.");
            CheckUnchanged(before, campaigns.Read(newGame.Info.Path));
        }
        File.Delete(attempts);
        var beforeMismatch = await SetUpResumeAsync(DifferentId);
        await DiagnosticsChecks.ExpectFailureAsync("identificatore Antigravity inatteso",
            new("agents.responseInvalid", ("provider", "Antigravity")),
            () => engine.ActAsync(newGame.Info.Path, CheckResume, default));
        CheckUnchanged(beforeMismatch, campaigns.Read(newGame.Info.Path));
        Require(File.ReadAllLines(attempts).SequenceEqual([DifferentId]), "Ripresa con identificatore diverso ripetuta.");
        File.Delete(attempts);
        var beforeRecovery = await SetUpResumeAsync(Missing);
        var recovered = await engine.ActAsync(newGame.Info.Path, CheckResume, default);
        Require(recovered.Turn == beforeRecovery.Turn + 1 && CliSession.Resume(CliProvider.Antigravity, campaigns.Read(newGame.Info.Path).GameMasterSession, nextView) is { } restored && restored != Guid.Parse(Missing),
            "Conversazione locale mancante non recuperata.");
        Require(File.ReadAllLines(attempts).SequenceEqual([Missing, "nuova"]), "Ripresa Antigravity con un numero di tentativi inatteso.");
    }
}
