using System.IO;

internal sealed class RepositoryPaths
{
    internal static RepositoryPaths Current { get; } = new();

    internal string Root { get; }
    internal string Settings { get; }

    private RepositoryPaths()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "VerbaFabula.slnx")))
            directory = directory.Parent;
        Root = directory?.FullName ?? throw new DirectoryNotFoundException("VerbaFabula.slnx non trovato.");
        Settings = Path.Combine(Root, "ambientazioni");
        if (!Directory.Exists(Settings)) throw new DirectoryNotFoundException($"Catalogo mancante: {Settings}");
    }
}
