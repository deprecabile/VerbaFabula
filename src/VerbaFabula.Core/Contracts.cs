using System.Text.Json.Serialization;

namespace VerbaFabula.Core;

public enum AgentRole { GameMaster, Advisor, Author }

public sealed record AgentSession(string Provider, string Id);
// A conversation requests persistence even on its first turn, when Previous is null.
public sealed record AgentConversation(AgentSession? Previous = null, string? ResumeContext = null);
public sealed record AgentRequest(AgentRole Role, string Instructions, string Context, string OutputSchema,
    AgentConversation? Conversation = null, string? WorkspacePath = null);
public sealed record AgentResult(string Output, AgentSession? Session = null);
public interface IAgentRunner
{
    Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct);
}

public sealed record SettingInfo(string Id, string Title, string Description, string Path, string StartLocation,
    string DefaultCharacter, string? Calendar = null, int? StartYear = null);
public sealed record SceneState(string LocationId, string LocationName, int Day, string Month, int Year,
    string Time, int TemperatureC, string Weather);
public sealed record CampaignInfo(string Path, string SettingId, string SettingTitle, int Number, string CharacterName, DateTimeOffset UpdatedAt);
public sealed record ChatLine(string Speaker, string Text);
public sealed record Plot(string Id, string Title, string Kind, string LocationId, string Status, string Notes);

public sealed record CampaignView(CampaignInfo Info, int Turn, string? WorldTime, string LocationName, string Sheet, string Journal,
    IReadOnlyList<ChatLine> GameChat, IReadOnlyList<ChatLine> AdvisorChat, bool NeedsPreparation, SceneState? Scene = null)
{
    public string? Notice { get; init; }
}

public sealed record CampaignData
{
    public required string Path { get; init; }
    public required SettingInfo Setting { get; init; }
    public int Number { get; init; }
    public int Revision { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    public string? CharacterInput { get; init; }
    public string CharacterName { get; init; } = "";
    public SceneState? Scene { get; init; }

    // Preserve the original fields until the first resolved scene of an older campaign.
    [JsonInclude, JsonPropertyName("locationId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal string? LegacyLocationId { get; init; }
    [JsonInclude, JsonPropertyName("locationName"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal string? LegacyLocationName { get; init; }
    [JsonInclude, JsonPropertyName("worldTime"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal string? LegacyWorldTime { get; init; }
    [JsonIgnore]
    public string LocationId => Scene?.LocationId ?? LegacyLocationId ?? Setting.StartLocation;
    [JsonIgnore]
    public string LocationName => Scene?.LocationName ?? LegacyLocationName ?? LocationId;
    [JsonIgnore]
    public string? WorldTime => Scene is null ? LegacyWorldTime : null;
    public string Sheet { get; init; } = "";
    public string Journal { get; init; } = "";
    [JsonIgnore]
    public IReadOnlyDictionary<string, string> Wiki { get; init; } = WikiSeed.Pages;
    public AgentSession? GameMasterSession { get; init; }
    public int Turn { get; init; }
    public bool NeedsOpening { get; init; } = true;
    public bool NeedsLocation { get; init; } = true;
    public List<string> PreparedLocations { get; init; } = [];
    public List<string> FollowedPlots { get; init; } = [];
    public List<Plot> Plots { get; init; } = [];
    internal CampaignHistory History { get; init; } = new([]);
    [JsonIgnore]
    public List<ChatLine> GameChat => History.Chat(advisor: false);
    [JsonIgnore]
    public List<ChatLine> AdvisorChat => History.Chat(advisor: true);
}
