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
            Roles = Enum.GetValues<AgentRole>().ToDictionary(role => role, _ => new RoleOptions(model, "low"))
        };
        store.Save(new(provider, ForTest(defaults.Codex, "gpt-6-luna"), ForTest(defaults.Antigravity, "gemini-4-hydrogen")));
        return new ConfiguredAgentRunner(store);
    }
}
