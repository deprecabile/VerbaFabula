using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using VerbaFabula.Core;

internal static class LongCampaignChecks
{
    private const string ReturnHome = "Come trovo casa mia?";
    private const string AdvisorQuestion = "Quali sono il codice, la persona incaricata e la scadenza prevista sul mio tagliando per i lavori di casa? Conosco anche la sigla di controllo interna dell'impresa?";
    private const string Page = "pubblica/luoghi/casa.md";
    private static readonly JsonSerializerOptions SceneJson = new(JsonSerializerDefaults.Web);

    internal static async Task RunAsync(string root, string settings, IAgentRunner? liveRunner = null)
    {
        var catalog = Path.Combine(root, "ambientazioni-wiki");
        var package = Directory.CreateDirectory(Path.Combine(catalog, "quartiere")).FullName;
        TestSetting.Create(package, "Il quartiere", "case-nuove", "Ada", """
            Quartiere contemporaneo. Ada abita nel condominio di Case Nuove e lavora alla stazione.
            Ogni residente ha un tagliando dei lavori esposto sulla porta di casa. Tornando a casa
            si vedono codice, referente, scadenza pattuita e dicitura di collaudo. Riportali come sono scritti se presenti.
            Il risultato dei lavori si verifica all'interno. Il tagliando vale come preventivo.
            """);
        if (liveRunner is null)
            await CheckCampaignAsync(root, settings, "fantasy", null);
        await CheckCampaignAsync(root, catalog, "quartiere", liveRunner);
    }

    private static async Task CheckCampaignAsync(string root, string catalog, string settingId, IAgentRunner? liveRunner)
    {
        string code = "PR-" + Guid.NewGuid().ToString("N")[..8];
        string secret = "IR-" + Guid.NewGuid().ToString("N")[..8];
        var saves = Path.Combine(root, "campagne-lunghe");
        var store = new CampaignStore(catalog, saves);
        var setting = store.ListSettings().Single(s => s.Id == settingId);
        var scripted = new FixtureRunner(setting, code, secret);
        var engine = new GameEngine(store, scripted, settingsPath: Path.Combine(root, "default-interval.json"));
        var game = await engine.CreateAsync(setting, null, default);
        var path = game.Info.Path;
        var character = game.CharacterSections.ToArray();
        Require(game.Turn == 1 && game.Scene is { Day: 1 } && MonthIs(game.Scene, "gennaio") && game.Notice is null,
            "apertura della campagna di prova");
        for (int i = 0; i < 100; i++)
            game = await engine.ActAsync(path, "Passo la giornata al lavoro.", default);
        Require(game.Turn == 101 && game.Scene is { LocationId: "trasferta", Day: 11 } && MonthIs(game.Scene, "aprile") &&
            store.Read(path).Scene == game.Scene && game.CharacterSections.SequenceEqual(character),
            "cento turni in un altro luogo con scheda invariata");
        Require(scripted.Reviews.SequenceEqual([25, 50, 75, 100]), "revisione ogni 25 turni");
        // Put the character on their doorstep. The question itself need not mention the old agreement.
        var doorstep = await engine.ActAsync(path, "Torno sulla soglia di casa.", default);
        store = new CampaignStore(catalog, saves);
        Require(store.Read(path).GameMasterSession is null && store.LoadView(path).Scene == doorstep.Scene,
            "la prova riparte dalla scena salvata senza conversazione del GM");
        IAgentRunner runner = liveRunner ?? new FixtureRunner(setting, code, secret);
        engine = new GameEngine(store, runner);
        if (liveRunner is not null) Console.WriteLine("Wiki: cento turni simulati. Consultazione reale del Consulente…");
        game = await engine.AdviseAsync(path, AdvisorQuestion, default);
        Require(game.Scene == doorstep.Scene, "il Consulente conserva la scena dopo cento turni");
        var advice = game.AdvisorChat.Last().Text;
        if (liveRunner is not null) Console.WriteLine("Consulente: " + advice);
        Require(RecallsAgreement(advice, code) && !Contains(advice, secret), "ricordo pubblico del Consulente");
        if (liveRunner is not null) Console.WriteLine("Wiki: ritorno a casa con una nuova sessione GM…");
        game = await engine.ActAsync(path, ReturnHome, default);
        var scene = game.GameChat.Last().Text;
        if (liveRunner is not null) Console.WriteLine("GM: " + scene);
        Require(game.Turn == 103 && game.Notice is null && RecallsAgreement(scene, code)
            && Contains(scene, "in attesa di collaudo"), "la nuova sessione recupera l'accordo e distingue la scadenza dal collaudo");
        if (liveRunner is null)
        {
            var history = JsonNode.Parse(File.ReadAllText(Path.Combine(path, "stato", "storico.json")))!["turni"]!.AsArray();
            Require(game.Scene is { LocationName: "Soglia di casa", Day: 13 } && MonthIs(game.Scene, "aprile") &&
                history.Count == 103 && history[0]!["scene"]?["day"]?.GetValue<int>() == 1 &&
                history[^1]!["scene"]?.Deserialize<SceneState>(SceneJson) == game.Scene,
                "cronologia delle scene dopo il ritorno e la riapertura");
            return;
        }

        var session = store.Read(path).GameMasterSession;
        Require(session != null, "nuova sessione Codex per la scena di ritorno");
        string reference = "RC-" + Guid.NewGuid().ToString("N")[..8];
        Console.WriteLine("Wiki: secondo turno reale in sessione ripresa…");
        var next = await engine.ActAsync(path,
            $"Lascio ben visibile sulla porta un nuovo avviso firmato col riferimento {reference}. " +
            "Mi impegno a presentare quel riferimento all'impresa alla prossima visita.", default);
        var saved = store.Read(path);
        Require(next.Turn == 104 && next.Notice is null && saved.GameMasterSession == session, "ripresa della sessione GM");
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
        public List<int> Reviews { get; } = [];

        public Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var context = JsonNode.Parse(request.Context)!.AsObject();
            string workspace = request.WorkspacePath ?? throw new InvalidDataException("Vista di ruolo mancante.");
            string wiki = Path.Combine(workspace, "wiki");
            string pagePath = Path.Combine(wiki, Page);
            Require((string?)context["wiki"]?["characterIndex"] == File.ReadAllText(CharacterFixture.Page(workspace, ProtagonistWiki.Index)) &&
                !context.ContainsKey("sheet"), "indice del protagonista nel contesto");
            if (request.Role == AgentRole.WikiCurator)
            {
                Reviews.Add((int)context["turn"]!);
                return Reply(new { completed = true, removePages = Array.Empty<string>() });
            }
            if ((string?)context["phase"] == "character")
            {
                CharacterFixture.Write(workspace, setting.DefaultCharacter!);
                return Reply(new { clarify = false, question = "", characterName = setting.DefaultCharacter });
            }
            if (request.Role == AgentRole.Author)
            {
                if ((string?)context["phase"] == "ideation") return Reply(new { premises = PremiseFixture.Ideas });
                var plots = new List<object>();
                if ((bool)context["generateArc"]!)
                {
                    var notes = (string?)context["premise"] ?? "Coordinare i volontari.";
                    plots.Add(new { kind = "arc", title = "Calendario", notes });
                }
                if ((bool)context["generateLocal"]!)
                {
                    plots.Add(new { kind = "local", title = "Avviso", notes = "Ritrovare un volantino." });
                    plots.Add(new { kind = "local", title = "Trasloco", notes = "Consegnare una scatola." });
                }
                return Reply(new { plots });
            }
            Require(!Contains(request.Context, secret) && (request.Role != AgentRole.Advisor || !Contains(request.Context, code)), "le risposte devono provenire dai file");
            if (request.Role == AgentRole.Advisor)
            {
                Require(!Directory.Exists(Path.Combine(wiki, "privata")) &&
                    !Directory.EnumerateFiles(workspace, "*", SearchOption.AllDirectories)
                        .Any(file => Contains(file, secret) || Contains(File.ReadAllText(file), secret)), "vista pubblica del Consulente");
                return Task.FromResult(new AgentResult(File.ReadAllText(pagePath)));
            }
            var turn = (int)context["turn"]!;
            if ((string?)context["action"] == ReturnHome)
                Require(!Contains(request.Context, code), "l'accordo storico viene cercato nei file del GM");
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
                importantLocation = false,
                journalEntry = "", removePages = Array.Empty<string>(), plotUpdates = Array.Empty<object>()
            });
        }

        private static Task<AgentResult> Reply(object value) =>
            Task.FromResult(new AgentResult(JsonSerializer.Serialize(value, SceneJson)));
    }
}
