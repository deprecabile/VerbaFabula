using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using VerbaFabula.Core;

internal static class StoreChecks
{
    internal static async Task RunAsync(string root, string source)
    {
        var packs = Path.Combine(root, "ambientazioni");
        var example = Path.Combine(packs, "fantasy");
        var shippedFantasy = Path.Combine(source, "fantasy");
        foreach (var file in Directory.EnumerateFiles(shippedFantasy, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(example, Path.GetRelativePath(shippedFantasy, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }
        var saves = Path.Combine(root, "campagne");
        var store = new CampaignStore(packs, saves);
        var fantasy = store.ListSettings().Single();
        var manifest = Path.Combine(example, "ambientazione.json");
        var original = File.ReadAllText(manifest);
        var invalid = JsonNode.Parse(original)!;
        invalid["startYear"] = 10000;
        File.WriteAllText(manifest, invalid.ToJsonString());
        Check(store.ListSettings().Count == 0, "anno iniziale gregoriano fuori intervallo escluso dal catalogo");
        File.WriteAllText(manifest, original);
        var cyber = Path.Combine(packs, "cyberpunk");
        const string world = "Ren è un pilota con un droide.";
        const string secret = "Il droide difettoso è la spia.";
        const string publicPort = "pubblica/darsena/porto.md";
        const string privateSecret = "privata/retroscena/segreti.md";
        const string port = "# Porto\n[Il mondo](../mondo.md#introduzione)";
        TestSetting.Create(cyber, "Città orbitale", "porto", "Ren", world);
        WritePackagePage(publicPort, port);
        WritePackagePage(privateSecret, secret + "\n[Il porto](../../pubblica/darsena/porto.md)");
        File.AppendAllText(PackagePage(cyber, "pubblica/indice.md"), "\n- [Porto](darsena/porto.md)\n");
        File.AppendAllText(PackagePage(cyber, "privata/indice.md"), "\n- [Segreti](retroscena/segreti.md)\n");
        File.WriteAllText(Path.Combine(cyber, "appunti-locali.md"), "Fuori dal manifesto.");
        CheckIncompatibleSettings(root);
        var export = Path.Combine(root, "ambientazioni-esportate");
        SettingDistribution.CopyPackages(packs, export);
        Check(Directory.GetDirectories(export).Length == 2 &&
            File.ReadAllText(PackagePage(Path.Combine(export, "cyberpunk"), privateSecret)).StartsWith(secret) &&
            File.ReadAllText(PackagePage(Path.Combine(export, "cyberpunk"), publicPort)) == port &&
            File.Exists(Path.Combine(export, "cyberpunk", "personaggio.md")) &&
            !File.Exists(Path.Combine(export, "cyberpunk", "appunti-locali.md")), "ambientazioni nella release");
        var orbital = store.ListSettings().Single(x => x.Id == "cyberpunk");
        WritePackagePage("pubblica/Registro.md", "Falso registro");
        RefuseInvalid(() => store.Create(orbital, null), "riservati al gioco");
        File.Delete(PackagePage(cyber, "pubblica/Registro.md"));
        WritePackagePage(ProtagonistWiki.Index, "# Profilo del pacchetto");
        RefuseInvalid(() => store.Create(orbital, null), "riservat");
        File.Delete(PackagePage(cyber, ProtagonistWiki.Index));
        Directory.Delete(Path.GetDirectoryName(PackagePage(cyber, ProtagonistWiki.Index))!);
        var campaigns = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => store.Create(fantasy, null))));
        var preset = File.ReadAllText(Path.Combine(shippedFantasy, "personaggio.md"));
        Check(preset.Contains("Iria del Guado") && campaigns.All(c =>
            c.CharacterName == "Iria del Guado" && c.Setting.DefaultCharacter == c.CharacterName &&
            File.ReadAllText(Path.Combine(c.Setting.Path, "personaggio.md")) == preset),
            "il profilo di Iria rimane disponibile scegliendo il personaggio pronto");
        Check(campaigns[0].CampaignId != campaigns[1].CampaignId && campaigns.All(c => c.CampaignId != Guid.Empty),
            "identità indipendenti anche a parità di personaggio e ambientazione");
        Check(CampaignWiki.Inspect(campaigns[0].Wiki).Count == 0, "wiki fantasy raggiungibile senza collegamenti interrotti");
        Check(campaigns.Select(x => x.Number).Order().SequenceEqual([1, 2]), "numerazione concorrente");
        var personal = store.Create(orbital, null);
        var sibling = store.Create(orbital, null);
        Check(personal.Number == 1 && personal.CharacterName == "Ren", "numerazione per ambientazione");
        var seed = personal.Wiki;
        var character = store.LoadView(personal.Path).CharacterSections;
        Check(character.Count == 10 && character.All(section => !section.HasContent && section.Title.Length > 0 &&
            seed[section.Path] == section.Markdown && ProtagonistWiki.IsProtected(section.Path)) &&
            ProtagonistWiki.IsProtected(ProtagonistWiki.Index) && seed["pubblica/indice.md"].Contains("protagonista/indice.md"),
            "indice e dieci sezioni iniziali protette del protagonista");
        Check(seed["pubblica/mondo.md"].Contains(world) && seed[publicPort] == port &&
            seed[privateSecret].StartsWith(secret) && seed["pubblica/indice.md"].Contains("darsena/porto.md") &&
            seed["privata/indice.md"].Contains("retroscena/segreti.md") &&
            campaigns.All(campaign => campaign.Wiki.ContainsKey("pubblica/avventura/impegni.md")),
            "pagine importate ricorsivamente e indici dell’ambientazione estesi");
        Check(!CampaignWiki.Inspect(seed).Any(), "link relativi tra pagine annidate e dalla wiki privata a quella pubblica");
        Check(seed["pubblica/registro.md"] != seed["privata/registro.md"] &&
            seed["pubblica/indice.md"].Contains("(registro.md)") && seed["privata/indice.md"].Contains("(registro.md)"),
            "registri distinti collegati ai rispettivi indici");
        var publicView = Path.Combine(root, "vista-wiki-pubblica");
        CampaignWiki.Write(publicView, seed, publicOnly: true);
        Check(File.Exists(Path.Combine(publicView, "pubblica", "indice.md")) &&
            !Directory.Exists(Path.Combine(publicView, "privata")), "indice e nomi dei file privati esclusi");
        WritePackagePage(publicPort, "# Porto riscritto nel pacchetto");
        Directory.Move(cyber, Path.Combine(root, "pacchetto-rimosso"));
        var load = new CampaignStore(packs, saves);
        Check(load.ListCampaigns().Count == 4 && load.ListSettings().Count == 1, "cataloghi indipendenti");
        Check(File.ReadAllText(PackagePage(personal.Setting.Path, publicPort)) == port &&
            File.ReadAllText(Path.Combine(personal.Setting.Path, "personaggio.md")) ==
                File.ReadAllText(Path.Combine(export, "cyberpunk", "personaggio.md")) &&
            !File.Exists(PackagePage(personal.Setting.Path, "pubblica/registro.md")),
            "copia indipendente del pacchetto originale");
        const string encounter = "pubblica/darsena/incontro.md";
        const string continuity = "privata/continuita-del-mondo.md";
        var changes = new Dictionary<string, string>(seed)
        {
            [publicPort] = port + "\n[Una banchina](banchina-mancante.md)",
            [encounter] = "# Un incontro\nAl turno 1, Ren incontra un amico.",
            [continuity] = "# Continuità del mondo\nUna decisione ancora segreta."
        };
        changes.Remove(privateSecret);
        var scene = new SceneState("porto", "Porto", 3, "Marzo", 2401, "08:00", 18, "Sereno");
        var pages = CampaignWiki.RecordChanges(seed, changes, 1, scene, AgentRole.GameMaster);
        var secondTurn = new Dictionary<string, string>(pages) { [publicPort] = port + "\nUna banchina deserta." };
        pages = CampaignWiki.RecordChanges(pages, secondTurn, 2, scene, AgentRole.GameMaster);
        var publicRegister = pages["pubblica/registro.md"];
        var privateRegister = pages["privata/registro.md"];
        Check(publicRegister.Contains("Turno 1 · 3 Marzo 2401 · Game Master") && publicRegister.Contains("Turno 2") &&
            publicRegister.Contains($"Creata: `{encounter}`") && publicRegister.Contains($"Modificata: `{publicPort}`") &&
            !publicRegister.Contains(privateSecret) && privateRegister.Contains($"Eliminata: `{privateSecret}`") &&
            privateRegister.Contains($"Modificata: `{continuity}`") && !privateRegister.Contains(encounter) &&
            !privateRegister.Contains("Turno 2"), "registri separati per visibilità e turno");
        var tampered = new Dictionary<string, string>(pages) { ["pubblica/registro.md"] = "Registro manomesso." };
        RefuseInvalid(() => CampaignWiki.RecordChanges(pages, tampered, 3, scene, AgentRole.GameMaster),
            "registri della wiki");
        tampered = new Dictionary<string, string>(pages);
        tampered.Remove("privata/registro.md");
        RefuseInvalid(() => CampaignWiki.RecordChanges(pages, tampered, 3, scene, AgentRole.GameMaster),
            "registri della wiki");
        var anomalies = CampaignWiki.Inspect(pages);
        Check(anomalies.Any(message => message.Contains("Pagina orfana") && message.Contains(encounter)) &&
            anomalies.Any(message => message.Contains("Collegamento interrotto") && message.Contains(privateSecret)),
            "orfani e collegamenti interrotti segnalati");
        var updated = load.Save(personal with { Journal = "Osservato il porto.", Wiki = pages });
        var restored = load.Read(personal.Path);
        var statePath = Path.Combine(personal.Path, "stato");
        var metadata = JsonNode.Parse(File.ReadAllText(Path.Combine(statePath, "campagna.json")))!.AsObject();
        Check(Directory.EnumerateDirectories(personal.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal)
                .SequenceEqual(["ambientazione", "stato"]) &&
            Directory.EnumerateFileSystemEntries(statePath).Select(Path.GetFileName).Order(StringComparer.Ordinal)
                .SequenceEqual(["campagna.json", "storico.json", "trame", "wiki"]) &&
            !File.Exists(Path.Combine(personal.Path, "campagna.json")) && !File.Exists(Path.Combine(personal.Path, "storico.json")) &&
            metadata["revision"]!.GetValue<int>() == updated.Revision &&
            !metadata.ContainsKey("formatVersion") && !metadata.ContainsKey("folder") &&
            !metadata.ContainsKey("path") && !metadata.ContainsKey("plots") && !metadata.ContainsKey("history") &&
            !metadata["setting"]!.AsObject().ContainsKey("path"), "layout stabile e metadati portatili");
        Check(restored.Wiki.OrderBy(p => p.Key).SequenceEqual(pages.OrderBy(p => p.Key)),
            "contenuto wiki della revisione riaperta");
        Check(restored.Revision == personal.Revision + 1 && load.Read(sibling.Path).Wiki[publicPort] == port &&
            File.ReadAllText(PackagePage(personal.Setting.Path, publicPort)) == port &&
            File.Exists(PackagePage(personal.Setting.Path, privateSecret)),
            "modifiche ai turni isolate dalla copia del pacchetto e dalle altre campagne");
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
        foreach (var target in new[] { "../../privata/indice.md", "../../%70rivata/indice.md" })
        {
            invalidWiki = new Dictionary<string, string>(pages) { [publicPort] = $"[Riservato]({target})" };
            RefuseInvalid(() => load.Save(updated with { Wiki = invalidWiki }), "verso la wiki privata");
        }
        invalidWiki = new Dictionary<string, string>(pages) { [publicPort] = "[Uscita](../../../personaggio.md)" };
        RefuseInvalid(() => CampaignWiki.ValidatePage(publicPort, "[Nota][id]\n\n[id]:\n  ../../privata/indice.md"), "verso la wiki privata");
        RefuseInvalid(() => CampaignWiki.ValidatePage(publicPort, "<a href='porto.md' src='../../privata/indice.md'>"), "verso la wiki privata");
        RefuseInvalid(() => load.Save(updated with { Wiki = invalidWiki }), "esterno alla wiki");
        invalidWiki = new Dictionary<string, string>(pages);
        invalidWiki.Remove("privata/indice.md");
        RefuseInvalid(() => load.Save(updated with { Wiki = invalidWiki }), "conservare i propri indici");
        Check(load.Read(personal.Path).Wiki.OrderBy(p => p.Key).SequenceEqual(pages.OrderBy(p => p.Key)),
            "wiki e stato precedenti dopo un aggiornamento invalido");
        using (var cancellation = new CancellationTokenSource())
        {
            var interrupted = new CancelAfterPages(new Dictionary<string, string>(pages), cancellation);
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
        Check(next.Path == Path.Combine(saves, fantasy.Id, "campagna_3") && load.ListCampaigns().Count == 5,
            "numerazione dopo la riapertura del catalogo");

        var nextFolder = Path.Combine(next.Path, "stato");
        var nextWiki = Path.Combine(nextFolder, "wiki");
        var badPage = Path.Combine(nextWiki, "pubblica", "esempio.md");
        File.WriteAllBytes(badPage, [0xff, 0x00, 0xf0]);
        try { load.Read(next.Path); throw new Exception("Pagina binaria accettata."); }
        catch (InvalidDataException) { }
        File.Delete(badPage);
        if (OperatingSystem.IsWindows())
        {
            Check(CreateHardLink(badPage, Path.Combine(nextFolder, "campagna.json"), IntPtr.Zero),
                "creazione collegamento fisico nella partita sintetica");
            try { load.Read(next.Path); throw new Exception("Pagina collegata allo stato accettata."); }
            catch (InvalidDataException) { }
            File.Delete(badPage);
        }
        Directory.Move(nextWiki, Path.Combine(root, "wiki-di-prova"));
        RefuseInvalid(() => load.Read(next.Path), "La wiki manca da questo salvataggio");
        Check(!Directory.Exists(nextWiki) && File.Exists(Path.Combine(nextFolder, "campagna.json")),
            "partita incompleta conservata senza modifiche");
        CheckStateRecovery(Path.Combine(root, "recupero"), packs, fantasy);
        await CheckDeletionAsync(Path.Combine(root, "eliminazione"), packs, fantasy);

        void WritePackagePage(string page, string content)
        {
            var path = PackagePage(cyber, page);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
    }

    private static void CheckIncompatibleSettings(string root)
    {
        var catalog = Path.Combine(root, "ambientazioni-incompatibili");
        var legacy = Path.Combine(catalog, "legacy");
        TestSetting.Create(legacy, "Vecchio mondo", "porto", "Ren", "Una vecchia ambientazione.");
        var manifest = Path.Combine(legacy, "ambientazione.json");
        string current = File.ReadAllText(manifest);
        var store = new CampaignStore(catalog, Path.Combine(root, "partite-incompatibili"));
        var info = store.ListSettings().Single();
        foreach (int? version in new int?[] { null, 1, 2 })
        {
            var old = JsonNode.Parse(current)!;
            if (version is int number)
                old["formatVersion"] = number;
            else
                old.AsObject().Remove("formatVersion");
            old["publicDocuments"] = new JsonArray(JsonValue.Create("lore.md"));
            old["privateDocuments"] = new JsonArray(JsonValue.Create("segreti.md"));
            string content = old.ToJsonString();
            File.WriteAllText(manifest, content);
            List<string> errors = [];
            Check(store.ListSettings(errors.Add).Count == 0 &&
                errors.Single().Contains("Formato di ambientazione incompatibile"), "diagnostica per ambientazioni legacy");
            RefuseInvalid(() => store.Create(info, null), "Formato di ambientazione incompatibile");
            Check(File.ReadAllText(manifest) == content && !Directory.Exists(Path.Combine(root, "partite-incompatibili")),
                "rifiuto del formato precedente senza modifiche o nuove campagne");
        }

        File.WriteAllText(manifest, current);
        var index = PackagePage(legacy, "pubblica/indice.md");
        string original = File.ReadAllText(index);
        File.WriteAllText(index, original + "\n[Segreti](../privata/indice.md)");
        RefuseInvalid(() => store.Create(info, null), "verso la wiki privata");
        File.Delete(index);
        RefuseInvalid(() => store.Create(info, null), "conservare i propri indici");
    }

    private static void CheckStateRecovery(string root, string packs, SettingInfo setting)
    {
        var store = new CampaignStore(packs, root);
        var campaign = store.Create(setting, null);
        var state = Path.Combine(campaign.Path, "stato");
        var previous = Path.Combine(campaign.Path, ".stato-precedente");
        var next = Path.Combine(campaign.Path, ".stato-nuovo");
        Directory.CreateDirectory(next);
        File.WriteAllText(Path.Combine(next, "storico.json"), "Scrittura non completata");
        Check(store.Read(campaign.Path).Revision == campaign.Revision && !Directory.Exists(next),
            "lo stato pubblicato ha precedenza su una scrittura incompleta");

        Directory.Move(state, previous);
        Directory.CreateDirectory(next);
        string stagedMetadata = Path.Combine(next, "campagna.json");
        var staged = JsonNode.Parse(File.ReadAllText(Path.Combine(previous, "campagna.json")))!;
        staged["revision"] = campaign.Revision + 1;
        staged["journal"] = "Scrittura non pubblicata";
        File.WriteAllText(stagedMetadata, staged.ToJsonString());
        var catalog = new CampaignStore(packs, root);
        Check(catalog.ListCampaigns().Single().Path == campaign.Path &&
            catalog.Read(campaign.Path).Journal == campaign.Journal && Directory.Exists(state) &&
            !Directory.Exists(previous) && !Directory.Exists(next),
            "il catalogo ripristina lo stato precedente dopo un’interruzione della pubblicazione");

        Directory.Move(state, previous);
        var previousHistory = Path.Combine(previous, "storico.json");
        var history = File.ReadAllBytes(previousHistory);
        File.WriteAllText(previousHistory, "{}");
        RefuseInvalid(() => catalog.Read(campaign.Path), "Storico della campagna non valido");
        Check(catalog.ListCampaigns().Count == 0 && !Directory.Exists(state) &&
            File.Exists(previousHistory), "una copia di ripristino incompleta resta intatta");
        File.WriteAllBytes(previousHistory, history);
        Check(catalog.Read(campaign.Path).Revision == campaign.Revision, "ripresa dopo la correzione della copia");

        var committed = store.Save(campaign with { Journal = "Turno pubblicato" });
        Directory.CreateDirectory(previous);
        File.WriteAllText(Path.Combine(previous, "storico.json"), "Pulizia non completata");
        Check(catalog.Read(campaign.Path).Journal == committed.Journal && !Directory.Exists(previous),
            "una pubblicazione riuscita rimane valida con una copia precedente residua");

        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(next);
            var linkedHistory = Path.Combine(next, "storico.json");
            var liveHistory = Path.Combine(state, "storico.json");
            Check(CreateHardLink(linkedHistory, liveHistory, IntPtr.Zero), "collegamento fisico nella cartella temporanea");
            try
            {
                RefuseInvalid(() => catalog.Read(campaign.Path), "Collegamento fisico non ammesso");
                Check(File.Exists(linkedHistory) && File.Exists(liveHistory),
                    "il recupero conserva i file quando trova un collegamento fisico");
            }
            finally { File.Delete(linkedHistory); }
            Check(catalog.Read(campaign.Path).Revision == committed.Revision && !Directory.Exists(next),
                "lo stato resta leggibile dopo aver eliminato il collegamento fisico");

            CheckDeferredRecovery(store, catalog, committed);
        }
    }

    private static void CheckDeferredRecovery(CampaignStore store, CampaignStore catalog, CampaignData original)
    {
        var root = original.Path;
        var state = Path.Combine(root, "stato");
        var previous = Path.Combine(root, ".stato-precedente");
        var next = Path.Combine(root, ".stato-nuovo");
        var deferred = Path.Combine(root, ".stato-confermato");
        var backup = Path.Combine(root, ".stato-confermato-precedente");
        CampaignData latest;
        using (File.Open(Path.Combine(state, "wiki", "pubblica", "indice.md"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var saved = store.Save(original with { Journal = "Salvato con editor aperto" });
            Directory.Move(deferred, backup);
            Directory.CreateDirectory(next);
            File.WriteAllText(Path.Combine(next, "campagna.json"), "Scrittura interrotta");
            Check(catalog.Read(root).Journal == saved.Journal && Directory.Exists(deferred) &&
                !Directory.Exists(backup) && !Directory.Exists(next), "recupero durante la sostituzione dello stato confermato");
            try { store.Save(original); throw new Exception("Revisione superata accettata con editor aperto."); }
            catch (InvalidOperationException) { }
            latest = store.Save(saved with { Journal = "Secondo aggiornamento" });
            var metadata = Path.Combine(deferred, "campagna.json");
            var json = File.ReadAllText(metadata);
            var foreign = JsonNode.Parse(json)!;
            foreign["campaignId"] = Guid.NewGuid();
            File.WriteAllText(metadata, foreign.ToJsonString());
            RefuseInvalid(() => catalog.Read(root), "non corrisponde alla campagna");
            Check(Directory.Exists(deferred) && Directory.Exists(state), "copie discordanti conservate");
            File.WriteAllText(metadata, json);
        }

        // Interruption after moving the stale state aside, before promoting the latest one.
        Directory.Move(state, previous);
        Check(catalog.Read(root).Journal == latest.Journal && store.Read(root).Revision == latest.Revision &&
            Directory.Exists(state) && !Directory.EnumerateDirectories(root, ".stato-*").Any(),
            "riallineamento interrotto e ripreso senza tornare a una revisione precedente");
    }

    private static string PackagePage(string package, string page) => Path.Combine(package, "wiki", page);

    private static void RefuseInvalid(Action operation, string message)
    {
        try { operation(); }
        catch (InvalidDataException error) when (error.Message.Contains(message, StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException($"Operazione non valida accettata: {message}.");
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
        using (File.Open(Path.Combine(second.Path, "stato", "campagna.json"), FileMode.Open, FileAccess.Read, FileShare.None))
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
            Check(File.Exists(Path.Combine(outside.Path, "stato", "campagna.json")), "destinazione del collegamento intatta");
        }
    }

    private static void Check(bool success, string label)
    {
        if (!success) throw new InvalidOperationException("Verifica archivio: " + label);
    }

    // Cancel during staging, before publication.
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
