using System.Text.Json.Serialization;

namespace VerbaFabula.Core;

public enum AgentRole { GameMaster, Advisor, Author, WikiCurator, Translator, PgCreator }

[JsonConverter(typeof(JsonStringEnumConverter<CampaignPhase>))]
public enum CampaignPhase { Character, AwaitingAnswer, Opening, Playing }

public sealed record AgentSession(string Id);
// A conversation requests persistence even on its first turn, when Previous is null.
public sealed record AgentConversation(AgentSession? Previous = null, string? ResumeContext = null);
// A null output schema requests plain text.
public sealed record AgentRequest(AgentRole Role, string Instructions, string Context, string? OutputSchema = null,
    AgentConversation? Conversation = null, string? WorkspacePath = null, string? TranslationFile = null);
public sealed record AgentResult(string Output, AgentSession? Session = null);
public interface IAgentRunner
{
    Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct);
}

// Configured providers can group roles that share a model. Core never needs a provider or a model ID.
public interface ICampaignModelPlanner
{
    Task<IReadOnlyList<CampaignModelCheck>> PlanModelChecksAsync(IReadOnlyList<AgentRole> roles, CancellationToken ct);
}

public sealed record CampaignModelCheck(IReadOnlyList<AgentRole> Roles, IAgentRunner Runner);

public sealed record CampaignLanguage(string Code, string? Name = null)
{
    public string Code { get; } = LanguageCode.Normalize(Code);

    [JsonIgnore]
    public bool IsValid => Code == "und"
        ? !string.IsNullOrWhiteSpace(Name) && Name.Length <= 100 && Name == Name.Trim() && !Name.Any(char.IsControl)
        : Name is null && ValidTag(Code);

    public bool Matches(string language) => Code != "und" && Code == LanguageCode.Normalize(language);

    internal bool SamePrimary(string language) => Code != "und" &&
        Code.Split('-')[0] == LanguageCode.Normalize(language).Split('-')[0];

    internal static bool ValidTag(string? code) => code is { Length: >= 3 and <= 63 } &&
        System.Text.RegularExpressions.Regex.IsMatch(code, @"\A[a-z]{3}(?:-[a-zA-Z0-9]{1,8})*\z") &&
        code is not ("und" or "mul" or "zxx");
}

public sealed record SettingInfo(string Id, string Title, string Description, string Path, string StartLocation, string Language,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DefaultCharacter,
    string? Calendar = null, int? StartYear = null)
{
    [JsonIgnore]
    internal SettingCatalog? Catalog { get; init; }

    public (string Title, string Description) Preview(string uiLanguage)
    {
        // Installed editions are ordered by code. Only translation sources prefer English.
        var edition = Catalog is null ? this :
            Catalog.Variants.FirstOrDefault(v => v.Language == uiLanguage) ?? Catalog.Variants[0];
        return (edition.Title, edition.Description);
    }
}
public sealed record SceneState(string LocationId, string LocationName, int Day, string Month, int Year,
    string Time, int TemperatureC, string Weather);
public sealed record CampaignInfo(string Path, string SettingId, string SettingTitle, int Number, string CharacterName, DateTimeOffset UpdatedAt)
{
    internal Guid CampaignId { get; init; }
    public required CampaignLanguage Language { get; init; }
    public bool Gregorian { get; init; }
}
public sealed record ChatLine(string Speaker, string Text);
public sealed record Plot(string Id, string Title, string Kind, string LocationId, string Status, string Notes);

public sealed record CharacterSection(string Path, string Title, string Markdown, bool HasContent);

public enum PreparationInterruption { Failed, Cancelled }

public sealed record CampaignView(CampaignInfo Info, int Turn, string LocationName, string Journal,
    IReadOnlyList<ChatLine> GameChat, IReadOnlyList<ChatLine> AdvisorChat, bool NeedsPreparation, SceneState? Scene = null)
{
    [JsonIgnore]
    public required IReadOnlyList<CharacterSection> CharacterSections { get; init; }
    public AppMessage? Notice { get; init; }
    [JsonIgnore]
    public PreparationInterruption? Interruption { get; init; }
    public CampaignPhase Phase { get; init; }
    public bool PendingWikiReview { get; init; }
}

public sealed record CampaignData
{
    public required string Path { get; init; }
    public required SettingInfo Setting { get; init; }
    public required Guid CampaignId { get; init; }
    public required CampaignLanguage Language { get; init; }
    [JsonInclude, JsonRequired]
    internal NarrativeTerms Terms { get; init; } = null!;
    [JsonRequired]
    public CampaignPhase Phase { get; init; }
    public int Number { get; init; }
    public int Revision { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    public string? CharacterInput { get; init; }
    public string CharacterName { get; init; } = "";
    public SceneState? Scene { get; init; }

    public int LastWikiReviewTurn { get; init; }
    public List<string> ReviewedArcIds { get; init; } = [];
    public bool PendingWikiReview { get; init; }
    [JsonIgnore]
    internal IReadOnlyDictionary<string, string>? CommittedFiles { get; init; }
    [JsonIgnore]
    internal AppMessage? ReviewWarning { get; init; }
    [JsonIgnore]
    public string LocationId => Scene?.LocationId ?? Setting.StartLocation;
    [JsonIgnore]
    public string LocationName => Scene?.LocationName ?? LocationId;
    public string Journal { get; init; } = "";
    [JsonIgnore]
    public IReadOnlyDictionary<string, string> Wiki { get; init; } = new Dictionary<string, string>();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgentSession? PreparationSession { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgentSession? GameMasterSession { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? ConversationCheckpoint { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PendingPremise { get; init; }
    public int Turn { get; init; }
    public bool NeedsLocation { get; init; } = true;
    public List<string> PreparedLocations { get; init; } = [];
    public List<string> FollowedPlots { get; init; } = [];
    public List<Plot> Plots { get; init; } = [];
    [JsonInclude, JsonRequired]
    internal string[] PlotIds { get; init; } = [];
    internal CampaignHistory History { get; init; } = new([]);
    [JsonIgnore]
    public List<ChatLine> GameChat => History.Chat(advisor: false);
    [JsonIgnore]
    public List<ChatLine> AdvisorChat => History.Chat(advisor: true);
}
