using System.Text.Json;

namespace VerbaFabula.Core;

// Identifier conversion only. Display names, message catalogs and cultures belong to views.
public static class LanguageCode
{
    private static readonly Dictionary<string, string> ThreeLetter = ReadCodes();
    private static readonly Dictionary<string, string> TwoLetter =
        ThreeLetter.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);

    public static string Normalize(string tag)
    {
        if (string.IsNullOrEmpty(tag)) return string.Empty;
        var normalized = tag.ToLowerInvariant();
        var primary = normalized.Split('-', 2)[0];
        return ThreeLetter.TryGetValue(primary, out var iso) ? iso + normalized[primary.Length..] : normalized;
    }

    public static string Locale(string code)
    {
        var parts = Normalize(code).Split('-');
        parts[0] = TwoLetter.GetValueOrDefault(parts[0]) ?? parts[0];
        for (int i = 1; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part.Length == 4 && part.All(char.IsAsciiLetter)) parts[i] = char.ToUpperInvariant(part[0]) + part[1..];
            else if (part.Length == 2 && part.All(char.IsAsciiLetter)) parts[i] = part.ToUpperInvariant();
        }
        return string.Join('-', parts);
    }

    private static Dictionary<string, string> ReadCodes()
    {
        using var stream = typeof(LanguageCode).Assembly.GetManifestResourceStream("LanguageCodes.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }
}
