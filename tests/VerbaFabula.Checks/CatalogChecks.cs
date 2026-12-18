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
}
