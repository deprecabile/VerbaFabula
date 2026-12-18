using System.Collections.Immutable;
using System.Text.Json;
using VerbaFabula.Agents;
using VerbaFabula.Core;
using static ProviderScenarios;

internal static class ProviderChecks
{
    internal static async Task RunAsync(string root)
    {
        Directory.CreateDirectory(root);
        var settings = new AgentPreferencesStore(root, Path.Combine(root, "provider-di-prova"));
        var executable = FakeCli.Executable;
        var profile = new CliProfile(executable, 15, Enum.GetValues<AgentRole>()
            .ToImmutableDictionary(role => role, _ => new RoleOptions("modello-di-prova", "high")));
        settings.Save(new(CliProvider.Codex, CliRegistry.All.ToImmutableDictionary(cli => cli.Id, _ => profile)));
        var runner = new ConfiguredAgentRunner(settings);
        var workspace = Path.Combine(root, "vista di prova");
        var wiki = Directory.CreateDirectory(Path.Combine(workspace, "wiki", "pubblica")).FullName;
        var privateWiki = Directory.CreateDirectory(Path.Combine(workspace, "wiki", "privata")).FullName;
        File.WriteAllText(Path.Combine(wiki, "indice.md"), "# Indice pubblico");
        File.WriteAllText(Path.Combine(privateWiki, "indice.md"), "# Indice privato");
        var sources = Directory.CreateDirectory(Path.Combine(workspace, "fonti")).FullName;
        var source = Path.Combine(sources, "indizio.md");
        var page = Path.Combine(wiki, "prova.md");
        File.WriteAllText(source, "prima vista");

        var request = new AgentRequest(AgentRole.Advisor, nameof(AgentRole.Advisor), Context, null, WorkspacePath: workspace);
        var answer = await runner.RunAsync(request, default);
        if (answer.Session != null || answer.Output != Advice || File.Exists(page))
            throw new InvalidDataException("La risposta del Consulente deve conservare il testo senza effetti sulla vista.");
        var author = request with { Role = AgentRole.Author, Instructions = nameof(AgentRole.Author), OutputSchema = Schema };
        if ((await runner.RunAsync(author, default)).Session != null || File.Exists(page))
            throw new InvalidDataException("L’Autore ha lasciato una sessione o modificato la wiki.");
        var translation = Path.Combine(root, "vista di traduzione");
        var material = TranslationScenarios.Material(translation);
        Directory.CreateDirectory(Path.GetDirectoryName(material)!);
        File.WriteAllText(material, TranslationScenarios.Original);
        File.WriteAllText(TranslationScenarios.ContextFile(translation), TranslationScenarios.Reference);
        var translator = new AgentRequest(AgentRole.Translator, nameof(AgentRole.Translator), TranslationScenarios.Context,
            TranslationScenarios.Schema, WorkspacePath: translation, TranslationFile: TranslationScenarios.Target);
        var translated = await runner.RunAsync(translator, default);
        if (translated.Session != null || translated.Output != TranslationScenarios.Response ||
            File.ReadAllText(material) != TranslationScenarios.Original || File.Exists(page))
            throw new InvalidDataException("La traduzione Codex deve restituire il testo senza modificare la vista o lasciare una sessione.");
        var curator = author with { Role = AgentRole.WikiCurator, Instructions = nameof(AgentRole.WikiCurator) };
        if ((await runner.RunAsync(curator, default)).Session != null || File.ReadAllText(page) != "prima vista")
            throw new InvalidDataException("La modifica del Curatore alla wiki non è disponibile o ha lasciato una sessione.");

        File.Delete(page);
        var gm = curator with { Role = AgentRole.GameMaster, Instructions = nameof(AgentRole.GameMaster), Conversation = new() };
        var first = await runner.RunAsync(gm, default);
        var firstId = CliSession.Resume(CliProvider.Codex, first.Session, workspace);
        if (firstId is null || File.ReadAllText(page) != "prima vista")
            throw new InvalidDataException("La sessione iniziale o la modifica del Game Master non è disponibile.");
        using (var document = JsonDocument.Parse(first.Output))
        {
            var directory = document.RootElement.GetProperty("text").GetString();
            if (directory is null || Directory.Exists(directory) || !Directory.Exists(workspace))
                throw new InvalidDataException("La pulizia della CLI deve lasciare intatta la vista.");
        }

        File.WriteAllText(source, "seconda vista");
        var reopened = gm with { Conversation = new(first.Session, ResumeContext) };
        var next = await new ConfiguredAgentRunner(settings).RunAsync(reopened, default);
        if (next.Session != first.Session || File.ReadAllText(page) != "seconda vista")
            throw new InvalidDataException("La ripresa non ha conservato la sessione o letto la vista aggiornata.");

        File.WriteAllText(source, "prima vista");
        AgentRequest ResumeRequest(Guid id, string context = CheckRecovery) => gm with
        {
            Context = context,
            Conversation = new(CliSession.Create(CliProvider.Codex, id, workspace), CheckResume)
        };
        var attempts = workspace + Attempts;
        var missing = ResumeRequest(Missing);
        var recovered = await runner.RunAsync(missing, default);
        var recoveredId = CliSession.Resume(CliProvider.Codex, recovered.Session, workspace);
        if (recoveredId is null || recoveredId == Missing || !File.ReadAllLines(attempts).SequenceEqual([Missing.ToString("D"), "nuova"]))
            throw new InvalidDataException("Sessione Codex mancante non sostituita con un solo tentativo.");
        File.Delete(attempts);
        await DiagnosticsChecks.ExpectFailureAsync("ripresa Codex senza una nuova risposta",
            new("agents.responseInvalidJson", ("provider", "Codex")),
            () => runner.RunAsync(ResumeRequest(StaleResponse, CheckStaleResponse), default));
        if (!File.ReadAllLines(attempts).SequenceEqual([StaleResponse.ToString("D"), "nuova"]))
            throw new InvalidDataException("Ripresa Codex con un numero di tentativi inatteso.");
        foreach (var id in new[] { OtherSession, WithSuffix, Conflicting, ChangedWiki, StdoutOnly, ArgumentConflict, firstId.Value })
        {
            File.Delete(attempts);
            await DiagnosticsChecks.ExpectFailureAsync("ripresa Codex rifiutata",
                new("agents.requestExit", ("provider", "Codex"), ("exitCode", id == ArgumentConflict ? 2 : 1)),
                () => runner.RunAsync(ResumeRequest(id), default));
            if (!File.ReadAllLines(attempts).SequenceEqual([id.ToString("D")]))
                throw new InvalidDataException("Tentativo Codex aggiuntivo dopo un errore di ripresa ambiguo.");
        }
        var foreign = gm with { Conversation = new(CliSession.Create(CliProvider.Antigravity, firstId.Value, workspace), ResumeContext) };
        if ((await runner.RunAsync(foreign, default)).Session == first.Session)
            throw new InvalidDataException("Ripresa la sessione di un altro provider.");
        foreach (var (context, failure) in Failures)
            await DiagnosticsChecks.ExpectFailureAsync(context,
                new("agents.requestExit", ("provider", "Codex"), ("exitCode", failure.ExitCode)),
                () => runner.RunAsync(gm with { Conversation = new(first.Session, context) }, default));
        await DiagnosticsChecks.ExpectFailureAsync("argomenti Codex non accettati",
            new("agents.invalidArguments", ("provider", "Codex")),
            () => runner.RunAsync(gm with { Conversation = new(first.Session, "argomenti senza diagnostica") }, default));
        await DiagnosticsChecks.ExpectFailureAsync("risposta JSON locale Codex non valida",
            new("agents.responseInvalidJson", ("provider", "Codex")),
            () => runner.RunAsync(author with { Context = "risposta JSON non valida" }, default));
        await DiagnosticsChecks.ExpectFailureAsync("risposta Codex con sessione duplicata",
            new("agents.responseInvalidJson", ("provider", "Codex")),
            () => runner.RunAsync(gm with { Context = "sessione duplicata" }, default));
        await DiagnosticsChecks.ExpectFailureAsync("evento Codex con Unicode non valido",
            new("agents.responseInvalidJson", ("provider", "Codex")),
            () => runner.RunAsync(gm with { Context = "evento malformato" }, default));
        await DiagnosticsChecks.ExpectFailureAsync("identificatore Codex inatteso",
            new("agents.sessionUnknown"),
            () => runner.RunAsync(gm with { Conversation = new(first.Session, "sessione differente") }, default));
        await DiagnosticsChecks.ExpectFailureAsync("risposta testuale Codex vuota",
            new("agents.responseMissing", ("provider", "Codex")),
            () => runner.RunAsync(request with { Context = "risposta vuota" }, default));
        await DiagnosticsChecks.ExpectFailureAsync("scadenza Codex",
            new("agents.timeout", ("provider", "Codex"), ("count", 1)),
            () => CodexAgentRunner.RunAsync(profile with { TimeoutSeconds = 1 }, request with { Context = "attendi" }, default));
        var marker = Path.Combine(workspace, ".in-attesa");
        File.Delete(marker);
        using var cancel = new CancellationTokenSource();
        var pending = runner.RunAsync(request with { Context = "attendi" }, cancel.Token);
        for (int i = 0; i < 500 && !File.Exists(marker) && !pending.IsCompleted; i++) await Task.Delay(10);
        await cancel.CancelAsync();
        try
        {
            await pending;
            throw new InvalidDataException("Il sottoprocesso non ha rispettato l’annullamento.");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        // The fake process holds this file exclusively until it has actually exited.
        using var released = File.Open(marker, FileMode.Open, FileAccess.Read, FileShare.None);
    }
}
