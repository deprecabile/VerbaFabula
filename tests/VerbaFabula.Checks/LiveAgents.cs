using System.Collections.Immutable;
using VerbaFabula.Agents;
using VerbaFabula.Core;

internal static class LiveAgents
{
    internal static async Task CheckCatalogAsync(string root, string repo, CliProvider provider)
    {
        var store = new AgentPreferencesStore(repo, Path.Combine(root, "profili-live"));
        Assert.IsTrue(store.Discover().Available.Any(cli => cli.Id == provider));
        var models = await store.ReadModelsAsync(provider, default);
        Assert.IsNotEmpty(models);
        Assert.AreEqual(models.Count, models.DistinctBy(m => m.Id).Count());
        foreach (var alias in models.Where(m => m.Kind == CliModelKind.Alias))
            Assert.IsTrue(models.Any(m => m.Id == alias.ResolvedId && m.Kind == CliModelKind.Version));
        Console.WriteLine($"{provider} · {models.Count} modelli, {models.Count(m => m.Kind == CliModelKind.Alias)} alias, " +
            $"{models.Count(m => m.Efforts.Count > 0)} con ragionamento configurabile.");
    }

    internal static CliProfile ClaudeProfile(CliProfile profile) => profile with
    {
        Roles = Enum.GetValues<AgentRole>().ToImmutableDictionary(role => role, _ => new RoleOptions("haiku"))
    };

    internal static ConfiguredAgentRunner Create(string root, string repo, CliProvider provider = CliProvider.Codex,
        bool compareClaudeSchema = false)
    {
        var store = new AgentPreferencesStore(repo, Path.Combine(root, "profili-live"));
        var defaults = store.Load();
        static CliProfile ForTest(CliProfile profile, string model) => profile with
        {
            Roles = Enum.GetValues<AgentRole>().ToImmutableDictionary(role => role, _ => new RoleOptions(model, "low"))
        };
        var settings = defaults
            .WithProfile(CliProvider.Codex, ForTest(defaults.Profile(CliProvider.Codex), "gpt-6-luna"))
            .WithProfile(CliProvider.Antigravity, ForTest(defaults.Profile(CliProvider.Antigravity), "gemini-4-hydrogen"))
            .WithProfile(CliProvider.ClaudeCode, ClaudeProfile(defaults.Profile(CliProvider.ClaudeCode)));
        if (compareClaudeSchema && provider == CliProvider.ClaudeCode)
        {
            var profile = settings.Profile(provider);
            settings = settings.WithProfile(provider, profile with
            {
                Roles = profile.Roles.SetItem(AgentRole.GameMaster, new RoleOptions("sonnet"))
            });
        }
        store.Save(settings with { Active = provider });
        if (!store.Discover().Available.Any(cli => cli.Id == provider))
            throw new InvalidOperationException($"CLI {provider} non disponibile per il test.");
        return new ConfiguredAgentRunner(store);
    }
}
