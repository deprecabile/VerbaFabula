namespace VerbaFabula.Core;

internal static class WikiSeed
{
    internal static IReadOnlyDictionary<string, string> Create(string snapshotPath)
    {
        SettingPackage.RejectLink(snapshotPath);
        var pages = new Dictionary<string, string>(CampaignWiki.Read(Path.Combine(snapshotPath, "wiki")),
            StringComparer.Ordinal);
        AddPage("pubblica/avventura/indice.md", "Avventura",
            "Raccogli ciò che il protagonista ha appreso durante la campagna.");
        AddPage("pubblica/avventura/impegni.md", "Impegni",
            "Raccogli gli accordi e le questioni ancora aperte per il protagonista.");
        AddPage("pubblica/avventura/scoperte.md", "Scoperte",
            "Raccogli ciò che il protagonista ha scoperto durante la campagna.");
        AddPage("privata/continuita-del-mondo.md", "Continuità del mondo",
            "Conserva i fatti stabiliti dietro le quinte e le conseguenze da risolvere.");
        AddPage("privata/avvenimenti/indice.md", "Avvenimenti",
            "Collega gli avvenimenti che cambiano la situazione del mondo.");
        AddPage("privata/relazioni/indice.md", "Relazioni",
            "Collega le relazioni e i cambiamenti che occorre seguire.");
        pages.Add(ProtagonistWiki.Index, "# Protagonista\n");
        foreach (var topic in ProtagonistWiki.Topics)
        {
            pages.Add(topic.Path, topic.Heading + "\n");
            Link(ProtagonistWiki.Index, topic.Title, topic.FileName, topic.Description);
        }
        pages.TryAdd(CampaignWiki.PublicRegister, CampaignWiki.RegisterTitle(CampaignWiki.PublicRegister));
        pages.TryAdd(CampaignWiki.PrivateRegister, CampaignWiki.RegisterTitle(CampaignWiki.PrivateRegister));

        Link("pubblica/indice.md", "Avventura", "avventura/indice.md", "Impegni e scoperte del protagonista.");
        Link(ProtagonistWiki.PublicIndex, "Protagonista", "protagonista/indice.md", "Scheda e approfondimenti del protagonista.");
        Link("pubblica/indice.md", "Registro della wiki pubblica", "registro.md", "Modifiche alle pagine pubbliche per turno.");
        Link("pubblica/avventura/indice.md", "Impegni", "impegni.md", "Accordi, scadenze e questioni aperte.");
        Link("pubblica/avventura/indice.md", "Scoperte", "scoperte.md", "Fatti appresi nel corso del viaggio.");
        Link("privata/indice.md", "Continuità del mondo", "continuita-del-mondo.md", "Fatti stabiliti dietro le quinte.");
        Link("privata/indice.md", "Avvenimenti", "avvenimenti/indice.md", "Eventi fuori scena e loro conseguenze.");
        Link("privata/indice.md", "Relazioni", "relazioni/indice.md", "Rapporti tra persone e organizzazioni.");
        Link("privata/indice.md", "Registro della wiki privata", "registro.md", "Modifiche alle pagine riservate per turno.");
        return pages.AsReadOnly();

        void AddPage(string path, string title, string body) => pages.TryAdd(path, $"# {title}\n\n{body}\n");

        void Link(string page, string label, string relative, string summary)
        {
            if (!CampaignWiki.HasLink(page, pages[page], relative))
                pages[page] = pages[page].TrimEnd('\r', '\n') + $"\n\n- [{label}]({relative}) — {summary}\n";
        }
    }
}
