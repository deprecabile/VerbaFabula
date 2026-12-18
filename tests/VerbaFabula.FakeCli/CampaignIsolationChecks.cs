using System.Text.Json;
using System.Text.RegularExpressions;
using VerbaFabula.Core;

internal static class CampaignIsolationChecks
{
    // Run in the simulated CLI process. Observe the real cwd and stdin supplied by each
    // adapter, including during resume, rather than just inspecting the engine's request.
    internal static void CheckProcess(string cwd, string input, AgentRole role)
    {
        using var doc = JsonDocument.Parse(input);
        var context = doc.RootElement;
        var index = context.GetProperty("wiki").GetProperty("publicIndex").GetString()!;
        var marker = Regex.Match(index, @"PARTITA-([a-f0-9]{32})");
        var world = context.GetProperty("world").GetString()!;
        var directory = new DirectoryInfo(cwd);
        var expected = role switch
        {
            AgentRole.GameMaster => context.GetProperty("turn").GetInt32() == 0 ? "preparazione" : "game-master",
            AgentRole.Author => "autore",
            AgentRole.Advisor => "consulente",
            AgentRole.WikiCurator => "curatore",
            _ => throw new InvalidOperationException()
        };
        if (!marker.Success || directory.Name != expected || directory.Parent!.Parent!.Name != "workspace" ||
            !directory.Parent.Name.StartsWith(marker.Groups[1].Value + "-", StringComparison.Ordinal) ||
            File.ReadAllText(Path.Combine(cwd, "wiki", "pubblica", "indice.md")) != index ||
            File.ReadAllText(Path.Combine(cwd, "wiki", "pubblica", "mondo.md")) != world)
            throw new InvalidDataException("La CLI ha ricevuto una directory di un’altra campagna, fase o ambientazione.");

        var content = string.Join('\n', Directory.EnumerateFiles(cwd, "*", SearchOption.AllDirectories)
            .Select(File.ReadAllText).Append(input));
        if (Regex.Matches(content, @"PARTITA-[a-f0-9]{32}").Any(token => token.Value != marker.Value) ||
            Regex.Matches(content, @"Isolamento-[a-z0-9]+(?:[-_][a-z0-9]+)*").Any(token => token.Value != world) ||
            content.Contains("NOTA-RISERVATA") || role == AgentRole.Advisor && content.Contains("SEGRETO-PRIVATO"))
            throw new InvalidDataException("La vista contiene informazioni di un’altra partita o di un altro ruolo.");
    }
}
