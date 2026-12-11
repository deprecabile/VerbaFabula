using VerbaFabula.Core;

namespace VerbaFabula.Agents;

public sealed class ConfiguredAgentRunner(AgentPreferencesStore store) : IAgentRunner
{
    public Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var settings = store.Load();
        return settings.Active switch
        {
            CliProvider.Codex => CodexAgentRunner.RunAsync(settings.Codex, request, ct),
            CliProvider.Antigravity => AntigravityAgentRunner.RunAsync(settings.Antigravity, request, ct),
            _ => throw new InvalidDataException("Provider IA sconosciuto.")
        };
    }
}
