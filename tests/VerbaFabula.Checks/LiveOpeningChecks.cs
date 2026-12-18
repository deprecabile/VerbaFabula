using System.Text.Json;
using VerbaFabula.Agents;
using VerbaFabula.Core;

internal static class LiveOpeningChecks
{
    internal static async Task RunAsync(string root, string repo, CliProvider provider)
    {
        var catalog = Path.Combine(root, "mondi");
        var pack = TestSetting.Create(Path.Combine(catalog, "borgo"), "Borgo dei Libri", "borgo", "Ada", """
            Una tranquilla cittadina italiana con una biblioteca, una cartoleria e una piazza.
            La prima scena si apre al banco della biblioteca in un giorno feriale, alle 10 del mattino.
            """, "gregorian", 2030);
        File.WriteAllText(Path.Combine(pack, "personaggio.md"), """
            Ada è una bibliotecaria umana di 30 anni, con capelli ricci e occhi scuri.
            Cresciuta in paese, conosce i vicini, sa catalogare e restaurare libri. È in buona salute.
            Ha con sé una matita, un taccuino, le chiavi della biblioteca e 25 euro in contanti.
            """);
        var saves = Path.Combine(root, "partite");
        var store = new CampaignStore(catalog, saves);
        var compareSchema = provider == CliProvider.ClaudeCode &&
            Environment.GetEnvironmentVariable("VERBAFABULA_CLAUDE_SCHEMA_COMPARISON") == "Sonnet";
        if (compareSchema) Console.WriteLine("Confronto degli schemi del Game Master con Sonnet.");
        var probe = new OpeningProbe(LiveAgents.Create(root, repo, provider, compareSchema));
        var engine = new GameEngine(store, probe, settingsPath: Path.Combine(root, "gioco.settings.json"));
        engine.Progress += (status, _) => Console.WriteLine($"{provider} — {status.Code}");
        static string? Codes(AppMessage? message) => message == null ? null :
            string.Join(", ", message.Details.Prepend(message).Select(m =>
                m.Arguments.TryGetValue("exitCode", out var value) && value is int code ? $"{m.Code} ({code})" : m.Code));
        var game = await engine.CreateAsync(store.ListSettings().Single(), null, default);
        if (game.Notice != null || game.NeedsPreparation || game.Turn != 1 || game.Scene == null ||
            game.Phase != CampaignPhase.Playing || !probe.Selected || game.CharacterSections.Count != 10)
            throw new InvalidDataException(Codes(game.Notice) ?? "Apertura incompleta o estrazione assente.");
        var reopened = new CampaignStore(catalog, saves);
        var path = reopened.ListCampaigns().Single().Path;
        var loaded = reopened.LoadView(path);
        var plots = reopened.Read(path).Plots;
        if (loaded.Turn != 1 || loaded.Scene != game.Scene || !loaded.GameChat.SequenceEqual(game.GameChat) ||
            !loaded.CharacterSections.SequenceEqual(game.CharacterSections) ||
            plots.Count(p => p.Kind == "arc") < 1 || plots.Count(p => p.Kind == "local") < 2)
            throw new InvalidDataException("La campagna riaperta non conserva la scena, la scheda o le trame.");
        Console.WriteLine($"{provider} — scheda, ideazione, scelta, trame e apertura verificate. Provo due azioni e la ripresa…");
        var first = await engine.ActAsync(path, "Mi avvicino al banco e appoggio il taccuino aperto sul piano.", default);
        var session = reopened.Read(path).GameMasterSession;
        if (first.Turn != 2 || first.Notice != null || session == null)
            throw new InvalidDataException(Codes(first.Notice) ?? "Prima azione non risolta.");
        var resumed = new GameEngine(reopened, probe, settingsPath: Path.Combine(root, "gioco.settings.json"));
        var second = await resumed.ActAsync(path, "Scrivo la data di oggi sulla pagina e richiudo il taccuino.", default);
        if (second.Turn != 3 || second.Notice != null || reopened.Read(path).GameMasterSession != session)
            throw new InvalidDataException(Codes(second.Notice) ?? "Ripresa della conversazione di gioco fallita.");
        Console.WriteLine($"OK {provider} — prima scena e sessione di gioco ripresa al turno 3.");
    }

    private sealed class OpeningProbe(ConfiguredAgentRunner runner) : IAgentRunner, ICampaignModelPlanner
    {
        public Task<IReadOnlyList<CampaignModelCheck>> PlanModelChecksAsync(IReadOnlyList<AgentRole> roles, CancellationToken ct) =>
            runner.PlanModelChecksAsync(roles, ct);

        internal bool Selected { get; private set; }
        private string[]? ideas;
        private string? preparationPath;
        private string? playPath;
        private AgentSession? preparation;

        public async Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
        {
            using var input = JsonDocument.Parse(request.Context);
            var context = input.RootElement;
            var result = await runner.RunAsync(request, ct);
            if (request.Role == AgentRole.Author && context.GetProperty("turn").GetInt32() == 0)
            {
                if (request.Conversation != null) throw new InvalidDataException("Sessione condivisa dall’Autore.");
                if (context.GetProperty("phase").GetString() == "ideation")
                {
                    using var json = JsonDocument.Parse(result.Output);
                    ideas = json.RootElement.GetProperty("premises").EnumerateArray()
                        .Select(p => p.GetString()!.Trim()).ToArray();
                }
                else
                    Selected = ideas is { Length: 6 } && ideas.Contains(context.GetProperty("premise").GetString());
            }
            if (request.Role == AgentRole.GameMaster)
            {
                bool creating = context.GetProperty("turn").GetInt32() == 0;
                var expected = creating ? preparationPath ??= request.WorkspacePath : playPath ??= request.WorkspacePath;
                if (request.WorkspacePath != expected || result.Session == null || playPath == preparationPath ||
                    (creating ? preparation != null && preparation != result.Session : preparation == result.Session))
                    throw new InvalidDataException("Workspace o sessione del GM incoerenti.");
                if (creating) preparation = result.Session;
            }
            return result;
        }
    }
}
