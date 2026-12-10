namespace VerbaFabula.Core;

public static class SettingDistribution
{
    // Both releases and campaign snapshots use the same package validation.
    public static void CopyPackages(string source, string destination)
    {
        if (Directory.Exists(destination)) throw new IOException("La destinazione delle ambientazioni deve essere nuova.");
        SettingPackage.RejectLink(source);
        foreach (var folder in Directory.EnumerateDirectories(source))
        {
            if (!File.Exists(Path.Combine(folder, SettingPackage.Manifest))) continue;
            SettingPackage.CopyTo(folder, Path.Combine(destination, Path.GetFileName(folder)));
        }
        Validate(destination);
    }

    public static void Validate(string root)
    {
        SettingPackage.RejectLink(root);
        var directories = Directory.GetDirectories(root);
        if (directories.Length == 0) throw new InvalidDataException("La release deve contenere almeno un'ambientazione.");
        foreach (var directory in directories) SettingPackage.Open(directory);
    }
}
