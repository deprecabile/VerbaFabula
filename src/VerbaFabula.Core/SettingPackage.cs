using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VerbaFabula.Core;

internal sealed record SettingPackage(string Title, string Description, string StartLocation, string DefaultCharacter,
    string[] PublicDocuments, string[] PrivateDocuments, string? Calendar = null, int? StartYear = null)
{
    internal const string Manifest = "ambientazione.json";
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    internal static SettingPackage Open(string path)
    {
        var pack = JsonSerializer.Deserialize<SettingPackage>(File.ReadAllText(DocumentPath(path, Manifest)), Json);
        if (pack is null || string.IsNullOrWhiteSpace(pack.Title) || string.IsNullOrWhiteSpace(pack.StartLocation)
            || string.IsNullOrWhiteSpace(pack.DefaultCharacter) || pack.PublicDocuments is not {Length: > 0}
            || pack.PrivateDocuments is null || !Regex.IsMatch(pack.StartLocation, @"\A[a-z0-9]+(?:-[a-z0-9]+)*\z"))
            throw new InvalidDataException("Manifesto di ambientazione incompleto.");
        if (string.Equals(pack.Calendar, "gregorian", StringComparison.OrdinalIgnoreCase)
            && pack.StartYear is < 1 or > 9999)
            throw new InvalidDataException("L'anno iniziale del calendario gregoriano deve essere compreso fra 1 e 9999.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in pack.PublicDocuments.Concat(pack.PrivateDocuments))
        {
            var file = DocumentPath(path, name);
            if (!file.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || !names.Add(file))
                throw new InvalidDataException($"Documento duplicato o formato non valido: {name}");
            if (!File.Exists(file)) throw new FileNotFoundException($"Documento mancante: {name}", file);
        }
        return pack;
    }

    internal SettingInfo Info(string id, string path) =>
        new(id, Title, Description, path, StartLocation, DefaultCharacter, Calendar, StartYear);

    internal void CopyTo(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        CopyFiles(source, destination, PublicDocuments.Concat(PrivateDocuments).Append(Manifest));
    }

    internal void CopyLore(string source, string destination, bool includePrivate) =>
        CopyFiles(source, destination, includePrivate ? PublicDocuments.Concat(PrivateDocuments) : PublicDocuments);

    private static void CopyFiles(string source, string destination, IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            var target = Path.Combine(destination, name);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(DocumentPath(source, name), target);
        }
    }

    internal string ReadDocuments(string path, bool includePrivate)
    {
        var result = new StringBuilder();
        foreach (var name in includePrivate ? PublicDocuments.Concat(PrivateDocuments) : PublicDocuments)
            result.AppendLine($"## {name}").AppendLine(File.ReadAllText(DocumentPath(path, name))).AppendLine();
        return result.ToString();
    }

    private static string DocumentPath(string root, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name)) throw new InvalidDataException("Percorso documento non valido.");
        var parts = name.Split('/', '\\');
        var current = root;
        RejectLink(current);
        foreach (var part in parts)
        {
            if (part is "" or "." or ".." || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidDataException($"Percorso documento non valido: {name}");
            current = Path.Combine(current, part);
            RejectLink(current);
        }
        return current;
    }

    internal static void RejectLink(string path)
    {
        if ((File.Exists(path) || Directory.Exists(path)) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException($"Collegamento non ammesso: {path}");
    }
}
