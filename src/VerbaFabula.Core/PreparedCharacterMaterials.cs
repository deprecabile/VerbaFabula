using System.Collections.Frozen;
using System.Text.Json.Nodes;

namespace VerbaFabula.Core;

public sealed class PreparedCharacterMaterials
{
    private readonly SettingPackage package;
    private readonly string manifest;
    private readonly string preset;
    private readonly IReadOnlyDictionary<string, string> pages;
    private readonly IReadOnlyDictionary<string, string> templates;

    internal PreparedCharacterMaterials(string settingId, CampaignLanguage language, SettingPackage package,
        string manifest, string preset, IReadOnlyDictionary<string, string> pages,
        IReadOnlyDictionary<string, string> templates, NarrativeTerms terms)
    {
        SettingId = settingId;
        Language = language;
        this.package = package;
        this.manifest = manifest;
        this.preset = preset;
        this.pages = pages;
        this.templates = templates;
        Terms = terms;
        PublicWiki = pages.Where(pair => pair.Key.StartsWith("pubblica/", StringComparison.Ordinal))
            .ToFrozenDictionary(StringComparer.Ordinal);
    }

    public string SettingId { get; }
    public CampaignLanguage Language { get; }
    public string Title => package.Title;
    public string Description => package.Description;
    public IReadOnlyDictionary<string, string> PublicWiki { get; }

    internal NarrativeTerms Terms { get; }
    internal string CreatorInstructions => templates[NarrativeInstructions.CreatorFile];

    internal SettingPackage Write(string stage, string? character)
    {
        var snapshot = package;
        var snapshotManifest = manifest;
        if (character is not null)
        {
            snapshot = snapshot with { DefaultCharacter = null };
            var personal = JsonNode.Parse(manifest)!.AsObject();
            personal.Remove("defaultCharacter");
            snapshotManifest = personal.ToJsonString(CampaignTranslator.Json);
        }
        SettingPackage.Write(Path.Combine(stage, "ambientazione"), snapshotManifest, character ?? preset, pages);
        foreach (var name in NarrativeInstructions.Files)
            FileContent.Text(templates[name]).WriteNew(Path.Combine(stage, "prompts", name));
        return snapshot;
    }
}
