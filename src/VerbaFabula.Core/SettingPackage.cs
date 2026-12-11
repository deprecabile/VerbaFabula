using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace VerbaFabula.Core;

internal sealed record SettingPackage(int FormatVersion, string Title, string Description, string StartLocation,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DefaultCharacter,
    string? Calendar = null, int? StartYear = null)
{
    internal const string Manifest = "ambientazione.json";
    internal const string CharacterFile = "personaggio.md";
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    internal static SettingPackage Open(string path)
    {
        Read(path, characterInput: null, out var pack, out _, out _, out _);
        return pack;
    }

    internal static SettingPackage OpenManifest(string path, bool includeDefaultCharacter = true) =>
        ReadManifest(path, includeDefaultCharacter, out _);

    private static void Read(string path, string? characterInput, out SettingPackage pack,
        out string manifest, out string character, out IReadOnlyDictionary<string, string> pages)
    {
        pack = ReadManifest(path, characterInput is null, out manifest);
        character = characterInput ?? ReadText(Path.Combine(path, CharacterFile));
        if (string.IsNullOrWhiteSpace(character))
            throw new InvalidDataException("Il documento personaggio.md è vuoto.");
        pages = CampaignWiki.Read(Path.Combine(path, "wiki"));
        if (pages.Keys.Any(page => CampaignWiki.IsRegister(page) || CampaignWiki.IsCorrectionReport(page)))
            throw new InvalidDataException("I percorsi dei registri della wiki sono riservati al gioco.");
        var protagonistPage = pages.Keys.FirstOrDefault(page =>
            page.StartsWith(ProtagonistWiki.Prefix, StringComparison.OrdinalIgnoreCase));
        if (protagonistPage is not null)
            throw new InvalidDataException($"La pagina {protagonistPage} è nella cartella del protagonista, riservata ai salvataggi.");
    }

    private static SettingPackage ReadManifest(string path, bool includeDefaultCharacter, out string manifest)
    {
        RejectLink(path);
        manifest = ReadText(Path.Combine(path, Manifest));
        using var document = JsonDocument.Parse(manifest);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("formatVersion", out var version)
            || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int formatVersion) || formatVersion != 2)
            throw new InvalidDataException("Formato di ambientazione incompatibile. È richiesto formatVersion: 2.");
        if (root.EnumerateObject().Any(property =>
            property.Name.Equals("publicDocuments", StringComparison.OrdinalIgnoreCase) ||
            property.Name.Equals("privateDocuments", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Formato di ambientazione incompatibile. Usa le cartelle wiki/pubblica e wiki/privata.");

        var pack = root.Deserialize<SettingPackage>(Json) ?? throw new InvalidDataException("Manifesto di ambientazione incompleto.");
        if (pack.FormatVersion != 2 || string.IsNullOrWhiteSpace(pack.Title) || string.IsNullOrWhiteSpace(pack.Description)
            || string.IsNullOrWhiteSpace(pack.StartLocation) || (includeDefaultCharacter && string.IsNullOrWhiteSpace(pack.DefaultCharacter))
            || !Regex.IsMatch(pack.StartLocation, @"\A[a-z0-9]+(?:-[a-z0-9]+)*\z"))
            throw new InvalidDataException("Manifesto di ambientazione incompleto.");
        if (string.Equals(pack.Calendar, "gregorian", StringComparison.OrdinalIgnoreCase)
            && pack.StartYear is < 1 or > 9999)
            throw new InvalidDataException("L'anno iniziale del calendario gregoriano deve essere compreso fra 1 e 9999.");
        return includeDefaultCharacter ? pack : pack with { DefaultCharacter = null };
    }

    internal SettingInfo Info(string id, string path) =>
        new(id, Title, Description, path, StartLocation, DefaultCharacter, Calendar, StartYear);

    internal static SettingPackage CopyTo(string source, string destination, string? characterInput = null)
    {
        var (pack, manifest, character, pages) = Snapshot(source, characterInput);
        RejectLink(destination);
        Directory.CreateDirectory(destination);
        WriteText(Path.Combine(destination, Manifest), manifest);
        WriteText(Path.Combine(destination, CharacterFile), character);
        CampaignWiki.Write(Path.Combine(destination, "wiki"), pages);
        return pack;
    }

    internal static (SettingPackage Package, string Manifest, string Character, IReadOnlyDictionary<string, string> Pages)
        Snapshot(string source, string? characterInput)
    {
        Read(source, characterInput, out var pack, out var manifest, out var character, out var pages);
        // Rebuild custom manifests even for older snapshots that still name the preset.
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
                throw new InvalidDataException($"Collegamento non ammesso: {current}");
        }
    }
}
