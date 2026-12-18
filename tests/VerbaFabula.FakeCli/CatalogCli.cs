using System.Text.Json;
using VerbaFabula.Core;
using static CatalogScenarios;

internal static class CatalogCli
{
    internal static async Task<bool> TryRunFakeAsync(string[] args)
    {
        var scenario = Environment.GetEnvironmentVariable(Scenario);
        if (args is ["--help"])
        {
            if (scenario != "no-effort-list")
                Console.Error.WriteLine("  --effort    Reasoning effort for the current CLI session (low|medium|high|future)");
            return true;
        }

        bool claude = args.Contains("--input-format") && args.Contains("--restricted");
        if (!claude && args is not (["debug", "models"] or ["models"])) return false;
        if (scenario is "unknown" or "arguments")
        {
            Console.Error.WriteLine("HTTP 401 Unauthorized. Segreto di prova.");
            Console.WriteLine(args.Length == 1 ? "demo\tModello parziale" :
                """{"models":[{"slug":"demo","display_name":"Modello parziale","supported_reasoning_levels":[]}]}""");
            Environment.ExitCode = scenario == "arguments" ? 2 : 1;
            return true;
        }
        if (scenario == "malformed")
        {
            Console.WriteLine("""{"models":"testo privato"}""");
            return true;
        }
        var roles = Enum.GetValues<AgentRole>();
        if (claude)
        {
            if (args is not ["--restricted", "--safe-mode", "--strict-mcp-config", "-p", "--tools", "",
                "--permission-mode", "dontAsk", "--no-session-persistence", "--input-format", "stream-json",
                "--output-format", "stream-json", "--verbose"] || ClaudeCodeCli.HasInheritedOverrides())
                throw new InvalidDataException("Opzioni del catalogo Claude Code non valide.");
            using var input = JsonDocument.Parse(await Console.In.ReadToEndAsync());
            var root = input.RootElement;
            if (root.GetProperty("type").GetString() != "control_request" ||
                root.GetProperty("request").GetProperty("subtype").GetString() != "initialize")
                throw new InvalidDataException("Richiesta di controllo mancante.");
            var id = root.GetProperty("request_id").GetString();
            List<object> models =
            [
                new { value = "default", displayName = "Default", resolvedModel = "claude-opus-5-5" },
                new { value = "opus", displayName = "Opus 5.5", resolvedModel = "claude-opus-5-5", supportedEffortLevels = new[] { "high" } },
                new { value = "sonnet", displayName = "Sonnet 5.5", resolvedModel = "claude-sonnet-5-5", supportedEffortLevels = new[] { "medium", "high" } },
                new { value = "fable", displayName = "Fable 5.2", resolvedModel = "claude-fable-5-2", supportedEffortLevels = new[] { "high" } },
                new { value = "future", displayName = "Future 9", resolvedModel = "native-9", supportedEffortLevels = new[] { "precise", "fast" } },
                new { value = "native-9", displayName = "Future 9", resolvedModel = "native-9", supportedEffortLevels = new[] { "precise", "fast" } },
                new { value = "old-1", displayName = "Old 1", resolvedModel = "old-1", supportsEffort = false }
            ];
            foreach (var role in roles)
                models.Add(new { value = $"fixture-claudecode-{role}", displayName = role.ToString(),
                    supportedEffortLevels = new[] { SwitchingScenarios.Effort(role) } });
            if (scenario == "retired") models.RemoveAt(3);
            if (scenario == "empty") models.Clear();
            if (scenario == "duplicate") models.Add(models[1]);
            var reply = JsonSerializer.Serialize(new
            {
                type = "control_response",
                response = new { request_id = scenario == "other" ? "other" : id, subtype = "success", response = new { models } }
            });
            Console.WriteLine("""{"type":"system","subtype":"status"}""");
            Console.WriteLine(reply);
            if (scenario == "conflict") Console.WriteLine(reply);
        }
        else if (args is ["models"])
        {
            if (scenario == "empty") return true;
            Console.WriteLine("gemini-4-neon-high\tGemini 4 Neon (High)\ngemini-4-neon-low\tGemini 4 Neon (Low)\nclaude-opus-5-5-high\tClaude Opus 5.5 (High)");
            Console.WriteLine("next-9-future\tNext 9 (Future)\norchestrator-neon\tOrchestrator (Neon)\nbrand-high\tBrand High");
            foreach (var role in roles)
            {
                var effort = SwitchingScenarios.Effort(role);
                Console.WriteLine($"fixture-antigravity-{role}-{effort}\t{role} ({effort})");
            }
        }
        else
        {
            static object Model(string slug, string effort) =>
                new { slug, display_name = slug, visibility = "list", supported_reasoning_levels = new[] { new { effort } } };
            List<object> models = [Model("demo", "medium"), Model("modello-di-prova", "high"), Model("next-9", "future")];
            models.AddRange(roles.Select(role => Model($"fixture-codex-{role}", SwitchingScenarios.Effort(role))));
            if (scenario == "empty") models.Clear();
            Console.WriteLine(JsonSerializer.Serialize(new { models }));
        }
        return true;
    }
}
