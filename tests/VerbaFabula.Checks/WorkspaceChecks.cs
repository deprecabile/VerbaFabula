using System.Runtime.InteropServices;
using System.Text.Json;
using VerbaFabula.Core;

internal static class WorkspaceChecks
{
    internal static void Run(string root, string settingsRoot)
    {
        var store = new CampaignStore(settingsRoot, Path.Combine(root, "campagne-workspace"));
        var setting = store.ListSettings().Single(item => item.Id == "high_fantasy");
        const string customCharacter = "# Rina\n\nScriba itinerante.";
        var data = store.Create(setting, customCharacter);
        File.WriteAllText(Path.Combine(data.Path, "note.rtf"), "Nota personale");
        const string obsolete = "pubblica/appunto-obsoleto.md";
        const string journal = "fonti/diario.md";
        const string index = "fonti/elenco-file.md";
        const string privatePage = "wiki/privata/indice.md";
        var oldWiki = new Dictionary<string, string>(data.Wiki) { [obsolete] = "# Annotazione obsoleta" };
        var workspace = Open(data with { Wiki = oldWiki }, AgentRole.GameMaster);
        data = data with { Journal = "Diario di Rina" };
        Check(Directory.Exists(workspace) && !File.Exists(workspace + ".in-uso"),
            "la chiusura mantiene la vista e libera la prenotazione");
        Check(!File.Exists(Path.Combine(workspace, "note.rtf")) &&
            File.ReadAllText(Path.Combine(workspace, "ambientazione", "personaggio.md")) == customCharacter,
            "la vista GM include il personaggio personale e rispetta la riservatezza delle note");
        using (var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(workspace, "ambientazione", "ambientazione.json"))))
            Check(!manifest.RootElement.TryGetProperty("defaultCharacter", out _), "il manifesto personale omette il personaggio pronto");

        var advisorData = data with
        {
            History = data.History.Append(1, new Exchange("Domanda riservata", MessaggioConsulente: "Risposta di prova"))
        };
        var advisor = Open(advisorData, AgentRole.Advisor);
        var advisorTimes = MarkFiles(advisor);
        Check(!Directory.Exists(Path.Combine(advisor, "wiki", "privata")) &&
            !Directory.Exists(Path.Combine(advisor, "ambientazione")) &&
            !File.Exists(Path.Combine(advisor, "note.rtf")) &&
            !File.Exists(Path.Combine(advisor, "fonti", "trame.json")) &&
            File.ReadAllText(Path.Combine(advisor, "fonti", "consulenze.json")).Contains("Domanda riservata") &&
            !File.ReadAllText(Path.Combine(advisor, "fonti", "scene.json")).Contains("Domanda riservata"),
            "la vista Consulente contiene solo le fonti della sua mansione");
        var sibling = store.Create(setting, null);
        var siblingView = Open(sibling, AgentRole.GameMaster);
        var siblingTimes = MarkFiles(siblingView);

        var technical = Directory.CreateDirectory(Path.Combine(workspace, ".agents", "rules"));
        File.WriteAllText(Path.Combine(technical.FullName, "provvisorio.md"), "Controllo temporaneo");
        File.WriteAllText(Path.Combine(workspace, "estraneo.txt"), "File estraneo");
        var repaired = Open(data, AgentRole.GameMaster);
        Check(repaired == workspace && !File.Exists(Path.Combine(workspace, "wiki", obsolete)) &&
            !Directory.Exists(Path.Combine(workspace, ".agents")) && !File.Exists(Path.Combine(workspace, "estraneo.txt")) &&
            File.Exists(Path.Combine(workspace, privatePage)), "la vista successiva rimuove le fonti obsolete e i residui tecnici");
        var names = Directory.EnumerateFiles(workspace, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(workspace, file).Replace('\\', '/')).Where(file => file != index);
        Check(File.ReadAllLines(Path.Combine(workspace, index)).SequenceEqual(names.Order(StringComparer.Ordinal)),
            "l’indice deterministico elenca solo i documenti della vista, escluso se stesso");

        var stable = MarkFiles(workspace);
        Check(Open(data, AgentRole.GameMaster) == workspace &&
            stable.All(pair => File.GetLastWriteTimeUtc(pair.Key) == pair.Value), "i file identici mantengono le date di scrittura");
        var journalPath = Path.GetFullPath(Path.Combine(workspace, journal));
        File.WriteAllText(journalPath, new string('x', data.Journal.Length));
        File.SetLastWriteTimeUtc(journalPath, stable[journalPath]);
        Open(data, AgentRole.GameMaster);
        Check(File.ReadAllText(journalPath) == data.Journal &&
            stable.Where(pair => pair.Key != journalPath).All(pair => File.GetLastWriteTimeUtc(pair.Key) == pair.Value),
            "si ripristina solo il file modificato, anche a parità di lunghezza e data");

        var external = Path.Combine(siblingView, journal);
        var externalText = File.ReadAllText(external);
        if (OperatingSystem.IsWindows())
        {
            File.Delete(journalPath);
            Check(CreateHardLink(journalPath, external, IntPtr.Zero), "creazione del collegamento fisico di prova");
            try
            {
                using var refused = CampaignWorkspace.Open(data, AgentRole.GameMaster);
                throw new InvalidOperationException("La vista ha accettato un collegamento fisico in un percorso previsto.");
            }
            catch (InvalidDataException) { }
            finally { File.Delete(journalPath); }

            var staleLink = Path.Combine(workspace, "collegamento-obsoleto.txt");
            Check(CreateHardLink(staleLink, external, IntPtr.Zero), "creazione del collegamento fisico obsoleto");
            Open(data, AgentRole.GameMaster);
            Check(!File.Exists(staleLink) && File.ReadAllText(external) == externalText,
                "la rimozione del collegamento fisico superfluo preserva i dati nell’altra vista");
        }

        var linkedFolder = Path.Combine(workspace, "collegamento-esterno");
        if (TryLinkDirectory(linkedFolder, siblingView))
        {
            Open(data, AgentRole.GameMaster);
            Check(!Path.Exists(linkedFolder) && File.ReadAllText(external) == externalText,
                "la sincronizzazione rimuove il collegamento senza seguire la destinazione");
        }

        Directory.Delete(workspace, recursive: true);
        Check(Open(data, AgentRole.GameMaster) == workspace && File.ReadAllText(journalPath) == data.Journal,
            "una vista perduta viene ricostruita nello stesso percorso");
        Check(advisorTimes.All(pair => File.GetLastWriteTimeUtc(pair.Key) == pair.Value),
            "la sincronizzazione del GM lascia intatta la vista Consulente");
        TryLinkDirectory(linkedFolder, siblingView);
        store.DeleteCampaign(CampaignStore.View(store.Read(data.Path)).Info);
        Check(!Directory.Exists(workspace) && !Directory.Exists(advisor) &&
            File.ReadAllText(external) == externalText && siblingTimes.All(pair => File.GetLastWriteTimeUtc(pair.Key) == pair.Value),
            "l’eliminazione della campagna rimuove solo le proprie viste senza seguire collegamenti");
    }

    private static string Open(CampaignData data, AgentRole role)
    {
        using var workspace = CampaignWorkspace.Open(data, role);
        return workspace.Path;
    }

    private static Dictionary<string, DateTime> MarkFiles(string path)
    {
        var result = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(file, new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc));
            result.Add(file, File.GetLastWriteTimeUtc(file));
        }
        return result;
    }

    private static bool TryLinkDirectory(string link, string target)
    {
        try { Directory.CreateSymbolicLink(link, target); }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows()) { return false; }
        catch (IOException ex) when (OperatingSystem.IsWindows() && (ex.HResult & 0xffff) == 1314) { return false; }
        return true;
    }

    private static void Check(bool success, string label)
    {
        if (!success) throw new InvalidOperationException("Verifica viste di lavoro: " + label);
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newName, string existingName, IntPtr securityAttributes);
}
