using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace VerbaFabula.Core;

internal sealed record SettingPackage(int FormatVersion, string Title, string Description, string StartLocation, string Language,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DefaultCharacter,
    string? Calendar = null, int? StartYear = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? ProperNames = null)
{
    internal const string Manifest = "ambientazione.json";
    internal const string CharacterFile = "personaggio.md";
    private static readonly string[] VariantEntries = [Manifest, CharacterFile, "wiki"];
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly JsonSerializerOptions VariantJson = new(Json)
    {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private static readonly Regex DeviceName = new(
        @"\A(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³]) *(?:\.|\z)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static bool IsSafeSegment(string value) => value.Length > 0 && !value.EndsWith('.') && !value.EndsWith(' ') &&
        !value.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c)) && !DeviceName.IsMatch(value);

    internal static SettingPackage OpenVariant(string path, string language)
    {
        RejectLink(path);
        var expected = new HashSet<string>(VariantEntries, StringComparer.Ordinal);
        foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos())
        {
            if (!VariantEntries.Contains(entry.Name, StringComparer.OrdinalIgnoreCase)) continue;
            RejectLink(entry.FullName);
            if (!expected.Remove(entry.Name) || (entry is DirectoryInfo) != (entry.Name == "wiki"))
                throw AppMessage.Invalid("setting.format");
        }
        if (expected.Count != 0) throw AppMessage.Invalid("setting.format");
        return Snapshot(path, null, language).Package;
    }

    internal static SettingPackage OpenManifest(string path, bool includeDefaultCharacter = true) =>
        ReadManifest(path, includeDefaultCharacter, out _);

    private static void Read(string path, string? characterInput, out SettingPackage pack,
        out string manifest, out string character, out IReadOnlyDictionary<string, string> pages, string? language = null)
    {
        pack = ReadManifest(path, characterInput is null, out manifest, language);
        character = characterInput ?? ReadText(Path.Combine(path, CharacterFile));
        if (string.IsNullOrWhiteSpace(character))
            throw AppMessage.Invalid("setting.character");
        pages = CampaignWiki.Read(Path.Combine(path, "wiki"));
        if (pages.Keys.Any(page => CampaignWiki.IsRegister(page) || CampaignWiki.IsCorrectionReport(page)))
            throw AppMessage.Invalid("setting.reserved");
        var protagonistPage = pages.Keys.FirstOrDefault(page =>
            page.StartsWith(ProtagonistWiki.Prefix, StringComparison.OrdinalIgnoreCase));
        if (protagonistPage is not null)
            throw AppMessage.Invalid("setting.reserved");
    }

    private static SettingPackage ReadManifest(string path, bool includeDefaultCharacter, out string manifest,
        string? language = null)
    {
        RejectLink(path);
        manifest = ReadText(Path.Combine(path, Manifest));
        using var document = JsonDocument.Parse(manifest);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("formatVersion", out var version)
            || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int formatVersion) || formatVersion != 2)
            throw AppMessage.Invalid("setting.format");
        if (root.EnumerateObject().Any(property =>
            property.Name.Equals("publicDocuments", StringComparison.OrdinalIgnoreCase) ||
            property.Name.Equals("privateDocuments", StringComparison.OrdinalIgnoreCase)))
            throw AppMessage.Invalid("setting.format");
        SettingPackage pack;
        try { pack = root.Deserialize<SettingPackage>(language is null ? Json : VariantJson) ?? throw AppMessage.Invalid("setting.invalid"); }
        catch (JsonException ex) { throw AppMessage.Invalid("setting.format", ex); }
        if (pack.ProperNames?.Any(string.IsNullOrWhiteSpace) == true || pack.FormatVersion != 2
            || (!CampaignLanguage.ValidTag(pack.Language) && pack.Language != "und")
            || (language is not null && pack.Language != language)
            || string.IsNullOrWhiteSpace(pack.Title) || string.IsNullOrWhiteSpace(pack.Description)
            || string.IsNullOrWhiteSpace(pack.StartLocation) || (includeDefaultCharacter && string.IsNullOrWhiteSpace(pack.DefaultCharacter))
            || !Regex.IsMatch(pack.StartLocation, @"\A[a-z0-9]+(?:-[a-z0-9]+)*\z"))
            throw AppMessage.Invalid("setting.invalid");
        if (string.Equals(pack.Calendar, "gregorian", StringComparison.OrdinalIgnoreCase)
            && pack.StartYear is < 1 or > 9999)
            throw AppMessage.Invalid("setting.year");
        pack = pack with { Language = LanguageCode.Normalize(pack.Language) };
        return includeDefaultCharacter ? pack : pack with { DefaultCharacter = null };
    }

    internal SettingInfo Info(string id, string path) =>
        new(id, Title, Description, path, StartLocation, Language, DefaultCharacter, Calendar, StartYear);

    internal static SettingPackage CopyTo(string source, string destination, string? characterInput = null)
    {
        var (pack, manifest, character, pages) = Snapshot(source, characterInput);
        Write(destination, manifest, character, pages);
        return pack;
    }

    internal static void Write(string destination, string manifest, string character, IReadOnlyDictionary<string, string> pages)
    {
        RejectLink(destination);
        Directory.CreateDirectory(destination);
        WriteText(Path.Combine(destination, Manifest), manifest);
        WriteText(Path.Combine(destination, CharacterFile), character);
        CampaignWiki.Write(Path.Combine(destination, "wiki"), pages);
    }

    internal static (SettingPackage Package, string Manifest, string Character, IReadOnlyDictionary<string, string> Pages)
        Snapshot(string source, string? characterInput, string? language = null)
    {
        Read(source, characterInput, out var pack, out var manifest, out var character, out var pages, language);
        // A custom character must not inherit the preset name.
        return (pack, characterInput is null ? manifest : JsonSerializer.Serialize(pack, Json), character, pages);
    }

    private static string ReadText(string path)
    {
        RejectLink(path);
        return CampaignWiki.ReadPage(path);
    }

    private static void WriteText(string path, string content)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream);
        writer.Write(content);
    }

    internal static void RejectLink(string path)
    {
        for (string? current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
        {
            var info = new FileInfo(current);
            var attributes = info.Attributes;
            // Missing entries return -1. Still probe for a dangling link before creation.
            if (attributes == (FileAttributes)(-1) ? info.LinkTarget != null :
                attributes.HasFlag(FileAttributes.ReparsePoint))
                throw AppMessage.Invalid("setting.path");
        }
    }
}
