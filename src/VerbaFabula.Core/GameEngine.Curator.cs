using System.Text.Json;
using System.Text.RegularExpressions;
using static VerbaFabula.Core.NarrativeProtocol;

namespace VerbaFabula.Core;

public sealed partial class GameEngine
{
    private int ReviewInterval(out string? warning)
    {
        const int fallback = 25;
        warning = null;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(configuration));
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("wikiReviewIntervalTurns", out var value) &&
                value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int turns) && turns > 0)
                return turns;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return fallback;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        warning = $"Controlla {configuration}. wikiReviewIntervalTurns deve essere un intero positivo. Uso {fallback} turni.";
        return fallback;
    }

    private static IEnumerable<string> UnreviewedArcs(IEnumerable<Plot> plots, CampaignData data) =>
        plots.Where(p => p.Kind == "arc" && p.Status != "active" && !data.ReviewedArcIds.Contains(p.Id))
            .Select(p => p.Id);

    private Task<CampaignData> ReviewWikiAsync(CampaignData data, CancellationToken ct) =>
        store.UpdateAsync(data, async () =>
        {
            var closedArcs = UnreviewedArcs(data.Plots, data).ToArray();
            var context = new
            {
                world = data.Setting.Title, wiki = WikiContext(data),
                correctionPage = "wiki/" + CorrectionPage(data.Turn),
                data.Setting.Calendar, data.Setting.StartYear, data.Turn, data.Scene, data.LocationId, data.LocationName,
                data.CharacterName, data.LastWikiReviewTurn, closedArcs,
                recentScenes = RecentScenes(data, 12), issues = CampaignWiki.Inspect(data.Wiki)
            };
            using var workspace = CampaignWorkspace.Open(data, AgentRole.WikiCurator);
            var (review, _) = await AskAsync<CuratorReply>(workspace, AgentRole.WikiCurator, context, CuratorSchema, ct);
            if (!review.Completed)
                throw new InvalidDataException("Il Curatore non ha completato la verifica.");
            var pages = DocumentCorrections(data, workspace.ReadWiki(data, review.RemovePages));
            return data with
            {
                Wiki = CampaignWiki.RecordChanges(data.Wiki, pages, data.Turn, data.Scene!, AgentRole.WikiCurator),
                PendingWikiReview = false, LastWikiReviewTurn = data.Turn,
                ReviewedArcIds = [.. data.ReviewedArcIds, .. closedArcs]
            };
        }, ct);

    private static string CorrectionPage(int turn) => $"privata/revisioni/protagonista-turno-{turn}.md";

    private static IReadOnlyDictionary<string, string> DocumentCorrections(CampaignData data,
        IReadOnlyDictionary<string, string> pages)
    {
        var changed = data.Wiki.Keys.Union(pages.Keys, StringComparer.Ordinal)
            .Where(path => path.StartsWith(ProtagonistWiki.Prefix, StringComparison.OrdinalIgnoreCase) &&
                data.Wiki.GetValueOrDefault(path) != pages.GetValueOrDefault(path))
            .Select(path => path[ProtagonistWiki.Prefix.Length..]).ToArray();
        var path = CorrectionPage(data.Turn);
        if (changed.Length == 0)
        {
            if (pages.ContainsKey(path) && !data.Wiki.ContainsKey(path))
                throw new InvalidDataException("Il resoconto non corrisponde a modifiche della scheda.");
            return pages;
        }

        if (!pages.TryGetValue(path, out var report) || data.Wiki.ContainsKey(path))
            throw new InvalidDataException($"Manca il resoconto delle correzioni in {path}.");
        var blocks = Regex.Split(report.ReplaceLineEndings("\n"), @"(?m)^##[ \t]+").Skip(1)
            .Select(block => block.Split('\n').Select(line => line.Trim()).ToArray()).ToArray();
        foreach (var file in changed)
        {
            if (!blocks.Any(block => block[0].Trim('`') == file &&
                block.Any(line => Regex.IsMatch(line, @"^Motivazione:\s*\S", RegexOptions.IgnoreCase)) &&
                block.Any(line => line.StartsWith("Fonti:", StringComparison.OrdinalIgnoreCase) &&
                    HasSource(line["Fonti:".Length..], data))))
                throw new InvalidDataException($"La correzione di {file} richiede una motivazione e una fonte verificabile.");
        }

        const string index = "privata/indice.md";
        var relative = path["privata/".Length..];
        var revision = data.Revision + 1;
        var result = new Dictionary<string, string>(pages, StringComparer.Ordinal)
        {
            [path] = $"# Correzioni del protagonista · Turno {data.Turn} · Revisione {revision}\n\n{report}"
        };
        if (!CampaignWiki.HasLink(index, pages[index], relative))
            result[index] = pages[index].TrimEnd() + $"\n\n- [Correzioni del protagonista, turno {data.Turn}]({relative}) — Revisione {revision}.\n";
        return result;
    }

    private static bool HasSource(string source, CampaignData data)
    {
        foreach (Match match in Regex.Matches(source, @"\bturno\s+([0-9]+)\b", RegexOptions.IgnoreCase))
            if (int.TryParse(match.Groups[1].Value, out int turn) &&
                data.History.Turni.Any(t => t.Turno == turn)) return true;

        foreach (var token in source.Split([' ', '\t', ',', ';', '`', '(', ')'], StringSplitOptions.RemoveEmptyEntries))
        {
            var file = token.TrimEnd('.', ':');
            if (file is "fonti/scene.json" or "fonti/diario.md" or "fonti/trame.json" or "ambientazione/personaggio.md")
                return true;
            if (file.StartsWith("wiki/", StringComparison.Ordinal) && data.Wiki.ContainsKey(file["wiki/".Length..]))
                return true;
        }
        return false;
    }
}
