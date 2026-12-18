using System.Collections.Immutable;
using VerbaFabula.Core;

namespace VerbaFabula.Agents;

public sealed record RoleOptions(string? Model = null, string? ReasoningEffort = null)
{
    // Resolved at invocation time. Never persist an alias's current target in the player's profile.
    internal string? ResolvedModel { get; init; }
}

public sealed record CliProfile(string Executable, int TimeoutSeconds, ImmutableDictionary<AgentRole, RoleOptions> Roles)
{
    internal bool IsValid => !string.IsNullOrWhiteSpace(Executable) && !Executable.Contains('\0') &&
        TimeoutSeconds is >= 1 and <= 86400 && Roles != null && Roles.Count == Enum.GetValues<AgentRole>().Length &&
        Enum.GetValues<AgentRole>().All(role => Roles.GetValueOrDefault(role) is { } options &&
            ValidOption(options.Model) && ValidOption(options.ReasoningEffort));

    private static bool ValidOption(string? value) =>
        value == null || !string.IsNullOrWhiteSpace(value) && !value.Contains('\0');

    internal CliProfile Resolve(string directory) => Executable.IndexOfAny(['/', '\\']) >= 0
        ? this with { Executable = Path.GetFullPath(Executable, directory) }
        : this;
}
