namespace VerbaFabula.Core;

internal sealed class SettingCatalog(string root, IReadOnlyList<SettingInfo> variants) : IEquatable<SettingCatalog>
{
    internal IReadOnlyList<SettingInfo> Variants { get; } = variants;

    internal static SettingCatalog Open(string root)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        SettingPackage.RejectLink(root);
        var id = Path.GetFileName(root);
        if (!SettingPackage.IsSafeSegment(id)) throw AppMessage.Invalid("setting.path");
        var variants = new List<SettingInfo>();
        var languages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in new DirectoryInfo(root).EnumerateFileSystemInfos().OrderBy(entry => entry.Name, StringComparer.Ordinal))
        {
            SettingPackage.RejectLink(entry.FullName);
            if (entry is not DirectoryInfo || !IsLanguageDirectory(entry.Name) || !languages.Add(entry.Name))
                throw AppMessage.Invalid("setting.format");
            variants.Add(SettingPackage.OpenVariant(entry.FullName, entry.Name).Info(id, entry.FullName));
        }
        if (variants.Count == 0) throw AppMessage.Invalid("setting.empty");
        return new(root, variants);
    }

    internal static bool IsLanguageDirectory(string language) =>
        CampaignLanguage.ValidTag(language) && language == LanguageCode.Normalize(language) &&
        SettingPackage.IsSafeSegment(language);

    internal static SettingCatalog For(SettingInfo setting) =>
        setting.Catalog ?? Open(setting.Path);

    internal SettingInfo Select(CampaignLanguage language) =>
        Variants.FirstOrDefault(variant => language.Matches(variant.Language)) ??
        Variants.FirstOrDefault(variant => variant.Language == NarrativeInstructions.SourceLanguage) ??
        Variants[0];

    internal SettingInfo Summary(CampaignLanguage language) => Select(language) with { Path = root, Catalog = this };

    public bool Equals(SettingCatalog? other) => other is not null && Variants.SequenceEqual(other.Variants);

    public override bool Equals(object? obj) => obj is SettingCatalog other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var variant in Variants) hash.Add(variant);
        return hash.ToHashCode();
    }
}
