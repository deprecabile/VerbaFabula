using VerbaFabula.Agents;
using VerbaFabula.Core;
using static CatalogScenarios;

internal static class CatalogChecks
{
    internal static async Task RunAsync()
    {
        var executable = FakeCli.Executable;
        var previous = Environment.GetEnvironmentVariable(Scenario);
        try
        {
            Environment.SetEnvironmentVariable(Scenario, null);
            await CheckDynamicCatalogsAsync(executable);
            var claude = CliRegistry.Get(CliProvider.ClaudeCode);
            foreach (var scenario in new[] { "other", "duplicate", "conflict", "malformed" })
                await CheckAsync(claude.ReadModelsAsync, scenario, new("agents.catalogInvalid", ("provider", "ClaudeCode")));
            await CheckAsync(claude.ReadModelsAsync, "empty", new("agents.catalogEmpty", ("provider", "ClaudeCode")));
            await CheckAsync(claude.ReadModelsAsync, "unknown",
                new("agents.catalogExit", ("provider", "ClaudeCode"), ("exitCode", 1)));
            await CheckAsync(CodexAgentRunner.ReadModelsAsync, "arguments", new("agents.invalidArguments", ("provider", "Codex")));
            await CheckAsync(AntigravityAgentRunner.ReadModelsAsync, "arguments",
                new("agents.catalogExit", ("provider", "Antigravity"), ("exitCode", 2)));
            await CheckAsync(CodexAgentRunner.ReadModelsAsync, "unknown",
                new("agents.catalogExit", ("provider", "Codex"), ("exitCode", 1)));
            await CheckAsync(AntigravityAgentRunner.ReadModelsAsync, "unknown",
                new("agents.catalogExit", ("provider", "Antigravity"), ("exitCode", 1)));
            await CheckAsync(CodexAgentRunner.ReadModelsAsync, "empty", new("agents.catalogEmpty", ("provider", "Codex")));
            await CheckAsync(AntigravityAgentRunner.ReadModelsAsync, "empty", new("agents.catalogEmpty", ("provider", "Antigravity")));
            await CheckAsync(CodexAgentRunner.ReadModelsAsync, "malformed", new("agents.catalogInvalid", ("provider", "Codex")));
        }
        finally { Environment.SetEnvironmentVariable(Scenario, previous); }

        Task CheckAsync(Func<string, CancellationToken, Task<IReadOnlyList<CliModel>>> read, string scenario, AppMessage expected)
        {
            Environment.SetEnvironmentVariable(Scenario, scenario);
            return DiagnosticsChecks.ExpectFailureAsync("catalogo " + scenario, expected,
                () => read(executable, default));
        }
    }

    private static async Task CheckDynamicCatalogsAsync(string executable)
    {
        var cli = CliRegistry.Get(CliProvider.ClaudeCode);
        var catalog = await cli.ReadModelsAsync(executable, default);
        Assert.IsFalse(catalog.Any(m => m.Id == "default"));
        var alias = catalog.Single(m => m.Id == "fable");
        Assert.AreEqual(CliModelKind.Alias, alias.Kind);
        Assert.AreEqual("claude-fable-5-2", alias.ResolvedId);
        Assert.AreEqual(CliModelKind.Version, catalog.Single(m => m.Id == alias.ResolvedId).Kind);
        Assert.AreEqual(0, catalog.Single(m => m.Id == "old-1").Efforts.Count);
        var future = catalog.Single(m => m.Id == "native-9");
        CollectionAssert.AreEqual(new[] { "precise", "fast" }, future.Efforts.ToArray());
        var selected = ModelSelection.Models(catalog, "future").Single(choice => choice.Id == "future");
        CollectionAssert.AreEqual(new string?[] { null, "precise", "fast" },
            ModelSelection.Efforts(selected, null).Select(e => e.Id).ToArray());
        var choices = ModelSelection.Models(catalog, "saved-model");
        Assert.IsNull(choices[0].Id);
        Assert.AreEqual("saved-model", choices[^1].Id);
        Assert.IsNull(choices[^1].Model);
        Assert.AreEqual(new CliEffortChoice("saved-effort", Configured: true),
            ModelSelection.Efforts(choices[^1], "saved-effort")[^1]);
        Assert.IsTrue(ModelSelection.IsUnavailable(new("future", "obsolete"), catalog));
        Assert.IsFalse(ModelSelection.IsUnavailable(new("future", "precise"), catalog));
        Assert.IsFalse(ModelSelection.IsUnavailable(new(), catalog));
        Assert.IsFalse(ModelSelection.IsUnavailable(new("saved-model"), []));
        Environment.SetEnvironmentVariable(Scenario, "retired");
        var refreshed = await cli.ReadModelsAsync(executable, default);
        Assert.IsTrue(ModelSelection.IsUnavailable(new("fable"), refreshed));
        Assert.IsTrue(ModelSelection.IsUnavailable(new("claude-fable-5-2"), refreshed));
        await Assert.ThrowsAsync<OperationCanceledException>(() => cli.ReadModelsAsync(executable, new(true)));
        Environment.SetEnvironmentVariable(Scenario, null);
        var codex = await CodexAgentRunner.ReadModelsAsync(executable, default);
        Assert.IsTrue(codex.Single(m => m.Id == "next-9").Efforts.Contains("future"));
        var agy = await AntigravityAgentRunner.ReadModelsAsync(executable, default);
        Assert.IsTrue(agy.Single(m => m.Id == "next-9").Efforts.Contains("future"));
        Assert.IsTrue(agy.Any(m => m.Id == "orchestrator-neon") && agy.Any(m => m.Id == "brand-high"));
        Environment.SetEnvironmentVariable(Scenario, "no-effort-list");
        var raw = await AntigravityAgentRunner.ReadModelsAsync(executable, default);
        Assert.IsTrue(raw.Any(m => m.Id == "next-9-future" && m.Efforts.Count == 0));
    }
}
