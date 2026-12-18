using System.Collections.Immutable;

namespace VerbaFabula.Agents;

public enum CliProvider { Codex, Antigravity, ClaudeCode }

public sealed record AgentPreferences(CliProvider Active, ImmutableDictionary<CliProvider, CliProfile> Profiles)
{
    public CliProfile Profile(CliProvider provider) => Profiles[provider];

    public AgentPreferences WithProfile(CliProvider provider, CliProfile profile) =>
        this with { Profiles = Profiles.SetItem(provider, profile) };

    internal bool IsValid => Profiles.Count == CliRegistry.All.Count && Profiles.ContainsKey(Active) &&
        CliRegistry.All.All(cli => Profiles.GetValueOrDefault(cli.Id)?.IsValid == true);
}
