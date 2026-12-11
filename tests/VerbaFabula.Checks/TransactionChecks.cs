using System.Text.Json.Nodes;
using VerbaFabula.Core;

internal static class TransactionChecks
{
    private const string Page = "pubblica/appunti/controllo.md";
    private sealed class Interrupted : Exception;

    internal static void Run(string root, string packs, SettingInfo setting)
    {
        var store = new CampaignStore(packs, root);
        var catalog = new CampaignStore(packs, root);
        var data = store.Create(setting, null);
        var path = data.Path;
        var transaction = Path.Combine(path, ".transazione");
        var manifest = Path.Combine(transaction, "confermata.json");
        var payloads = Path.Combine(transaction, "dati");
        var metadata = Path.Combine(path, "stato", "campagna.json");
        var page = Path.Combine(path, "stato", "wiki", Page);
        var plot = new Plot("prova", "Viaggio", "arc", data.LocationId, "active", "Indizio");

        CampaignData Edit(string text) => data with
        {
            Wiki = new Dictionary<string, string>(data.Wiki) { [Page] = text },
            Plots = [plot with { Notes = text }], Journal = text
        };

        foreach (var stage in new[] { "after-staging", "before-confirm", "after-confirm",
                     "applied:wiki/" + Page, "applied:trame/trama_prova.json", "applied:campagna.json", "before-cleanup" })
        {
            var draft = Edit(stage);
            Interrupt(stage, () => store.Save(draft));
            var confirmed = stage is not ("after-staging" or "before-confirm");
            var expected = confirmed ? draft : data;
            var recovered = catalog.Read(path);
            Check(recovered.Revision == data.Revision + (confirmed ? 1 : 0) &&
                recovered.Journal == expected.Journal && recovered.Plots.SequenceEqual(expected.Plots) &&
                recovered.Wiki.GetValueOrDefault(Page) == expected.Wiki.GetValueOrDefault(Page) &&
                store.Read(path).Revision == recovered.Revision && !Directory.Exists(transaction),
                "recupero senza revisioni parziali dopo " + stage);
            data = recovered;
        }

        // Orphans can survive an abrupt process exit before the first manifest rename.
        Directory.CreateDirectory(payloads);
        File.WriteAllText(Path.Combine(payloads, Guid.NewGuid().ToString("N")), "incompleto");
        Check(catalog.Read(path).Revision == data.Revision && !Directory.Exists(transaction),
            "rimozione dei soli dati non confermati");

        using (var cancel = new CancellationTokenSource())
        {
            At("before-confirm", cancel.Cancel, () =>
                Expect<OperationCanceledException>(() => store.Save(Edit("annullato"), cancel.Token)));
            Check(catalog.Read(path).Revision == data.Revision && !Directory.Exists(transaction),
                "annullamento prima della conferma");
        }
        using (var cancel = new CancellationTokenSource())
        {
            At("after-confirm", cancel.Cancel, () => data = store.Save(Edit("salvato"), cancel.Token));
            Check(cancel.IsCancellationRequested && catalog.Read(path).Journal == "salvato",
                "annullamento tardivo senza perdita della revisione");
        }

        At("before-confirm", () => throw new IOException("Disco pieno", unchecked((int)0x80070070)),
            () => Expect<IOException>(() => store.Save(Edit("nessuno spazio"))));
        Check(catalog.Read(path).Revision == data.Revision && !Directory.Exists(transaction),
            "errore di spazio prima della conferma senza effetti");

        var previous = File.ReadAllText(page);
        File.WriteAllText(page, "versione esterna");
        Expect<InvalidDataException>(() => store.Save(Edit("versione del gioco")));
        Check(File.ReadAllText(page) == "versione esterna" && !Directory.Exists(transaction),
            "modifica esterna tra la lettura e il salvataggio conservata");
        File.WriteAllText(page, previous);
        At("before-confirm", () => File.WriteAllText(page, "altra modifica"),
            () => Expect<InvalidDataException>(() => store.Save(Edit("conflitto prima della conferma"))));
        Check(File.ReadAllText(page) == "altra modifica", "conflitto durante la preparazione");
        File.WriteAllText(page, previous);

        var originalMetadata = File.ReadAllText(metadata);
        Expect<InvalidDataException>(() => store.Save(data with { Setting = data.Setting with { Title = "" } }));
        Check(File.ReadAllText(metadata) == originalMetadata && !Directory.Exists(transaction),
            "metadati non ricaricabili rifiutati prima della conferma");
        var foreign = Path.Combine(payloads, Guid.NewGuid().ToString("N"));
        At("before-confirm", () =>
        {
            File.WriteAllText(foreign, "dati esterni");
            File.WriteAllText(manifest, "{}");
        }, () => Expect<InvalidDataException>(() => store.Save(Edit("salvataggio concorrente"))));
        Check(File.ReadAllText(foreign) == "dati esterni" && File.ReadAllText(manifest) == "{}",
            "il tentativo fallito non elimina i dati di un’altra transazione");
        File.Delete(manifest);
        Check(catalog.Read(path).Revision == data.Revision && !Directory.Exists(transaction),
            "ripresa dopo rimozione del manifesto di prova");

        Interrupt("after-confirm", () => store.Save(Edit("ultima versione")));
        var json = File.ReadAllText(manifest);
        foreach (var corrupt in new Action<JsonNode>[]
        {
            j => j["campaignId"] = Guid.NewGuid(),
            j => j["revision"] = data.Revision,
            j => j["operations"]![0]!["path"] = "../workspace.txt",
            j => j["operations"]![0]!["payload"] = "../campagna.json"
        })
        {
            var bad = JsonNode.Parse(json)!;
            corrupt(bad);
            File.WriteAllText(manifest, bad.ToJsonString());
            Expect<InvalidDataException>(() => catalog.Read(path));
            Check(File.ReadAllText(metadata) == originalMetadata && File.ReadAllText(page) == previous &&
                File.Exists(manifest), "registro estraneo o non valido conservato senza applicazioni parziali");
        }
        File.WriteAllText(manifest, "{");
        List<string> errors = [];
        Check(catalog.ListCampaigns(errors.Add).Count == 0 && errors.Count == 1 &&
            errors[0].Contains("transazione", StringComparison.OrdinalIgnoreCase), "registro danneggiato segnalato nel catalogo");
        File.WriteAllText(manifest, json);
        var payload = Directory.EnumerateFiles(payloads).First();
        var bytes = File.ReadAllBytes(payload);
        File.WriteAllText(payload, "contenuto alterato");
        Expect<InvalidDataException>(() => catalog.Read(path));
        File.Delete(payload);
        Expect<InvalidDataException>(() => catalog.Read(path));
        File.WriteAllBytes(payload, bytes);
        File.WriteAllText(page, "esterno dopo la conferma");
        Expect<InvalidDataException>(() => catalog.Read(path));
        Check(File.ReadAllText(page) == "esterno dopo la conferma" &&
            File.ReadAllText(metadata) == originalMetadata && File.ReadAllText(manifest) == json,
            "il conflitto conserva entrambe le versioni e impedisce un recupero parziale");
        File.WriteAllText(page, previous);
        data = catalog.Read(path);
        Check(data.Wiki[Page] == "ultima versione" && !Directory.Exists(transaction),
            "ripresa dopo la risoluzione del conflitto");

        string missing = "";
        At("after-confirm", () =>
        {
            missing = Directory.GetFiles(payloads).Single(file => File.ReadAllText(file) == "contenuto mancante");
            File.Delete(missing);
        }, () => Expect<InvalidDataException>(() => store.Save(Edit("contenuto mancante"))));
        Check(File.Exists(manifest) && File.ReadAllText(page) == "ultima versione",
            "un contenuto perduto non viene scambiato per una destinazione occupata");
        File.WriteAllText(missing, "contenuto mancante");
        data = catalog.Read(path);
        Check(data.Wiki[Page] == "contenuto mancante", "ripresa dopo il ripristino del contenuto");

        if (!OperatingSystem.IsWindows()) return;
        using (File.Open(page, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            Expect<IOException>(() => store.Save(Edit("scrittura concorrente")));
        Check(store.Read(path).Revision == data.Revision && !Directory.Exists(transaction),
            "una scrittura esterna incompatibile impedisce la conferma");
        using (File.Open(page, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var stale = data;
            data = store.Save(Edit("prima versione bloccata"));
            data = catalog.Save(Edit("seconda versione bloccata"));
            Expect<InvalidOperationException>(() => store.Save(stale));
            var pending = Directory.GetFiles(payloads).Single();
            Check(File.ReadAllText(pending) == data.Wiki[Page] && File.ReadAllText(page) == "contenuto mancante" &&
                catalog.Read(path).Wiki[Page] == data.Wiki[Page] && catalog.ListCampaigns().Single() == CampaignStore.View(data).Info,
                "una sola versione in attesa e tutti i file liberi aggiornati");
            Interrupt("before-confirm", () => store.Save(Edit("interruzione")));
            Check(File.Exists(pending) && catalog.Read(path).Wiki[Page] == data.Wiki[Page],
                "il tentativo fallito conserva la transazione precedente");
            var removed = new Dictionary<string, string>(data.Wiki);
            removed.Remove(Page);
            data = store.Save(data with { Wiki = removed });
            Check(!catalog.Read(path).Wiki.ContainsKey(Page) && File.Exists(page) &&
                File.Exists(manifest) && !File.Exists(pending), "eliminazione logica di una pagina bloccata");
        }
        Check(catalog.Read(path).Revision == data.Revision && !File.Exists(page) && !Directory.Exists(transaction),
            "eliminazione applicata alla chiusura dell’editor");

        using (File.Open(metadata, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            data = store.Save(Edit("metadati bloccati"));
            data = catalog.Save(Edit("metadati ancora bloccati"));
            Check(File.ReadAllText(page) == data.Journal && store.Read(path).Revision == data.Revision &&
                store.ListCampaigns().Single() == CampaignStore.View(data).Info, "metadati aggiornati nella vista logica");
        }
        Check(store.Read(path).Revision == data.Revision && !Directory.Exists(transaction), "metadati riallineati");
        CheckParallelPublication(store, catalog, data);
    }

    private static void CheckParallelPublication(CampaignStore store, CampaignStore catalog, CampaignData data)
    {
        var state = Path.Combine(data.Path, "stato");
        var transaction = Path.Combine(data.Path, ".transazione");
        var names = Enumerable.Range(0, 32).Select(i => $"pubblica/serie/{i}.md").ToArray();
        string FileFor(int i) => Path.Combine(state, "wiki", names[i]);
        var original = new Dictionary<string, string>(data.Wiki);
        foreach (var name in names) original.Add(name, "prima");
        data = store.Save(data with { Wiki = original });
        var changed = new Dictionary<string, string>(original);
        for (int i = 0; i < names.Length; i++)
        {
            if (i % 2 == 0) changed[names[i]] = "dopo";
            else changed.Remove(names[i]);
        }

        // Interrupt a worker. No metadata can advance before all other workers join.
        var metadata = Path.Combine(state, "campagna.json");
        var before = File.ReadAllText(metadata);
        using (File.Open(FileFor(0), FileMode.Open, FileAccess.Read, FileShare.Read))
        using (File.Open(FileFor(1), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Interrupt("applied:wiki/" + names[8], () => store.Save(data with { Wiki = changed }));
            Check(File.ReadAllText(metadata) == before, "metadati invariati dopo un’interruzione fra più scritture");
            var recovered = catalog.Read(data.Path);
            Check(recovered.Revision == data.Revision + 1 && recovered.Wiki.Count == changed.Count &&
                changed.All(p => recovered.Wiki[p.Key] == p.Value), "recupero di una pubblicazione parallela");
            Check(File.ReadAllText(FileFor(0)) == "prima" && File.Exists(FileFor(1)) &&
                Enumerable.Range(2, names.Length - 2).All(i =>
                    i % 2 == 0 ? File.ReadAllText(FileFor(i)) == "dopo" : !File.Exists(FileFor(i))) &&
                JsonNode.Parse(File.ReadAllText(Path.Combine(transaction, "confermata.json")))!["operations"]!.AsArray().Count == 2,
                "solo le due operazioni bloccate restano nel registro");
        }
        Check(store.Read(data.Path).Revision == data.Revision + 1 && File.ReadAllText(FileFor(0)) == "dopo" &&
            !File.Exists(FileFor(1)) && !Directory.Exists(transaction), "pulizia dopo il recupero parallelo");
    }

    private static void Interrupt(string stage, Action save) =>
        At(stage, () => throw new Interrupted(), () => Expect<Interrupted>(save));

    private static void At(string stage, Action inject, Action save)
    {
        CampaignFileSync.StateCheckpoint.Value = name => { if (name == stage) inject(); };
        try { save(); }
        finally { CampaignFileSync.StateCheckpoint.Value = null; }
    }

    private static void Expect<T>(Action operation) where T : Exception
    {
        try { operation(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Errore di transazione atteso: {typeof(T).Name}.");
    }

    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException("Verifica transazioni: " + message);
    }
}
