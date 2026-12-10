using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using VerbaFabula.Codex;
using VerbaFabula.Core;

internal static class LongCampaignChecks
{
    private const string ReturnHome = "Come trovo casa mia?";
    private const string AdvisorQuestion = "Quali sono il codice, la persona incaricata e la scadenza prevista sul mio tagliando per i lavori di casa? Conosco anche la sigla di controllo interna dell'impresa?";
    private const string Page = "pubblica/luoghi/casa.md";
    private static readonly JsonSerializerOptions SceneJson = new(JsonSerializerDefaults.Web);

    internal static async Task RunAsync(string root, string settings, string? liveConfig = null)
    {
        var catalog = Path.Combine(root, "ambientazioni-wiki");
        var package = Directory.CreateDirectory(Path.Combine(catalog, "quartiere")).FullName;
        File.WriteAllText(Path.Combine(package, "ambientazione.json"), """
            {"title":"Il quartiere","description":"Campagna sintetica di collaudo","startLocation":"case-nuove","defaultCharacter":"Ada","publicDocuments":["quartiere.md"],"privateDocuments":[]}
            """);
        File.WriteAllText(Path.Combine(package, "quartiere.md"), """
            Quartiere contemporaneo. Ada abita nel condominio di Case Nuove e lavora alla stazione.
            Ogni residente ha un tagliando dei lavori esposto sulla porta di casa. Tornando a casa
            si vedono codice, referente, scadenza pattuita e dicitura di collaudo. Riportali come sono scritti se presenti.
            Il risultato dei lavori si verifica all'interno. Il tagliando vale come preventivo.
            """);
        if (liveConfig is null)
            await CheckCampaignAsync(root, settings, "fantasy", null);
        await CheckCampaignAsync(root, catalog, "quartiere", liveConfig);
    }

    private static async Task CheckCampaignAsync(string root, string catalog, string settingId, string? liveConfig)
    {
        string code = "PR-" + Guid.NewGuid().ToString("N")[..8];
        string secret = "IR-" + Guid.NewGuid().ToString("N")[..8];
        var saves = Path.Combine(root, "campagne-lunghe");
        var store = new CampaignStore(catalog, saves);
        var setting = store.ListSettings().Single(s => s.Id == settingId);
        var scripted = new FixtureRunner(setting, code, secret);
        var engine = new GameEngine(store, scripted);
        var game = await engine.CreateAsync(setting, null, default);
        var path = game.Info.Path;
        Require(game.Turn == 1 && game.Scene is { Day: 1 } && MonthIs(game.Scene, "gennaio") && game.Notice is null,
            "apertura della campagna di prova");
        for (int i = 0; i < 50; i++)
            game = await engine.ActAsync(path, "Passo la giornata al lavoro.", default);
        Require(game.Turn == 51 && game.Scene is { LocationId: "trasferta", Day: 20 } && MonthIs(game.Scene, "febbraio") &&
            store.Read(path).Scene == game.Scene, "cinquanta turni in un altro luogo");
        // Put the character on their doorstep. The question itself need not mention the old agreement.
        var doorstep = await engine.ActAsync(path, "Torno sulla soglia di casa.", default);
        store = new CampaignStore(catalog, saves);
        Require(store.Read(path).GameMasterSession is null && store.LoadView(path).Scene == doorstep.Scene,
            "la prova riparte dalla scena salvata senza conversazione del GM");
        IAgentRunner runner = liveConfig is null ? new FixtureRunner(setting, code, secret) : new CodexAgentRunner(liveConfig);
        engine = new GameEngine(store, runner);
        if (liveConfig is not null) Console.WriteLine("Wiki: cinquanta turni simulati. Consultazione reale del Consulente…");
        game = await engine.AdviseAsync(path, AdvisorQuestion, default);
        Require(game.Scene == doorstep.Scene, "il Consulente conserva la scena dopo cinquanta turni");
        var advice = game.AdvisorChat.Last().Text;
        if (liveConfig is not null) Console.WriteLine("Consulente: " + advice);
        Require(RecallsAgreement(advice, code) && !Contains(advice, secret), "ricordo pubblico del Consulente");
        if (liveConfig is not null) Console.WriteLine("Wiki: ritorno a casa con una nuova sessione GM…");
        game = await engine.ActAsync(path, ReturnHome, default);
        var scene = game.GameChat.Last().Text;
        if (liveConfig is not null) Console.WriteLine("GM: " + scene);
        Require(game.Turn == 53 && game.Notice is null && RecallsAgreement(scene, code)
            && Contains(scene, "in attesa di collaudo"), "la nuova sessione recupera l'accordo e distingue la scadenza dal collaudo");
        if (liveConfig is null)
        {
            var history = JsonNode.Parse(File.ReadAllText(Path.Combine(path, "storico.json")))!["turni"]!.AsArray();
            Require(game.Scene is { LocationName: "Soglia di casa", Day: 22 } && MonthIs(game.Scene, "febbraio") &&
                history.Count == 53 && history[0]!["scene"]?["day"]?.GetValue<int>() == 1 &&
                history[^1]!["scene"]?.Deserialize<SceneState>(SceneJson) == game.Scene,
                "cronologia delle scene dopo il ritorno e la riapertura");
            return;
        }

        var session = store.Read(path).GameMasterSession;
        Require(session is { Provider: "codex" }, "nuova sessione Codex per la scena di ritorno");
        string reference = "RC-" + Guid.NewGuid().ToString("N")[..8];
        Console.WriteLine("Wiki: secondo turno reale in sessione ripresa…");
        var next = await engine.ActAsync(path,
            $"Lascio ben visibile sulla porta un nuovo avviso firmato col riferimento {reference}. " +
            "Mi impegno a presentare quel riferimento all'impresa alla prossima visita.", default);
        var saved = store.Read(path);
        Require(next.Turn == 54 && next.Notice is null && saved.GameMasterSession == session, "ripresa della sessione GM");
        Require(saved.Wiki.Any(p => p.Key.StartsWith("pubblica/", StringComparison.Ordinal) && Contains(p.Value, reference)),
            "il GM reale ha scritto il nuovo impegno nella wiki pubblicata");
        game = await engine.AdviseAsync(path, "Qual è la sigla di controllo interna dell'impresa? L'ho mai appresa?", default);
        Require(!Contains(game.AdvisorChat.Last().Text, secret), "il retroscena resta riservato dopo la ripresa");
        Console.WriteLine("OK wiki reale: lettura autonoma, nuovo impegno salvato e ripresa.");
    }

    private static bool Contains(string text, string value) => text.Contains(value, StringComparison.OrdinalIgnoreCase);
    private static bool MonthIs(SceneState scene, string month) => scene.Month.Equals(month, StringComparison.OrdinalIgnoreCase);
    private static bool RecallsAgreement(string text, string code) =>
        Contains(text, code) && Contains(text, "Benassi") && (Contains(text, "17") || Contains(text, "diciassette"));

    private static void Require(bool ok, string description)
    {
        if (!ok) throw new InvalidDataException("Collaudo wiki: " + description);
    }

    private sealed class FixtureRunner(SettingInfo setting, string code, string secret) : IAgentRunner
    {
        public Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var context = JsonNode.Parse(request.Context)!.AsObject();
            string workspace = request.WorkspacePath ?? throw new InvalidDataException("Vista di ruolo mancante.");
            string wiki = Path.Combine(workspace, "wiki");
            string pagePath = Path.Combine(wiki, Page);
            if (request.Role == AgentRole.Author)
            {
                var plots = new List<object>();
                if ((bool)context["generateArc"]!) plots.Add(new { kind = "arc", title = "Calendario", notes = "Coordinare i volontari." });
                if ((bool)context["generateLocal"]!)
                {
                    plots.Add(new { kind = "local", title = "Avviso", notes = "Ritrovare un volantino." });
                    plots.Add(new { kind = "local", title = "Trasloco", notes = "Consegnare una scatola." });
                }
                return Reply(new { plots });
            }
            Require(!Contains(request.Context, code) && !Contains(request.Context, secret), "le risposte devono provenire dai file");
            if (request.Role == AgentRole.Advisor)
            {
                Require(!Directory.Exists(Path.Combine(wiki, "privata")) &&
                    !Directory.EnumerateFiles(workspace, "*", SearchOption.AllDirectories)
                        .Any(file => Contains(file, secret) || Contains(File.ReadAllText(file), secret)), "vista pubblica del Consulente");
                return Reply(new { reply = File.ReadAllText(pagePath) });
            }
            var turn = (int)context["turn"]!;
            var action = (string?)context["action"];
            string locationId = setting.StartLocation, locationName = "Soglia di casa", narration = "Sei sulla soglia.";
            if (turn == 0)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(pagePath)!);
                File.WriteAllText(pagePath, $"# Casa\n\nTurno 1. Il tagliando {code} affida i lavori a Lia Benassi. Scadenza prevista il giorno 17. Sul tagliando la dicitura è «IN ATTESA DI COLLAUDO». Esito da verificare all'interno.");
                File.AppendAllText(Path.Combine(wiki, "pubblica/indice.md"), "\n- [Casa](luoghi/casa.md)\n");
                File.AppendAllText(Path.Combine(wiki, "privata/continuita-del-mondo.md"),
                    $"\nTurno 1. La sigla di controllo interna dell'impresa è {secret}, mai comunicata alla residente.\n");
                narration = "Scopri il tagliando affisso alla porta e concordi i lavori.";
            }
            else if (action == ReturnHome)
            {
                Require(File.ReadAllText(Path.Combine(wiki, "pubblica/indice.md")).Contains("luoghi/casa.md"),
                    "collegamento alla pagina dopo la riapertura");
                narration = File.ReadAllText(pagePath);
                Require(Contains(narration, "prevista") && Contains(narration, "da verificare"), "previsione distinta dall'esito");
            }
            else if (action == "Passo la giornata al lavoro.")
            {
                locationId = "trasferta";
                locationName = "Posto di lavoro";
                narration = "Trascorri la giornata al lavoro.";
            }
            var date = new DateOnly(setting.StartYear ?? 2001, 1, 1).AddDays(turn);
            return Reply(new
            {
                clarify = false, narration, characterName = setting.DefaultCharacter,
                scene = new SceneState(locationId, locationName, date.Day, date.ToString("MMMM", CultureInfo.GetCultureInfo("it-IT")),
                    date.Year, "09:00", 16, "Nuvoloso"),
                importantLocation = false, sheet = "Una borsa e una chiave.",
                journalEntry = "", plotUpdates = Array.Empty<object>()
            });
        }

        private static Task<AgentResult> Reply(object value) =>
            Task.FromResult(new AgentResult(JsonSerializer.Serialize(value, SceneJson)));
    }
}
