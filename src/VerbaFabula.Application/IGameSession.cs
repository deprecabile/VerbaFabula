using System.Collections.Immutable;
using VerbaFabula.Core;

namespace VerbaFabula.Application;

public interface IGameSession
{
    GameSessionState Current { get; }
    SessionNotes? Notes { get; }
    event Action<GameSessionState>? StateChanged;

    Task<CommandResult> RefreshCatalogAsync();
    Task<CommandResult> CreateCampaignAsync(string settingId, string? character);
    Task<CommandResult> LoadCampaignAsync(Guid selection);
    Task<CommandResult> DeleteCampaignAsync(Guid selection);
    Task<CommandResult> LeaveCampaignAsync(Guid sessionId);
    Task<CommandResult> ActAsync(Guid sessionId, string message);
    Task<CommandResult> AdviseAsync(Guid sessionId, string message);
    Task<CommandResult> ClearAdvisorChatAsync(Guid sessionId);
    Task<CommandResult> RetryPreparationAsync(Guid sessionId);
    bool CancelCurrentOperation(long operationId);
    Task<CommandResult> ShutdownAsync();
}

public enum CommandOutcome { Completed, Rejected, Cancelled, Failed }

public sealed record CommandResult(CommandOutcome Outcome, string? Message = null, bool MessageRecorded = false);

public enum GameOperation { Refresh, Create, Load, Delete, Act, Advise, ClearAdvisor, Prepare, Leave, Shutdown }

public sealed record SettingEntry(string Id, string Title, string Description, string? DefaultCharacter);
public sealed record CampaignEntry(Guid Selection, string SettingId, string SettingTitle, int Number,
    string CharacterName, DateTimeOffset UpdatedAt);

public sealed record GameCatalog(ImmutableArray<SettingEntry> Settings, ImmutableArray<CampaignEntry> Campaigns);

public sealed record PlayingCampaign(Guid SessionId, string SettingTitle, int Number, string CharacterName,
    int Turn, CampaignPhase Phase, bool NeedsPreparation, SceneState? Scene, string Journal,
    ImmutableArray<ChatLine> GameChat, ImmutableArray<ChatLine> AdvisorChat,
    ImmutableArray<CharacterSection> CharacterSections);

public sealed record GameSessionState
{
    public long Version { get; init; }
    public GameCatalog Catalog { get; init; } = new([], []);
    public PlayingCampaign? Campaign { get; init; }
    public NotesState? Notes { get; init; }
    public string? Status { get; init; }
    public GameOperation? Operation { get; init; }
    public long OperationId { get; init; }
    public bool Cancelling { get; init; }
    public bool Stopping { get; init; }

    public bool Idle => Operation is null && !Stopping;
    public bool InMenu => Idle && Campaign is null;
    public bool CanCreate => InMenu && Catalog.Settings.Length > 0;
    public bool CanLoad => InMenu && Catalog.Campaigns.Length > 0;
    public bool CanDelete => CanLoad;
    public bool CanLeave => Idle && Campaign is not null;
    public bool CanAct => Idle && Campaign is { NeedsPreparation: false };
    public bool CanAdvise => Idle && Campaign is { Phase: CampaignPhase.Playing };
    public bool CanClearAdvisor => Idle && Campaign is { AdvisorChat.Length: > 0 };
    public bool CanPrepare => Idle && Campaign is { NeedsPreparation: true };
    public bool Cancellable => Operation is GameOperation.Create or GameOperation.Load or GameOperation.Act
        or GameOperation.Advise or GameOperation.ClearAdvisor or GameOperation.Prepare;
    public bool CanCancel => Cancellable && !Cancelling && !Stopping;
}
