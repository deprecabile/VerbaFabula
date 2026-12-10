using System.Text.Json;
using System.Text.RegularExpressions;
using VerbaFabula.Codex;
using VerbaFabula.Core;

internal static class LiveCharacterChecks
{
    internal static async Task RunAsync(string root, string repo)
    {
        var catalog = Path.Combine(root, "mondi");
        var pack = Path.Combine(catalog, "cartoleria");
        TestSetting.Create(pack, "Borgo dei Libri", "borgo", "Ada", """
            L'avventura si apre al banco di una cartoleria del Borgo dei Libri, in orario di apertura.
            Il negozio ha in vendita quaderni color ambra. Il prezzo per chi consegna un buono di carta
            è di 13 denanti per un quaderno. La cartolaia accetta il buono e vende a chiunque paghi.
            """, "gregorian", 2030);
        File.WriteAllText(Path.Combine(pack, "personaggio.md"), """
            Ada, umana di 30 anni, capelli ricci e occhi scuri. È cresciuta nel borgo e fa la copista.
            È in salute, sa leggere e scrivere. Porta una borsa di tela con una matita e un buono di carta
            della cartoleria. Ha 47 denanti in contanti. I saldi si esprimono in cifre.
            """);
        var saves = Path.Combine(root, "campagne");
        var store = new CampaignStore(catalog, saves);
        var runner = new SessionProbe(new CodexAgentRunner(Path.Combine(repo, "codex.settings.json")));
        var engine = new GameEngine(store, runner, settingsPath: Path.Combine(root, "impostazioni.json"));
        engine.Progress += (status, _) => Console.WriteLine(status);
        var start = await engine.CreateAsync(store.ListSettings().Single(), null, default);
        Check(start.Turn == 1 && start.Notice is null, start.Notice ?? "Creazione incompleta.");
        string path = start.Info.Path;
        var before = store.Read(path);
        Check(runner.Preparation != null && before.PreparationSession == null && before.GameMasterSession == null,
            "La sessione di preparazione non si è chiusa all’apertura.");
        Check(before.Wiki["pubblica/registro.md"].Contains("Turno 0") &&
            before.Wiki[CharacterFixture.Inventory].Contains("buono", StringComparison.OrdinalIgnoreCase) &&
            Number(before.Wiki[CharacterFixture.Finances], 47), "Profilo iniziale incompleto.");
        Console.WriteLine("OK scheda compilata al turno zero. Acquisto con buono e 13 denanti…");
        var purchase = await engine.ActAsync(path,
            "Estraggo il buono dalla mia borsa e lo consegno alla cartolaia insieme a 13 denanti per comprare un quaderno color ambra. Lo metto in borsa.", default);
        Check(purchase.Turn == 2 && purchase.Notice is null, purchase.Notice ?? "Acquisto non risolto.");
        var changed = purchase.CharacterSections.Where(section => before.Wiki.GetValueOrDefault(section.Path) != section.Markdown)
            .Select(section => section.Path).ToHashSet();
        Console.WriteLine("Sezioni aggiornate: " + string.Join(", ", changed));
        Check(changed.Contains(CharacterFixture.Inventory) && changed.Contains(CharacterFixture.Finances),
            "Acquisto privo di aggiornamenti a inventario e finanze.");
        foreach (var file in new[] { "anagrafica", "aspetto", "biografia", "capacita" })
            Check(!changed.Contains(ProtagonistWiki.Prefix + file + ".md"), "Sezione estranea riscritta: " + file);

        var reopened = new CampaignStore(catalog, saves);
        var saved = reopened.Read(path);
        Check(saved.GameMasterSession != null && saved.GameMasterSession != runner.Preparation && saved.PreparationSession == null,
            "Il primo intento deve avviare una sessione indipendente.");
        Console.WriteLine("OK sessione di preparazione distinta dalla sessione di gioco.");
        var inventory = saved.Wiki[CharacterFixture.Inventory];
        Check(inventory.Contains("quaderno", StringComparison.OrdinalIgnoreCase) &&
            inventory.Contains("matita", StringComparison.OrdinalIgnoreCase) &&
            Number(saved.Wiki[CharacterFixture.Finances], 34) &&
            reopened.LoadView(path).CharacterSections.SequenceEqual(purchase.CharacterSections),
            "Inventario o saldo incoerenti alla riapertura.");
        var state = Path.Combine(path, $"revisione_{saved.Revision:D8}", "stato.json");
        using var json = JsonDocument.Parse(File.ReadAllText(state));
        Check(!json.RootElement.TryGetProperty("sheet", out _), "Scheda duplicata nello stato.");
        var advice = await new GameEngine(reopened, runner).AdviseAsync(path,
            "Controlla le mie finanze e il mio inventario. Quanti denanti mi restano, in cifre? Che cosa ho appena comprato?", default);
        string reply = advice.AdvisorChat[^1].Text;
        Console.WriteLine(reply);
        Check(advice.Turn == purchase.Turn && advice.CharacterSections.SequenceEqual(purchase.CharacterSections) &&
            Number(reply, 34) && reply.Contains("quaderno", StringComparison.OrdinalIgnoreCase),
            "Il Consulente non ha recuperato il saldo o l'acquisto.");
        Console.WriteLine("OK scheda, inventario, finanze, riapertura e consulenza a tempo fermo.");
    }

    private sealed class SessionProbe(IAgentRunner runner) : IAgentRunner
    {
        public AgentSession? Preparation { get; private set; }

        public async Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
        {
            if (request.Role != AgentRole.GameMaster) return await runner.RunAsync(request, ct);
            using var json = JsonDocument.Parse(request.Context);
            var context = json.RootElement;
            bool preparing = context.GetProperty("turn").GetInt32() == 0;
            if (preparing)
                Check(request.Conversation?.Previous == Preparation, "Conversazione di preparazione interrotta.");
            else
                Check(request.Conversation is { Previous: null } && context.GetProperty("recentScenes").GetArrayLength() == 1 &&
                    !context.TryGetProperty("characterConversation", out _) && !context.TryGetProperty("defaultProfile", out _),
                    "La prima azione deve ricevere solo la narrazione dell’apertura come dialogo recente.");
            var result = await runner.RunAsync(request, ct);
            if (preparing)
            {
                Check(result.Session != null && (Preparation == null || Preparation == result.Session),
                    "La CLI ha cambiato sessione durante la preparazione.");
                Preparation = result.Session;
            }
            return result;
        }
    }

    private static bool Number(string text, int number) => Regex.IsMatch(text, $@"\b{number}\b");

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }
}
