[TestClass]
public sealed class OfflineTests : CheckFixture
{
    [TestMethod, TestCategory("Theme")]
    public Task ThemeAsync() => ThemeChecks.RunAsync(Repo);

    [TestMethod, TestCategory("Documentation")]
    public void Documentation() => DocumentationChecks.Run(Repo);

    [TestMethod, TestCategory("Diagnostics")]
    public Task DiagnosticsAsync() => DiagnosticsChecks.RunAsync();

    [TestMethod, TestCategory("Permissions")]
    public void Permissions() => LivePermissionChecks.RunOffline(Scratch);

    [TestMethod, TestCategory("Catalog")]
    public Task CatalogAsync() => CatalogChecks.RunAsync();

    [TestMethod, TestCategory("Preferences")]
    public void Preferences() => PreferencesChecks.Run(Scratch, Repo);

    [TestMethod, TestCategory("CliDiscovery")]
    public void CliDiscovery() => CliDiscoveryChecks.Run(Scratch, Repo);

    [TestMethod, TestCategory("FileContent")]
    public void FileContent() => FileContentChecks.Run(Scratch);

    [TestMethod, TestCategory("Store")]
    public Task StoreAsync() => StoreChecks.RunAsync(Scratch, Settings);

    [TestMethod, TestCategory("Workspace")]
    public void Workspace() => WorkspaceChecks.Run(Scratch, Settings);

    [TestMethod, TestCategory("Incremental")]
    public void Incremental() => IncrementalChecks.Run(Scratch, Settings);

    [TestMethod, TestCategory("NotesAutosave")]
    public Task NotesAutosaveAsync() => NotesAutosaveChecks.RunAsync();

    [TestMethod, TestCategory("GameSession")]
    public Task GameSessionAsync() => GameSessionChecks.RunAsync(Scratch, Settings);

    [TestMethod, TestCategory("SessionNotes")]
    public Task SessionNotesAsync() => SessionNotesChecks.RunAsync(Scratch, Settings);

    [TestMethod, TestCategory("Web")]
    public Task WebAsync() => WebChecks.RunAsync(Scratch, Settings);

    [TestMethod, TestCategory("LongCampaign")]
    public Task LongCampaignAsync() => LongCampaignChecks.RunAsync(Scratch, Settings);

    [TestMethod, TestCategory("Provider")]
    public Task ProviderAsync() => ProviderChecks.RunAsync(Scratch);

    [TestMethod, TestCategory("Provider")]
    public Task ClaudeCodeAsync() => ClaudeCodeChecks.RunAsync(Scratch);

    [TestMethod, TestCategory("Switching")]
    public Task SwitchingAsync() => SwitchingChecks.RunAsync(Scratch, Repo);
}
