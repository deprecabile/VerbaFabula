using static CatalogScenarios;

internal static class CatalogCli
{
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
}
