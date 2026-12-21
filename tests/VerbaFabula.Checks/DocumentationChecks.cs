using System.Text.RegularExpressions;

internal static class DocumentationChecks
{
    private static readonly Regex MarkdownLink = new(
        @"!?\[[^\]]*\]\(\s*(?<target><[^>]+>|[^\s)]+)(?:\s+[^)]*)?\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static void Run(string repo)
    {
        var root = Path.GetFullPath(repo);
        var markdownFiles = Directory.EnumerateFiles(Path.Combine(root, "docs"), "*.md", SearchOption.AllDirectories)
            .Prepend(Path.Combine(root, "README.it.md"))
            .Prepend(Path.Combine(root, "README.md"));

        foreach (var markdown in markdownFiles)
            CheckLinks(markdown, Path.GetDirectoryName(markdown)!);

    }

    private static void CheckLinks(string markdown, string baseDirectory)
    {
        var content = File.ReadAllText(markdown);
        foreach (Match match in MarkdownLink.Matches(content))
        {
            var target = match.Groups["target"].Value.Trim('<', '>');
            if (target.Length == 0 || target.StartsWith('#') ||
                Uri.TryCreate(target, UriKind.Absolute, out var uri) &&
                (uri.Scheme is "http" or "https" or "mailto" or "data")) continue;

            var localTarget = Uri.UnescapeDataString(target.Split('#', '?')[0]).Replace('/', Path.DirectorySeparatorChar);
            if (localTarget.Length == 0) continue;
            var resolved = Path.GetFullPath(Path.Combine(baseDirectory, localTarget));
            if (!File.Exists(resolved) && !Directory.Exists(resolved))
                throw new InvalidOperationException(
                    $"Collegamento Markdown non trovato in {Path.GetRelativePath(baseDirectory, markdown)}: {target}");
        }
    }
}
