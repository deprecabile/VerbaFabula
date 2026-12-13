using VerbaFabula.Core;

namespace VerbaFabula.Agents;

public sealed class ConfiguredAgentRunner(AgentPreferencesStore store) : IAgentRunner
{
    public Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (cli, profile) = store.ResolveActive();
        return cli.RunAsync(profile, request, ct);
    }
}
