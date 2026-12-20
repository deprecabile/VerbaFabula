using System.Text.Json;

internal static class TestSetting
{
    internal static string Create(string directory, string title, string startLocation, string character, string content,
        string? calendar = null, int? startYear = null, string language = "ita",
        string description = "Mondo sintetico di collaudo")
    {
        directory = Path.Combine(directory, language);
        var publicRoot = Directory.CreateDirectory(Path.Combine(directory, "wiki", "pubblica")).FullName;
        var privateRoot = Directory.CreateDirectory(Path.Combine(directory, "wiki", "privata")).FullName;
        File.WriteAllText(Path.Combine(directory, "ambientazione.json"), JsonSerializer.Serialize(new
        {
            formatVersion = 2, language, title, description, startLocation,
            defaultCharacter = character, calendar, startYear
        }));
        File.WriteAllText(Path.Combine(directory, "personaggio.md"), $"# {character}\n\n{content}");
        File.WriteAllText(Path.Combine(publicRoot, "indice.md"), "# Indice pubblico\n\n- [Il mondo](mondo.md) — Usi e luoghi.");
        File.WriteAllText(Path.Combine(publicRoot, "mondo.md"), content);
        File.WriteAllText(Path.Combine(privateRoot, "indice.md"), "# Indice privato");
        return directory;
    }
}
