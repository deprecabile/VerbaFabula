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
        var manifest = Path.Combine(example, "ambientazione.json");
        var original = File.ReadAllText(manifest);
        var invalid = System.Text.Json.Nodes.JsonNode.Parse(original)!;
        invalid["startYear"] = 10000;
        File.WriteAllText(manifest, invalid.ToJsonString());
        Check(store.ListSettings().Count == 0, "anno iniziale gregoriano fuori intervallo escluso dal catalogo");
        File.WriteAllText(manifest, original);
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

        var savedData = load.Read(personal.Path);
        var originalNotes = "{\\rtf1\\ansi Appunti iniziali}"u8.ToArray();
        var replacementNotes = "{\\rtf1\\ansi\\b Appunti aggiornati}"u8.ToArray();
        Check(await load.LoadNotesAsync(personal.Path) is null, "appunti assenti alla creazione");
        await load.SaveNotesAsync(personal.Path, originalNotes);
        await load.SaveNotesAsync(personal.Path, replacementNotes);
        Check((await load.LoadNotesAsync(personal.Path))!.SequenceEqual(replacementNotes) &&
            !Directory.EnumerateFiles(personal.Path, ".note-*", SearchOption.TopDirectoryOnly).Any(), "RTF riaperto byte per byte senza temporanei");
        if (OperatingSystem.IsWindows())
        {
            using (File.Open(Path.Combine(personal.Path, "note.rtf"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try { await load.SaveNotesAsync(personal.Path, originalNotes); throw new Exception("Sostituzione degli appunti bloccati riuscita."); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            Check((await load.LoadNotesAsync(personal.Path))!.SequenceEqual(replacementNotes) &&
                !Directory.EnumerateFiles(personal.Path, ".note-*", SearchOption.TopDirectoryOnly).Any(),
                "errore di sostituzione conserva il file e pulisce i temporanei");
        }
        var afterNotes = load.Read(personal.Path);
        Check(afterNotes.Revision == savedData.Revision && afterNotes.UpdatedAt == savedData.UpdatedAt &&
            afterNotes.Turn == savedData.Turn, "appunti fuori dalle revisioni e dai turni");
        var noteCampaign = campaigns[0];
        var isolatedNotes = "{\\rtf1\\ansi Seconda campagna}"u8.ToArray();
        await load.SaveNotesAsync(noteCampaign.Path, isolatedNotes);
        Check((await load.LoadNotesAsync(personal.Path))!.SequenceEqual(replacementNotes) &&
            (await load.LoadNotesAsync(noteCampaign.Path))!.SequenceEqual(isolatedNotes), "appunti isolati per campagna");
        var empty = "{\\rtf1\\ansi\\par}"u8.ToArray();
        await load.SaveNotesAsync(personal.Path, empty);
        Check((await new CampaignStore(packs, saves).LoadNotesAsync(personal.Path))!.SequenceEqual(empty),
            "documento svuotato dopo la riapertura");

        var next = load.Create(fantasy, null);
        Check(next.Path == Path.Combine(saves, fantasy.Id, "campagna_3") && load.ListCampaigns().Count == 4,
            "numerazione dopo la riapertura del catalogo");

        var nextFolder = Path.Combine(next.Path, $"revisione_{next.Revision:D8}");
        var nextWiki = Path.Combine(nextFolder, "wiki");
        var badPage = Path.Combine(nextWiki, "pubblica", "esempio.md");
        File.WriteAllBytes(badPage, [0xff, 0x00, 0xf0]);
        try { load.Read(next.Path); throw new Exception("Pagina binaria accettata."); }
        catch (InvalidDataException) { }
        File.Delete(badPage);
        if (OperatingSystem.IsWindows())
        {
            Check(CreateHardLink(badPage, Path.Combine(nextFolder, "stato.json"), IntPtr.Zero),
                "creazione collegamento fisico nella partita sintetica");
            try { load.Read(next.Path); throw new Exception("Pagina collegata allo stato accettata."); }
            catch (InvalidDataException) { }
            File.Delete(badPage);
        }
        Directory.Move(nextWiki, Path.Combine(root, "wiki-di-prova"));
        try { load.Read(next.Path); throw new Exception("Partita senza wiki migrata implicitamente."); }
        catch (InvalidDataException) { }
        Check(!Directory.Exists(nextWiki) && File.Exists(Path.Combine(nextFolder, "stato.json")),
            "partita senza wiki conservata senza migrazione");
        await CheckDeletionAsync(Path.Combine(root, "eliminazione"), packs, fantasy);
    }

    private static async Task CheckDeletionAsync(string root, string packs, SettingInfo setting)
    {
        var saves = Path.Combine(root, "partite");
        var store = new CampaignStore(packs, saves);
        var other = new CampaignStore(packs, saves);
        var first = store.Create(setting, null);
        var second = store.Create(setting, null, out var session);
        await store.SaveNotesAsync(second.Path, "{\\rtf1\\ansi Vecchia partita}"u8.ToArray());
        var selected = other.ListCampaigns().Single(c => c.Path == second.Path);
        using (session)
        {
            using (other.AcquireSession(selected))
                RefuseDelete<InvalidOperationException>(selected, "campagna aperta in due sessioni");
            RefuseDelete<InvalidOperationException>(selected, "sessione della nuova campagna ancora aperta");
        }
        using (store.AcquireSession(selected))
            RefuseDelete<InvalidOperationException>(selected, "campagna caricata in un’altra finestra");

        var outside = new CampaignStore(packs, Path.Combine(root, "esterni")).Create(setting, null);
        RefuseDelete<InvalidDataException>(CampaignStore.View(outside).Info, "percorso fuori catalogo");
        RefuseDelete<InvalidDataException>(selected with { Path = setting.Path }, "ambientazione originale");
        RefuseDelete<InvalidOperationException>(selected with { Number = first.Number }, "numero discordante");
        CheckLinkedFolder();

        var updated = store.Save(second with { Journal = "Nuovo turno" });
        RefuseDelete<InvalidOperationException>(selected, "conferma precedente all’ultimo turno");
        var latest = CampaignStore.View(updated).Info;
        using (File.Open(Path.Combine(second.Path, ".turno.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            RefuseDelete<IOException>(latest, "turno in corso");
        using (File.Open(Path.Combine(second.Path, "campagna.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            RefuseDelete<IOException>(latest, "metadati inaccessibili");
        Check(store.Read(second.Path).Journal == updated.Journal, "campagna intatta dopo i rifiuti");

        other.DeleteCampaign(latest with { UpdatedAt = latest.UpdatedAt.ToLocalTime() });
        Check(!Directory.Exists(second.Path) && store.ListCampaigns().Single().Path == first.Path &&
            store.Read(first.Path).Number == 1 && Directory.EnumerateDirectories(Path.GetDirectoryName(second.Path)!).Single() == first.Path,
            "rimozione completa della sola campagna selezionata");
        RefuseDelete<IOException>(latest, "campagna già eliminata");
        var replacement = store.Create(setting, null);
        Check(replacement.Path == second.Path, "riuso dell’ultimo numero eliminato");
        Check(await store.LoadNotesAsync(replacement.Path) is null, "riuso senza appunti della partita eliminata");
        RefuseDelete<InvalidOperationException>(selected, "conferma relativa alla precedente campagna con lo stesso numero");
        try { store.Save(second); throw new Exception("Scrittura della vecchia campagna nello slot riutilizzato."); }
        catch (InvalidOperationException) { }
        store.DeleteCampaign(CampaignStore.View(first).Info);
        Check(!Directory.Exists(first.Path) && store.ListCampaigns().Single().Path == replacement.Path,
            "eliminazione senza rinumerare le altre campagne");
        store.DeleteCampaign(CampaignStore.View(replacement).Info);
        Check(store.ListCampaigns().Count == 0 && !Directory.Exists(replacement.Path) &&
            store.ListSettings().Contains(setting) && Directory.Exists(outside.Path), "eliminazione dell’ultima campagna");

        if (OperatingSystem.IsWindows())
        {
            var locked = store.Create(setting, null);
            var file = Path.Combine(locked.Path, "sola-lettura.txt");
            File.WriteAllText(file, "Prova di pulizia incompleta");
            File.SetAttributes(file, FileAttributes.ReadOnly);
            try
            {
                RefuseDelete<IOException>(CampaignStore.View(locked).Info, "pulizia incompleta");
                var staged = Directory.EnumerateDirectories(Path.GetDirectoryName(locked.Path)!, ".eliminazione-*").Single();
                file = Path.Combine(staged, Path.GetFileName(file));
                Check(File.Exists(file) && !Directory.Exists(locked.Path) && store.ListCampaigns().Count == 0,
                    "i file residui non appaiono come una partita giocabile");
            }
            finally { if (File.Exists(file)) File.SetAttributes(file, FileAttributes.Normal); }
        }

        void RefuseDelete<T>(CampaignInfo info, string label) where T : Exception
        {
            try { other.DeleteCampaign(info); }
            catch (T) { return; }
            throw new InvalidOperationException($"Eliminazione accettata: {label}.");
        }

        void CheckLinkedFolder()
        {
            var link = Path.Combine(second.Path, "collegamento");
            try { Directory.CreateSymbolicLink(link, outside.Path); }
            // Creating symbolic links on Windows may require Developer Mode or elevation.
            catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows()) { return; }
            catch (IOException ex) when (OperatingSystem.IsWindows() && (ex.HResult & 0xffff) == 1314) { return; }
            try { RefuseDelete<InvalidDataException>(selected, "collegamento a una cartella esterna"); }
            finally { Directory.Delete(link); }
            Check(File.Exists(Path.Combine(outside.Path, "campagna.json")), "destinazione del collegamento intatta");
        }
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
