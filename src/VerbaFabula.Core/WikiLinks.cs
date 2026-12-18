using System.Net;
using System.Text.RegularExpressions;

namespace VerbaFabula.Core;

public static partial class CampaignWiki
{
    private static readonly Regex MarkdownLinks = new(
        """
        ^[ ]{0,3}\[(?:\\.|[^\]\r\n])+\]:[ \t]*(?:\r?\n[ \t]*)?(?:<(?<target>[^>\r\n]*)>|(?<target>[^\s]+))
        |(?<!\\)\]\([ \t\r\n]*(?:<(?<target>[^>\r\n]*)>|(?<target>(?:\\.|[^\s()]|\([^\s()]*\))*))
        |<(?<target>[a-z][a-z0-9+.-]*:[^<>\s]+)>
        |<[a-z][a-z0-9:-]*\b(?:(?>[^>]*?\s(?:href|src)\s*=\s*)(?:"(?<target>[^"]*)"|'(?<target>[^']*)'|(?<target>[^\s>]+)))+
        """, RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant);

    private static readonly Regex Code = new(
        """
        ^[ ]{0,3}(?<backtickFence>`{3,})(?!`)[^`\r\n]*(?:\r?\n|\z)[\s\S]*?(?:^[ ]{0,3}\k<backtickFence>`*[ \t]*\r?$|\z)
        |^[ ]{0,3}(?<tildeFence>~{3,})(?!~)[^\r\n]*(?:\r?\n|\z)[\s\S]*?(?:^[ ]{0,3}\k<tildeFence>~*[ \t]*\r?$|\z)
        |(?<!`)(?<ticks>`+)(?!`)[\s\S]*?(?<!`)\k<ticks>(?!`)
        """,
        RegexOptions.Multiline | RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant);

    public static IReadOnlyList<string> Inspect(IReadOnlyDictionary<string, string> pages) =>
        Inspect(pages, NarrativeTerms.Italian);

    internal static IReadOnlyList<string> Inspect(IReadOnlyDictionary<string, string> pages, NarrativeTerms terms)
    {
        ValidatePages(pages, publicOnly: false);
        var links = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var anomalies = new List<string>();
        foreach (var (page, content) in pages.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var targets = LinkTargets(content).Select(target => ResolveLink(page, target))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            links.Add(page, targets);
        }

        foreach (var (page, targets) in links)
        {
            foreach (var target in targets.Where(target => !links.ContainsKey(target)))
                anomalies.Add(terms.Format("brokenLink", page, target));
        }

        foreach (var section in new[] { "pubblica", "privata" })
        {
            var reached = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pending = new Stack<string>();
            pending.Push(section + "/indice.md");
            while (pending.TryPop(out var page))
            {
                if (!page.StartsWith(section + "/", StringComparison.OrdinalIgnoreCase)
                    || !links.TryGetValue(page, out var targets) || !reached.Add(page)) continue;
                foreach (var target in targets)
                    pending.Push(target);
            }
            foreach (var page in links.Keys.Where(page =>
                page.StartsWith(section + "/", StringComparison.Ordinal) && !reached.Contains(page)))
                anomalies.Add(terms.Format("orphan", page));
        }
        return anomalies;
    }

    internal static IEnumerable<string> LinkTargets(string content)
    {
        string prose = Code.Replace(content, match => new string(match.Value
            .Select(c => c is '\r' or '\n' ? c : ' ').ToArray()));
        return MarkdownLinks.Matches(prose).SelectMany(match => match.Groups["target"].Captures.Select(c => c.Value));
    }

    private static readonly Regex NavigationLink = new(
        """(?<![!\\])\[(?=[^\]\r\n]*\S[^\]\r\n]*\])(?:\\.|[^\[\]\r\n])+\]\(\s*(?:<(?<path>[^>\r\n]+)>|(?<path>[^()\s]+))(?:[ \t]+"[^"]*")?\s*\)""");

    internal static bool IsStandaloneLink(ReadOnlySpan<char> source)
    {
        if (source.IsEmpty || source[0] != '[' || source[^1] != ')') return false;
        var matches = NavigationLink.EnumerateMatches(source);
        return matches.MoveNext() && matches.Current.Length == source.Length;
    }

    internal static bool HasLink(string page, string content, string relative)
    {
        string target = ResolveLink(page, relative);
        return NavigationLink.Matches(Code.Replace(content, " ")).Any(match =>
            ResolveLink(page, match.Groups["path"].Value).Equals(target, StringComparison.OrdinalIgnoreCase));
    }

    private static string ResolveLink(string page, string destination)
    {
        string target = WebUtility.HtmlDecode(destination).Trim();
        int suffix = target.IndexOfAny(['#', '?']);
        if (suffix >= 0)
            target = target[..suffix];
        target = Uri.UnescapeDataString(target);
        if (target.Length == 0) return page;
        if (target.StartsWith('/') || target.Any(c => c is '\\' or ':' || char.IsControl(c)))
            throw AppMessage.Invalid("wiki.external");

        var parts = page.Split('/').SkipLast(1).ToList();
        foreach (var part in target.Split('/'))
        {
            if (part is "" or ".") continue;
            if (part == "..")
            {
                if (parts.Count == 0)
                    throw AppMessage.Invalid("wiki.external");
                parts.RemoveAt(parts.Count - 1);
            }
            else
                parts.Add(part);
        }

        if (parts.Count == 0 || (!parts[0].Equals("pubblica", StringComparison.OrdinalIgnoreCase)
            && !parts[0].Equals("privata", StringComparison.OrdinalIgnoreCase)))
            throw AppMessage.Invalid("wiki.external");
        if (page.StartsWith("pubblica/", StringComparison.Ordinal) &&
            parts[0].Equals("privata", StringComparison.OrdinalIgnoreCase))
            throw AppMessage.Invalid("wiki.private");
        string name = string.Join('/', parts);
        ValidateName(parts[0].ToLowerInvariant() + name[parts[0].Length..],
            isDirectory: !name.EndsWith(".md", StringComparison.OrdinalIgnoreCase));
        return name;
    }
}
