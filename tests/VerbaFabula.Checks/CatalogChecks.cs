using VerbaFabula.Agents;

internal static class CatalogChecks
{
    private const string Scenario = "VERBAFABULA_CHECK_CATALOG";

    internal static bool TryRunFake(string[] args)
    {
        if (args is not (["debug", "models"] or ["models"])) return false;
        switch (Environment.GetEnvironmentVariable(Scenario))
        {
            case "unknown":
            case "arguments":
                Console.Error.WriteLine("HTTP 401 Unauthorized. Segreto di prova.");
                Console.WriteLine(args.Length == 1 ? "demo\tModello parziale" :
                    """{"models":[{"slug":"demo","display_name":"Modello parziale","supported_reasoning_levels":[]}]}""");
                Environment.ExitCode = Environment.GetEnvironmentVariable(Scenario) == "arguments" ? 2 : 1;
                break;
            case "malformed":
                Console.WriteLine("""{"models":"testo privato"}""");
                break;
            case "empty":
                if (args.Length == 2) Console.WriteLine("""{"models":[]}""");
                break;
            default:
                return false;
        }
        return true;
    }

    internal static async Task RunAsync()
    {
        var executable = Path.ChangeExtension(typeof(CatalogChecks).Assembly.Location, ".exe");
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
