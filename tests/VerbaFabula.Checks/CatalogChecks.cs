using VerbaFabula.Agents;
using static CatalogScenarios;

internal static class CatalogChecks
{
    internal static async Task RunAsync()
    {
        var executable = FakeCli.Executable;
        var previous = Environment.GetEnvironmentVariable(Scenario);
        try
        {
            await CheckAsync(CodexAgentRunner.ReadModelsAsync, "arguments", "Codex non ha accettato gli argomenti di avvio.");
            await CheckAsync(AntigravityAgentRunner.ReadModelsAsync, "arguments",
                "Impossibile caricare il catalogo dei modelli Antigravity (codice 2).");
            await CheckAsync(CodexAgentRunner.ReadModelsAsync, "unknown", "Impossibile caricare il catalogo dei modelli Codex (codice 1).");
            await CheckAsync(AntigravityAgentRunner.ReadModelsAsync, "unknown",
                "Impossibile caricare il catalogo dei modelli Antigravity (codice 1).");
            await CheckAsync(CodexAgentRunner.ReadModelsAsync, "empty", "La CLI Codex non ha restituito modelli selezionabili.");
            await CheckAsync(AntigravityAgentRunner.ReadModelsAsync, "empty", "La CLI Antigravity non ha restituito modelli selezionabili.");
            await CheckAsync(CodexAgentRunner.ReadModelsAsync, "malformed", "Formato del catalogo Codex non riconosciuto.");
        }
        finally { Environment.SetEnvironmentVariable(Scenario, previous); }

        Task CheckAsync(Func<string, CancellationToken, Task<IReadOnlyList<CliModel>>> read, string scenario, string expected)
        {
            Environment.SetEnvironmentVariable(Scenario, scenario);
            return DiagnosticsChecks.ExpectFailureAsync<InvalidDataException>("catalogo " + scenario, expected,
                () => read(executable, default));
        }
    }
}
