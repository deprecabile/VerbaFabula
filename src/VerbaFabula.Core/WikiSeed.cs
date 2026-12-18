namespace VerbaFabula.Core;

internal static class WikiSeed
{
    internal static IReadOnlyDictionary<string, string> Create(string snapshotPath, NarrativeTerms terms)
    {
        SettingPackage.RejectLink(snapshotPath);
        var pages = new Dictionary<string, string>(CampaignWiki.Read(Path.Combine(snapshotPath, "wiki")),
            StringComparer.Ordinal);
        const string adventureIndex = "pubblica/avventura/indice.md";
        const string privateIndex = "privata/indice.md";
        AddPage(adventureIndex, "adventure");
        AddPage("pubblica/avventura/impegni.md", "commitments");
        AddPage("pubblica/avventura/scoperte.md", "discoveries");
        AddPage("privata/continuita-del-mondo.md", "continuity");
        AddPage("privata/avvenimenti/indice.md", "events");
        AddPage("privata/relazioni/indice.md", "relationships");
        pages.Add(ProtagonistWiki.Index, $"# {terms["protagonist"]}\n");
        foreach (var topic in ProtagonistWiki.Topics)
        {
            pages.Add(topic.Path, topic.Heading(terms) + "\n");
            Link(ProtagonistWiki.Index, topic.Slug, topic.FileName);
        }
        pages.Add(CampaignWiki.PublicRegister, "# " + terms["publicRegister"]);
        pages.Add(CampaignWiki.PrivateRegister, "# " + terms["privateRegister"]);

        Link(ProtagonistWiki.PublicIndex, "adventure", "avventura/indice.md");
        Link(ProtagonistWiki.PublicIndex, "protagonist", "protagonista/indice.md");
        Link(ProtagonistWiki.PublicIndex, "publicRegister", "registro.md");
        Link(adventureIndex, "commitments", "impegni.md");
        Link(adventureIndex, "discoveries", "scoperte.md");
        Link(privateIndex, "continuity", "continuita-del-mondo.md");
        Link(privateIndex, "events", "avvenimenti/indice.md");
        Link(privateIndex, "relationships", "relazioni/indice.md");
        Link(privateIndex, "privateRegister", "registro.md");
        return pages.AsReadOnly();

        void AddPage(string path, string key) =>
            pages.TryAdd(path, $"# {terms[key]}\n\n{terms[key + "Body"]}\n");

        void Link(string page, string key, string relative)
        {
            if (!CampaignWiki.HasLink(page, pages[page], relative))
                pages[page] = pages[page].TrimEnd('\r', '\n') + $"\n\n- [{terms[key]}]({relative}) — {terms[key + "Summary"]}\n";
        }
    }
}
