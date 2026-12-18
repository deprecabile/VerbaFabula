using VerbaFabula.Agents;
using VerbaFabula.Core;

internal static class CampaignIsolationChecks
{
    internal static async Task RunAsync(string root, AgentPreferencesStore preferences)
    {
        var catalog = Path.Combine(root, "ambientazioni");
        foreach (var world in new[] { "high_fantasy", "orbita" })
            TestSetting.Create(Path.Combine(catalog, world), "Isolamento-" + world, "porto", "Ada",
                "Isolamento-" + world, "gregorian", 6541);

        var initial = preferences.Load();
        var settings = Path.Combine(root, "revisione-isolamento.json");
        File.WriteAllText(settings, """{"wikiReviewIntervalTurns":1}""");
        foreach (var provider in Enum.GetValues<CliProvider>())
        {
            preferences.Save(initial with { Active = provider });
            var saves = Path.Combine(root, "isolamento-" + provider, "campagne");
            var campaigns = new CampaignStore(catalog, saves);
            var engine = new GameEngine(campaigns, new ConfiguredAgentRunner(preferences), settingsPath: settings);
            var paths = new List<string>();
            foreach (var world in new[] { "high_fantasy", "high_fantasy", "orbita" })
            {
                var game = campaigns.Create(campaigns.ListSettings().Single(s => s.Id == world), null);
                var wiki = new Dictionary<string, string>(game.Wiki);
                wiki["pubblica/indice.md"] += $"\nPARTITA-{game.CampaignId:N}\n";
                wiki["privata/indice.md"] += "\nSEGRETO-PRIVATO\n";
                campaigns.Save(game with { Wiki = wiki });
                await campaigns.SaveNotesAsync(game.Path, "NOTA-RISERVATA"u8.ToArray());
                paths.Add(game.Path);
            }
            foreach (var path in paths)
            {
                var opened = await engine.PrepareAsync(path, default);
                if (opened.Turn != 1 || opened.Notice != null)
                    throw new InvalidDataException(opened.Notice?.Code ?? "Apertura della vista incompleta.");
                await engine.AdviseAsync(path, "Un indizio?", default);
                await engine.ActAsync(path, "Cerco il libro.", default);
            }
            var sessions = paths.Select(path => campaigns.Read(path).GameMasterSession!).ToArray();
            if (sessions.Distinct().Count() != paths.Count)
                throw new InvalidDataException("Sessione condivisa tra più campagne.");
            foreach (var path in paths.AsEnumerable().Reverse())
            {
                var data = campaigns.Read(path);
                var resumed = await engine.ActAsync(path, "Cerco ancora.", default);
                if (resumed.Turn != 3 || campaigns.Read(path).GameMasterSession != data.GameMasterSession)
                    throw new InvalidDataException("Ripresa della sessione della campagna errata.");
            }
            // Even a misplaced handle from the same provider cannot select another campaign.
            var other = campaigns.Read(paths[1]);
            var folder = Directory.EnumerateDirectories(Path.Combine(Path.GetDirectoryName(saves)!, "workspace"),
                $"{other.CampaignId:N}-*").Single();
            if (CliSession.Resume(provider, sessions[0], Path.Combine(folder, "game-master")) != null ||
                CliSession.Resume(provider, sessions[1], Path.Combine(folder, "preparazione")) != null)
                throw new InvalidDataException("Sessione di un'altra vista accettata.");
        }
        preferences.Save(initial);
        Console.WriteLine("OK directory e sessioni isolate per entrambe le CLI, tre campagne e due ambientazioni.");
    }
}
