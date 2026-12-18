using System.Text.Json;

internal static class CreatorCli
{
    internal static async Task<bool> TryRunAsync(string[] args)
    {
        string? Option(string name) => Array.IndexOf(args, name) is int index && index >= 0 ? args[index + 1] : null;
        if (Option("--model") != "creator-offline") return false;

        var codex = args.Contains("exec");
        var claude = args.Contains("-p");
        var workspace = Directory.GetCurrentDirectory();
        var input = await Console.In.ReadToEndAsync();
        var resume = Option(codex ? "resume" : claude ? "--resume" : "--conversation");
        var page = Path.Combine(workspace, "wiki", "pubblica", "indice.md");
        var readOnly = codex
            ? args.Any(arg => arg.StartsWith("permissions.verbafabula.filesystem=", StringComparison.Ordinal) &&
                !arg.Contains("=\"write\"", StringComparison.Ordinal)) && !args.Contains("--ephemeral")
            : claude ? Option("--tools") == "Read" && !args.Contains("--allowedTools") && !args.Contains("--no-session-persistence")
            : Option("--agent") == "verbafabula-pgcreator" &&
                Option("--settings")!.Contains("write_file(*)", StringComparison.Ordinal) &&
                Option("--settings")!.Contains("\"allowNonWorkspaceAccess\":false", StringComparison.Ordinal);
        if (!readOnly || !File.Exists(page) || Directory.Exists(Path.Combine(workspace, "wiki", "privata")) ||
            Directory.Exists(Path.Combine(workspace, "ambientazione")) || File.Exists(Path.Combine(workspace, "note.rtf")))
            throw new InvalidDataException("Vista o permessi pgCreator inattesi.");
        File.AppendAllText(workspace + ".creator-attempts", (resume ?? "new") + Environment.NewLine);
        if (input.Contains("wait-creator", StringComparison.Ordinal))
            await Task.Delay(TimeSpan.FromMinutes(1));

        if (resume is not null && input.Contains("missing-creator", StringComparison.Ordinal))
        {
            if (input.Contains("changed-creator", StringComparison.Ordinal)) File.AppendAllText(page, "\nModified");
            var diagnostic = codex
                ? $"Error: thread/resume: thread/resume failed: no rollout found for thread id {resume} (code -32600)"
                : claude ? $"No conversation found with session ID: {resume}" : $"error: conversation \"{resume}\" not found";
            if (input.Contains("ambiguous-creator", StringComparison.Ordinal)) diagnostic += " ambiguous";
            Console.Error.WriteLine(diagnostic);
            Environment.ExitCode = 1;
            return true;
        }

        string id = resume ?? Guid.NewGuid().ToString("D");
        if (input.Contains("mismatch-creator", StringComparison.Ordinal)) id = Guid.NewGuid().ToString("D");
        if (input.Contains("invalid-creator", StringComparison.Ordinal))
        {
            if (codex) File.WriteAllText(Option("--output-last-message")!, "{");
            else Console.WriteLine("{");
            return true;
        }
        var response = new { message = input.Contains("resume-creator", StringComparison.Ordinal) ? "Resumed" : "Fresh" };
        if (codex)
        {
            File.WriteAllText(Option("--output-last-message")!, JsonSerializer.Serialize(response));
            Console.WriteLine(JsonSerializer.Serialize(new { type = "thread.started", thread_id = id }));
        }
        else if (claude)
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                type = "result", subtype = "success", is_error = false, session_id = id, structured_output = response
            }));
        else
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                status = "SUCCESS", conversation_id = id, structured_output = response
            }));
        if (input.Contains("nonzero-creator", StringComparison.Ordinal)) Environment.ExitCode = 17;
        return true;
    }
}
