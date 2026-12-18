namespace VerbaFabula.Core;

public static class SettingDistribution
{
    // Both releases and campaign snapshots use the same package validation.
    public static void CopyPackages(string source, string destination)
    {
        if (Directory.Exists(destination)) throw new IOException("La destinazione delle ambientazioni deve essere nuova.");
        foreach (var catalog in OpenCatalogs(source))
            foreach (var variant in catalog.Variants)
                SettingPackage.CopyTo(variant.Path, Path.Combine(destination, variant.Id, variant.Language));
        Validate(destination);
    }

    public static void Validate(string root) => OpenCatalogs(root);

    private static SettingCatalog[] OpenCatalogs(string root)
    {
        SettingPackage.RejectLink(root);
        var directories = Directory.GetDirectories(root);
        if (directories.Length == 0) throw AppMessage.Invalid("setting.empty");
        if (directories.Distinct(StringComparer.OrdinalIgnoreCase).Count() != directories.Length)
            throw AppMessage.Invalid("setting.path");
        return directories.Select(SettingCatalog.Open).ToArray();
    }
}
