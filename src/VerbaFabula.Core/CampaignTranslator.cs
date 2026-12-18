using System.Security.Cryptography;
using System.Text;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VerbaFabula.Core;

// Write only a detached copy. The process never receives a cache or campaign path.
internal static class CampaignTranslator
{
    internal const string Scenario = "scenario";
    internal const string SystemPrompts = "sys_prompts";
    internal const string Terms = "terms.json";
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, AllowDuplicateProperties = false,
        WriteIndented = true
    };

    internal static long MaxBytes(string original) => 32L * original.Length + 4096;

    internal static InvalidDataException Invalid(string stage, Exception? inner = null) =>
        AppMessage.Invalid("engine.translationInvalid", inner, ("stage", stage));

    internal static async Task TranslateAsync(IAgentRunner runner, string instructions, Dictionary<string, string> files,
        IReadOnlyList<string> targets, string scenarioLanguage, string systemLanguage,
        CampaignLanguage language, IReadOnlyList<string> names,
        Action<string, string> validate, Action<AppMessage> progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var workspace = Directory.CreateTempSubdirectory("verbafabula-traduzione-");
        try
        {
            string root = Path.Combine(workspace.FullName, "materiali");
            var hashes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var (key, content) in files)
            {
                ct.ThrowIfCancellationRequested();
                FileContent.Text(content).WriteNew(Path.Combine(root, key));
                hashes.Add("materiali/" + key, SHA256.HashData(Encoding.UTF8.GetBytes(content)));
            }

            var inventory = string.Join('\n', files.Keys.Order(StringComparer.Ordinal).Select(key => "materiali/" + key));
            FileContent.Text(inventory).WriteNew(Path.Combine(workspace.FullName, "fonti", "elenco-file.md"));
            hashes.Add("fonti/elenco-file.md", SHA256.HashData(Encoding.UTF8.GetBytes(inventory)));
            var directories = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in hashes.Keys)
                for (int i = key.IndexOf('/'); i >= 0; i = key.IndexOf('/', i + 1))
                    directories.Add(key[..i]);

            var patterns = names.Distinct(StringComparer.Ordinal).OrderByDescending(name => name.Length)
                .Select(Regex.Escape).ToArray();
            var protectedNames = patterns.Length == 0 ? null : new Regex(
                @"(?<![\p{L}\p{N}])(?:" + string.Join('|', patterns) + @")(?![\p{L}\p{N}])",
                RegexOptions.CultureInvariant);

            // One non-interactive call per file. Subsequent requests can consult earlier translations.
            for (int index = 0; index < targets.Count; index++)
            {
                ct.ThrowIfCancellationRequested();
                var key = targets[index];
                string file = "materiali/" + key;
                var document = new TranslationDocument(key, files[key], protectedNames);
                var context = new
                {
                    task = "Traduci esclusivamente il file indicato in file. La cartella materiali/ è consultabile in sola lettura.",
                    file,
                    targetLanguage = language,
                    targetName = LanguageName(language),
                    scenarioLanguage,
                    systemLanguage,
                    documents = document.Segments
                };
                var request = new AgentRequest(AgentRole.Translator, instructions, JsonSerializer.Serialize(context, Json),
                    document.Schema(), WorkspacePath: workspace.FullName, TranslationFile: file);
                progress(new("engine.translating", ("current", index + 1), ("total", targets.Count)));
                var result = await runner.RunAsync(request, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                try
                {
                    VerifyView(workspace.FullName, hashes, directories, ct);
                    var translated = document.Render(result);
                    if (Encoding.UTF8.GetByteCount(translated) > MaxBytes(files[key])) throw Invalid("size");
                    validate(key, translated);
                    FileContent.Text(translated).Replace(Path.Combine(root, key));
                    hashes[file] = SHA256.HashData(Encoding.UTF8.GetBytes(translated));
                    files[key] = translated;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    throw Invalid("output", ex);
                }
            }
        }
        finally
        {
            try { CampaignWorkspace.DeleteEntry(new DirectoryInfo(workspace.FullName)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string LanguageName(CampaignLanguage language)
    {
        if (language.Name is not null) return language.Name;
        try { return CultureInfo.GetCultureInfo(LanguageCode.Locale(language.Code)).EnglishName; }
        catch (CultureNotFoundException) { return language.Code; }
    }

    private static void VerifyView(string root, Dictionary<string, byte[]> hashes,
        HashSet<string> directories, CancellationToken ct)
    {
        SettingPackage.RejectLink(root);
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new(root));
        int seen = 0;
        while (pending.TryPop(out var folder))
        {
            foreach (var entry in folder.EnumerateFileSystemInfos())
            {
                ct.ThrowIfCancellationRequested();
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw Invalid("link");
                var key = Path.GetRelativePath(root, entry.FullName).Replace(Path.DirectorySeparatorChar, '/');
                if (entry is DirectoryInfo subdirectory && directories.Contains(key))
                {
                    pending.Push(subdirectory);
                    continue;
                }
                if (entry is not FileInfo file || !hashes.TryGetValue(key, out var expected))
                    throw Invalid("unexpected");

                using var stream = FileContent.OpenRead(file.FullName);
                if (!SHA256.HashData(stream).AsSpan().SequenceEqual(expected))
                    throw Invalid("workspaceChanged");
                seen++;
            }
        }
        if (seen != hashes.Count) throw Invalid("missing");
    }

    internal static readonly Regex Literals = new(
        """
        ^[ ]{0,3}(?<backtickFence>`{3,})(?!`)[^`\n]*\n[\s\S]*?(?:^[ ]{0,3}\k<backtickFence>`*[ \t]*\r?$|\z)
        |^[ ]{0,3}(?<tildeFence>~{3,})(?!~)[^\n]*\n[\s\S]*?(?:^[ ]{0,3}\k<tildeFence>~*[ \t]*\r?$|\z)
        |(?<!`)(?<ticks>`+)(?!`)[\s\S]*?(?<!`)\k<ticks>(?!`)
        |(?<=\]\()[ \t\n]*(?:<[^>\n]*>|(?:\\.|[^\s()]|\([^\s()]*\))+)
        |^[ ]{0,3}\[(?:\\.|[^\]\n])+\]:[ \t]*(?:\n[ \t]*)?(?:<[^>\n]*>|[^\s]+)
        |(?<=\]\[)(?:\\.|[^\]\n])+(?=\])
        |<!--[\s\S]*?(?:-->|\z)
        |</?[a-zA-Z][a-zA-Z0-9:-]*(?=[\s/>])(?:[^'"<>]|"[^"]*"|'[^']*')*>
        |<[a-zA-Z][a-zA-Z0-9+.-]*:[^<>\s]+>
        |https?://[^\s<>()\[\]]+
        """, RegexOptions.Multiline | RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant);

    internal static readonly Regex Placeholder = new(
        @"\{\{[^{}\r\n]+\}\}|\$?\{[a-zA-Z0-9_][a-zA-Z0-9_.-]*\}|%[A-Z_][A-Z_0-9]*%",
        RegexOptions.CultureInvariant);
    private static readonly Regex MarkdownPrefix = new(
        @"^[ \t]*(?:>[ \t]*)*(?:(?:#{1,6}|[-+*]|[0-9]+[.)])(?:[ \t]+|$))?",
        RegexOptions.CultureInvariant);
    private static readonly Regex MarkdownSyntax = new(
        @"(?<!\\)(?:\*+|_+|~~|\||!?\[|\]\(|\](?=\[)|\])",
        RegexOptions.CultureInvariant);
    private static readonly Regex MarkdownRule = new(
        @"^[ \t]*(?:-{2,}|={2,}|(?:\*[ \t]*){3,}|(?:_[ \t]*){3,}|(?:-[ \t]*){3,})[ \t]*$",
        RegexOptions.CultureInvariant);

    internal static void ValidateMarkdown(string source, string translated, IReadOnlyList<string> names, bool samePrimary)
    {
        source = source.ReplaceLineEndings("\n").TrimEnd('\n');
        translated = translated.ReplaceLineEndings("\n").TrimEnd('\n');
        if (string.IsNullOrWhiteSpace(translated) && !string.IsNullOrWhiteSpace(source))
            throw Invalid("empty");
        if (!CampaignWiki.LinkTargets(source).SequenceEqual(CampaignWiki.LinkTargets(translated)))
            throw Invalid("links");
        if (!Tokens(Literals, source).SequenceEqual(Tokens(Literals, translated)))
            throw Invalid("literals");
        if (!Tokens(Placeholder, source).Order(StringComparer.Ordinal)
            .SequenceEqual(Tokens(Placeholder, translated).Order(StringComparer.Ordinal)))
            throw Invalid("placeholders");

        // Code and link destinations may contain Markdown punctuation of their own.
        // A literal occupies space but is neither indentation nor a trailing hard break.
        var originalProse = Literals.Replace(source, "\uFFFC");
        var targetProse = Literals.Replace(translated, "\uFFFC");
        var lines = originalProse.Split('\n');
        var translatedLines = targetProse.Split('\n');
        if (lines.Length != translatedLines.Length) throw Invalid("lines");
        for (int i = 0; i < lines.Length; i++)
        {
            var a = lines[i];
            var b = translatedLines[i];
            ValidateNames(a, b, names);
            if (string.IsNullOrWhiteSpace(a) != string.IsNullOrWhiteSpace(b) ||
                a.Any(char.IsLetterOrDigit) && !b.Any(char.IsLetterOrDigit) ||
                MarkdownPrefix.Match(a).Value != MarkdownPrefix.Match(b).Value ||
                !SameInlineLayout(a, b) ||
                (MarkdownRule.IsMatch(a) || MarkdownRule.IsMatch(b)) && a != b ||
                a.EndsWith("  ", StringComparison.Ordinal) != b.EndsWith("  ", StringComparison.Ordinal))
                throw Invalid("layout");
        }
        if (!samePrimary && source.Trim() == translated.Trim())
        {
            foreach (var name in names.OrderByDescending(name => name.Length))
                originalProse = originalProse.Replace(name, " ", StringComparison.Ordinal);
            if (Regex.Matches(originalProse, @"\p{L}+").Count > 4) throw Invalid("unchanged");
        }
    }

    private static bool SameInlineLayout(string source, string translated)
    {
        var before = MarkdownSyntax.Matches(source);
        var after = MarkdownSyntax.Matches(translated);
        if (before.Count != after.Count) return false;
        for (int i = 0; i < before.Count; i++)
        {
            var original = before[i];
            var replacement = after[i];
            if (original.Value != replacement.Value) return false;
            if (original.Value == "|") continue;

            // Articles and spaces may move outside a link or emphasis. Keep the
            // inside edges tight and prevent a non-empty label from disappearing.
            bool labelStart = original.Value.EndsWith('[');
            bool labelEnd = original.Value.StartsWith(']');
            int left = original.Index - 1;
            int right = original.Index + original.Length;
            bool opens = labelStart || IsBoundary(source, left);
            bool closes = labelEnd || IsBoundary(source, right);
            if (!labelEnd && opens && IsTight(source, right) &&
                !IsTight(translated, replacement.Index + replacement.Length)) return false;
            if (!labelStart && closes && IsTight(source, left) &&
                !IsTight(translated, replacement.Index - 1)) return false;
            if (labelStart && i + 1 < before.Count && before[i + 1].Value.StartsWith(']') &&
                before[i + 1].Index > right && after[i + 1].Index == replacement.Index + replacement.Length)
                return false;
        }
        return true;

        static bool IsTight(string text, int index) =>
            index >= 0 && index < text.Length && !char.IsWhiteSpace(text[index]);

        static bool IsBoundary(string text, int index) =>
            !IsTight(text, index) || char.IsPunctuation(text[index]);
    }

    private static void ValidateNames(string before, string after, IReadOnlyList<string> names)
    {
        foreach (var name in names)
        {
            if (!before.Contains(name, StringComparison.Ordinal)) continue;
            var pattern = @"(?<![\p{L}\p{N}])" + Regex.Escape(name) + @"(?![\p{L}\p{N}])";
            if (Regex.Count(before, pattern, RegexOptions.CultureInvariant) > after.AsSpan().Count(name.AsSpan()))
                throw Invalid("properNames");
        }
    }

    private static IEnumerable<string> Tokens(Regex expression, string text) =>
        expression.Matches(text).Select(match => match.Value);
}
