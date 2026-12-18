using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VerbaFabula.Core;

// These strings belong to a campaign and its documents, independently of the UI culture.
internal sealed record NarrativeTerms
{
    private static readonly Dictionary<string, string> Source = ReadItalianSource();

    private static Dictionary<string, string> ReadItalianSource()
    {
        using var stream = typeof(NarrativeTerms).Assembly.GetManifestResourceStream("NarrativeTerms.ita.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream, CampaignTranslator.Json)!;
    }

    internal static NarrativeTerms Parse(string text) =>
        new(JsonSerializer.Deserialize<Dictionary<string, string>>(text, CampaignTranslator.Json)!);

    internal static NarrativeTerms Italian { get; } = new(Source);

    public NarrativeTerms(IReadOnlyDictionary<string, string> values)
    {
        if (values is null || values.Count != Source.Count)
            throw new JsonException();
        var copy = new Dictionary<string, string>(values, StringComparer.Ordinal);
        foreach (var (key, original) in Source)
        {
            if (!copy.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value) || value != value.Trim() ||
                value.Any(char.IsControl) || value.IndexOfAny(['[', ']', '<', '>', '`', '\\', '\u2028', '\u2029']) >= 0 ||
                !HasSameArguments(original, value))
                throw new JsonException();
            if (key.EndsWith("Label", StringComparison.Ordinal) &&
                (!value.Any(char.IsLetterOrDigit) || value.IndexOfAny([':', '：', '*', '_']) >= 0))
                throw new JsonException();
        }
        if (copy["reasonLabel"].Equals(copy["sourcesLabel"], StringComparison.OrdinalIgnoreCase))
            throw new JsonException();
        Values = copy.AsReadOnly();
    }

    // Only the original positional arguments may move. Reject extra braces and format specifiers.
    private static bool HasSameArguments(string original, string value)
    {
        if (value == original) return true;
        if (!original.Contains('{')) return value.IndexOfAny(['{', '}']) < 0;
        return Placeholders(original).SequenceEqual(Placeholders(value));

        static IEnumerable<string> Placeholders(string text) =>
            Regex.Matches(text, @"\{[0-9]+\}|[{}]").Select(match => match.Value).Order(StringComparer.Ordinal);
    }

    public IReadOnlyDictionary<string, string> Values { get; }
    internal string this[string key] => Values[key];
    internal string NameLabel => this["nameLabel"];
    internal string PersonalCharacter => this["personalCharacter"];
    internal string Format(string key, params object[] arguments) =>
        string.Format(CultureInfo.InvariantCulture, this[key], arguments);
}
