using System.IO;
using VerbaFabula.Core;

internal static class CharacterFixture
{
    internal const string Inventory = ProtagonistWiki.Prefix + "inventario.md";
    internal const string Finances = ProtagonistWiki.Prefix + "finanze.md";

    internal static string Page(string workspace, string path) => Path.Combine(workspace, "wiki", path);

    internal static void Write(string workspace, string name, bool incomplete = false, string nameLabel = "Nome")
    {
        Append(workspace, ProtagonistWiki.Prefix + "anagrafica.md", $"{nameLabel}: {name}");
        Append(workspace, ProtagonistWiki.Prefix + "aspetto.md", "Occhi scuri e capelli corti.");
        Append(workspace, ProtagonistWiki.Prefix + "biografia.md", "Ha imparato il mestiere al porto.");
        if (!incomplete)
            Complete(workspace);
        Append(workspace, Inventory, "- Una borsa\n- Una bussola");
        Append(workspace, Finances, "Tre monete.");
    }

    internal static void Complete(string workspace)
    {
        Append(workspace, ProtagonistWiki.Prefix + "capacita.md", "Sa leggere le mappe.");
        Append(workspace, ProtagonistWiki.Prefix + "condizioni.md", "In buona salute.");
    }

    internal static void Append(string workspace, string page, string body) =>
        File.AppendAllText(Page(workspace, page), "\n\n" + body + "\n");
}
