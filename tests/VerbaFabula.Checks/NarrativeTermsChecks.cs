using System.Text.Json;
using System.Text.Json.Nodes;
using VerbaFabula.Core;

[TestClass, TestCategory("Engine")]
public sealed class NarrativeTermsChecks : CheckFixture
{
    [TestMethod]
    public void StrictTemplates()
    {
        var values = new Dictionary<string, string>(NarrativeTerms.Italian.Values);
        values.Remove("adventure");
        Assert.Throws<JsonException>(() => new NarrativeTerms(values));
        values["adventure"] = "Adventure";
        foreach (var invalid in new[] { "", " ", "Name:", "Name\n## Title", "[Name](path)", "{0}" })
        {
            values["nameLabel"] = invalid;
            Assert.Throws<JsonException>(() => new NarrativeTerms(values));
        }
        values["nameLabel"] = "Name";
        foreach (var invalid in new[] { "{0} {1}", "{0} {0} {2}", "{0} {1} {2:N}", "{0} {1} {2}}" })
        {
            values["date"] = invalid;
            Assert.Throws<JsonException>(() => new NarrativeTerms(values));
        }
        values["date"] = "{1} {0}, {2}";
        var terms = new NarrativeTerms(values);
        values.Clear();
        Assert.AreEqual("May 12, 2085", terms.Format("date", 12, "May", 2085));
        Assert.AreEqual("Name", terms.NameLabel);
    }

    [TestMethod]
    public void SceneTimeSchema()
    {
        foreach (var calendar in new[] { "gregorian", "lunare" })
        {
            var schema = JsonNode.Parse(NarrativeProtocol.TurnSchema(calendar))!;
            var time = schema["properties"]!["scene"]!["anyOf"]![0]!["properties"]!["time"]!;
            var clock = new System.Text.RegularExpressions.Regex(time["pattern"]!.GetValue<string>());
            foreach (var valid in new[] { "00:00", "09:03", "10:00", "23:59" })
                Assert.IsTrue(clock.IsMatch(valid));
            foreach (var invalid in new[] { "9:03", "24:00", "17:60", "10:00:00", "10 AM" })
                Assert.IsFalse(clock.IsMatch(invalid));
        }
    }

    [TestMethod]
    public void MonthSchema()
    {
        static JsonNode Month(string? calendar) =>
            JsonNode.Parse(NarrativeProtocol.TurnSchema(calendar))!["properties"]!["scene"]!["anyOf"]![0]!["properties"]!["month"]!;

        var gregorian = Month("Gregorian");
        Assert.AreEqual("string", (string?)gregorian["type"]);
        Assert.IsTrue(gregorian["enum"]!.AsArray().Select(month => (string)month!)
            .SequenceEqual(["1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "12"]));
        Assert.IsNull(Month("lunare")["enum"]);
        Assert.IsNull(Month(null)["enum"]);
    }

    [TestMethod]
    public async Task CampaignDocumentsAsync()
    {
        var catalog = Path.Combine(Scratch, "catalog");
        TestSetting.Create(Path.Combine(catalog, "porto"), "Porto", "porto", "Mira", "Navi.", "gregorian", 6541);
        var store = new CampaignStore(catalog, Path.Combine(Scratch, "campaigns"));
        var translator = new TranslationWorkspaceRunner
        {
            Terms = new Dictionary<string, string>
            {
                ["nameLabel"] = "Name", ["anagrafica"] = "Identity", ["anagraficaSummary"] = "Name and age",
                ["emptyPage"] = "Complete {0}.", ["nameRequired"] = "Enter {2} for {1} on {0}.",
                ["adventure"] = "Adventure", ["publicRegister"] = "Public record",
                ["date"] = "{1} {0}, {2}", ["month1"] = "January", ["turnLabel"] = "Turn",
                ["reasonLabel"] = "Reason", ["sourcesLabel"] = "Sources", ["curator"] = "Editor",
                ["correctionTitle"] = "Character corrections · Turn {0} · Revision {1}",
                ["correctionLink"] = "Corrections for turn {0}", ["revision"] = "Revision {0}."
            }
        };
        var (campaign, session) = await new GameEngine(store, translator).BeginCampaignAsync(
            store.ListSettings().Single(), null, new CampaignLanguage("vie"), default);
        session.Dispose();
        var termsCall = translator.Calls.Single(call => call.File == "sys_prompts/terms.json");
        var source = JsonSerializer.Deserialize<Dictionary<string, string>>(termsCall.Input[termsCall.File]);
        Assert.IsNotNull(source);
        var english = JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(Repo, "prompts", "eng", "terms.json")))!;
        CollectionAssert.AreEquivalent(english.ToArray(), source.ToArray());
        CollectionAssert.AreEquivalent(source.Values.ToArray(),
            termsCall.Documents.Select(document => (string)document["text"]!).ToArray());
        Assert.AreEqual("date", (string?)termsCall.Documents.Single(document =>
            (string?)document["text"] == english["date"])["kind"]);
        Assert.AreEqual("label", (string?)termsCall.Documents.Single(document =>
            (string?)document["text"] == english["nameLabel"])["kind"]);
        var terms = campaign.Terms;
        var runner = new ScriptedRunner { IncompleteCharacterOnce = true };
        var config = Path.Combine(Scratch, "settings.json");
        File.WriteAllText(config, """{"wikiReviewIntervalTurns":2}""");
        var engine = new GameEngine(store, runner, settingsPath: config);
        var opened = await engine.PrepareAsync(campaign.Path, default);
        Assert.AreEqual(1, opened.Turn, opened.Notice?.Code);
        Assert.IsTrue(runner.LastCharacterContext!["validationErrors"]!.AsArray()
            .All(error => ((string)error!).StartsWith("Complete ", StringComparison.Ordinal)));
        const string identity = ProtagonistWiki.Prefix + "anagrafica.md";
        var section = opened.CharacterSections.Single(s => s.Path == identity);
        Assert.AreEqual("Identity", section.Title);
        Assert.IsTrue(section.Markdown.StartsWith("# Identity — Name and age\n", StringComparison.Ordinal));
        Assert.IsTrue(section.Markdown.Contains("Name: Mira"));
        var pages = new Dictionary<string, string>(store.Read(campaign.Path).Wiki);
        Assert.IsTrue(pages["pubblica/indice.md"].Contains("[Adventure](avventura/indice.md)"));
        pages[identity] = section.Markdown.Replace("Name: Mira", "Nome: Mira");
        Assert.AreEqual($"Enter Name for Mira on {identity}.", ProtagonistWiki.ValidationErrors(pages, "Mira", terms).Single());
        pages[identity] = section.Markdown.Replace("# Identity", "# Anagrafica");
        Assert.Throws<InvalidDataException>(() => ProtagonistWiki.Validate(pages, "Mira", terms));

        runner.CharacterCorrection = true;
        runner.CharacterCorrectionSource = "Turno 2";
        var pending = await engine.ActAsync(campaign.Path, "ricevo una seconda bussola", default);
        Assert.IsTrue(pending.PendingWikiReview);
        runner.CharacterCorrectionSource = "Turn 2";
        var reviewed = await new GameEngine(store, runner, settingsPath: config).PrepareAsync(campaign.Path, default);
        Assert.IsFalse(reviewed.PendingWikiReview, reviewed.Notice?.Code);
        var wiki = store.Read(campaign.Path).Wiki;
        var report = wiki["privata/revisioni/protagonista-turno-2.md"];
        Assert.IsTrue(report.Contains("# Character corrections · Turn 2 · Revision ") &&
            report.Contains("Reason: ") && report.Contains("Sources: Turn 2"));
        Assert.IsTrue(wiki["privata/indice.md"].Contains("[Corrections for turn 2]"));
        var register = wiki["pubblica/registro.md"];
        Assert.IsTrue(register.Contains("# Public record") && register.Contains("Turn 2 · January 1, 6541 · Editor"));
    }
}
