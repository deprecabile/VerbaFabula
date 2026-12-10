using System.Text.RegularExpressions;

namespace VerbaFabula.Core;

public static class ProtagonistWiki
{
    public const string Prefix = "pubblica/protagonista/";
    public const string Index = Prefix + "indice.md";
    internal const string PublicIndex = "pubblica/indice.md";

    internal sealed record Topic(string Slug, string Title, string Description, bool Required = true)
    {
        internal string FileName => Slug + ".md";
        internal string Path => Prefix + FileName;
        internal string Heading => $"# {Title} — {Description}";
    }

    internal static IReadOnlyList<Topic> Topics { get; } = Array.AsReadOnly<Topic>(
    [
        new("anagrafica", "Anagrafica", "Nome, età, popolo, origini e professione"),
        new("aspetto", "Aspetto fisico", "Corporatura, lineamenti e segni distintivi"),
        new("biografia", "Biografia", "Storia personale, formazione ed eventi significativi"),
        new("personalita", "Personalità", "Carattere, valori, convinzioni e giuramenti", Required: false),
        new("capacita", "Capacità", "Abilità, conoscenze, poteri e limitazioni"),
        new("inventario", "Inventario", "Equipaggiamento, oggetti posseduti, quantità e collocazione"),
        new("finanze", "Finanze", "Denaro disponibile, crediti, debiti e beni patrimoniali"),
        new("condizioni", "Condizioni", "Salute, ferite, affaticamento ed effetti temporanei"),
        new("relazioni", "Relazioni", "Legami personali, familiari, amicizie e rivalità conosciute", Required: false),
        new("obiettivi", "Obiettivi", "Aspirazioni, intenzioni e progetti personali", Required: false)
    ]);

    private static readonly Regex Comments = new(@"<!--[\s\S]*?(?:-->|\z)");
    private static readonly Regex ListPrefix = new(@"^(?:[-+*]|[0-9]+[.)])\s+");
    private static readonly Regex Bold = new(@"\*\*(.+?)\*\*|__(.+?)__");

    public static bool IsProtected(string page) =>
        page.Equals(Index, StringComparison.OrdinalIgnoreCase) ||
        Topics.Any(topic => page.Equals(topic.Path, StringComparison.OrdinalIgnoreCase));

    internal static void Validate(IReadOnlyDictionary<string, string> pages, string? characterName)
    {
        var errors = ValidationErrors(pages, characterName);
        if (errors.Count > 0)
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));
    }

    internal static IReadOnlyList<string> ValidationErrors(IReadOnlyDictionary<string, string> pages, string? characterName)
    {
        var errors = new List<string>();
        var paths = pages.Keys.ToHashSet(StringComparer.Ordinal);
        string? index = FindPage(Index);
        string? publicIndex = FindPage(PublicIndex);
        CheckLink(PublicIndex, publicIndex, "protagonista/indice.md");

        foreach (var topic in Topics)
        {
            CheckLink(Index, index, topic.FileName);
            string? markdown = FindPage(topic.Path);
            if (markdown is null) continue;

            var firstLine = FirstLine(markdown);
            if (firstLine != topic.Heading)
                errors.Add($"La pagina {topic.Path} deve conservare il titolo «{topic.Heading[2..]}».");
            if (characterName is null || !topic.Required) continue;

            string body = firstLine.StartsWith("# ", StringComparison.Ordinal) ? Body(markdown) : markdown;
            if (!HasContent(body))
                errors.Add($"La pagina {topic.Path} deve essere compilata.");
            else if (topic.Slug == "anagrafica" && !HasName(body, characterName))
                errors.Add($"La pagina {topic.Path} deve riportare il nome «{characterName}» in una riga «Nome: …».");
        }

        return errors.AsReadOnly();

        string? FindPage(string path)
        {
            if (paths.Contains(path)) return pages[path];
            errors.Add($"Manca la pagina obbligatoria {path}.");
            return null;
        }

        void CheckLink(string page, string? markdown, string relative)
        {
            if (markdown is not null && !CampaignWiki.HasLink(page, Comments.Replace(markdown, ""), relative))
                errors.Add($"Manca il collegamento a {relative} nella pagina {page}.");
        }
    }

    internal static IReadOnlyList<CharacterSection> Sections(IReadOnlyDictionary<string, string> pages)
    {
        var sections = new List<CharacterSection>();
        foreach (var topic in Topics)
        {
            string markdown = pages.GetValueOrDefault(topic.Path, "");
            sections.Add(new CharacterSection(topic.Path, topic.Title, markdown, HasContent(Body(markdown))));
        }

        var additionalPages = pages.Where(pair => pair.Key.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) &&
            !IsProtected(pair.Key)).OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var (path, markdown) in additionalPages)
        {
            var firstLine = FirstLine(markdown);
            bool hasTitle = firstLine.StartsWith("# ", StringComparison.Ordinal);
            string title = hasTitle ? firstLine[2..].Trim() : Path.GetFileNameWithoutExtension(path);
            sections.Add(new CharacterSection(path, title, markdown, HasContent(hasTitle ? Body(markdown) : markdown)));
        }
        return sections.AsReadOnly();
    }

    private static bool HasName(string markdown, string characterName)
    {
        var names = ContentLines(markdown)
            .Select(line => Bold.Replace(ListPrefix.Replace(line, ""), "$1$2"))
            .Where(line => line.StartsWith("Nome:", StringComparison.OrdinalIgnoreCase))
            .Select(line => line["Nome:".Length..].Trim()).ToArray();
        return names.Length > 0 && names.All(name => name.Equals(characterName.Trim(), StringComparison.Ordinal));
    }

    private static string FirstLine(string markdown) => markdown.Split('\n', 2)[0].TrimEnd();

    private static string Body(string markdown)
    {
        int firstBreak = markdown.IndexOf('\n');
        return firstBreak < 0 ? "" : markdown[(firstBreak + 1)..];
    }

    private static IEnumerable<string> ContentLines(string markdown) =>
        Comments.Replace(markdown, "").Split('\n').Select(line => line.Trim());

    private static bool HasContent(string markdown) =>
        ContentLines(markdown).Any(line => !line.StartsWith('#') && line.Any(char.IsLetterOrDigit));
}
