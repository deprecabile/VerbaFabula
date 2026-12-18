using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace VerbaFabula.Core;

// Keep each line of prose together. Protected runs travel as numbered markers so
// the translator can change word boundaries without rewriting any protected bytes.
internal sealed class TranslationDocument
{
    // Limit regex complexity in the CLI schema. Local checks cover every marker.
    private const int MaxMarkersPerPattern = 8;
    private const int MaxProseMarkersPerSchema = 20;
    private const int MaxInstructionMarkersPerSchema = 64;
    private const string BetweenMarkers = "[^⟦⟧]*";

    internal sealed record Segment(string Id, string Kind, string Text, IReadOnlyList<string>? Protected = null);
    private sealed record Slot(int Start, int Length, string Id);
    private readonly List<Segment> segments = [];
    private readonly bool instruction;
    private readonly Func<Dictionary<string, string>, string> render;

    private static readonly Regex Boundaries = new(
        @"(?m)^[ \t]*(?:>[ \t]*)*(?:#{1,6}|[-+*]|[0-9]+[.)])[ \t]+|^[ \t]*(?:>[ \t]*)+|\r\n|\n|\r|\|",
        RegexOptions.CultureInvariant);
    private static readonly Regex Inline = new(
        @"\*+|_+|~~|!?\[|\]\(|\]|\)|[—–⟦⟧]", RegexOptions.CultureInvariant);
    private static readonly Regex SentenceGap = new(
        @"(?<=[.!?])[ \t]+(?=[\p{Lu}`])", RegexOptions.CultureInvariant);
    private static readonly Regex Marker = new(@"⟦[0-9]+⟧|[⟦⟧]", RegexOptions.CultureInvariant);

    internal TranslationDocument(string key, string source, Regex? names)
    {
        if (key == CampaignTranslator.SystemPrompts + "/" + CampaignTranslator.Terms)
        {
            var terms = JsonSerializer.Deserialize<Dictionary<string, string>>(source, CampaignTranslator.Json)!;
            var ids = terms.ToDictionary(pair => pair.Key, pair => Add(TermKind(pair.Key), pair.Value));
            render = output => JsonSerializer.Serialize(ids.ToDictionary(pair => pair.Key, pair => output[pair.Value]),
                CampaignTranslator.Json);
        }
        else if (key == CampaignTranslator.Scenario + "/" + SettingPackage.Manifest)
        {
            var manifest = JsonNode.Parse(source)!.AsObject();
            var title = Prepare(manifest["title"]!.GetValue<string>(), "text", names);
            var description = Prepare(manifest["description"]!.GetValue<string>(), "text", names);
            render = output =>
            {
                manifest["title"] = title(output);
                manifest["description"] = description(output);
                return manifest.ToJsonString(CampaignTranslator.Json);
            };
        }
        else
        {
            instruction = key.StartsWith(CampaignTranslator.SystemPrompts + "/", StringComparison.Ordinal);
            render = Prepare(source, instruction ? "instruction" : "markdown", instruction ? null : names);
        }
    }

    internal IReadOnlyList<Segment> Segments => segments;

    private static string TermKind(string key) => key switch
    {
        "date" => "date",
        _ when key.EndsWith("Label", StringComparison.Ordinal) => "label",
        _ => "term"
    };

    private static string MarkerAt(int index) => $"⟦{index}⟧";

    internal string Schema()
    {
        var fields = segments.ToDictionary(segment => segment.Id,
            _ => new JsonObject { ["type"] = "string", ["minLength"] = 1 });

        // Prioritize dense lines without changing the order of the response fields.
        // System prompts are denser than prose. Cover every technical field in
        // the shipped prompts while bounding individual patterns for long inputs.
        int remaining = instruction ? MaxInstructionMarkersPerSchema : MaxProseMarkersPerSchema;
        foreach (var segment in segments.OrderByDescending(segment => segment.Protected?.Count ?? 0))
        {
            if (remaining == 0) break;
            int count = segment.Protected?.Count ?? 0;
            if (count == 0 || count > MaxMarkersPerPattern || count > remaining) continue;
            var markers = Enumerable.Range(1, count).Select(index => MarkerAt(index) + BetweenMarkers);
            fields[segment.Id]["pattern"] = "^" + BetweenMarkers + string.Concat(markers) + "$";
            remaining -= count;
        }

        return JsonSerializer.Serialize(new
        {
            type = "object", additionalProperties = false, required = new[] { "documents" },
            properties = new
            {
                documents = new { type = "object", additionalProperties = false, required = fields.Keys, properties = fields }
            }
        });
    }

    private string Add(string kind, string text, IReadOnlyList<string>? protectedText = null)
    {
        var id = $"t{segments.Count + 1}";
        segments.Add(new(id, kind, text, protectedText));
        return id;
    }

    private Func<Dictionary<string, string>, string> Prepare(string source, string kind, Regex? names)
    {
        var slots = new List<Slot>();
        // System instructions contain long lists of field names. Keep a literal
        // list together, and split prose only between complete sentences.
        var spans = CampaignTranslator.Literals.Matches(source)
            .Concat(CampaignTranslator.Placeholder.Matches(source))
            .Concat(names?.Matches(source).Cast<Match>() ?? [])
            .Concat(Inline.Matches(source))
            .Select(match => (Match: match, Boundary: match.ValueSpan.ContainsAny('\r', '\n')))
            .Concat(Boundaries.Matches(source).Select(match => (Match: match, Boundary: true)))
            .Concat(instruction ? InstructionGaps(source).Select(match => (Match: match, Boundary: true)) : [])
            .OrderBy(span => span.Match.Index).ThenByDescending(span => span.Match.Length);
        int start = 0, cursor = 0;
        var runs = new List<(int Start, int End)>();
        foreach (var (span, boundary) in spans)
        {
            if (span.Index < cursor) continue;
            cursor = span.Index + span.Length;
            if (boundary)
            {
                Include(span.Index);
                start = cursor;
                runs.Clear();
            }
            else if (runs.Count > 0 && (runs[^1].End == span.Index ||
                instruction && IsCodeList(source, runs[^1].End, span)))
                runs[^1] = (runs[^1].Start, cursor);
            else
                runs.Add((span.Index, cursor));
        }
        Include(source.Length);
        return output => Assemble(source, slots, output);

        void Include(int end)
        {
            var slot = PrepareLine(source, kind, start, end, runs);
            if (slot != null) slots.Add(slot);
        }
    }

    private static IEnumerable<Match> InstructionGaps(string source)
    {
        // Keep ordinary prose intact. Only subdivide lines dense with inline code.
        int start = 0;
        while (start < source.Length)
        {
            int end = source.IndexOf('\n', start);
            if (end < 0) end = source.Length;
            if (source.AsSpan(start, end - start).Count('`') >= 2 * MaxMarkersPerPattern)
                for (var gap = SentenceGap.Match(source, start, end - start); gap.Success; gap = gap.NextMatch())
                    yield return gap;
            start = end + 1;
        }
    }

    private static bool IsCodeList(string source, int end, Match next) =>
        source[end - 1] == '`' && next.ValueSpan[0] == '`' &&
        source.AsSpan(end, next.Index - end).Trim().SequenceEqual(",");

    private Slot? PrepareLine(string source, string kind, int start, int end, List<(int Start, int End)> runs)
    {
        // Keep indentation and hard breaks outside the translation. A protected
        // run can itself include whitespace, e.g. an indented link definition.
        int left = runs.Count == 0 ? end : runs[0].Start;
        while (start < left && char.IsWhiteSpace(source[start])) start++;
        int right = runs.Count == 0 ? start : runs[^1].End;
        while (end > right && char.IsWhiteSpace(source[end - 1])) end--;
        if (start == end) return null;

        var text = new StringBuilder(end - start);
        var items = new List<string>(runs.Count);
        int position = start;
        foreach (var run in runs)
        {
            text.Append(source, position, run.Start - position);
            items.Add(source[run.Start..run.End]);
            text.Append(MarkerAt(items.Count));
            position = run.End;
        }
        var value = text.Append(source, position, end - position).ToString();
        if (!value.Any(char.IsLetter)) return null;
        return new(start, end - start, Add(kind, value, items.Count == 0 ? null : items));
    }

    private static string Assemble(string source, List<Slot> slots, Dictionary<string, string> output)
    {
        var text = new StringBuilder(source.Length);
        int position = 0;
        foreach (var slot in slots)
        {
            text.Append(source, position, slot.Start - position);
            text.Append(PreserveFullLineLink(source.AsSpan(slot.Start, slot.Length), output[slot.Id]));
            position = slot.Start + slot.Length;
        }
        return text.Append(source, position, source.Length - position).ToString();
    }

    // A standalone navigation link must keep its entire label clickable, even
    // when the translation has moved words before or after a protected name.
    internal static string PreserveFullLineLink(ReadOnlySpan<char> source, string translated)
    {
        if (!CampaignWiki.IsStandaloneLink(source)) return translated;
        var destination = source[source.IndexOf("](")..];
        int opening = translated.IndexOf('[');
        int closing = translated.AsSpan().IndexOf(destination);
        if (opening < 0 || closing <= opening) return translated;
        int end = closing + destination.Length;
        if (opening == 0 && end == translated.Length) return translated;
        var label = translated.Remove(closing, destination.Length).Remove(opening, 1);
        return string.Concat("[", label, destination);
    }

    private static string Restore(Segment segment, string value)
    {
        var items = segment.Protected ?? [];
        int index = 0;
        var restored = Marker.Replace(value, match =>
        {
            if (index >= items.Count || match.Value != MarkerAt(index + 1))
                throw CampaignTranslator.Invalid("marker");
            return items[index++];
        });
        if (index != items.Count) throw CampaignTranslator.Invalid("marker");
        // A lone article can disappear in translation, but a phrase cannot be
        // replaced by the protected names or code it contains.
        if (index > 0 && !Marker.Replace(value, "").Any(char.IsLetterOrDigit) &&
            Marker.Split(segment.Text).Any(part => Regex.Count(part, @"\p{L}+") > 1))
            throw CampaignTranslator.Invalid("empty");
        return restored;
    }

    internal string Render(AgentResult reply)
    {
        var response = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(reply.Output,
            CampaignTranslator.Json);
        if (reply.Session != null || response is not { Count: 1 } ||
            response.GetValueOrDefault("documents") is not { } output || output.Count != segments.Count)
            throw CampaignTranslator.Invalid("coverage");
        foreach (var segment in segments)
        {
            if (!output.TryGetValue(segment.Id, out var value) || string.IsNullOrWhiteSpace(value) ||
                value.Length > segment.Text.Length * 8 + 512)
                throw CampaignTranslator.Invalid("segment");
            value = value.Trim();
            if (value.Any(char.IsControl) || value.Contains('`') || Regex.IsMatch(value, @"^#{1,6}\s"))
                throw CampaignTranslator.Invalid("segment");
            output[segment.Id] = Restore(segment, value);
        }
        return render(output);
    }
}
