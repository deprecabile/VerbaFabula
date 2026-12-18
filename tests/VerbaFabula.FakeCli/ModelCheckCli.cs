using System.Text;
using System.Text.Json;
using static CatalogScenarios;

internal static class ModelCheckCli
{
    internal static async Task<bool> TryRunFakeAsync(string[] args)
    {
        string? Value(string option)
        {
            var index = Array.IndexOf(args, option);
            return index < 0 ? null : args[index + 1];
        }
        var codex = args.Contains("exec") && args.Contains("--ephemeral") && File.Exists("ruolo.txt");
        var claude = Value("--tools") == "" && args.Contains("--no-session-persistence");
        var agy = Value("--agent") is { } agent && File.Exists(Path.Combine(".agents", "agents", agent + ".md")) &&
            File.ReadAllText(Path.Combine(".agents", "agents", agent + ".md")).Contains("tools: [finish]");
        if (!codex && !claude && !agy) return false;
        if (File.Exists("note.rtf") || Directory.Exists("wiki") || Directory.Exists("fonti") ||
            args.Any(v => v is "--resume" or "resume" or "--conversation" or "--json-schema" or "--output-schema"))
            throw new InvalidDataException("La verifica deve essere isolata e senza sessione.");

        Console.InputEncoding = new UTF8Encoding(false);
        var input = await Console.In.ReadToEndAsync();
        if (agy) input = input.Split("\n\nContesto della richiesta\n\n").Last();
        if (input != "sei operativo e funzionante?") throw new InvalidDataException("Domanda di verifica errata.");
        var model = Value("--model");
        string? effort = Value("--effort");
        if (codex && args.FirstOrDefault(a => a.StartsWith("model_reasoning_effort=", StringComparison.Ordinal)) is { } option)
            effort = JsonSerializer.Deserialize<string>(option.Split('=', 2)[1]);
        if (Environment.GetEnvironmentVariable(CheckTrace) is { } trace)
        {
            var call = new ModelCall(codex ? "Codex" : agy ? "Antigravity" : "ClaudeCode", model, effort, input);
            await File.AppendAllTextAsync(trace, JsonSerializer.Serialize(call) + "\n");
        }
        bool rejected = Environment.GetEnvironmentVariable(RejectedModel) is { } target && target == model;
        if (rejected) Environment.ExitCode = 1;
        if (claude)
        {
            var id = Guid.NewGuid().ToString("D");
            if (rejected)
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    type = "rate_limit_event", session_id = id,
                    rate_limit_info = new { status = "rejected", overageDisabledReason = "org_level_disabled" }
                }));
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                type = "result", subtype = "success", session_id = id, is_error = rejected,
                api_error_status = rejected ? 429 : (int?)null, result = "Sì"
            }));
        }
        else if (codex) await File.WriteAllTextAsync(Value("--output-last-message")!, "Sì");
        else
        {
            if (Value("--output-format") != "json") throw new InvalidDataException("Stato di Antigravity assente.");
            Console.WriteLine(JsonSerializer.Serialize(new { status = rejected ? "ERROR" : "SUCCESS", response = "Sì" }));
        }
        return true;
    }
}
