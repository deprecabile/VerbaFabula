using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using VerbaFabula.Core;
using DocumentList = System.Windows.Documents.List;

namespace VerbaFabula.Desktop;

internal sealed class CharacterMarkdown
{
    private static readonly Regex Heading = new(@"^ {0,3}(#{1,6})[ \t]+(.+?)\s*#*\s*$");
    private static readonly Regex ListMarker = new(@"^([ \t]*)([-+*]|[0-9]{1,9}[.)])[ \t]+(.*)$");
    private static readonly Regex TableRule = new(@"^:?-{3,}:?$");
    private static readonly Regex TableDivider = new(@"(?<!\\)\|");
    private static readonly Regex HtmlComments = new(@"<!--[\s\S]*?(?:-->|\z)");
    private static readonly Regex ReferenceDefinition = new(
        """^ {0,3}\[(?<id>[^\[\]]+)\]:[ \t]*(?:<(?<target>[^<>]+)>|(?<target>\S+))(?:[ \t]+(?:"[^"]*"|'[^']*'|\([^()]*\)))?[ \t]*$""");
    private static readonly Regex AnchorPunctuation = new(@"[^\p{L}\p{M}\p{N}\s_-]");
    private static readonly Regex Whitespace = new(@"\s+");
    private static readonly Regex InlineTokens = new(
        """
        \\(?<escape>[\x21-\x2f\x3a-\x40\x5b-\x60\x7b-\x7e])|`(?<code>[^`]+)`
        |(?<image>!)?\[(?<label>[^\[\]]+)\](?:\(\s*(?:<(?<target>[^<>]+)>|(?<target>[^()\s]+))(?:[ \t]+"[^"]*")?\s*\)|\[(?<reference>[^\[\]]*)\])
        |(?<both>\*\*\*|___)(?<text>\S.*?)(?<!\s)\k<both>|(?<strong>\*\*|__)(?<text>\S.*?)(?<!\s)\k<strong>(?![*_])
        |(?<italic>\*|(?<!\w)_)(?![*_])(?<text>\S.*?)(?<!\s)(?:(?<![*_])|(?<=\*\*|__))\k<italic>(?![*_])
        """, RegexOptions.IgnorePatternWhitespace, TimeSpan.FromMilliseconds(100));

    private readonly Brush ink;
    private readonly Brush accent;
    private readonly Brush muted;
    private readonly Brush cool;
    private readonly Brush raised;
    private readonly Brush rule;
    private readonly FontFamily serif;
    private readonly Func<string, string, (string Path, string Fragment)?> resolveLink;
    private readonly Action<string, string> navigate;
    private readonly Dictionary<string, string> references = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Source, string Anchor), Paragraph> headings = [];
    private readonly Dictionary<(string Source, string Destination), (string Path, string Fragment)?> linkTargets = [];
    private readonly Dictionary<string, Section> parts = [];

    public CharacterMarkdown(FrameworkElement theme, Func<string, string, (string Path, string Fragment)?> resolveLink,
        Action<string, string> navigate)
    {
        this.resolveLink = resolveLink;
        this.navigate = navigate;
        ink = (Brush)theme.FindResource("Ink");
        accent = (Brush)theme.FindResource("Accent");
        muted = (Brush)theme.FindResource("Muted");
        cool = (Brush)theme.FindResource("Cool");
        raised = (Brush)theme.FindResource("Raised");
        rule = (Brush)theme.FindResource("Rule");
        serif = (FontFamily)theme.FindResource("Serif");
        Document = new FlowDocument
        {
            PagePadding = new Thickness(22, 16, 22, 20),
            FontFamily = (FontFamily)theme.FindResource("Sans"),
            FontSize = 16,
            Foreground = ink,
            LineHeight = 24
        };
    }

    public FlowDocument Document { get; }

    public bool LinkTargetsChanged() => linkTargets.Any(link => resolveLink(link.Key.Source, link.Key.Destination) != link.Value);

    public Paragraph? FindHeading(string path, string fragment) => headings.GetValueOrDefault((path, Anchor(fragment)));

    public void AddSection(CharacterSection section)
    {
        var part = new Section();
        parts.Add(section.Path, part);
        Document.Blocks.Add(part);
        FillSection(section, part);
    }

    public void ReplaceSection(CharacterSection section)
    {
        var part = parts[section.Path];
        foreach (var key in headings.Keys.Where(k => k.Source == section.Path).ToArray()) headings.Remove(key);
        foreach (var key in linkTargets.Keys.Where(k => k.Source == section.Path).ToArray()) linkTargets.Remove(key);
        part.Blocks.Clear();
        FillSection(section, part);
    }

    private void FillSection(CharacterSection section, Section part)
    {
        var lines = HtmlComments.Replace(section.Markdown.ReplaceLineEndings("\n"), "").Split('\n');
        ReadReferences(lines);
        int at = 0;
        while (at < lines.Length && string.IsNullOrWhiteSpace(lines[at])) at++;

        var firstHeading = at < lines.Length ? Heading.Match(lines[at]) : Match.Empty;
        string title = section.Title;
        string? subtitle = null;
        if (firstHeading.Success && firstHeading.Groups[1].Length == 1)
        {
            at++;
            var parts = firstHeading.Groups[2].Value.Split(" — ", 2);
            title = parts[0];
            subtitle = parts.Length == 2 ? parts[1] : null;
        }

        bool first = Document.Blocks.FirstBlock == part;
        var heading = NewHeading(title, section.Path, 1);
        heading.Margin = new Thickness(0, first ? 0 : 20, 0, 7);
        heading.BorderBrush = rule;
        heading.BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0);
        if (!first) heading.Padding = new Thickness(0, 14, 0, 0);
        part.Blocks.Add(heading);
        headings[(section.Path, "")] = heading;
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var description = NewParagraph(subtitle, section.Path);
            description.Foreground = muted;
            part.Blocks.Add(description);
        }

        if (!section.HasContent)
        {
            AddEmptyMessage("desktop.sheet.emptySection", part.Blocks);
            return;
        }
        AddBlocks(lines, ref at, section.Path, part.Blocks);
    }

    private void ReadReferences(string[] lines)
    {
        references.Clear();
        string? fence = null;
        for (int i = 0; i < lines.Length; i++)
        {
            if (fence is not null)
            {
                if (lines[i].Trim().StartsWith(fence, StringComparison.Ordinal)) fence = null;
                continue;
            }
            fence = Fence(lines[i]);
            if (fence is not null) continue;

            var definition = ReferenceDefinition.Match(lines[i]);
            if (!definition.Success) continue;
            references.TryAdd(ReferenceId(definition.Groups["id"].Value), definition.Groups["target"].Value);
            lines[i] = "";
        }
    }

    public void AddEmptyMessage(string key, BlockCollection? destination = null)
    {
        var text = new Run();
        text.SetBinding(Run.TextProperty, new Binding($"[{key}]") { Source = Loc.Source, Mode = BindingMode.OneWay });
        (destination ?? Document.Blocks).Add(new Paragraph(text)
        {
            Foreground = muted,
            FontStyle = FontStyles.Italic,
            Margin = new Thickness(0, 2, 0, 8)
        });
    }

    private void AddBlocks(string[] lines, ref int at, string source, BlockCollection destination)
    {
        while (at < lines.Length)
        {
            var line = lines[at];
            if (string.IsNullOrWhiteSpace(line))
            {
                at++;
                continue;
            }

            var heading = Heading.Match(line);
            if (heading.Success)
            {
                destination.Add(NewHeading(heading.Groups[2].Value, source, heading.Groups[1].Length));
                at++;
                continue;
            }

            var marker = ListMarker.Match(line);
            if (marker.Success)
            {
                destination.Add(ReadList(lines, ref at, source, marker, depth: 0));
                continue;
            }

            var fence = Fence(line);
            if (fence is not null)
            {
                at++;
                var code = new List<string>();
                while (at < lines.Length && !lines[at].Trim().StartsWith(fence, StringComparison.Ordinal))
                    code.Add(lines[at++]);
                if (at < lines.Length) at++;
                destination.Add(new Paragraph(new Run(string.Join('\n', code)))
                {
                    FontFamily = new FontFamily("Consolas"),
                    Background = raised,
                    Padding = new Thickness(8),
                    Margin = new Thickness(0, 0, 0, 10)
                });
                continue;
            }

            if (IsTable(lines, at))
            {
                destination.Add(ReadTable(lines, ref at, source));
                continue;
            }

            var prose = new List<string> { line.Trim() };
            at++;
            while (at < lines.Length && !string.IsNullOrWhiteSpace(lines[at]) && !Heading.IsMatch(lines[at])
                && !ListMarker.IsMatch(lines[at]) && Fence(lines[at]) is null && !IsTable(lines, at))
                prose.Add(lines[at++].Trim());
            destination.Add(NewParagraph(string.Join(' ', prose), source));
        }
    }

    private DocumentList ReadList(string[] lines, ref int at, string source, Match first, int depth)
    {
        int indentation = Indent(first);
        string firstMarker = first.Groups[2].Value;
        bool ordinal = firstMarker.Length > 1;
        var list = new DocumentList
        {
            MarkerStyle = ordinal ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            StartIndex = ordinal ? Math.Max(1, int.Parse(firstMarker[..^1], System.Globalization.CultureInfo.InvariantCulture)) : 1,
            Margin = new Thickness(0, 0, 0, depth == 0 ? 9 : 0),
            Padding = new Thickness(20, 0, 0, 0)
        };

        ListItem? item = null;
        while (at < lines.Length)
        {
            var marker = ListMarker.Match(lines[at]);
            if (!marker.Success || Indent(marker) < indentation) break;
            if (Indent(marker) > indentation && depth < 8 && item is not null)
            {
                item.Blocks.Add(ReadList(lines, ref at, source, marker, depth + 1));
                continue;
            }
            if ((marker.Groups[2].Length > 1) != ordinal) break;

            var text = new List<string> { marker.Groups[3].Value };
            at++;
            while (at < lines.Length && !string.IsNullOrWhiteSpace(lines[at])
                && !ListMarker.IsMatch(lines[at]) && Indent(lines[at]) > indentation)
                text.Add(lines[at++].Trim());
            var paragraph = NewParagraph(string.Join(' ', text), source);
            paragraph.Margin = new Thickness(0, 0, 0, 2);
            item = new ListItem(paragraph);
            list.ListItems.Add(item);

            int next = at;
            while (next < lines.Length && string.IsNullOrWhiteSpace(lines[next])) next++;
            if (next < lines.Length && ListMarker.IsMatch(lines[next])) at = next;
        }
        return list;
    }

    private Table ReadTable(string[] lines, ref int at, string source)
    {
        var header = Cells(lines[at]);
        var alignments = Cells(lines[at + 1]);
        at += 2;
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 1, 0, 12) };
        var rows = new TableRowGroup();
        table.RowGroups.Add(rows);
        foreach (var _ in header)
            table.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        AddTableRow(rows, header, alignments, source, header: true);
        while (at < lines.Length && !string.IsNullOrWhiteSpace(lines[at]) && !Heading.IsMatch(lines[at])
            && !ListMarker.IsMatch(lines[at]) && Fence(lines[at]) is null)
        {
            var values = Cells(lines[at]);
            if (values.Length != header.Length) break;
            AddTableRow(rows, values, alignments, source, header: false);
            at++;
        }
        return table;
    }

    private void AddTableRow(TableRowGroup group, string[] values, string[] alignments, string source, bool header)
    {
        var row = new TableRow();
        for (int i = 0; i < values.Length; i++)
        {
            string alignment = alignments[i];
            var paragraph = NewParagraph(values[i], source);
            paragraph.Margin = new Thickness(0);
            paragraph.TextAlignment = alignment.EndsWith(':')
                ? alignment.StartsWith(':') ? TextAlignment.Center : TextAlignment.Right
                : TextAlignment.Left;
            row.Cells.Add(new TableCell(paragraph)
            {
                Padding = new Thickness(8, 4, 8, 4),
                BorderThickness = new Thickness(i == 0 ? 1 : 0, header ? 1 : 0, 1, 1),
                BorderBrush = rule,
                Background = header ? raised : Brushes.Transparent,
                Foreground = header ? accent : ink,
                FontWeight = header ? FontWeights.SemiBold : FontWeights.Normal
            });
        }
        group.Rows.Add(row);
    }

    private Paragraph NewHeading(string text, string source, int level)
    {
        var paragraph = NewParagraph(text, source);
        paragraph.FontFamily = serif;
        paragraph.Foreground = level <= 2 ? accent : ink;
        paragraph.FontSize = level switch { 1 => 26, 2 => 22, _ => 18 };
        paragraph.LineHeight = paragraph.FontSize + 7;
        paragraph.Margin = new Thickness(0, 10, 0, 5);
        paragraph.KeepWithNext = true;
        var anchor = Anchor(new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text);
        if (anchor.Length > 0)
        {
            var key = anchor;
            for (int suffix = 1; !headings.TryAdd((source, key), paragraph); suffix++)
                key = $"{anchor}-{suffix}";
        }
        return paragraph;
    }

    private Paragraph NewParagraph(string text, string source)
    {
        var paragraph = new Paragraph
        {
            Margin = new Thickness(0, 0, 0, 10), FlowDirection = NarrativeText.Direction(text)
        };
        AddSpans(paragraph.Inlines, text, source);
        return paragraph;
    }

    private void AddSpans(InlineCollection inlines, string text, string source, int depth = 0, bool links = true)
    {
        if (depth == 8)
        {
            inlines.Add(new Run(text));
            return;
        }

        int at = 0;
        var tokens = InlineTokens.Matches(text);
        try
        {
            // Force evaluation before adding any inlines so a pathological page can fall back to plain text.
            _ = tokens.Count;
        }
        catch (RegexMatchTimeoutException)
        {
            inlines.Add(new Run(text));
            return;
        }

        foreach (Match match in tokens)
        {
            if (match.Index > at) inlines.Add(new Run(text[at..match.Index]));
            at = match.Index + match.Length;
            if (match.Groups["escape"].Success)
                inlines.Add(new Run(match.Groups["escape"].Value));
            else if (match.Groups["code"].Success)
                inlines.Add(new Run(match.Groups["code"].Value) { FontFamily = new FontFamily("Consolas") });
            else if (match.Groups["label"].Success)
            {
                var label = match.Groups["label"].Value;
                string destination = match.Groups["target"].Value;
                if (match.Groups["reference"].Success)
                {
                    string id = match.Groups["reference"].Length == 0 ? label : match.Groups["reference"].Value;
                    if (!references.TryGetValue(ReferenceId(id), out var target))
                    {
                        inlines.Add(new Run(match.Value));
                        continue;
                    }
                    destination = target;
                }

                (string Path, string Fragment)? resolved = null;
                if (links && !match.Groups["image"].Success)
                {
                    resolved = resolveLink(source, destination);
                    linkTargets[(source, destination)] = resolved;
                }
                if (resolved is not { } linkTarget)
                    AddSpans(inlines, label, source, depth + 1, links: false);
                else
                {
                    var link = new Hyperlink { Foreground = cool };
                    link.Click += (_, _) => navigate(linkTarget.Path, linkTarget.Fragment);
                    AddSpans(link.Inlines, label, source, depth + 1, links: false);
                    inlines.Add(link);
                }
            }
            else
            {
                var span = new Span();
                if (match.Groups["strong"].Success || match.Groups["both"].Success) span.FontWeight = FontWeights.Bold;
                if (match.Groups["italic"].Success || match.Groups["both"].Success) span.FontStyle = FontStyles.Italic;
                AddSpans(span.Inlines, match.Groups["text"].Value, source, depth + 1, links);
                inlines.Add(span);
            }
        }
        if (at < text.Length) inlines.Add(new Run(text[at..]));
    }

    private static string Anchor(string text) => Whitespace.Replace(AnchorPunctuation.Replace(text.Trim(), ""), "-").ToLowerInvariant();

    private static string ReferenceId(string text) => Whitespace.Replace(text.Trim(), " ");

    private static bool IsTable(string[] lines, int at)
    {
        if (at + 1 == lines.Length || !lines[at].Contains('|') || !lines[at + 1].Contains('|')) return false;
        var header = Cells(lines[at]);
        var rule = Cells(lines[at + 1]);
        return header.Length >= 2 && header.Length == rule.Length && rule.All(value => TableRule.IsMatch(value));
    }

    private static string[] Cells(string line)
    {
        var cells = TableDivider.Split(line.Trim()).AsEnumerable();
        if (line.TrimStart().StartsWith('|')) cells = cells.Skip(1);
        if (line.TrimEnd().EndsWith('|') && !line.TrimEnd().EndsWith("\\|", StringComparison.Ordinal)) cells = cells.SkipLast(1);
        return cells.Select(value => value.Trim()).ToArray();
    }

    private static int Indent(Match marker) => marker.Groups[1].Value.Sum(c => c == '\t' ? 4 : 1);

    private static int Indent(string line) => line.TakeWhile(c => c is ' ' or '\t').Sum(c => c == '\t' ? 4 : 1);

    private static string? Fence(string line)
    {
        var text = line.TrimStart();
        if (text.StartsWith("```", StringComparison.Ordinal)) return "```";
        if (text.StartsWith("~~~", StringComparison.Ordinal)) return "~~~";
        return null;
    }
}
