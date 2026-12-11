namespace VerbaFabula.Agents;

public enum CliProvider { Codex, Antigravity }

public sealed record AgentPreferences(CliProvider Active, CliProfile Codex, CliProfile Antigravity)
{
    public CliProfile Profile(CliProvider provider) => provider switch
    {
        CliProvider.Codex => Codex,
        CliProvider.Antigravity => Antigravity,
        _ => throw new ArgumentOutOfRangeException(nameof(provider))
    };

    internal bool IsValid => Enum.IsDefined(Active) && Codex?.IsValid == true && Antigravity?.IsValid == true;
}
