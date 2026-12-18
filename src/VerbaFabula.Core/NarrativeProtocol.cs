using System.Text.Json;
using System.Text.Json.Serialization;

namespace VerbaFabula.Core;

// Keep the wire types private to the engine: another runner only needs the supplied JSON Schema.
internal static class NarrativeProtocol
{
    internal sealed record Draft(string Kind, string Title, string Notes);
    internal sealed record PremiseReply(string[] Premises);
    internal sealed record AuthorReply(Draft[] Plots);
    internal sealed record CharacterReply(bool Clarify, string Question, string CharacterName);
    internal sealed record CreatorReply(string Message, string Description);
    internal static string CreatorSchema => JsonSerializer.Serialize(Obj(("message", Str), ("description", Str)), Json);
    internal sealed record CuratorReply(bool Completed, string[] RemovePages);
    internal sealed record Update(string Id, string Status, string Notes, bool Discovered);
    internal sealed record TurnReply(bool Clarify, string Narration, string CharacterName, SceneState? Scene,
        bool ImportantLocation, string JournalEntry,
        Update[] PlotUpdates, string[] RemovePages);

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static object Obj(params (string Name, object Spec)[] fields) => new
    {
        type = "object",
        additionalProperties = false,
        properties = fields.ToDictionary(f => f.Name, f => f.Spec),
        required = fields.Select(f => f.Name).ToArray()
    };
    private static object Str => new { type = "string" };
    private static object Bool => new { type = "boolean" };
    private static object Int => new { type = "integer" };
    private static object Nullable(object value) => new { anyOf = new[] { value, new { type = "null" } } };
    private static object Arr(object element) => new { type = "array", items = element };
    private static object Enum(params string[] values) => new { type = "string", @enum = values };
    internal static readonly string PremiseSchema = JsonSerializer.Serialize(Obj(("premises",
        new { type = "array", items = Str, minItems = 6, maxItems = 6 })));
    internal static readonly string AuthorSchema = JsonSerializer.Serialize(Obj(("plots", Arr(
        Obj(("kind", Enum("arc", "local")), ("title", Str), ("notes", Str))))));
    internal static readonly string CharacterSchema = JsonSerializer.Serialize(Obj(
        ("clarify", Bool), ("question", Str), ("characterName", Str)));
    internal static readonly string CuratorSchema = JsonSerializer.Serialize(Obj(("completed", Bool), ("removePages", Arr(Str))));
    internal static string TurnSchema(string? calendar) =>
        SceneValidation.IsGregorian(calendar) ? GregorianTurnSchema : CustomTurnSchema;

    private static readonly string GregorianTurnSchema = BuildTurnSchema(Enum(SceneValidation.GregorianMonths));
    private static readonly string CustomTurnSchema = BuildTurnSchema(Str);

    private static string BuildTurnSchema(object month) => JsonSerializer.Serialize(Obj(
        ("clarify", Bool), ("narration", Str), ("characterName", Str),
        ("scene", Nullable(Obj(("locationId", Str), ("locationName", Str), ("day", Int), ("month", month),
            ("year", Int), ("time", new { type = "string", pattern = "^([01][0-9]|2[0-3]):[0-5][0-9]$" }),
            ("temperatureC", Int), ("weather", Str)))),
        ("importantLocation", Bool),
        ("journalEntry", Str), ("removePages", Arr(Str)),
        ("plotUpdates", Arr(Obj(("id", Str), ("status", Enum("active", "resolved", "abandoned")),
            ("notes", Str), ("discovered", Bool))))));
}
