using VerbaFabula.Codex;
using VerbaFabula.Core;

internal static class LiveAdvisorChecks
{
    internal static async Task RunAsync(string root, string repo, CliProvider provider)
    {
        var catalog = Path.Combine(root, "mondi");
        var code = Guid.NewGuid().ToString("N")[..8];
        var notice = $"**Biblioteca**\n\n- La sala è aperta.\n- Codice del giorno: {code}";
        TestSetting.Create(Path.Combine(catalog, "borgo"), "Borgo dei Libri", "borgo", "Ada", notice);
        var store = new CampaignStore(catalog, Path.Combine(root, "campagne"));
        var game = store.Create(store.ListSettings().Single(), null);

        var settings = new AgentPreferencesStore(repo, root);
        var preferences = settings.Load();
        preferences.Antigravity.Roles[AgentRole.Advisor] = new(Model: "gemini-4-neon", ReasoningEffort: "low");
        settings.Save(preferences with { Active = provider });
        var engine = new GameEngine(store, new ConfiguredAgentRunner(settings));
        const string question = "Leggi l'avviso in wiki/pubblica/mondo.md. Trascrivilo esattamente, " +
            "con grassetto, righe vuote ed elenco originali, senza aggiungere commenti o delimitatori.";
        var advice = await engine.AdviseAsync(game.Path, question, default);
        var text = advice.AdvisorChat[^1].Text;
        Console.WriteLine($"{provider} — risposta del Consulente:\n{text}");
        if (text.ReplaceLineEndings("\n").TrimEnd('\n') != notice || advice.Turn != game.Turn ||
            !store.LoadView(game.Path).AdvisorChat.SequenceEqual(advice.AdvisorChat))
            throw new InvalidDataException($"Consulenza {provider} diversa dall'avviso originale o dallo storico.");
        Console.WriteLine($"OK {provider}: lettura della wiki, testo libero e ricaricamento.");
    }
}
