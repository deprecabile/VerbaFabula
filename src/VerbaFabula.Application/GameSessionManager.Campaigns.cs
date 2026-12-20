using System.Collections.Immutable;
using VerbaFabula.Core;

namespace VerbaFabula.Application;

public sealed partial class GameSessionManager
{
    // Only the admitted command uses these handles. Keep the original catalog records
    // so the store can check identity and modification time again under its file lock.
    private IReadOnlyList<SettingInfo> settings = [];
    private ImmutableArray<NarrativeEdition> editions = [];
    private readonly record struct NarrativeEdition(SettingInfo Setting, bool TranslationNeeded);
    private Task translationCheck = Task.CompletedTask;
    private Dictionary<Guid, CampaignInfo> saves = [];
    private IDisposable? campaignLock;
    private string? path;
    private Guid sessionId;

    public Task<CommandResult> RefreshCatalogAsync(long? expectedOperationId = null) =>
        Start(expectedOperationId, GameOperation.Refresh, new("session.refreshing"), s => s.InMenu, _ => Task.FromResult(Scan()));

    private CommandResult Scan()
    {
        List<AppMessage> warnings = [];
        bool failed = false;
        // The catalog and its prompt inventory can fail independently of saved campaigns.
        // Scan runs on the command worker, outside the admission lock.
        var language = Current.CampaignLanguage;
        ImmutableArray<NarrativeEdition> scannedEditions;
        IReadOnlyList<SettingInfo> scanned = [];
        try
        {
            scanned = store.ListSettings(warnings.Add);
            scannedEditions = SelectEditions(scanned, language, checkCache: true);
        }
        catch (Exception ex)
        {
            scannedEditions = [];
            failed = true;
            warnings.Add(AppMessage.Join(new AppMessage("session.settingsReadFailed"), AppMessage.FromException(ex))!);
        }
        IReadOnlyList<CampaignInfo> campaigns;
        try { campaigns = store.ListCampaigns(warnings.Add); }
        catch (Exception ex)
        {
            campaigns = [];
            failed = true;
            warnings.Add(AppMessage.Join(new AppMessage("session.campaignsReadFailed"), AppMessage.FromException(ex))!);
        }

        var previous = saves.ToDictionary(pair => pair.Value, pair => pair.Key);
        saves = campaigns.ToDictionary(c => previous.TryGetValue(c, out var id) ? id : Guid.NewGuid());
        ImmutableArray<CampaignEntry> entries = [.. saves.Select(pair =>
        {
            var c = pair.Value;
            return new CampaignEntry(pair.Key, c.SettingId, c.SettingTitle, c.Number, c.CharacterName, c.UpdatedAt, c.Language);
        })];

        lock (gate)
        {
            settings = scanned;
            editions = state.CampaignLanguage == language ? scannedEditions : PreviewLanguageChange(state.CampaignLanguage);
            Publish(state with { Catalog = new(CatalogEntries(state.UiLanguage), entries) });
        }
        return new(failed ? CommandOutcome.Failed : CommandOutcome.Completed,
            AppMessage.Join([.. warnings]));
    }

    // Resolve display text at publication time, independently of any ongoing cache check.
    private ImmutableArray<SettingEntry> CatalogEntries(string uiLanguage) =>
        [.. editions.Select(edition =>
        {
            var setting = edition.Setting;
            var (title, description) = setting.Preview(uiLanguage);
            return new SettingEntry(setting.Id, title, description, setting.DefaultCharacter,
                setting.Language, edition.TranslationNeeded);
        })];

    private ImmutableArray<NarrativeEdition> SelectEditions(IReadOnlyList<SettingInfo> sources, CampaignLanguage language,
        bool checkCache)
    {
        var selected = store.SettingsForLanguage(sources, language);
        var required = engine.SettingsRequiringTranslation(selected, language, checkCache);
        return [.. selected.Select(s => new NarrativeEdition(s, required.Contains(s.Id)))];
    }

    // Language changes take effect immediately, including while a command is running.
    // Refine the estimate off the UI thread, discarding results for superseded catalogs.
    private ImmutableArray<NarrativeEdition> PreviewLanguageChange(CampaignLanguage language)
    {
        var sources = settings;
        var estimate = SelectEditions(sources, language, checkCache: false);
        // A known language folder can still contain an incomplete prompt bundle.
        if (estimate.IsEmpty) return estimate;

        var previous = translationCheck;
        translationCheck = Task.Run(async () =>
        {
            await previous.ConfigureAwait(false);
            lock (gate)
                if (state.Stopping || editions != estimate) return;
            ImmutableArray<NarrativeEdition> checkedEditions;
            try { checkedEditions = SelectEditions(sources, language, checkCache: true); }
            catch (Exception ex)
            {
                // A concurrent refresh publishes its own status on completion. Wait
                // before reporting a failure for the language that superseded it.
                Task? refresh;
                lock (gate) refresh = state.Operation == GameOperation.Refresh ? running : null;
                if (refresh is not null) await refresh.ConfigureAwait(false);
                lock (gate)
                {
                    if (state.Stopping || editions != estimate) return;
                    editions = [];
                    Publish(state with
                    {
                        Catalog = state.Catalog with { Settings = [] },
                        Status = state.InMenu
                            ? AppMessage.Join(new("session.settingsReadFailed"), AppMessage.FromException(ex))
                            : state.Status
                    });
                }
                return;
            }
            lock (gate)
            {
                if (state.Stopping || editions != estimate || checkedEditions.AsSpan().SequenceEqual(estimate.AsSpan())) return;
                editions = checkedEditions;
                Publish(state with { Catalog = state.Catalog with { Settings = CatalogEntries(state.UiLanguage) } });
            }
        });
        return estimate;
    }

    public Task<CommandResult> DeleteCampaignAsync(Guid selection) =>
        Start(null, GameOperation.Delete, new("session.deleting"), s => s.CanDelete && saves.ContainsKey(selection), _ =>
        {
            AppMessage? error = null;
            try { store.DeleteCampaign(saves[selection]); }
            catch (Exception ex)
            {
                error = AppMessage.Join(new AppMessage("session.deleteFailed"), AppMessage.FromException(ex),
                    ex is IOException or UnauthorizedAccessException ? new AppMessage("session.deleteRetry") : null);
            }
            // A failed cleanup can still have removed the entry from the catalog.
            var refreshed = Scan();
            return Task.FromResult(error is null ? refreshed :
                new CommandResult(CommandOutcome.Failed, AppMessage.Join(error, refreshed.Message)));
        });

    public Task<CommandResult> CreateCampaignAsync(string settingId, string? character, long? expectedOperationId = null)
    {
        lock (gate)
        {
            // Capture the preference atomically with admission, before the worker starts.
            var language = state.CampaignLanguage;
            return Start(expectedOperationId, GameOperation.Create, new("session.creating"),
                s => s.CanCreate && settings.Any(x => x.Id == settingId) &&
                    (character is null || !string.IsNullOrWhiteSpace(character)),
                ct => RunGameAsync(async () =>
                {
                    var setting = settings.Single(x => x.Id == settingId);
                    var created = await engine.BeginCampaignAsync(setting, character, language, ct);
                    campaignLock = created.Session;
                    path = created.Data.Path;
                    sessionId = Guid.NewGuid();
                    return await engine.PrepareAsync(path, ct);
                }));
        }
    }

    public Task<CommandResult> LoadCampaignAsync(Guid selection, long? expectedOperationId = null) =>
        Start(expectedOperationId, GameOperation.Load, new("session.loading"), s => s.CanLoad && saves.ContainsKey(selection),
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
        Start(expectedOperationId, GameOperation.Leave, new("session.leaving"),
            s => s.CanLeave && s.Campaign!.SessionId == sessionId, _ => CloseCampaignAsync(refresh: true));

    private async Task<CommandResult> CloseCampaignAsync(bool refresh)
    {
        if (Notes is { } editor && !await editor.CloseAsync())
            return new(CommandOutcome.Cancelled, new("session.closeCancelled"));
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
