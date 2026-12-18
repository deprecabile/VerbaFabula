using System.Text;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using System.Text.Unicode;

namespace VerbaFabula.Core;

public static partial class CampaignWiki
{
    internal const string PublicRegister = "pubblica/registro.md";
    internal const string PrivateRegister = "privata/registro.md";
    private static readonly Regex Backticks = new("`+");
    private static readonly HtmlEncoder MonthEncoder = HtmlEncoder.Create(UnicodeRanges.All);

    public static bool IsRegister(string page) =>
        string.Equals(page, PublicRegister, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(page, PrivateRegister, StringComparison.OrdinalIgnoreCase);

    public static bool IsCorrectionReport(string page) =>
        page.StartsWith("privata/revisioni/protagonista-turno-", StringComparison.OrdinalIgnoreCase)
        && page.EndsWith(".md", StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyDictionary<string, string> RecordChanges(IReadOnlyDictionary<string, string> before,
        IReadOnlyDictionary<string, string> after, int turn, SceneState? scene, AgentRole role) =>
        RecordChanges(before, after, turn, scene, role, NarrativeTerms.Italian, calendar: null);

    internal static IReadOnlyDictionary<string, string> RecordChanges(IReadOnlyDictionary<string, string> before,
        IReadOnlyDictionary<string, string> after, int turn, SceneState? scene, AgentRole role,
        NarrativeTerms terms, string? calendar)
    {
        if (scene is null && turn != 0)
            throw new ArgumentNullException(nameof(scene));
        ValidatePages(after, publicOnly: false);
        foreach (var (path, text) in before.Where(pair => IsCorrectionReport(pair.Key)))
        {
            if (after.GetValueOrDefault(path) != text ||
                !HasLink("privata/indice.md", after["privata/indice.md"], path["privata/".Length..]))
                throw AppMessage.Invalid("wiki.report");
        }
        if (after.Keys.Any(path => IsCorrectionReport(path) && !before.ContainsKey(path) &&
            (role != AgentRole.WikiCurator || path != $"privata/revisioni/protagonista-turno-{turn}.md")))
            throw AppMessage.Invalid("wiki.report");
        foreach (var register in before.Keys.Concat(after.Keys).Where(IsRegister).Distinct(StringComparer.Ordinal))
        {
            if (!before.Keys.Contains(register, StringComparer.Ordinal) ||
                !after.Keys.Contains(register, StringComparer.Ordinal) || before[register] != after[register])
                throw AppMessage.Invalid("wiki.register");
        }

        string roleName = role switch
        {
            AgentRole.GameMaster => terms["gameMaster"],
            AgentRole.WikiCurator => terms["curator"],
            _ => throw new ArgumentOutOfRangeException(nameof(role))
        };
        var result = new Dictionary<string, string>(after, StringComparer.Ordinal);
        var allPages = before.Keys.Concat(after.Keys).Where(page => !IsRegister(page))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        foreach (var group in allPages.GroupBy(page => page.StartsWith("pubblica/", StringComparison.Ordinal)
            ? PublicRegister : PrivateRegister))
        {
            var entries = new StringBuilder();
            foreach (var page in group)
            {
                bool hadPage = before.TryGetValue(page, out var previous);
                bool hasPage = after.TryGetValue(page, out var current);
                if (hadPage && hasPage && previous == current) continue;
                string action = terms[!hadPage ? "created" : hasPage ? "changed" : "deleted"];
                entries.AppendLine($"- {action}: {CodeSpan(page)}");
            }

            if (entries.Length == 0) continue;
            var title = terms[group.Key == PublicRegister ? "publicRegister" : "privateRegister"];
            var content = new StringBuilder(result.GetValueOrDefault(group.Key, "# " + title).TrimEnd());
            content.AppendLine().AppendLine();
            var date = scene is null
                ? terms["creation"]
                : terms.Format("date", scene.Day, SceneValidation.IsGregorian(calendar)
                    ? terms["month" + scene.Month] : MonthEncoder.Encode(scene.Month), scene.Year);
            content.AppendLine($"## {terms["turnLabel"]} {turn} · {date} · {roleName}");
            content.AppendLine().Append(entries);
            result[group.Key] = content.ToString();
        }
        return result.AsReadOnly();
    }

    private static string CodeSpan(string page)
    {
        int ticks = Backticks.Matches(page).Select(run => run.Length).DefaultIfEmpty().Max();
        return ticks == 0 ? $"`{page}`" : $"{new string('`', ticks + 1)} {page} {new string('`', ticks + 1)}";
    }
}
