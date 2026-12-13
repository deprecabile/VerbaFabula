using VerbaFabula.Core;

namespace VerbaFabula.Application;

public sealed partial class GameSessionManager
{
    // Only the admitted command uses these handles. Keep the original catalog records
    // so the store can check identity and modification time again under its file lock.
    private IReadOnlyList<SettingInfo> settings = [];
    private Dictionary<Guid, CampaignInfo> saves = [];
    private IDisposable? campaignLock;
    private string? path;
    private Guid sessionId;

    public Task<CommandResult> RefreshCatalogAsync(long? expectedOperationId = null) =>
        Start(expectedOperationId, GameOperation.Refresh, "Lettura delle campagne…", s => s.InMenu, _ => Task.FromResult(Scan()));

    private CommandResult Scan()
    {
        List<string> warnings = [];
        bool failed = false;
        try { settings = store.ListSettings(warnings.Add); }
        catch (Exception ex)
        {
            settings = [];
            failed = true;
            warnings.Add($"Impossibile leggere le ambientazioni. {ex.Message}");
        }
        IReadOnlyList<CampaignInfo> campaigns;
        try { campaigns = store.ListCampaigns(warnings.Add); }
        catch (Exception ex)
        {
            campaigns = [];
            failed = true;
            warnings.Add($"Impossibile leggere le campagne salvate. {ex.Message}");
        }

        var previous = saves.ToDictionary(pair => pair.Value, pair => pair.Key);
        saves = campaigns.ToDictionary(c => previous.TryGetValue(c, out var id) ? id : Guid.NewGuid());
        var catalog = new GameCatalog(
            [.. settings.Select(s => new SettingEntry(s.Id, s.Title, s.Description, s.DefaultCharacter))],
            [.. saves.Select(pair =>
            {
                var c = pair.Value;
                return new CampaignEntry(pair.Key, c.SettingId, c.SettingTitle, c.Number, c.CharacterName, c.UpdatedAt);
            })]);
        lock (gate) Publish(state with { Catalog = catalog });
        return new(failed ? CommandOutcome.Failed : CommandOutcome.Completed,
            warnings.Count == 0 ? null : DisplayMessage(string.Join(Environment.NewLine, warnings)));
    }

    public Task<CommandResult> DeleteCampaignAsync(Guid selection) =>
        Start(null, GameOperation.Delete, "Eliminazione della campagna…", s => s.CanDelete && saves.ContainsKey(selection), _ =>
        {
            string? error = null;
            try { store.DeleteCampaign(saves[selection]); }
            catch (Exception ex)
            {
                error = $"Eliminazione non completata. {DisplayMessage(ex.Message)}";
                if (ex is IOException or UnauthorizedAccessException)
                    error += " Chiudi eventuali file aperti e premi «Aggiorna elenco».";
            }
            // A failed cleanup can still have removed the entry from the catalog.
            var refreshed = Scan();
            return Task.FromResult(error is null ? refreshed :
                new CommandResult(CommandOutcome.Failed, $"{error} {refreshed.Message}".TrimEnd()));
        });

    public Task<CommandResult> CreateCampaignAsync(string settingId, string? character, long? expectedOperationId = null) =>
        Start(expectedOperationId, GameOperation.Create, "Preparazione della campagna e della scena iniziale…",
            s => s.CanCreate && settings.Any(x => x.Id == settingId) &&
                (character is null || !string.IsNullOrWhiteSpace(character)),
            ct => RunGameAsync(() =>
            {
                ct.ThrowIfCancellationRequested();
                var created = store.Create(settings.Single(x => x.Id == settingId), character, out campaignLock);
                path = created.Path;
                sessionId = Guid.NewGuid();
                return engine.PrepareAsync(path, ct);
            }));

    public Task<CommandResult> LoadCampaignAsync(Guid selection, long? expectedOperationId = null) =>
        Start(expectedOperationId, GameOperation.Load, "Caricamento della campagna…", s => s.CanLoad && saves.ContainsKey(selection),
            ct => RunGameAsync(() =>
            {
                var selected = saves[selection];
                campaignLock = store.AcquireSession(selected);
                path = selected.Path;
                sessionId = Guid.NewGuid();
                var saved = store.LoadView(path);
                ct.ThrowIfCancellationRequested();
                return saved.PendingWikiReview && Current.AgentsAvailable ? engine.PrepareAsync(path, ct) : Task.FromResult(saved);
            }));

    public Task<CommandResult> LeaveCampaignAsync(Guid sessionId, long? expectedOperationId = null) =>
        Start(expectedOperationId, GameOperation.Leave, "Chiusura della campagna in corso…",
            s => s.CanLeave && s.Campaign!.SessionId == sessionId, _ => CloseCampaignAsync(refresh: true));

    private async Task<CommandResult> CloseCampaignAsync(bool refresh)
    {
        if (Notes is { } editor && !await editor.CloseAsync())
            return new(CommandOutcome.Cancelled, "Chiusura annullata.");
        ReleaseCampaign();
        return refresh ? Scan() : new(CommandOutcome.Completed);
    }

    private void ReleaseCampaign()
    {
        campaignLock?.Dispose();
        campaignLock = null;
        path = null;
        lock (gate)
        {
            notes = null;
            Publish(state with { Campaign = null, Notes = null, PreparationNotice = null });
        }
    }
}
