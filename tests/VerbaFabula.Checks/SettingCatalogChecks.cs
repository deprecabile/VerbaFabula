using VerbaFabula.Core;

[TestClass, TestCategory("Store")]
public sealed class SettingCatalogChecks : CheckFixture
{
    [TestMethod]
    public async Task SelectsExactEnglishThenOrdinalEditionAsync()
    {
        var catalog = Path.Combine(Scratch, "catalog");
        var port = Path.Combine(catalog, "porto");
        TestSetting.Create(port, "Porto", "porto", "Mira", "Barche.", language: "ita");
        TestSetting.Create(port, "Port", "porto", "Mira", "Boats.", language: "eng");
        TestSetting.Create(port, "Hafen", "porto", "Mira", "Boote.", language: "deu");
        var woodland = Path.Combine(catalog, "bosco");
        TestSetting.Create(woodland, "Bosco", "bosco", "Mira", "Alberi.", language: "ita");
        TestSetting.Create(woodland, "Forêt", "bosco", "Mira", "Arbres.", language: "fra");
        var store = new CampaignStore(catalog, Path.Combine(Scratch, "campaigns"));
        var settings = store.ListSettings();

        Assert.HasCount(2, settings);
        var preview = settings.Single(s => s.Id == "porto");
        Assert.AreEqual("Porto", preview.Preview("ita").Title);
        Assert.AreEqual("Hafen", preview.Preview("por-br").Title);
        Assert.AreEqual("Hafen", store.SettingsForLanguage(settings, new("de")).Single(s => s.Id == "porto").Title);
        Assert.AreEqual("Port", store.SettingsForLanguage(settings, new("por-br")).Single(s => s.Id == "porto").Title);
        Assert.AreEqual("Forêt", store.SettingsForLanguage(settings, new("por-br")).Single(s => s.Id == "bosco").Title);
        await TranslateAsync("porto", "eng", "Vi Port");
        await TranslateAsync("bosco", "fra", "Vi Forêt");

        async Task TranslateAsync(string id, string expectedSource, string expectedTitle)
        {
            var runner = new TranslationWorkspaceRunner();
            var (data, lease) = await new GameEngine(store, runner)
                .BeginCampaignAsync(settings.Single(s => s.Id == id), null, new("jpn"), default);
            using (lease)
            {
                var call = TranslationWorkspaceRunner.AssertTargets(runner.Calls, prompts: false);
                Assert.AreEqual(expectedSource, (string?)call.Context["scenarioLanguage"]);
                Assert.AreEqual("jpn", (string?)call.Context["systemLanguage"]);
                Assert.AreEqual(expectedTitle, data.Setting.Title);
            }
        }
    }

    [TestMethod]
    [DataRow("flat")]
    [DataRow("mixed")]
    [DataRow("mismatch")]
    [DataRow("alias")]
    [DataRow("duplicateLanguage")]
    [DataRow("wrongCase")]
    public void ExcludesMalformedScenarioPacks(string shape)
    {
        var catalog = Path.Combine(Scratch, "catalog");
        var invalid = Path.Combine(catalog, "invalid");
        var variant = TestSetting.Create(invalid, "Porto", "porto", "Mira", "Barche.");
        var manifest = Path.Combine(variant, "ambientazione.json");
        switch (shape)
        {
            case "flat":
                foreach (var file in Directory.GetFiles(variant))
                    File.Move(file, Path.Combine(invalid, Path.GetFileName(file)));
                Directory.Move(Path.Combine(variant, "wiki"), Path.Combine(invalid, "wiki"));
                Directory.Delete(variant);
                break;
            case "mixed":
                File.Copy(manifest, Path.Combine(invalid, "ambientazione.json"));
                break;
            case "mismatch":
                File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("\"ita\"", "\"eng\"", StringComparison.Ordinal));
                break;
            case "alias":
                Directory.Move(variant, Path.Combine(invalid, "it"));
                break;
            case "duplicateLanguage":
                File.WriteAllText(manifest, File.ReadAllText(manifest)
                    .Replace("\"language\":", "\"language\":\"ita\",\"Language\":", StringComparison.Ordinal));
                break;
            case "wrongCase":
                File.WriteAllText(manifest, File.ReadAllText(manifest)
                    .Replace("\"calendar\":null", "\"calendar\":\"gregorian\"", StringComparison.Ordinal)
                    .Replace("\"startYear\":null", "\"StartYear\":10000", StringComparison.Ordinal));
                break;
        }
        TestSetting.Create(Path.Combine(catalog, "good"), "Bosco", "bosco", "Mira", "Alberi.");
        var store = new CampaignStore(catalog, Path.Combine(Scratch, "campaigns"));
        var errors = new List<AppMessage>();
        Assert.AreEqual("good", store.ListSettings(errors.Add).Single().Id);
        var warning = errors.Single().Details.Single(detail => detail.Code == "failure.catalogItem");
        Assert.AreEqual("invalid", warning.Arguments["name"]);
        Assert.ThrowsExactly<InvalidDataException>(() => SettingDistribution.Validate(catalog));
    }

    [TestMethod]
    public void RejectsLinkedLanguageDirectory()
    {
        var catalog = Path.Combine(Scratch, "catalog");
        var outside = TestSetting.Create(Path.Combine(Scratch, "outside"), "Port", "porto", "Mira", "Boats.", language: "eng");
        var scenario = Path.Combine(catalog, "porto");
        TestSetting.Create(scenario, "Porto", "porto", "Mira", "Barche.");
        var linked = Path.Combine(scenario, "eng");
        try { Directory.CreateSymbolicLink(linked, outside); }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows()) { Assert.Inconclusive("Creazione di collegamenti simbolici non abilitata."); }
        catch (IOException ex) when (OperatingSystem.IsWindows() && (ex.HResult & 0xffff) == 1314)
        {
            Assert.Inconclusive("Creazione di collegamenti simbolici non abilitata.");
        }
        try
        {
            var store = new CampaignStore(catalog, Path.Combine(Scratch, "campaigns"));
            Assert.IsEmpty(store.ListSettings());
            Assert.ThrowsExactly<InvalidDataException>(() => SettingDistribution.Validate(catalog));
        }
        finally { Directory.Delete(linked); }
    }
}
