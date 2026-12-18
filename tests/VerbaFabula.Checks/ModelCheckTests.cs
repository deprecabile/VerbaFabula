using System.Collections.Immutable;
using System.Text.Json;
using VerbaFabula.Agents;
using VerbaFabula.Application;
using VerbaFabula.Core;
using static CatalogScenarios;

[TestClass, TestCategory("ModelChecks")]
public sealed class ModelCheckTests : CheckFixture
{
    private string Trace => Path.Combine(Scratch, "checks.jsonl");
    private ModelCall[] Calls => !File.Exists(Trace) ? [] :
        File.ReadLines(Trace).Select(line => JsonSerializer.Deserialize<ModelCall>(line)!).ToArray();

    private CampaignStore CreateStore()
    {
        var catalog = Path.Combine(Scratch, "settings");
        TestSetting.Create(Path.Combine(catalog, "porto"), "Porto", "porto", "Mira", "Un ponte.", "gregorian", 1321);
        return new CampaignStore(catalog, Path.Combine(Scratch, "campagne"));
    }

    private ConfiguredAgentRunner Runner(CliProvider provider, Func<AgentRole, RoleOptions> options)
    {
        var profile = new CliProfile(FakeCli.Executable, 15, Enum.GetValues<AgentRole>().ToImmutableDictionary(r => r, options));
        var store = new AgentPreferencesStore(Repo, Path.Combine(Scratch, "profili"));
        store.Save(new(provider, CliRegistry.All.ToImmutableDictionary(cli => cli.Id, _ => profile)));
        return new ConfiguredAgentRunner(store);
    }

    private async Task WithTraceAsync(string? rejected, Func<Task> test)
    {
        var oldTrace = Environment.GetEnvironmentVariable(CheckTrace);
        var oldRejected = Environment.GetEnvironmentVariable(RejectedModel);
        Environment.SetEnvironmentVariable(CheckTrace, Trace);
        Environment.SetEnvironmentVariable(RejectedModel, rejected);
        try { await test(); }
        finally
        {
            Environment.SetEnvironmentVariable(CheckTrace, oldTrace);
            Environment.SetEnvironmentVariable(RejectedModel, oldRejected);
        }
    }

    [TestMethod]
    [DataRow(CliProvider.Antigravity, "gemini-4-neon", "high", "low")]
    [DataRow(CliProvider.Codex, "next-9", "future", "future")]
    [DataRow(CliProvider.ClaudeCode, "sonnet", "high", "medium")]
    public Task ProbeOnceAtMinimumAsync(CliProvider provider, string model, string effort, string minimum) =>
        WithTraceAsync(null, async () =>
        {
            var store = CreateStore();
            var runner = Runner(provider, role => role switch
            {
                AgentRole.Translator or AgentRole.PgCreator => new("non-installato"),
                AgentRole.Advisor => new(model),
                _ => new(model, effort)
            });
            var engine = new GameEngine(store, runner);
            var (_, lease) = await engine.BeginCampaignAsync(store.ListSettings().Single(), "Personaggio riservato", new("ita"), default);
            using (lease)
                Assert.AreEqual(new ModelCall(provider.ToString(), model, minimum, "sei operativo e funzionante?"), Calls.Single());
        });

    [TestMethod]
    public Task GroupAliasesAndDefaultAsync() => WithTraceAsync(null, async () =>
    {
        var store = CreateStore();
        var runner = Runner(CliProvider.ClaudeCode, role => role switch
        {
            AgentRole.GameMaster => new("opus", "high"),
            AgentRole.Advisor => new("claude-opus-5-5"),
            AgentRole.Author => new("sonnet"),
            _ => new()
        });
        var engine = new GameEngine(store, runner);
        var (_, lease) = await engine.BeginCampaignAsync(store.ListSettings().Single(), null, new("ita"), default);
        using (lease)
            CollectionAssert.AreEqual(new[] { "opus", "sonnet" }, Calls.Select(c => c.Model).ToArray());
    });

    [TestMethod]
    public Task RejectedAuthorLeavesNoCampaignAsync() => WithTraceAsync("fable", async () =>
    {
        var store = CreateStore();
        var runner = Runner(CliProvider.ClaudeCode, role =>
            role is AgentRole.Author or AgentRole.WikiCurator ? new("fable", "high") : new("opus", "high"));
        var session = new GameSessionManager(store, runner);
        try
        {
            session.SetLanguages("ita", null);
            await session.RefreshCatalogAsync();
            var result = await session.CreateCampaignAsync("porto", null);
            Assert.AreEqual(CommandOutcome.Failed, result.Outcome);
            Assert.IsTrue(result.Message!.HasCode("agents.extraUsageDisabled"));
            var names = result.Message.Details.Where(m => m.Code == "agents.checkPlan")
                .Select(m => (string)m.Arguments["role"]).ToArray();
            CollectionAssert.AreEquivalent(new[] { "Author", "WikiCurator" }, names);
            CollectionAssert.AreEqual(new[] { "opus", "fable" }, Calls.Select(c => c.Model).ToArray());
            Assert.IsTrue(session.Current.InMenu && session.Current.CanCreate && session.Current.Campaign == null);
            Assert.IsEmpty(store.ListCampaigns());
            Assert.IsEmpty(Directory.GetDirectories(Path.Combine(Scratch, "campagne", "porto")));
        }
        finally { await session.ShutdownAsync(); }
    });

    [TestMethod]
    [DataRow(CliProvider.Codex)]
    [DataRow(CliProvider.Antigravity)]
    public Task UnclassifiedFailureIsNotABillingDiagnosisAsync(CliProvider provider) => WithTraceAsync("next-9", async () =>
    {
        var store = CreateStore();
        var engine = new GameEngine(store, Runner(provider, _ => new("next-9")));
        var error = await Assert.ThrowsAsync<AppException>(() => engine.CreateAsync(store.ListSettings().Single(), null, default));
        Assert.IsTrue(error.Error.HasCode("agents.checkFailed") && !error.Error.HasCode("agents.checkPlan"));
        Assert.HasCount(1, Calls);
        Assert.IsEmpty(store.ListCampaigns());
    });

    [TestMethod]
    public Task UnknownModelStopsBeforeAnyProbeAsync() => WithTraceAsync(null, async () =>
    {
        var store = CreateStore();
        var engine = new GameEngine(store, Runner(CliProvider.Codex,
            role => role == AgentRole.WikiCurator ? new("retired") : new("demo")));
        var error = await Assert.ThrowsAsync<AppException>(() => engine.CreateAsync(store.ListSettings().Single(), null, default));
        Assert.IsTrue(error.Error.HasCode("agents.modelUnavailable"));
        Assert.AreEqual("WikiCurator", error.Error.Details.Single(m => m.Code == "agents.checkFailed").Arguments["role"]);
        Assert.IsEmpty(Calls);
        Assert.IsEmpty(store.ListCampaigns());
    });

    [TestMethod]
    public Task CancelBeforeSecondProbeAsync() => WithTraceAsync(null, async () =>
    {
        using var cancel = new CancellationTokenSource();
        var store = CreateStore();
        var engine = new GameEngine(store, Runner(CliProvider.ClaudeCode,
            role => role == AgentRole.GameMaster ? new("opus") : new("sonnet")));
        engine.Progress += (message, _) =>
        {
            if (message.Code == "engine.checkingModels" && message.Arguments["current"] is 2)
                cancel.Cancel();
        };
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            engine.CreateAsync(store.ListSettings().Single(), null, cancel.Token));
        Assert.AreEqual("opus", Calls.Single().Model);
        Assert.IsEmpty(store.ListCampaigns());
    });

    [TestMethod]
    public Task TranslateOnlyOnCacheMissAsync() => WithTraceAsync("future", async () =>
    {
        var store = CreateStore();
        var setting = store.ListSettings().Single();
        var runner = Runner(CliProvider.ClaudeCode, r => r == AgentRole.Translator ? new("future") : new("sonnet"));
        var engine = new GameEngine(store, runner);
        var language = new CampaignLanguage("eng");
        var error = await Assert.ThrowsAsync<AppException>(() => engine.BeginCampaignAsync(setting, null, language, default));
        Assert.AreEqual("Translator", error.Error.Details.Single(m => m.Code == "agents.checkPlan").Arguments["role"]);
        Assert.IsEmpty(store.ListCampaigns());
        Assert.IsFalse(Directory.Exists(Path.Combine(Scratch, "multilang")));
        var seed = new GameEngine(store, new TranslationWorkspaceRunner());
        var (_, first) = await seed.BeginCampaignAsync(setting, null, language, default);
        first.Dispose();
        var (_, second) = await engine.BeginCampaignAsync(setting, null, language, default);
        second.Dispose();
        CollectionAssert.AreEqual(new[] { "sonnet", "future", "sonnet" }, Calls.Select(c => c.Model).ToArray());
    });
}
