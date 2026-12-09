using System.Runtime.InteropServices;
using VerbaFabula.Core;

internal static class StoreChecks
{
    internal static async Task RunAsync(string root, string source)
    {
        var packs = Path.Combine(root, "ambientazioni");
        var example = Path.Combine(packs, "fantasy");
        Directory.CreateDirectory(example);
        foreach (var file in Directory.GetFiles(Path.Combine(source, "fantasy")))
            File.Copy(file, Path.Combine(example, Path.GetFileName(file)));
        var saves = Path.Combine(root, "saves");
        var store = new CampaignStore(packs, saves);
        var fantasy = store.ListSettings().Single();
        var cyber = Path.Combine(packs, "cyberpunk");
        Directory.CreateDirectory(cyber);
        File.WriteAllText(Path.Combine(cyber, "ambientazione.json"), """
            {"title":"Città orbitale","description":"Habitat artificiale","startLocation":"porto","defaultCharacter":"Ren","publicDocuments":["citta.md"],"privateDocuments":["segreti.md"]}
            """);
        File.WriteAllText(Path.Combine(cyber, "citta.md"), "Ren è un pilota con un droide.");
        File.WriteAllText(Path.Combine(cyber, "segreti.md"), "Il droide difettoso è la spia.");
        File.WriteAllText(Path.Combine(cyber, "appunti-locali.md"), "Fuori dal manifesto.");
        var export = Path.Combine(root, "ambientazioni-esportate");
        SettingDistribution.CopyPackages(packs, export);
        Check(Directory.GetDirectories(export).Length == 2 &&
            File.Exists(Path.Combine(export, "cyberpunk", "segreti.md")) &&
            !File.Exists(Path.Combine(export, "cyberpunk", "appunti-locali.md")), "ambientazioni nella release");
        var orbital = store.ListSettings().Single(x => x.Id == "cyberpunk");
        var campaigns = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => store.Create(fantasy, null))));
        Check(campaigns.Select(x => x.Number).Order().SequenceEqual([1, 2]), "numerazione concorrente");
        var personal = store.Create(orbital, null);
        Check(personal.Number == 1 && personal.CharacterName == "Ren", "numerazione per ambientazione");
        var seed = personal.Wiki;
        Check(seed.Count == 6 && seed.OrderBy(p => p.Key).SequenceEqual(campaigns[0].Wiki.OrderBy(p => p.Key)),
            "ossatura wiki comune alle ambientazioni");
        var publicView = Path.Combine(root, "vista-wiki-pubblica");
        CampaignWiki.Write(publicView, seed, publicOnly: true);
        Check(File.Exists(Path.Combine(publicView, "pubblica", "indice.md")) &&
            !Directory.Exists(Path.Combine(publicView, "privata")), "indice e nomi dei file privati esclusi");
        Directory.Move(cyber, Path.Combine(root, "pacchetto-rimosso"));
        var load = new CampaignStore(packs, saves);
        Check(load.ListCampaigns().Count == 3 && load.ListSettings().Count == 1, "cataloghi indipendenti");
        Check(load.ReadLore(load.Read(personal.Path), true).Contains("spia") && !load.ReadLore(personal, false).Contains("spia"), "copia del pacchetto");
        var pages = new Dictionary<string, string>(seed)
        {
            ["pubblica/darsena/incontro.md"] = "# Un incontro\nAl turno 1, Ren incontra un amico.",
            ["privata/continuita-del-mondo.md"] = "# Continuità del mondo\nUna decisione ancora segreta."
        };
        var updated = load.Save(personal with { Journal = "Osservato il porto.", Wiki = pages });
        var restored = load.Read(personal.Path);
        Check(restored.Wiki.OrderBy(p => p.Key).SequenceEqual(pages.OrderBy(p => p.Key)),
            "contenuto wiki della revisione riaperta");
        try { load.Save(personal); throw new Exception("Scrittura concorrente accettata."); }
        catch (InvalidOperationException) { }
        try
        {
            load.Save(updated with { Plots = [new Plot("../errato", "titolo", "arc", "porto", "active", "note")] });
            throw new Exception("Trama con percorso non valido accettata.");
        }
        catch (InvalidDataException) { }
        Check(load.Read(personal.Path).Revision == updated.Revision, "commit interrotto");
        var invalidWiki = new Dictionary<string, string>(pages) { ["pubblica/../uscita.md"] = "Prova" };
        try { load.Save(updated with { Wiki = invalidWiki }); throw new Exception("Pagina con percorso non valido accettata."); }
        catch (InvalidDataException) { }
        Check(load.Read(personal.Path).Wiki.OrderBy(p => p.Key).SequenceEqual(pages.OrderBy(p => p.Key)),
            "wiki e stato precedenti dopo un aggiornamento invalido");
        using (var cancellation = new CancellationTokenSource())
        {
            var interrupted = new CancelAfterPages(pages, cancellation);
            try
            {
                load.Save(updated with { Wiki = interrupted }, cancellation.Token);
                throw new Exception("Annullamento durante la scrittura delle pagine ignorato.");
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            Check(load.Read(personal.Path).Revision == updated.Revision, "annullamento prima della pubblicazione");
        }
        Check(load.Save(updated).Revision == updated.Revision + 1, "ripresa dopo commit interrotto");

        var newSaves = Path.Combine(root, "VerbaFabula");
        var renamed = new CampaignStore(packs, newSaves, saves);
        var previous = renamed.Read(personal.Path);
        renamed.Save(previous with { Journal = "Riaperta dopo il cambio di nome." });
        var next = renamed.Create(fantasy, null);
        Check(next.Path == Path.Combine(newSaves, fantasy.Id, "campagna_3") &&
            renamed.ListCampaigns().Count == 4 && load.Read(personal.Path).Journal == "Riaperta dopo il cambio di nome.",
            "continuità delle campagne dopo il cambio di nome");

        var nextFolder = Path.Combine(next.Path, $"revisione_{next.Revision:D8}");
        var nextWiki = Path.Combine(nextFolder, "wiki");
        var badPage = Path.Combine(nextWiki, "pubblica", "esempio.md");
        File.WriteAllBytes(badPage, [0xff, 0x00, 0xf0]);
        try { renamed.Read(next.Path); throw new Exception("Pagina binaria accettata."); }
        catch (InvalidDataException) { }
        File.Delete(badPage);
        if (OperatingSystem.IsWindows())
        {
            Check(CreateHardLink(badPage, Path.Combine(nextFolder, "stato.json"), IntPtr.Zero),
                "creazione collegamento fisico nella partita sintetica");
            try { renamed.Read(next.Path); throw new Exception("Pagina collegata allo stato accettata."); }
            catch (InvalidDataException) { }
            File.Delete(badPage);
        }
        Directory.Move(nextWiki, Path.Combine(root, "wiki-di-prova"));
        try { renamed.Read(next.Path); throw new Exception("Partita senza wiki migrata implicitamente."); }
        catch (InvalidDataException) { }
        Check(!Directory.Exists(nextWiki) && File.Exists(Path.Combine(nextFolder, "stato.json")),
            "partita senza wiki conservata senza migrazione");
    }

    private static void Check(bool success, string label)
    {
        if (!success) throw new InvalidOperationException("Verifica archivio: " + label);
    }

    // Cancel after the last Markdown file is written, before the pointer changes.
    private sealed class CancelAfterPages(IDictionary<string, string> pages, CancellationTokenSource cancellation)
        : System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(pages), IReadOnlyDictionary<string, string>
    {
        IEnumerator<KeyValuePair<string, string>> IEnumerable<KeyValuePair<string, string>>.GetEnumerator()
        {
            foreach (var page in Dictionary) yield return page;
            cancellation.Cancel();
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newName, string existingName, IntPtr securityAttributes);
}
