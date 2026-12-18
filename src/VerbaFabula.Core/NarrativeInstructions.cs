namespace VerbaFabula.Core;

public sealed class NarrativeInstructions(string directory)
{
    private readonly string root = Path.GetFullPath(directory);
    // Language changes under the session lock only consult the last inventory.
    private IReadOnlySet<string> installedLanguages = new HashSet<string>(StringComparer.Ordinal);

    internal const string SourceLanguage = "eng";
    internal const string CreatorFile = "pg-creator.md";
    internal static readonly string[] Files =
    [
        "comuni.md", "wiki.md", "game-master.md", "creazione-personaggio.md",
        "ideazione.md", "autore.md", "consulente.md", "curatore.md", CreatorFile
    ];
    private static readonly string[] TemplateFiles = [.. Files, CampaignTranslator.Terms];

    internal static NarrativeInstructions For(CampaignData data) => new(Path.Combine(data.Path, "prompts"));

    public void ValidateInstallation(IEnumerable<string> languages)
    {
        Read(AgentRole.Translator);
        foreach (var language in languages) ReadTemplates(language);
    }

    internal bool HasTemplates(string language, bool refresh = true)
    {
        if (refresh)
        {
            SettingPackage.RejectLink(root);
            var available = Directory.EnumerateDirectories(root).Select(Path.GetFileName)
                .OfType<string>().Where(SettingCatalog.IsLanguageDirectory);
            Volatile.Write(ref installedLanguages, available.ToHashSet(StringComparer.Ordinal));
        }
        return Volatile.Read(ref installedLanguages).Contains(language);
    }

    internal Dictionary<string, string> ReadTemplates(string language)
    {
        if (!SettingCatalog.IsLanguageDirectory(language)) throw AppMessage.Invalid("engine.language");
        var folder = Path.Combine(root, language);
        SettingPackage.RejectLink(folder);
        var matches = Directory.EnumerateFileSystemEntries(root).Select(Path.GetFileName)
            .Where(name => string.Equals(name, language, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length != 1 || matches[0] != language)
            throw AppMessage.Invalid("engine.prompt", null, ("file", language));

        var expected = new HashSet<string>(TemplateFiles, StringComparer.Ordinal);
        var templates = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            if (!TemplateFiles.Contains(entry.Name, StringComparer.OrdinalIgnoreCase)) continue;
            if (entry is not FileInfo || !expected.Remove(entry.Name))
                throw AppMessage.Invalid("engine.prompt", null, ("file", language));
            templates.Add(entry.Name, ReadFile(entry.FullName, language + "/" + entry.Name));
        }
        if (expected.Count != 0)
            throw AppMessage.Invalid("engine.prompt", null, ("file", language + "/" + expected.Order(StringComparer.Ordinal).First()));
        NarrativeTerms.Parse(templates[CampaignTranslator.Terms]);
        return templates;
    }

    // Read at each request so edits also apply to a running game and a resumed GM session.
    internal string Read(AgentRole role)
    {
        if (role == AgentRole.Translator) return ReadFile("traduttore.md");
        var file = role switch
        {
            AgentRole.GameMaster => "game-master.md",
            AgentRole.Author => "autore.md",
            AgentRole.Advisor => "consulente.md",
            AgentRole.WikiCurator => "curatore.md",
            _ => throw new ArgumentOutOfRangeException(nameof(role))
        };
        return Compose(file);
    }

    internal string ReadCharacterCreation() => Compose("creazione-personaggio.md");

    internal string ReadIdeation() => Compose("ideazione.md");

    private string Compose(string file) =>
        string.Join("\n\n", ReadFile("comuni.md"), ReadFile("wiki.md"), ReadFile(file));

    private string ReadFile(string name) => ReadFile(Path.Combine(root, name), name);

    private static string ReadFile(string path, string name)
    {
        string text;
        try
        {
            SettingPackage.RejectLink(path);
            text = CampaignWiki.ReadPage(path).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw AppMessage.Invalid("engine.prompt", ex, ("file", name));
        }
        if (text.Length == 0)
            throw AppMessage.Invalid("engine.prompt", null, ("file", name));
        return text;
    }
}
