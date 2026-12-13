using System.Collections.Immutable;
using VerbaFabula.Agents;
using VerbaFabula.Core;

internal static class LiveAgents
{
    internal static ConfiguredAgentRunner Create(string root, string repo, CliProvider provider = CliProvider.Codex)
    {
        var store = new AgentPreferencesStore(repo, Path.Combine(root, "profili-live"));
        var defaults = store.Load();
        static CliProfile ForTest(CliProfile profile, string model) => profile with
        {
            Roles = Enum.GetValues<AgentRole>().ToImmutableDictionary(role => role, _ => new RoleOptions(model, "low"))
        };
        var settings = defaults
            .WithProfile(CliProvider.Codex, ForTest(defaults.Profile(CliProvider.Codex), "gpt-6-luna"))
            .WithProfile(CliProvider.Antigravity, ForTest(defaults.Profile(CliProvider.Antigravity), "gemini-4-hydrogen"));
        store.Save(settings with { Active = provider });
        if (!store.Discover().Available.Any(cli => cli.Id == provider))
            throw new InvalidOperationException($"CLI {provider} non disponibile per il test.");
        return new ConfiguredAgentRunner(store);
    }
}
