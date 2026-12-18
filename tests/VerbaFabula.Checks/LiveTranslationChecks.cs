using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using VerbaFabula.Agents;
using VerbaFabula.Application;
using VerbaFabula.Core;

internal static class LiveTranslationChecks
{
    internal static async Task RunAsync(string root, string repo, CliProvider provider,
        string target = "vie", string effort = "medium", bool sample = false)
    {
        var (pattern, action, question) = LanguageProbe(target);
        var settings = Path.Combine(root, "ambientazioni");
        string id = sample ? "borgo" : "high_fantasy";
        string sourceLanguage = sample || target == "eng" ? "ita" : "eng";
        var source = Path.Combine(settings, id, sourceLanguage);
        if (sample) WriteSample(source);
        else SettingPackage.CopyTo(Path.Combine(repo, "ambientazioni", id, sourceLanguage), source);
        bool translatePrompts = !Directory.Exists(Path.Combine(repo, "prompts", target));
        var store = new CampaignStore(settings, Path.Combine(root, "campagne"));
        var preferences = new AgentPreferencesStore(repo, Path.Combine(root, "profili-live"));
        var configuration = preferences.Load() with { Active = provider };
        if (provider == CliProvider.Codex)
        {
            var profile = configuration.Profile(provider);
            var roles = profile.Roles;
            if (sample)
                foreach (var role in Enum.GetValues<AgentRole>())
                    roles = roles.SetItem(role, new RoleOptions("gpt-6-luna", "low"));
            configuration = configuration.WithProfile(provider, profile with
            {
                Roles = roles.SetItem(AgentRole.Translator, new RoleOptions("gpt-6-luna", effort))
            });
            Console.WriteLine($"Traduttore gpt-6-luna {effort}, {sourceLanguage} → {target}");
        }
        else if (provider == CliProvider.ClaudeCode)
            configuration = configuration.WithProfile(provider, LiveAgents.ClaudeProfile(configuration.Profile(provider)));
        preferences.Save(configuration);
        bool ExpectedLanguage(string text) => Regex.IsMatch(text.Normalize(NormalizationForm.FormC), pattern,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        Assert.IsTrue(preferences.Discover().Available.Any(cli => cli.Id == provider));
        var probe = new Probe(new ConfiguredAgentRunner(preferences));
        var session = new GameSessionManager(store, probe);
        try
        {
            session.SetLanguages("eng", new(target));
            Check(await session.RefreshCatalogAsync());
            Assert.IsTrue(session.Current.Catalog.Settings.Single().TranslationNeeded);
            var scenarioTime = Stopwatch.StartNew();
            var creation = await session.CreateCampaignAsync(id, null);
            Console.WriteLine($"Totale Traduttore: {probe.TranslationTime.TotalSeconds:F2} s in {probe.Translations} invocazioni");
            Check(creation);
            Console.WriteLine($"Apertura inclusa traduzione: {scenarioTime.Elapsed.TotalSeconds:F2} s");
            var opening = session.Current.Campaign!;
            int files = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).Count()
                + (translatePrompts ? NarrativeInstructions.Files.Length + 1 : 0);
            Assert.AreEqual(files, probe.Translations);
            Assert.IsTrue(opening is { Turn: 1, NeedsPreparation: false } && opening.Language.Code == target);
            int translations = probe.Translations;
            var path = store.ListCampaigns().Single().Path;
            var data = store.Read(path);
            Assert.IsTrue(data.Language.Code == target && data.Setting.Language == target);
            Assert.IsTrue(CampaignWiki.Inspect(data.Wiki).Count == 0);
            Assert.IsTrue(ExpectedLanguage(data.Setting.Description) && ExpectedLanguage(data.Wiki["pubblica/indice.md"]));
            foreach (var name in NarrativeInstructions.Files)
                Assert.IsTrue(ExpectedLanguage(File.ReadAllText(Path.Combine(path, "prompts", name))), name);
            Assert.IsTrue(ExpectedLanguage(opening.GameChat[^1].Text));
            Check(await session.ActAsync(opening.SessionId, action));
            Assert.AreEqual(2, session.Current.Campaign!.Turn);
            Assert.IsTrue(ExpectedLanguage(session.Current.Campaign.GameChat[^1].Text));
            Check(await session.AdviseAsync(opening.SessionId, question));
            Assert.IsTrue(ExpectedLanguage(session.Current.Campaign!.AdvisorChat[^1].Text));
            Check(await session.LeaveCampaignAsync(opening.SessionId));
            Assert.IsFalse(session.Current.Catalog.Settings.Single().TranslationNeeded);
            session.SetLanguages("ita", null);
            Check(await session.LoadCampaignAsync(session.Current.Catalog.Campaigns.Single().Selection));
            Assert.IsTrue(session.Current.Campaign is { Turn: 2 } loaded && loaded.Language.Code == target);
            Console.WriteLine($"Scenario completo: {scenarioTime.Elapsed.TotalSeconds:F2} s");
            var warm = Stopwatch.StartNew();
            var engine = new GameEngine(store, probe);
            var (second, lease) = await engine.BeginCampaignAsync(store.ListSettings().Single(), null, new(target), default);
            using (lease)
            {
                warm.Stop();
                Assert.AreEqual(translations, probe.Translations);
                Assert.AreNotEqual(data.CampaignId, second.CampaignId);
                Assert.AreEqual(data.Setting.Title, second.Setting.Title);
                Assert.AreEqual(data.Terms.NameLabel, second.Terms.NameLabel);
                Assert.AreEqual(0, second.Turn);
                Console.WriteLine($"Seconda campagna prima della scena: {warm.Elapsed.TotalMilliseconds:F0} ms, 0 traduzioni");
            }
        }
        finally { await session.ShutdownAsync(); }
    }

    private static void Check(CommandResult result) =>
        Assert.AreEqual(CommandOutcome.Completed, result.Outcome, result.Message is null ? null :
            string.Join(", ", result.Message.Details.Prepend(result.Message).Select(m => m.Code + " " + m.Arguments.GetValueOrDefault("stage"))));

    // Script and common words are smoke indicators, not a linguistic quality score.
    private static (string Pattern, string Action, string Question) LanguageProbe(string code) => code switch
    {
        "vie" => (@"[ăâđêôơưẠ-ỹ]", "Tôi quan sát xung quanh và tìm lối đi gần nhất.",
            "Tôi đang ở đâu và nên chú ý điều gì?"),
        "eng" => (@"\b(the|and|you|your|from|of|to|is|with|for)\b", "I look around and find the nearest path.",
            "Where am I and what should I pay attention to?"),
        "spa" => (@"\b(el|los|las|una|del|con|su|sus|por|que|y|en|para)\b", "Miro a mi alrededor en busca de un camino.",
            "¿Dónde estoy y a qué debo prestar atención?"),
        "fra" => (@"\b(les|une|des|du|un|dans|vous|tu|suis|est|sur|sous|avec|pour|et|au)\b",
            "Je regarde autour de moi pour trouver un chemin.", "Où suis-je et à quoi dois-je faire attention ?"),
        "deu" => (@"\b(der|die|das|ein|eine|ist|im|und|du|für|dem|den|mit)\b",
            "Ich schaue mich nach einem Weg um.", "Wo bin ich und worauf sollte ich achten?"),
        "tur" => ("[ıİşŞğĞçÇ]", "Etrafa bakıp bir yol arıyorum.", "Neredeyim ve nelere dikkat etmeliyim?"),
        "zho-hans" => (@"[\u4e00-\u9fff]{3,}", "我环顾四周，寻找一条路。", "我在哪里？需要注意什么？"),
        "jpn" => (@"[\u3041-\u309f]", "周りを見回して道を探します。", "ここはどこですか。何に気をつければいいですか。"),
        _ => throw new ArgumentOutOfRangeException(nameof(code))
    };

    private static void WriteSample(string path) => SettingPackage.Write(path, """
        {
          "formatVersion": 2, "language": "ita", "title": "Il ponte dei venti",
          "description": "La tua storia comincia sul ponte di un piccolo villaggio sul fiume. Una campana suona nella nebbia e le barche tornano al porto.",
          "startLocation": "porto", "defaultCharacter": "Mira", "calendar": "gregorian",
          "startYear": 1321, "properNames": ["Mira"]
        }
        """, "# Mira\n\nMira è una barcaiola di trent'anni. Ha una corda, un mantello, dieci monete e una barca. Vuole trovare suo fratello.",
        new Dictionary<string, string>
        {
            ["pubblica/indice.md"] = "# Il villaggio\n\nIl ponte collega le due rive del fiume. Una strada scende al porto e una sale alla torre.",
            ["privata/indice.md"] = "# Il mistero della campana\n\nIl custode ha trovato una barca vuota e chiede aiuto con tre rintocchi."
        });

    private sealed class Probe(ConfiguredAgentRunner runner) : IAgentRunner, ICampaignModelPlanner
    {
        public Task<IReadOnlyList<CampaignModelCheck>> PlanModelChecksAsync(IReadOnlyList<AgentRole> roles, CancellationToken ct) =>
            runner.PlanModelChecksAsync(roles, ct);

        public int Translations { get; private set; }
        public TimeSpan TranslationTime { get; private set; }

        public async Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
        {
            if (request.Role == AgentRole.Translator) Translations++;
            Console.WriteLine($"{request.Role} · {Translations}");
            var elapsed = Stopwatch.StartNew();
            try { return await runner.RunAsync(request, ct); }
            finally
            {
                elapsed.Stop();
                Console.WriteLine($"{request.Role}: {elapsed.Elapsed.TotalSeconds:F2} s");
                if (request.Role == AgentRole.Translator) TranslationTime += elapsed.Elapsed;
            }
        }
    }
}
