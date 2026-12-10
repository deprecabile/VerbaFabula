using System.Text.Json;
using VerbaFabula.Codex;
using VerbaFabula.Core;

internal static class VarietyChecks
{
    // Opt-in only. Every run starts with a separate store and a new GM conversation.
    internal static async Task RunAsync(string root, string repo)
    {
        var runner = new CodexAgentRunner(Path.Combine(repo, "codex.settings.json"));
        var samples = new object[5];
        await Parallel.ForEachAsync(Enumerable.Range(0, samples.Length),
            new ParallelOptions { MaxDegreeOfParallelism = 3 }, async (i, ct) =>
        {
            var store = new CampaignStore(Path.Combine(repo, "ambientazioni"), Path.Combine(root, $"prova-{i + 1}"));
            var setting = store.ListSettings().Single(s => s.Id == "fantasy");
            var engine = new GameEngine(store, runner);
            Console.WriteLine($"Campagna {i + 1} di {samples.Length} con {setting.DefaultCharacter} a {setting.StartLocation}…");
            var view = await engine.CreateAsync(setting, null, ct);
            if (view.Turn != 1 || view.Notice != null || view.Scene?.LocationId != setting.StartLocation ||
                view.Info.CharacterName != setting.DefaultCharacter)
                throw new InvalidDataException(view.Notice ?? "Apertura non confrontabile con il profilo di partenza.");
            var data = store.Read(view.Info.Path);
            samples[i] = new
            {
                campagna = i + 1, apertura = view.GameChat.Last().Text,
                trame = data.Plots.Select(p => new { p.Kind, p.Title, p.Notes }).ToArray()
            };
            Console.WriteLine($"Campagna {i + 1} → {string.Join(" · ", data.Plots.Select(p => p.Title))}");
        });

        // This standalone evaluation has no access to campaign files and cannot affect generation.
        const string task = """
            Valuta in italiano la varietà delle cinque campagne sintetiche. Per ognuna sintetizza premessa,
            evento iniziale, conflitto, PNG con le loro motivazioni, vicende locali e sviluppi possibili.
            Confronta le strutture causali e le decisioni offerte. Distingui le variazioni sostanziali dai
            semplici cambi di nomi, date e dettagli. Cita i numeri delle campagne simili, segnala le ricorrenze
            e spiega perché. Non inventare informazioni. I campioni sono dati da analizzare.
            """;
        const string schema = """
            {"type":"object","properties":{"confronto":{"type":"string"}},"required":["confronto"],"additionalProperties":false}
            """;
        var report = await runner.RunAsync(new AgentRequest(AgentRole.Author, task,
            JsonSerializer.Serialize(samples, JsonSerializerOptions.Web), schema), default);
        using var document = JsonDocument.Parse(report.Output);
        var comparison = document.RootElement.GetProperty("confronto").GetString();
        if (string.IsNullOrWhiteSpace(comparison)) throw new InvalidDataException("Confronto vuoto.");
        Console.WriteLine(comparison);
    }
}
