using System.Text.Json;
using System.Text.RegularExpressions;
using VerbaFabula.Agents;
using VerbaFabula.Core;

internal static class CampaignIsolationChecks
{
    // Run in the simulated CLI process. Observe the real cwd and stdin supplied by each
    // adapter, including during resume, rather than just inspecting the engine's request.
    internal static void CheckProcess(string cwd, string input, AgentRole role)
    {
        using var doc = JsonDocument.Parse(input);
        var context = doc.RootElement;
        var index = context.GetProperty("wiki").GetProperty("publicIndex").GetString()!;
        var marker = Regex.Match(index, @"PARTITA-([a-f0-9]{32})");
        var world = context.GetProperty("world").GetString()!;
        var directory = new DirectoryInfo(cwd);
        var expected = role switch
        {
            AgentRole.GameMaster => context.GetProperty("turn").GetInt32() == 0 ? "preparazione" : "game-master",
            AgentRole.Author => "autore",
            AgentRole.Advisor => "consulente",
            AgentRole.WikiCurator => "curatore",
            _ => throw new InvalidOperationException()
        };
        if (!marker.Success || directory.Name != expected || directory.Parent!.Parent!.Name != "workspace" ||
            !directory.Parent.Name.StartsWith(marker.Groups[1].Value + "-", StringComparison.Ordinal) ||
            File.ReadAllText(Path.Combine(cwd, "wiki", "pubblica", "indice.md")) != index ||
            File.ReadAllText(Path.Combine(cwd, "wiki", "pubblica", "mondo.md")) != world)
            throw new InvalidDataException("La CLI ha ricevuto una directory di un’altra campagna, fase o ambientazione.");

        var content = string.Join('\n', Directory.EnumerateFiles(cwd, "*", SearchOption.AllDirectories)
            .Select(File.ReadAllText).Append(input));
        if (Regex.Matches(content, @"PARTITA-[a-f0-9]{32}").Any(token => token.Value != marker.Value) ||
            Regex.Matches(content, @"Isolamento-[a-z]+").Any(token => token.Value != world) ||
            content.Contains("NOTA-RISERVATA") || role == AgentRole.Advisor && content.Contains("SEGRETO-PRIVATO"))
            throw new InvalidDataException("La vista contiene informazioni di un’altra partita o di un altro ruolo.");
    }

    internal static async Task RunAsync(string root, AgentPreferencesStore preferences)
    {
        var catalog = Path.Combine(root, "ambientazioni");
        foreach (var world in new[] { "fantasy", "orbita" })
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
            foreach (var world in new[] { "fantasy", "fantasy", "orbita" })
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
                    throw new InvalidDataException(opened.Notice ?? "Apertura della vista incompleta.");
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
