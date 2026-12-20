using System.Text.Json;
using VerbaFabula.Application;
using VerbaFabula.Core;
using VerbaFabula.Web;

[TestClass, TestCategory("Translation")]
public sealed class TranslationPreviewChecks : CheckFixture
{
    [TestMethod]
    public async Task BrokenInstallationDoesNotHideSavedCampaignsAsync()
    {
        var catalog = Path.Combine(Scratch, "catalog");
        TestSetting.Create(Path.Combine(catalog, "porto"), "Porto", "porto", "Ada", "Barche");
        TestSetting.Create(Path.Combine(catalog, "porto"), "Port", "porto", "Ada", "Boats", language: "eng");
        var store = new CampaignStore(catalog, Path.Combine(Scratch, "saves"));
        var campaign = store.Create(store.ListSettings().Single(), null);
        var root = Path.Combine(Scratch, "prompts");
        Directory.CreateDirectory(Path.Combine(root, "ita"));
        Directory.CreateDirectory(Path.Combine(root, "eng"));
        foreach (var file in NarrativeInstructions.Files.Append("terms.json"))
            File.Copy(Path.Combine(Repo, "prompts", "eng", file), Path.Combine(root, "eng", file));
        var runner = new TranslationWorkspaceRunner();
        var session = new GameSessionManager(store, runner, new NarrativeInstructions(root));
        try
        {
            session.SetLanguages("ita", new("ita"));
            var result = await session.RefreshCatalogAsync();
            Assert.AreEqual(CommandOutcome.Failed, result.Outcome);
            Assert.IsTrue(result.Message?.HasCode("engine.prompt"));
            var saved = session.Current.Catalog.Campaigns.Single();
            Assert.AreEqual(campaign.Setting.Title, saved.SettingTitle);
            session.SetLanguages("ita", new("eng"));
            Assert.AreEqual("Porto", session.Current.Catalog.Settings.Single().Title);
            Assert.IsNull(session.Current.Status);
            var before = session.Current.Version;
            var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            session.StateChanged += state =>
            {
                if (state.Version > before && state.InMenu && state.CampaignLanguage.Code == "ita" &&
                    state.Status?.HasCode("engine.prompt") == true)
                    failed.TrySetResult();
            };
            session.SetLanguages("ita", new("ita"));
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.IsFalse(session.Current.CanCreate);
            Assert.IsTrue(session.Current.CanLoad);
            File.Delete(Path.Combine(root, "eng", "terms.json"));
            session.SetLanguages("ita", new("vie"));
            result = await session.RefreshCatalogAsync();
            Assert.AreEqual(CommandOutcome.Failed, result.Outcome);
            Assert.IsTrue(result.Message?.HasCode("engine.prompt"));
            Assert.AreEqual(CommandOutcome.Completed, (await session.LoadCampaignAsync(saved.Selection)).Outcome);
            Assert.AreEqual("ita", session.Current.Campaign!.Language.Code);
            Assert.IsEmpty(runner.Calls);
        }
        finally { await session.ShutdownAsync(); }
    }

    [TestMethod]
    public async Task ChangesEditionWithoutDuplicatingTheSettingOrStartingTranslationAsync()
    {
        var catalog = Path.Combine(Scratch, "catalog");
        var port = Path.Combine(catalog, "porto");
        TestSetting.Create(port, "Porto", "porto", "Ada", "Barche");
        TestSetting.Create(port, "Port", "porto", "Mira", "Boats", language: "eng");
        var store = new CampaignStore(catalog, Path.Combine(Scratch, "saves"));
        var runner = new TranslationWorkspaceRunner();
        var session = new GameSessionManager(store, runner);
        try
        {
            session.SetLanguages("ita", new("ita"));
            Assert.AreEqual(CommandOutcome.Completed, (await session.RefreshCatalogAsync()).Outcome);
            CheckEdition("ita", "Porto", "Ada", false);
            session.SetLanguages("ita", new("eng"));
            CheckEdition("eng", "Porto", "Mira", false);
            session.SetLanguages("eng", new("eng"));
            CheckEdition("eng", "Port", "Mira", false);
            session.SetLanguages("ita", new("eng-gb"));
            CheckEdition("eng", "Porto", "Mira", true);
            session.SetLanguages("ita", new("ita"));
            CheckEdition("ita", "Porto", "Ada", false);
            Assert.IsEmpty(runner.Calls);
        }
        finally { await session.ShutdownAsync(); }

        void CheckEdition(string language, string title, string character, bool translate)
        {
            var entry = session.Current.Catalog.Settings.Single();
            Assert.AreEqual("porto", entry.Id);
            Assert.AreEqual(language, entry.Language);
            Assert.AreEqual(title, entry.Title);
            Assert.AreEqual(character, entry.DefaultCharacter);
            Assert.AreEqual(translate, entry.TranslationNeeded);
        }
    }

    [TestMethod]
    public async Task WebLanguageUpdatesOmitUnchangedSettingsAsync()
    {
        var catalog = Path.Combine(Scratch, "catalog");
        TestSetting.Create(Path.Combine(catalog, "porto"), "Porto", "porto", "Ada", "Barche");
        var store = new CampaignStore(catalog, Path.Combine(Scratch, "saves"));
        var session = new GameSessionManager(store, new TranslationWorkspaceRunner());
        try
        {
            session.SetLanguages("ita", new("fra"));
            await session.RefreshCatalogAsync();
            var first = session.ReadUpdate();
            Assert.IsTrue(NeedsTranslation(first, "porto"));

            session.SetLanguages("eng", new("fra"));
            var menus = session.ReadUpdate(first.Cursor);
            CheckLanguageOnly(menus, "French");
            session.SetLanguages("eng", new("deu"));
            var story = session.ReadUpdate(menus.Cursor);
            CheckLanguageOnly(story, "German");

            session.SetLanguages("eng", new("ita"));
            Assert.IsFalse(NeedsTranslation(session.ReadUpdate(story.Cursor), "porto"));
        }
        finally { await session.ShutdownAsync(); }

        static void CheckLanguageOnly(SessionUpdate update, string expected)
        {
            var state = JsonSerializer.SerializeToElement(StateUpdates.Project(update), JsonSerializerOptions.Web);
            var catalog = state.GetProperty("catalog");
            Assert.AreEqual(expected, catalog.GetProperty("campaignLanguage").GetString());
            Assert.IsFalse(catalog.TryGetProperty("settings", out _));
        }
    }

    [TestMethod]
    public async Task RefreshDiscoversPersonalSettingAndKeepsSavedTitleAsync()
    {
        var catalog = Path.Combine(Scratch, "catalog");
        var port = Path.Combine(catalog, "porto");
        var store = new CampaignStore(catalog, Path.Combine(Scratch, "saves"));
        var runner = new TranslationWorkspaceRunner();
        var session = new GameSessionManager(store, runner);
        try
        {
            session.SetLanguages("ita", new("eng"));
            await session.RefreshCatalogAsync();
            Assert.IsEmpty(session.Current.Catalog.Settings);
            TestSetting.Create(port, "Port", "porto", "Mira", "Boats", language: "eng", description: "At sea");
            await session.RefreshCatalogAsync();
            var english = session.Current.Catalog.Settings.Single();
            Assert.AreEqual(new SettingEntry("porto", "Port", "At sea", "Mira", "eng", false), english);
            store.Create(store.ListSettings().Single(), null);

            TestSetting.Create(port, "Hafen", "porto", "Ada", "Boote", language: "deu", description: "Am Meer");
            Directory.CreateDirectory(Path.Combine(catalog, "incompleto"));
            var result = await session.RefreshCatalogAsync();
            Assert.IsTrue(result.Message?.HasCode("failure.catalogItem"));
            var german = english with { Title = "Hafen", Description = "Am Meer" };
            Assert.AreEqual(german, session.Current.Catalog.Settings.Single());
            session.SetLanguages("eng", new("eng"));
            Assert.AreEqual(english, session.Current.Catalog.Settings.Single());
            TestSetting.Create(port, "New Port", "porto", "Mira", "Boats", language: "eng", description: "New coast");
            await session.RefreshCatalogAsync();
            Assert.AreEqual(english with { Title = "New Port", Description = "New coast" },
                session.Current.Catalog.Settings.Single());
            Assert.AreEqual("Port", session.Current.Catalog.Campaigns.Single().SettingTitle);
            Assert.IsEmpty(runner.Calls);
        }
        finally { await session.ShutdownAsync(); }
    }

    [TestMethod]
    public async Task RechecksCacheAfterLanguageChangesAndCatalogRefreshAsync()
    {
        var catalog = Path.Combine(Scratch, "catalog");
        foreach (var id in new[] { "porto", "bosco" })
            TestSetting.Create(Path.Combine(catalog, id), id, "porto", "Mira", "Barche");
        TestSetting.Create(Path.Combine(catalog, "porto"), "Port", "porto", "Mira", "Bateaux", language: "fra");
        var store = new CampaignStore(catalog, Path.Combine(Scratch, "saves"));
        var runner = new TranslationWorkspaceRunner();
        var engine = new GameEngine(store, runner);
        var session = new GameSessionManager(store, runner);
        try
        {
            session.SetLanguages("ita", new("vie"));
            Assert.AreEqual(CommandOutcome.Completed, (await session.RefreshCatalogAsync()).Outcome);
            Assert.IsTrue(session.Current.Catalog.Settings.All(entry => entry.TranslationNeeded));
            Assert.IsEmpty(runner.Calls);

            var setting = store.ListSettings().Single(s => s.Id == "porto");
            var (_, lease) = await engine.BeginCampaignAsync(setting, null, new("vie"), default);
            lease.Dispose();
            int calls = runner.Calls.Count;
            var cold = session.ReadUpdate();
            await session.RefreshCatalogAsync();
            var warm = session.ReadUpdate(cold.Cursor);
            Assert.IsTrue(warm.SettingsChanged);
            Assert.IsFalse(NeedsTranslation(warm, "porto"));
            Assert.IsTrue(NeedsTranslation(warm, "bosco"));
            Assert.IsFalse(warm.State.Catalog.Settings.Single(s => s.Id == "porto").TranslationNeeded);

            // The PC can change languages twice while the previous cache check is running.
            session.SetLanguages("fra", new("deu"));
            Assert.IsTrue(session.Current.Catalog.Settings.All(entry => entry.TranslationNeeded));
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            session.StateChanged += s =>
            {
                if (s.UiLanguage == "ita" && s.CampaignLanguage.Code == "vie" &&
                    s.Catalog.Settings.Any(entry => entry.Id == "porto" && !entry.TranslationNeeded))
                    ready.TrySetResult();
            };
            session.SetLanguages("fra", new("vie"));
            Assert.AreEqual("Port", session.Current.Catalog.Settings.Single(s => s.Id == "porto").Title);
            session.SetLanguages("ita", new("vie"));
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.AreEqual("porto", session.Current.Catalog.Settings.Single(s => s.Id == "porto").Title);
            Assert.IsFalse(NeedsTranslation(session.ReadUpdate(), "porto"));

            var cursor = session.ReadUpdate().Cursor;
            File.WriteAllText(Path.Combine(Scratch, "multilang", "vie", "sys_prompts", "terms.json"), "{}");
            await session.RefreshCatalogAsync();
            var changed = session.ReadUpdate(cursor);
            Assert.IsTrue(changed.SettingsChanged);
            Assert.IsTrue(NeedsTranslation(changed, "porto"));
            Assert.HasCount(calls, runner.Calls);
        }
        finally { await session.ShutdownAsync(); }
    }

    private static bool NeedsTranslation(SessionUpdate update, string id)
    {
        var state = JsonSerializer.SerializeToElement(StateUpdates.Project(update), JsonSerializerOptions.Web);
        return state.GetProperty("catalog").GetProperty("settings").EnumerateArray()
            .Single(entry => entry.GetProperty("id").GetString() == id).GetProperty("translationNeeded").GetBoolean();
    }
}
