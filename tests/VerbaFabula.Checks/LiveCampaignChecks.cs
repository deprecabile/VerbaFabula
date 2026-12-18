using VerbaFabula.Core;

internal static class LiveCampaignChecks
{
    internal static async Task RunAsync(string root, string repo)
    {
        // Live verification uses only public synthetic input, independent of installed worlds and user saves.
        var fixture = Path.Combine(root, "demo", "esempio");
        TestSetting.Create(fixture, "Prova pubblica", "isola", "Ada", """
            Esempio narrativo pubblico per il collaudo. Ada ha una borsa e una moneta. Parte la mattina al banco dei libri di un'isola immaginaria.
            La bibliotecaria Lia cerca un aiutante per ritrovare un volume preso in prestito. Una seconda occasione riguarda l'allestimento
            della sala di lettura. Usa queste opportunità per le trame locali. Un festival del libro può diventare l'arco lungo.
            """);
        var syntheticSettings = Path.GetDirectoryName(fixture)!;
        var syntheticSaves = Path.Combine(root, "partite-demo");
        var store = new CampaignStore(syntheticSettings, syntheticSaves);
        var runner = LiveAgents.Create(root, repo);
        var engine = new GameEngine(store, runner);
        var game = await engine.CreateAsync(store.ListSettings().Single(), null, default);
        if (game.NeedsPreparation) throw new InvalidOperationException(game.Notice?.Code);
        Console.WriteLine($"Apertura: {game.Info.CharacterName}, {game.LocationName}, turno {game.Turn}.");
        var advice = await engine.AdviseAsync(game.Info.Path, "Chi potrei incontrare in biblioteca?", default);
        if (advice.Turn != game.Turn || advice.AdvisorChat.Count != 2) throw new InvalidDataException("Consulenza non registrata.");
        string[] actions = [
            "Chiedo alla bibliotecaria Lia se serve aiuto per recuperare un libro. Ascolto la risposta.",
            "Mi offro di recuperare il volume. Chiedo a chi è stato prestato e dove posso trovarlo.",
            "Mi presento in sala di lettura e chiedo a chi allestisce il festival di raccontarmi cosa posso fare."
        ];
        foreach (var action in actions)
        {
            game = await engine.ActAsync(game.Info.Path, action, default);
            if (game.NeedsPreparation) throw new InvalidOperationException(game.Notice?.Code);
            if (store.Read(game.Info.Path).FollowedPlots.Count > 0) break;
        }
        var reopened = new CampaignStore(syntheticSettings, syntheticSaves);
        var loaded = reopened.LoadView(reopened.ListCampaigns().Single().Path);
        if (loaded.Turn != game.Turn || loaded.Journal != game.Journal || reopened.Read(loaded.Info.Path).FollowedPlots.Count == 0)
            throw new InvalidDataException("Scoperta o ripresa della missione non confermata.");
        Console.WriteLine($"OK Codex reale: consiglio, scoperta e ripresa al turno {loaded.Turn}.");
    }
}
