using System.Text.Json;
using System.Text.Json.Serialization;

namespace VerbaFabula.Core;

// Keep the wire types private to the engine: another runner only needs the supplied JSON Schema.
internal static class NarrativeProtocol
{
    internal sealed record Draft(string Kind, string Title, string Notes);
    internal sealed record AuthorReply(Draft[] Plots);
    internal sealed record AdvisorReply(string Reply);
    internal sealed record Update(string Id, string Status, string Notes, bool Discovered);
    internal sealed record TurnReply(bool Clarify, string Narration, string CharacterName, string WorldTime,
        string LocationId, string LocationName, bool ImportantLocation, string Sheet, string JournalEntry,
        Update[] PlotUpdates);

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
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
    private static object Arr(object element) => new { type = "array", items = element };
    private static object Enum(params string[] values) => new { type = "string", @enum = values };
    internal static readonly string AuthorSchema = JsonSerializer.Serialize(Obj(("plots", Arr(
        Obj(("kind", Enum("arc", "local")), ("title", Str), ("notes", Str))))));
    internal static readonly string AdvisorSchema = JsonSerializer.Serialize(Obj(("reply", Str)));
    internal static readonly string TurnSchema = JsonSerializer.Serialize(Obj(
        ("clarify", Bool), ("narration", Str), ("characterName", Str), ("worldTime", Str),
        ("locationId", Str), ("locationName", Str), ("importantLocation", Bool),
        ("sheet", Str), ("journalEntry", Str),
        ("plotUpdates", Arr(Obj(("id", Str), ("status", Enum("active", "resolved", "abandoned")),
            ("notes", Str), ("discovered", Bool))))));
}
