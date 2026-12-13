using VerbaFabula.Agents;
using VerbaFabula.Core;

if (CatalogChecks.TryRunFake(args)) return;
if (await SwitchingChecks.TryRunFakeAsync(args)) return;
if (await ProviderChecks.TryRunFakeAsync(args)) return;
var repo = new DirectoryInfo(AppContext.BaseDirectory);
while (repo is not null && !File.Exists(Path.Combine(repo.FullName, "VerbaFabula.slnx"))) repo = repo.Parent;
if (repo is null) throw new InvalidOperationException("Progetto non trovato.");
var settings = Path.Combine(repo.FullName, "ambientazioni");
var scratch = Directory.CreateTempSubdirectory("verbafabula-checks-");
try
{
    if (args is ["--web"])
    {
        await WebChecks.RunAsync(scratch.FullName, settings);
    }
    else if (args is ["--benchmark-sync"])
    {
        SyncBenchmark.Run(scratch.FullName, settings);
    }
    else if (args is ["--live-opening", var openingProvider] && openingProvider is "Codex" or "Antigravity")
    {
        await LiveOpeningChecks.RunAsync(scratch.FullName, repo.FullName, Enum.Parse<CliProvider>(openingProvider));
    }
    else if (args.Contains("--live-opening"))
    {
        throw new ArgumentException("Indica il provider con --live-opening Codex oppure --live-opening Antigravity.");
    }
    else if (args is ["--live-permissions", var permissionsProvider] && permissionsProvider is "Codex" or "Antigravity")
    {
        await LivePermissionChecks.RunAsync(scratch.FullName, repo.FullName, Enum.Parse<CliProvider>(permissionsProvider));
    }
    else if (args.Contains("--live-permissions"))
    {
        throw new ArgumentException("Indica il provider con --live-permissions Codex oppure --live-permissions Antigravity.");
    }
    else if (args is ["--live-advisor", var provider] && provider is "Codex" or "Antigravity")
    {
        await LiveAdvisorChecks.RunAsync(scratch.FullName, repo.FullName, Enum.Parse<CliProvider>(provider));
    }
    else if (args.Contains("--live-advisor"))
    {
        throw new ArgumentException("Indica il provider con --live-advisor Codex oppure --live-advisor Antigravity.");
    }
    else if (args.Contains("--live-character"))
    {
        await LiveCharacterChecks.RunAsync(scratch.FullName, repo.FullName);
    }
    else if (args.Contains("--live-variety"))
    {
        await VarietyChecks.RunAsync(scratch.FullName, repo.FullName);
    }
    else if (args.Contains("--live-antigravity"))
    {
        await SwitchingChecks.CheckLiveAsync(scratch.FullName, repo.FullName);
    }
    else if (args.Contains("--live-wiki"))
    {
        await LongCampaignChecks.RunAsync(scratch.FullName, settings, LiveAgents.Create(scratch.FullName, repo.FullName));
    }
    else if (args.Contains("--live"))
    {
        // Live verification uses only public synthetic input, independent of installed worlds and user saves.
        var fixture = Path.Combine(scratch.FullName, "demo", "esempio");
        TestSetting.Create(fixture, "Prova pubblica", "isola", "Ada", """
            Esempio narrativo pubblico per il collaudo. Ada ha una borsa e una moneta. Parte la mattina al banco dei libri di un'isola immaginaria.
            La bibliotecaria Lia cerca un aiutante per ritrovare un volume preso in prestito. Una seconda occasione riguarda l'allestimento
            della sala di lettura. Usa queste opportunità per le trame locali. Un festival del libro può diventare l'arco lungo.
            """);
        var syntheticSettings = Path.GetDirectoryName(fixture)!;
        var syntheticSaves = Path.Combine(scratch.FullName, "partite-demo");
        var store = new CampaignStore(syntheticSettings, syntheticSaves);
        var runner = LiveAgents.Create(scratch.FullName, repo.FullName);
        var engine = new GameEngine(store, runner);
        var game = await engine.CreateAsync(store.ListSettings().Single(), null, default);
        if (game.NeedsPreparation) throw new InvalidOperationException(game.Notice);
        Console.WriteLine($"Apertura: {game.Info.CharacterName}, {game.LocationName}, turno {game.Turn}.");
        var advice = await engine.AdviseAsync(game.Info.Path, "Chi potrei incontrare in biblioteca?", default);
        if (advice.Turn != game.Turn || advice.AdvisorChat.Count != 2) throw new InvalidDataException("Consulenza non registrata.");
        string[] actions = [
            "Chiedo alla bibliotecaria Lia se serve aiuto per recuperare un libro. Ascolto la risposta.",
            "Mi offro di recuperare il volume. Chiedo a chi è stato prestato e dove posso trovarlo.",
            "Mi presento in sala di lettura e chiedo a chi allestisce il festival di raccontarmi cosa posso fare."
        ];
        foreach (var action in actions)
        {
            game = await engine.ActAsync(game.Info.Path, action, default);
            if (game.NeedsPreparation) throw new InvalidOperationException(game.Notice);
            if (store.Read(game.Info.Path).FollowedPlots.Count > 0) break;
        }
        var reopened = new CampaignStore(syntheticSettings, syntheticSaves);
        var loaded = reopened.LoadView(reopened.ListCampaigns().Single().Path);
        if (loaded.Turn != game.Turn || loaded.Journal != game.Journal || reopened.Read(loaded.Info.Path).FollowedPlots.Count == 0)
            throw new InvalidDataException("Scoperta o ripresa della missione non confermata.");
        Console.WriteLine($"OK Codex reale: consiglio, scoperta e ripresa al turno {loaded.Turn}.");
    }
    else
    {
        await ThemeChecks.RunAsync(repo.FullName);
        DocumentationChecks.Run(repo.FullName);
        await DiagnosticsChecks.RunAsync();
        LivePermissionChecks.RunOffline(scratch.FullName);
        await CatalogChecks.RunAsync();
        PreferencesChecks.Run(scratch.FullName, repo.FullName);
        CliDiscoveryChecks.Run(scratch.FullName, repo.FullName);
        FileContentChecks.Run(scratch.FullName);
        await StoreChecks.RunAsync(scratch.FullName, settings);
        WorkspaceChecks.Run(scratch.FullName, settings);
        IncrementalChecks.Run(scratch.FullName, settings);
        await NotesAutosaveChecks.RunAsync();
        await GameSessionChecks.RunAsync(scratch.FullName, settings);
        await SessionNotesChecks.RunAsync(scratch.FullName, settings);
        await WebChecks.RunAsync(scratch.FullName, settings);
        await EngineChecks.RunAsync(scratch.FullName, settings);
        await LongCampaignChecks.RunAsync(scratch.FullName, settings);
        await ProviderChecks.RunAsync(scratch.FullName);
        await SwitchingChecks.RunAsync(scratch.FullName, repo.FullName);
        Console.WriteLine("OK stato e recupero, premesse, scheda wiki, Curatore, 100 turni, note, segreti e strumenti nativi.");
    }
}
finally { scratch.Delete(recursive: true); }
