using System.Text.Json;
using System.Text.Json.Nodes;
using VerbaFabula.Application;
using VerbaFabula.Core;

[TestClass, TestCategory("Translation")]
public sealed class CampaignLanguageChecks : CheckFixture
{
    private const string Player = "  Mia descrizione privata e intatta.  ";

    [TestMethod]
    [DataRow("eng")]
    [DataRow("ita")]
    [DataRow("spa")]
    [DataRow("fra")]
    [DataRow("deu")]
    [DataRow("tur")]
    [DataRow("zho-hans")]
    [DataRow("jpn")]
    public async Task UsesInstalledMaterialsWithoutInvokingAgentsAsync(string code)
    {
        var catalog = new CampaignStore(Settings, Path.Combine(Scratch, "campaigns"));
        var source = catalog.ListSettings().Single(item => item.Id == "high_fantasy");
        var language = new CampaignLanguage(code);
        var runner = new TranslationWorkspaceRunner();
        var engine = new GameEngine(catalog, runner);
        var selected = catalog.SettingsForLanguage([source], language).Single();
        var installed = Path.Combine(source.Path, code);
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(installed, "ambientazione.json")))!;
        var promptRoot = Path.Combine(Repo, "prompts", code);

        Assert.AreEqual(code, selected.Language);
        Assert.AreEqual((string?)manifest["title"], selected.Title);
        Assert.AreEqual((string?)manifest["description"], selected.Description);
        Assert.IsEmpty(engine.SettingsRequiringTranslation([source], language));
        var (data, lease) = await engine.BeginCampaignAsync(source, null, language, default);
        using (lease)
        {
            Assert.AreEqual(language, data.Language);
            Assert.AreEqual(selected.Title, data.Setting.Title);
            Assert.AreEqual(selected.Description, data.Setting.Description);
            Assert.AreEqual(File.ReadAllText(Path.Combine(installed, "personaggio.md")),
                File.ReadAllText(Path.Combine(data.Setting.Path, "personaggio.md")));
            var installedPage = Path.Combine("wiki", "pubblica", "mondo", "oria.md");
            Assert.AreEqual(File.ReadAllText(Path.Combine(installed, installedPage)),
                File.ReadAllText(Path.Combine(data.Setting.Path, installedPage)));
            foreach (var name in NarrativeInstructions.Files)
                Assert.AreEqual(File.ReadAllText(Path.Combine(promptRoot, name)).Trim(),
                    File.ReadAllText(Path.Combine(data.Path, "prompts", name)).Trim(), name);
            var terms = JsonSerializer.Deserialize<Dictionary<string, string>>(
                File.ReadAllText(Path.Combine(promptRoot, "terms.json")))!;
            CollectionAssert.AreEquivalent(terms.ToArray(), catalog.Read(data.Path).Terms.Values.ToArray());
            Assert.IsEmpty(runner.Calls);
            Assert.IsFalse(Directory.Exists(Path.Combine(Scratch, "multilang")));
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task CharacterMaterialsRetryOnlyMissingCacheGroupAsync(bool blockScenario)
    {
        var saves = Path.Combine(Scratch, "campaigns");
        var store = new CampaignStore(Settings, saves);
        var setting = store.ListSettings().Single(item => item.Id == "high_fantasy");
        var runner = new TranslationWorkspaceRunner();
        var engine = new GameEngine(store, runner);
        var language = new CampaignLanguage("vie");
        var cache = Path.Combine(Scratch, "multilang", "vie");
        var scenario = Path.Combine(cache, "scenario", setting.Id);
        var templates = Path.Combine(cache, "sys_prompts");
        var blocked = blockScenario ? scenario : templates;
        var available = blockScenario ? templates : scenario;
        Directory.CreateDirectory(Path.GetDirectoryName(blocked)!);
        File.WriteAllText(blocked, "block directory publication");

        var error = await Assert.ThrowsExactlyAsync<AppException>(() =>
            engine.PrepareCharacterMaterialsAsync(setting, language, default));
        Assert.AreEqual("pg.cacheFailed", error.Error.Code);
        Assert.IsNotEmpty(runner.Calls);
        int translations = runner.Calls.Count;
        Assert.IsFalse(Directory.Exists(saves));
        var availableManifest = Path.Combine(available, ".translation-cache.json");
        var published = File.ReadAllText(availableManifest);

        File.Delete(blocked);
        var materials = await engine.PrepareCharacterMaterialsAsync(setting, language, default);

        Assert.HasCount(translations, runner.Calls);
        Assert.AreEqual(published, File.ReadAllText(availableManifest));
        Assert.IsTrue(File.Exists(Path.Combine(blocked, ".translation-cache.json")));
        Assert.IsFalse(Directory.Exists(saves));
        Assert.IsNotEmpty(materials.PublicWiki);
        Assert.IsTrue(materials.PublicWiki.Keys.All(path => path.StartsWith("pubblica/", StringComparison.Ordinal)));
        Assert.AreEqual("Vi The Lands of the Seven Tides", materials.Title);

        var id = Guid.NewGuid();
        var (data, lease) = await engine.BeginCampaignAsync(materials, Player, id, default);
        using (lease)
        {
            Assert.AreEqual(id, data.CampaignId);
            Assert.AreEqual(1, data.Number);
            Assert.AreEqual(language, data.Language);
            Assert.AreEqual(Player, data.CharacterInput);
            foreach (var (name, value) in materials.PublicWiki)
                Assert.AreEqual(value, File.ReadAllText(Path.Combine(data.Setting.Path, "wiki", name)));
            Assert.HasCount(translations, runner.Calls);
        }
    }

    [TestMethod]
    public async Task ReuseFantasyWithoutInvokingAgentsAsync()
    {
        var store = new CampaignStore(Settings, Path.Combine(Scratch, "campaigns"));
        var setting = store.ListSettings().Single(item => item.Id == "high_fantasy");
        var runner = new TranslationWorkspaceRunner();
        var engine = new GameEngine(store, runner);
        var (first, originalLease) = await engine.BeginCampaignAsync(setting, null, new("vie"), default);
        originalLease.Dispose();
        var call = TranslationWorkspaceRunner.AssertTargets(runner.Calls);
        var source = Path.Combine(setting.Path, "eng");
        var sourceFiles = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
            .Select(path => "scenario/" + Path.GetRelativePath(source, path).Replace('\\', '/'))
            .Concat(NarrativeInstructions.Files.Append("terms.json").Select(name => "sys_prompts/" + name))
            .ToArray();
        CollectionAssert.AreEquivalent(sourceFiles, runner.Calls.Select(attempt => attempt.File).ToArray());
        Assert.IsFalse(Directory.Exists(call.Root));
        var sourceCount = sourceFiles.Length;
        var localPrompt = Path.Combine(first.Path, "prompts", "comuni.md");
        var expected = File.ReadAllText(localPrompt);
        File.AppendAllText(localPrompt, "\nCampaign-specific content");
        var time = System.Diagnostics.Stopwatch.StartNew();
        var (second, lease) = await engine.BeginCampaignAsync(setting, null, new("vi"), default);
        using (lease)
        {
            time.Stop();
            Assert.HasCount(sourceCount, runner.Calls);
            Assert.AreEqual(0, second.Turn);
            Assert.AreNotEqual(first.CampaignId, second.CampaignId);
            Assert.AreEqual(expected, File.ReadAllText(Path.Combine(second.Path, "prompts", "comuni.md")));
            Assert.AreEqual(first.Setting.Title, second.Setting.Title);
            Assert.IsTrue(first.Wiki.OrderBy(p => p.Key).SequenceEqual(second.Wiki.OrderBy(p => p.Key)));
            Console.WriteLine($"Cache high_fantasy simulata: {sourceCount} file, {time.Elapsed.TotalMilliseconds:F0} ms, 0 invocazioni");
        }
    }

    [TestMethod]
    public async Task CaptureAndReloadAsync()
    {
        var store = new CampaignStore(Settings, Path.Combine(Scratch, "campaigns"));
        var game = new ScriptedRunner { CustomProfile = Player };
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new TranslationWorkspaceRunner
        {
            Game = game,
            FinishAsync = async (_, reply, ct) =>
            {
                if (started.TrySetResult()) await resume.Task.WaitAsync(ct);
                return reply;
            }
        };
        var session = new GameSessionManager(store, runner);
        try
        {
            await session.RefreshCatalogAsync();
            session.SetLanguages("en", new("vi"));
            var creation = session.CreateCampaignAsync("high_fantasy", Player);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.IsEmpty(store.ListCampaigns());
            session.SetLanguages("es", null);
            resume.SetResult();
            var result = await creation;
            Assert.AreEqual(CommandOutcome.Completed, result.Outcome, result.Message?.Code);
            var current = session.Current.Campaign!;
            Assert.AreEqual("vie", current.Language.Code);
            var call = TranslationWorkspaceRunner.AssertTargets(runner.Calls);
            var invocationCount = runner.Calls.Count;
            foreach (var invocation in runner.Calls)
            {
                Assert.AreEqual("Vietnamese", (string?)invocation.Context["targetName"]);
                Assert.AreEqual("vie", (string?)invocation.Context["targetLanguage"]!["code"]);
                Assert.AreEqual("eng", (string?)invocation.Context["scenarioLanguage"]);
                Assert.AreEqual("eng", (string?)invocation.Context["systemLanguage"]);
                Assert.DoesNotContain(Player.Trim(), invocation.Context.ToJsonString());
                Assert.IsFalse(invocation.Input.Values.Any(value => value.Contains(Player.Trim(), StringComparison.Ordinal)));
            }
            var preset = File.ReadAllText(Path.Combine(Settings, "high_fantasy", "eng", "personaggio.md"));
            Assert.AreEqual(preset, call.Input["scenario/personaggio.md"]);
            var cache = Path.Combine(Scratch, "multilang", "vie");
            Assert.IsFalse(Directory.EnumerateFiles(cache, "*", SearchOption.AllDirectories)
                .Any(file => File.ReadAllText(file).Contains(Player.Trim(), StringComparison.Ordinal)));
            Assert.AreEqual("spa", session.Current.CampaignLanguage.Code);
            var path = store.ListCampaigns().Single().Path;
            var saved = store.Read(path);
            Assert.AreEqual("vie", saved.Language.Code);
            Assert.AreEqual("vie", saved.Setting.Language);
            Assert.AreEqual(Player, saved.CharacterInput);
            Assert.IsNull(saved.Setting.DefaultCharacter);
            Assert.AreEqual(Player, File.ReadAllText(Path.Combine(path, "ambientazione", "personaggio.md")));
            Assert.AreEqual("Vi The Lands of the Seven Tides", saved.Setting.Title);
            Assert.IsFalse(File.Exists(Path.Combine(path, "prompts", "traduttore.md")));
            Assert.HasCount(NarrativeInstructions.Files.Length, Directory.GetFiles(Path.Combine(path, "prompts")));
            Assert.IsTrue(game.CharacterInstructions!.Contains("Vi Shared instructions", StringComparison.Ordinal));
            Assert.AreEqual("vie", (string?)game.LastCharacterContext!["campaignLanguage"]!["code"]);
            Assert.AreEqual(CommandOutcome.Completed, (await session.ActAsync(current.SessionId, "Quan sát")).Outcome);
            Assert.AreEqual(CommandOutcome.Completed, (await session.LeaveCampaignAsync(current.SessionId)).Outcome);
            var selected = session.Current.Catalog.Campaigns.Single();
            Assert.AreEqual("vie", selected.Language.Code);
            Assert.AreEqual(saved.Setting.Title, selected.SettingTitle);
            Assert.AreEqual(CommandOutcome.Completed, (await session.LoadCampaignAsync(selected.Selection)).Outcome);
            Assert.AreEqual("vie", session.Current.Campaign!.Language.Code);
            Assert.AreEqual(CommandOutcome.Completed, (await session.AdviseAsync(session.Current.Campaign.SessionId, "Gợi ý?")).Outcome);
            Assert.HasCount(invocationCount, runner.Calls);
            Assert.IsFalse(Directory.Exists(call.Root));
        }
        finally
        {
            resume.TrySetResult();
            await session.ShutdownAsync();
        }
    }

    [TestMethod]
    [DataRow("cancel")]
    [DataRow("invalid")]
    [DataRow("timeout")]
    public async Task AtomicFailureAsync(string outcome)
    {
        var root = Path.Combine(Scratch, "campaigns");
        var store = new CampaignStore(Settings, root);
        var game = new ScriptedRunner();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int attempts = 0;
        var runner = new TranslationWorkspaceRunner
        {
            Game = game,
            FinishAsync = async (_, reply, ct) =>
            {
                if (++attempts == 1) return reply;
                started.SetResult();
                await resume.Task.WaitAsync(ct);
                if (outcome == "timeout") throw new TimeoutException();
                return new("{}");
            }
        };
        var session = new GameSessionManager(store, runner);
        try
        {
            await session.RefreshCatalogAsync();
            session.SetLanguages("en", new("vi"));
            var operation = session.CreateCampaignAsync("high_fantasy", null);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (outcome == "cancel") Assert.IsTrue(session.CancelCurrentOperation(session.Current.OperationId));
            resume.SetResult();
            var result = await operation;
            Assert.AreEqual(outcome == "cancel" ? CommandOutcome.Cancelled : CommandOutcome.Failed, result.Outcome);
            if (outcome == "invalid")
            {
                Assert.AreEqual("engine.translationInvalid", result.Message?.Code);
                Assert.IsTrue(result.Message!.Arguments.Values.OfType<string>().All(value =>
                    !value.Contains("materiali", StringComparison.Ordinal) && !Path.IsPathRooted(value)));
            }
            Assert.IsTrue(session.Current.InMenu);
            Assert.IsEmpty(store.ListCampaigns());
            var saves = Path.Combine(root, "high_fantasy");
            Assert.IsFalse(Directory.Exists(saves) && Directory.EnumerateDirectories(saves).Any());
            Assert.AreEqual(0, game.CharacterCalls);
            Assert.HasCount(2, runner.Calls);
            Assert.AreEqual(runner.Calls[0].Root, runner.Calls[1].Root);
            Assert.IsFalse(Directory.Exists(runner.Calls[0].Root));
            var cache = Path.Combine(Scratch, "multilang");
            Assert.IsFalse(Directory.Exists(cache) && Directory.EnumerateFiles(cache, "*", SearchOption.AllDirectories).Any());
        }
        finally
        {
            resume.TrySetResult();
            await session.ShutdownAsync();
        }
    }

    [TestMethod]
    [DataRow("ita", "it", "ita", false, false)]
    [DataRow("eng", "en", "eng", false, false)]
    [DataRow("eng", "ita", "ita", true, false)]
    [DataRow("eng", "vi", "vie", true, true)]
    [DataRow("por-br", "pt-BR", "por-br", false, true)]
    [DataRow("por-pt", "por-BR", "por-br", true, true)]
    [DataRow("ita", "und", "und", true, true)]
    public async Task SelectSourcesAsync(string source, string target, string expected, bool scenario, bool instructions)
    {
        var catalog = Path.Combine(Scratch, "catalog");
        TestSetting.Create(Path.Combine(catalog, "sample"), "SCENARIO", "porto", "Mira", "Mondo", language: source);
        var runner = new TranslationWorkspaceRunner();
        var store = new CampaignStore(catalog, Path.Combine(Scratch, "campaigns"));
        var language = new CampaignLanguage(target, target == "und" ? "Variante locale" : null);
        var engine = new GameEngine(store, runner);
        var settings = store.ListSettings();
        Assert.AreEqual(scenario || instructions, engine.SettingsRequiringTranslation(settings, language).Contains("sample"));
        Assert.IsEmpty(runner.Calls);
        var (data, lease) = await engine.BeginCampaignAsync(settings.Single(), null, language, default);
        Assert.IsEmpty(engine.SettingsRequiringTranslation(settings, language));
        using (lease)
        {
            if (scenario || instructions)
            {
                var call = TranslationWorkspaceRunner.AssertTargets(runner.Calls, scenario, instructions);
                Assert.AreEqual(source, (string?)call.Context["scenarioLanguage"]);
                Assert.AreEqual(instructions ? "eng" : expected, (string?)call.Context["systemLanguage"]);
                Assert.AreEqual(expected, (string?)call.Context["targetLanguage"]!["code"]);
                Assert.IsFalse(Directory.Exists(call.Root));
            }
            else Assert.IsEmpty(runner.Calls);
            var storedLanguage = new CampaignLanguage(expected, language.Name);
            Assert.AreEqual(storedLanguage, data.Language);
            Assert.AreEqual(storedLanguage, store.Read(data.Path).Language);
            var metadata = JsonNode.Parse(File.ReadAllText(Path.Combine(data.Path, "stato", "campagna.json")))!;
            Assert.AreEqual(expected, (string?)metadata["language"]!["code"]);
            var snapshot = JsonNode.Parse(File.ReadAllText(Path.Combine(data.Setting.Path, "ambientazione.json")))!;
            Assert.AreEqual(expected, (string?)snapshot["language"]);
        }
    }

    [TestMethod]
    public async Task ReusesAndRefreshesEachCacheTreeAsync()
    {
        var catalog = Path.Combine(Scratch, "catalog");
        var settingPath = TestSetting.Create(Path.Combine(catalog, "sample"), "Port", "porto", "Mira", "Boats", language: "eng");
        var prompts = Directory.CreateDirectory(Path.Combine(Scratch, "prompts")).FullName;
        var english = Directory.CreateDirectory(Path.Combine(prompts, "eng")).FullName;
        foreach (var name in NarrativeInstructions.Files.Append("terms.json"))
            File.Copy(Path.Combine(Repo, "prompts", "eng", name), Path.Combine(english, name));
        File.Copy(Path.Combine(Repo, "prompts", "traduttore.md"), Path.Combine(prompts, "traduttore.md"));
        var store = new CampaignStore(catalog, Path.Combine(Scratch, "campaigns"));
        var runner = new TranslationWorkspaceRunner();
        var engine = new GameEngine(store, runner, new NarrativeInstructions(prompts));
        var cache = Path.Combine(Scratch, "multilang", "vie");
        var scenarioCache = Path.Combine(cache, "scenario", "sample");
        var promptCache = Path.Combine(cache, "sys_prompts");
        var cachedProfile = Path.Combine(scenarioCache, "personaggio.md");
        int invocationCount = 0;

        var cold = await CreateAsync(Player);
        AssertNewCalls(scenario: true, prompts: true);
        Assert.AreEqual(Player, ReadProfile(cold));
        Assert.AreEqual("# Mira\n\nVi Boats", File.ReadAllText(cachedProfile));
        Assert.AreEqual("Adventure", cold.Terms["adventure"]);

        var warm = await CreateAsync(null, "vie");
        Assert.HasCount(invocationCount, runner.Calls);
        Assert.AreEqual(File.ReadAllText(cachedProfile), ReadProfile(warm));
        Assert.AreEqual("Mira", warm.Setting.DefaultCharacter);
        Assert.AreEqual(cold.Setting.Title, warm.Setting.Title);
        Assert.AreEqual(cold.Terms["adventure"], warm.Terms["adventure"]);
        Assert.AreEqual(File.ReadAllText(Path.Combine(cold.Path, "prompts", "comuni.md")),
            File.ReadAllText(Path.Combine(warm.Path, "prompts", "comuni.md")));

        var sourcePage = Path.Combine(settingPath, "wiki", "pubblica", "mondo.md");
        var timestamp = File.GetLastWriteTimeUtc(sourcePage);
        File.WriteAllText(sourcePage, "Fiume.");
        File.SetLastWriteTimeUtc(sourcePage, timestamp);
        var changedSetting = await CreateAsync(null);
        AssertNewCalls(scenario: true, prompts: false);
        Assert.AreEqual("Vi Fiume.", File.ReadAllText(Path.Combine(
            changedSetting.Setting.Path, "wiki", "pubblica", "mondo.md")));

        var sourcePrompt = Path.Combine(english, "comuni.md");
        File.AppendAllText(sourcePrompt, "\n\nNuove istruzioni.");
        var changedPrompts = await CreateAsync(null);
        AssertNewCalls(scenario: false, prompts: true);
        Assert.IsTrue(File.ReadAllText(Path.Combine(changedPrompts.Path, "prompts", "comuni.md"))
            .Contains("Nuove istruzioni.", StringComparison.Ordinal));

        File.Delete(cachedProfile);
        var missing = await CreateAsync(null);
        AssertNewCalls(scenario: true, prompts: false);
        Assert.AreEqual(File.ReadAllText(cachedProfile), ReadProfile(missing));

        var originals = new NarrativeInstructions(prompts).ReadTemplates("eng");
        var invalid = new Dictionary<string, string>(originals) { ["terms.json"] = "{}" };
        Directory.Delete(promptCache, recursive: true);
        new TranslationCache(Path.Combine(Scratch, "multilang"), new("vie")).Publish(null, originals, invalid, default);
        var corrupted = await CreateAsync(null);
        AssertNewCalls(scenario: false, prompts: true);
        Assert.AreEqual("Adventure", corrupted.Terms["adventure"]);

        await CreateAsync(null);
        Assert.HasCount(invocationCount, runner.Calls);
        Assert.IsTrue(runner.Calls.All(call => !Directory.Exists(call.Root)));

        async Task<CampaignData> CreateAsync(string? character, string language = "vi")
        {
            var settings = store.ListSettings();
            var target = new CampaignLanguage(language);
            var expected = engine.SettingsRequiringTranslation(settings, target).Contains("sample");
            var before = runner.Calls.Count;
            var (data, lease) = await engine.BeginCampaignAsync(settings.Single(), character, target, default);
            lease.Dispose();
            Assert.AreEqual(expected, runner.Calls.Count > before);
            Assert.IsEmpty(engine.SettingsRequiringTranslation(settings, target));
            return data;
        }

        void AssertNewCalls(bool scenario, bool prompts)
        {
            var calls = runner.Calls.Skip(invocationCount).ToArray();
            var first = TranslationWorkspaceRunner.AssertTargets(calls, scenario, prompts);
            Assert.IsFalse(runner.Calls.Take(invocationCount).Any(call => call.Root == first.Root));
            invocationCount = runner.Calls.Count;
        }
    }

    private static string ReadProfile(CampaignData data) =>
        File.ReadAllText(Path.Combine(data.Setting.Path, "personaggio.md"));

    [TestMethod]
    public async Task ScopesScenarioCachesByIdAndPrefersInstalledEditionsAsync()
    {
        var catalog = Path.Combine(Scratch, "catalog");
        var promptRoot = Path.Combine(Scratch, "prompts");
        foreach (var id in new[] { "porto", "bosco" })
            TestSetting.Create(Path.Combine(catalog, id), "Port", "porto", "Mira",
                id == "porto" ? "Boats." : "Trees.", language: "eng");
        CopyPrompts("eng", "eng");
        File.Copy(Path.Combine(Repo, "prompts", "traduttore.md"), Path.Combine(promptRoot, "traduttore.md"));

        var store = new CampaignStore(catalog, Path.Combine(Scratch, "campaigns"));
        var language = new CampaignLanguage("vie");
        var runner = new TranslationWorkspaceRunner();
        var engine = new GameEngine(store, runner, new NarrativeInstructions(promptRoot));
        var cold = store.ListSettings();
        Assert.HasCount(2, engine.SettingsRequiringTranslation(cold, language));
        var harbor = await CreateAsync("porto");
        TranslationWorkspaceRunner.AssertTargets(runner.Calls);
        Assert.HasCount(1, engine.SettingsRequiringTranslation(cold, language));
        Assert.Contains("bosco", engine.SettingsRequiringTranslation(cold, language));
        var first = runner.Calls.Count;
        var woodland = await CreateAsync("bosco");
        TranslationWorkspaceRunner.AssertTargets(runner.Calls.Skip(first).ToArray(), prompts: false);
        Assert.AreEqual("Vi Port", woodland.Setting.Title);
        Assert.AreEqual("# Mira\n\nVi Trees.", ReadProfile(woodland));
        Assert.AreEqual("# Mira\n\nVi Boats.", ReadProfile(harbor));
        var cache = Path.Combine(Scratch, "multilang", "vie", "scenario");
        foreach (var id in new[] { "porto", "bosco" })
            Assert.IsTrue(File.Exists(Path.Combine(cache, id, "ambientazione.json")), id);
        Assert.IsEmpty(engine.SettingsRequiringTranslation(cold, language));

        var warmCount = runner.Calls.Count;
        Assert.AreEqual(ReadProfile(harbor), ReadProfile(await CreateAsync("porto")));
        Assert.AreEqual(ReadProfile(woodland), ReadProfile(await CreateAsync("bosco")));
        Assert.HasCount(warmCount, runner.Calls);
        TestSetting.Create(Path.Combine(catalog, "bosco"), "Rừng", "porto", "Mira", "Cây.", language: "vie");
        CopyPrompts("vie", "ita");
        var installed = await CreateAsync("bosco");
        Assert.HasCount(warmCount, runner.Calls);
        Assert.AreEqual("Rừng", installed.Setting.Title);
        Assert.AreEqual("# Mira\n\nCây.", File.ReadAllText(Path.Combine(installed.Setting.Path, "personaggio.md")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(promptRoot, "vie", "comuni.md")).Trim(),
            File.ReadAllText(Path.Combine(installed.Path, "prompts", "comuni.md")).Trim());

        async Task<CampaignData> CreateAsync(string id)
        {
            var setting = store.ListSettings().Single(item => item.Id == id);
            var (data, lease) = await engine.BeginCampaignAsync(setting, null, language, default);
            lease.Dispose();
            return data;
        }

        void CopyPrompts(string target, string source)
        {
            var directory = Directory.CreateDirectory(Path.Combine(promptRoot, target)).FullName;
            foreach (var file in NarrativeInstructions.Files.Append("terms.json"))
                File.Copy(Path.Combine(Repo, "prompts", source, file), Path.Combine(directory, file));
        }
    }
}
