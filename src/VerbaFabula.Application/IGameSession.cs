using System.Collections.Immutable;
using VerbaFabula.Core;

namespace VerbaFabula.Application;

public interface IGameSessionHost : IGameSession
{
    void SetAgentAvailability(bool available, AppMessage? notice = null);
    void SetLanguages(string uiLanguage, CampaignLanguage? campaignLanguage);
}

public interface IGameSession
{
    Task<CommandResult> OpenCreatorAsync(string settingId, long? expectedOperationId = null);
    CreatorView? ReadCreator(string settingId, Guid editorId, bool acquire = false);
    void ReleaseCreator(Guid editorId);
    Task<CreatorResult> EditCreatorAsync(CreatorEdit edit);
    Task<CommandResult> CreateFromCreatorAsync(CreatorEdit edit, long? expectedOperationId = null);

    GameSessionState Current { get; }
    SessionUpdate ReadUpdate(Guid? since = null);
    SessionNotes? Notes { get; }
    SessionNotes? GetNotes(Guid sessionId);
    event Action<GameSessionState>? StateChanged;

    Task<CommandResult> RefreshCatalogAsync(long? expectedOperationId = null);
    Task<CommandResult> CreateCampaignAsync(string settingId, string? character, long? expectedOperationId = null);
    Task<CommandResult> LoadCampaignAsync(Guid selection, long? expectedOperationId = null);
    Task<CommandResult> DeleteCampaignAsync(Guid selection);
    Task<CommandResult> LeaveCampaignAsync(Guid sessionId, long? expectedOperationId = null);
    Task<CommandResult> ActAsync(Guid sessionId, string message, long? expectedOperationId = null);
    Task<CommandResult> AdviseAsync(Guid sessionId, string message, long? expectedOperationId = null);
    Task<CommandResult> ClearAdvisorChatAsync(Guid sessionId, long? expectedOperationId = null);
    Task<CommandResult> RetryPreparationAsync(Guid sessionId, long? expectedOperationId = null);
    bool CancelCurrentOperation(long operationId);
    Task<CommandResult> ShutdownAsync();
}

public enum CommandOutcome { Completed, Rejected, Cancelled, Failed }

public sealed record CommandResult(CommandOutcome Outcome, AppMessage? Message = null, bool MessageRecorded = false);

public enum GameOperation { Refresh, Create, Load, Delete, Act, Advise, ClearAdvisor, Prepare, Leave, Shutdown, OpenCreator }

public sealed record SettingEntry(string Id, string Title, string Description, string? DefaultCharacter, string Language,
    bool TranslationNeeded);
public sealed record CampaignEntry(Guid Selection, string SettingId, string SettingTitle, int Number,
    string CharacterName, DateTimeOffset UpdatedAt, CampaignLanguage Language);

public sealed record GameCatalog(ImmutableArray<SettingEntry> Settings, ImmutableArray<CampaignEntry> Campaigns);

public sealed record PlayingCampaign(Guid SessionId, string SettingTitle, int Number, string CharacterName,
    int Turn, CampaignPhase Phase, bool NeedsPreparation, SceneState? Scene, string Journal,
    ImmutableArray<ChatLine> GameChat, ImmutableArray<ChatLine> AdvisorChat,
    ImmutableArray<CharacterSection> CharacterSections)
{
    public required CampaignLanguage Language { get; init; }
    public bool Gregorian { get; init; }
}

public sealed record GameSessionState
{
    public long CreatorVersion { get; init; }
    public long Version { get; init; }
    public GameCatalog Catalog { get; init; } = new([], []);
    public PlayingCampaign? Campaign { get; init; }
    public NotesState? Notes { get; init; }
    public string UiLanguage { get; init; } = "eng";
    public CampaignLanguage CampaignLanguage { get; init; } = new("eng");
    public bool AgentsAvailable { get; init; } = true;
    public AppMessage? AgentNotice { get; init; }
    public AppMessage? PreparationNotice { get; init; }
    public AppMessage? Status { get; init; }
    public GameOperation? Operation { get; init; }
    public long OperationId { get; init; }
    public bool Cancelling { get; init; }
    public bool Stopping { get; init; }

    public bool Idle => Operation is null && !Stopping;
    public bool InMenu => Idle && Campaign is null;
    public bool CanCreate => AgentsAvailable && InMenu && Catalog.Settings.Length > 0;
    public bool CanLoad => InMenu && Catalog.Campaigns.Length > 0;
    public bool CanDelete => CanLoad;
    public bool CanLeave => Idle && Campaign is not null;
    public bool CanAct => AgentsAvailable && Idle && Campaign is { NeedsPreparation: false };
    public bool CanAdvise => AgentsAvailable && Idle && Campaign is { Phase: CampaignPhase.Playing };
    public bool CanClearAdvisor => Idle && Campaign is { AdvisorChat.Length: > 0 };
    public bool CanPrepare => AgentsAvailable && Idle && Campaign is { NeedsPreparation: true };
    public bool Cancellable => Operation is GameOperation.OpenCreator or GameOperation.Create or GameOperation.Load or GameOperation.Act
        or GameOperation.Advise or GameOperation.ClearAdvisor or GameOperation.Prepare;
    public bool CanCancel => Cancellable && !Cancelling && !Stopping;
}
