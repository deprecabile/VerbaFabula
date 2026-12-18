using System.Text.Json;
using System.Text.RegularExpressions;
using static VerbaFabula.Core.NarrativeProtocol;

namespace VerbaFabula.Core;

public sealed partial class GameEngine
{
    private int ReviewInterval(out AppMessage? warning)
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
        warning = new("engine.interval", ("count", fallback));
        return fallback;
    }

    private static IEnumerable<string> UnreviewedArcs(IEnumerable<Plot> plots, CampaignData data) =>
        plots.Where(p => p.Kind == "arc" && p.Status != "active" && !data.ReviewedArcIds.Contains(p.Id))
            .Select(p => p.Id);

    private Task<CampaignData> ReviewWikiAsync(CampaignData data, CancellationToken ct) =>
        store.UpdateAsync(data, async () =>
        {
            var closedArcs = UnreviewedArcs(data.Plots, data).ToArray();
            var terms = data.Terms;
            var context = new
            {
                campaignLanguage = data.Language, nameLabel = terms.NameLabel,
                reasonLabel = terms["reasonLabel"], sourcesLabel = terms["sourcesLabel"], turnLabel = terms["turnLabel"],
                world = data.Setting.Title, wiki = WikiContext(data),
                correctionPage = "wiki/" + CorrectionPage(data.Turn),
                data.Setting.Calendar, data.Setting.StartYear, data.Turn, data.Scene, data.LocationId, data.LocationName,
                data.CharacterName, data.LastWikiReviewTurn, closedArcs,
                recentScenes = RecentScenes(data, 12), issues = CampaignWiki.Inspect(data.Wiki, terms)
            };
            using var workspace = CampaignWorkspace.Open(data, AgentRole.WikiCurator);
            var (review, _) = await AskAsync<CuratorReply>(data, workspace, AgentRole.WikiCurator, context, CuratorSchema, ct);
            if (!review.Completed)
                throw AppMessage.Invalid("engine.review");
            var pages = DocumentCorrections(data, workspace.ReadWiki(data, review.RemovePages));
            return data with
            {
                Wiki = CampaignWiki.RecordChanges(data.Wiki, pages, data.Turn, data.Scene!, AgentRole.WikiCurator,
                    terms, data.Setting.Calendar),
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
                throw AppMessage.Invalid("engine.report");
            return pages;
        }

        if (!pages.TryGetValue(path, out var report) || data.Wiki.ContainsKey(path))
            throw AppMessage.Invalid("engine.report");
        var blocks = Regex.Split(report.ReplaceLineEndings("\n"), @"(?m)^##[ \t]+").Skip(1)
            .Select(block => block.Split('\n').Select(line => line.Trim()).ToArray()).ToArray();
        var terms = data.Terms;
        var reason = terms["reasonLabel"] + ":";
        var sources = terms["sourcesLabel"] + ":";
        foreach (var file in changed)
        {
            if (!blocks.Any(block => block[0].Trim('`') == file &&
                block.Any(line => line.StartsWith(reason, StringComparison.OrdinalIgnoreCase) && line.Length > reason.Length) &&
                block.Any(line => line.StartsWith(sources, StringComparison.OrdinalIgnoreCase) &&
                    HasSource(line[sources.Length..], data))))
                throw AppMessage.Invalid("engine.report");
        }

        const string index = "privata/indice.md";
        var relative = path["privata/".Length..];
        var revision = data.Revision + 1;
        var result = new Dictionary<string, string>(pages, StringComparer.Ordinal)
        {
            [path] = $"# {terms.Format("correctionTitle", data.Turn, revision)}\n\n{report}"
        };
        if (!CampaignWiki.HasLink(index, pages[index], relative))
            result[index] = pages[index].TrimEnd() +
                $"\n\n- [{terms.Format("correctionLink", data.Turn)}]({relative}) — {terms.Format("revision", revision)}\n";
        return result;
    }

    private static bool HasSource(string source, CampaignData data)
    {
        var turnLabel = Regex.Escape(data.Terms["turnLabel"]);
        foreach (Match match in Regex.Matches(source, $@"(?<!\w){turnLabel}\s+([0-9]+)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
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
