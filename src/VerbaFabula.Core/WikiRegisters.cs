using System.Text;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;

namespace VerbaFabula.Core;

public static partial class CampaignWiki
{
    internal const string PublicRegister = "pubblica/registro.md";
    internal const string PrivateRegister = "privata/registro.md";
    private static readonly Regex Backticks = new("`+");

    public static bool IsRegister(string page) =>
        string.Equals(page, PublicRegister, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(page, PrivateRegister, StringComparison.OrdinalIgnoreCase);

    public static bool IsCorrectionReport(string page) =>
        page.StartsWith("privata/revisioni/protagonista-turno-", StringComparison.OrdinalIgnoreCase)
        && page.EndsWith(".md", StringComparison.OrdinalIgnoreCase);

    internal static string RegisterTitle(string register) => register == PublicRegister
        ? "# Registro della wiki pubblica"
        : "# Registro della wiki privata";

    public static IReadOnlyDictionary<string, string> RecordChanges(IReadOnlyDictionary<string, string> before,
        IReadOnlyDictionary<string, string> after, int turn, SceneState? scene, AgentRole role)
    {
        if (scene is null && turn != 0)
            throw new ArgumentNullException(nameof(scene));
        ValidatePages(after, publicOnly: false);
        foreach (var (path, text) in before.Where(pair => IsCorrectionReport(pair.Key)))
        {
            if (after.GetValueOrDefault(path) != text ||
                !HasLink("privata/indice.md", after["privata/indice.md"], path["privata/".Length..]))
                throw new InvalidDataException("Conserva i resoconti del Curatore e i collegamenti nell'indice privato.");
        }
        if (after.Keys.Any(path => IsCorrectionReport(path) && !before.ContainsKey(path) &&
            (role != AgentRole.WikiCurator || path != $"privata/revisioni/protagonista-turno-{turn}.md")))
            throw new InvalidDataException("Il resoconto delle correzioni è riservato al Curatore del turno corrente.");
        foreach (var register in before.Keys.Concat(after.Keys).Where(IsRegister).Distinct(StringComparer.Ordinal))
        {
            if (!before.Keys.Contains(register, StringComparer.Ordinal) ||
                !after.Keys.Contains(register, StringComparer.Ordinal) || before[register] != after[register])
                throw new InvalidDataException("I registri della wiki sono aggiornati dall'applicazione.");
        }

        string roleName = role switch
        {
            AgentRole.GameMaster => "Game Master",
            AgentRole.WikiCurator => "Curatore",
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
                string action = !hadPage ? "Creata" : hasPage ? "Modificata" : "Eliminata";
                entries.AppendLine($"- {action}: {CodeSpan(page)}");
            }

            if (entries.Length == 0) continue;
            var content = new StringBuilder(result.GetValueOrDefault(group.Key, RegisterTitle(group.Key)).TrimEnd());
            content.AppendLine().AppendLine();
            var date = scene is null
                ? "Creazione del personaggio"
                : $"{scene.Day} {HtmlEncoder.Default.Encode(scene.Month)} {scene.Year}";
            content.AppendLine($"## Turno {turn} · {date} · {roleName}");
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
