using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;

namespace VerbaFabula.Core;

internal sealed partial class CampaignFileSync
{
    private const string State = "stato";
    private const string MetadataFile = "campagna.json";
    private const string HistoryFile = "storico.json";
    private static readonly JsonSerializerOptions MetadataJson = new(SettingPackage.Json)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers = { OmitDerivedFields }
        }
    };
    private static readonly JsonSerializerOptions HistoryJson = new(SettingPackage.Json)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public CampaignData ReadState(string root, bool includeContents = true)
    {
        var journal = new Journal(root);
        if (!includeContents && !journal.Exists)
            return ReadMetadata(Path.Combine(root, State, MetadataFile));
        return journal.Recover();
    }

    public CampaignData SaveState(string root, CampaignData data, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var journal = new Journal(root);
        bool creating = data.Revision == 0 && Path.GetFileName(root).StartsWith(".creazione-", StringComparison.Ordinal);
        if (!creating) journal.PrepareWrite(data);

        data = data with
        {
            Revision = checked(data.Revision + 1), UpdatedAt = DateTimeOffset.UtcNow,
            PlotIds = data.Plots.Select(plot => plot.Id).Order(StringComparer.Ordinal).ToArray()
        };
        ValidateMetadata(data);
        ValidateHistory(data.History);
        ValidateCharacter(data, data.Wiki);
        ValidateProgress(data);
        CampaignWiki.ValidatePages(data.Wiki, publicOnly: false);
        var files = new Dictionary<string, FileContent>(StringComparer.Ordinal)
        {
            [MetadataFile] = FileContent.Json(data, MetadataJson),
            [HistoryFile] = FileContent.Json(data.History, HistoryJson)
        };
        foreach (var (name, text) in data.Wiki)
            files.Add("wiki/" + name, FileContent.Text(text));
        var plots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var plot in data.Plots)
        {
            string name = "trame/" + PlotFileName(plot.Id);
            if (!plots.Add(name)) throw AppMessage.Invalid("save.plots");
            files.Add(name, FileContent.Json(plot, SettingPackage.Json));
        }

        if (!creating) return journal.Commit(data, files, ct);

        // The entire new campaign is still private until CampaignStore renames .creazione-*.
        var state = Path.Combine(root, State);
        Directory.CreateDirectory(Path.Combine(state, "trame"));
        var written = MapFiles(files, entry =>
        {
            var (name, content) = entry;
            var path = Path.Combine(state, name);
            content.WriteNew(path, durable: true);
            return (name, hash: Digest(path));
        }, ct);
        return data with { CommittedFiles = written.ToDictionary(item => item.name, item => item.hash) };
    }

    public void EnsureCurrent(CampaignData data) => CheckRevision(data, ReadState(data.Path));

    private static void CheckRevision(CampaignData data, CampaignData current)
    {
        if (data.Language != current.Language || data.CampaignId != current.CampaignId || data.Revision != current.Revision || data.UpdatedAt != current.UpdatedAt)
            throw AppMessage.Refused("save.changed");
        if (data.CommittedFiles is not { } expected || current.CommittedFiles is { } actual &&
            (expected.Count != actual.Count || expected.Any(pair => actual.GetValueOrDefault(pair.Key) != pair.Value)))
            throw Conflict();
    }

    private static InvalidDataException Conflict() =>
        AppMessage.Invalid("save.conflict");

    private static string Digest(string path)
    {
        using var file = FileContent.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    private static T Decode<T>(Stream file, JsonSerializerOptions options) =>
        JsonSerializer.Deserialize<T>(file, options) ?? throw AppMessage.Invalid("save.invalid");

    private static CampaignData ReadMetadata(string path)
    {
        using var file = FileContent.OpenRead(path);
        return Metadata(file);
    }

    private static CampaignData Metadata(Stream file)
    {
        var data = Decode<CampaignData>(file, MetadataJson);
        ValidateMetadata(data);
        return data;
    }

    private static void ValidateMetadata(CampaignData data)
    {
        if (data.Language is not { IsValid: true } || data.Terms is null || data.Setting?.Language != data.Language.Code ||
            data.Revision <= 0 || data.UpdatedAt == default || data.CampaignId == Guid.Empty ||
            string.IsNullOrWhiteSpace(data.Setting?.Title) || string.IsNullOrWhiteSpace(data.CharacterName) ||
            !Enum.IsDefined(data.Phase))
            throw AppMessage.Invalid("save.invalid");
    }

    private static void ValidateHistory(CampaignHistory history)
    {
        if (history?.Turni is null || history.Turni.Any(turn => turn is null || turn.Scambi is null ||
            turn.Scambi.Any(exchange => exchange is null)))
            throw AppMessage.Invalid("save.history");
    }

    // Hash the handle we decode so a later edit cannot become the caller's baseline.
    private static CampaignData ReadContents(Dictionary<string, string> sources)
    {
        var baseline = new Dictionary<string, string>();
        (T Value, string Hash) Read<T>(string name, Func<Stream, T> decode)
        {
            if (!sources.TryGetValue(name, out var path))
                throw AppMessage.Invalid("save.invalid");
            using var file = FileContent.OpenRead(path);
            var hash = Convert.ToHexString(SHA256.HashData(file));
            file.Position = 0;
            return (decode(file), hash);
        }

        var (data, metadataHash) = Read(MetadataFile, Metadata);
        var (history, historyHash) = Read(HistoryFile, file => Decode<CampaignHistory>(file, HistoryJson));
        baseline.Add(MetadataFile, metadataHash);
        baseline.Add(HistoryFile, historyHash);
        ValidateHistory(history);
        var wiki = new Dictionary<string, string>(StringComparer.Ordinal);
        var plots = new List<Plot>();
        var names = sources.Keys.Order(StringComparer.Ordinal).ToArray();
        var pages = MapFiles(names.Where(name => name.StartsWith("wiki/", StringComparison.Ordinal)),
            name => (name, page: Read<string>(name, CampaignWiki.ReadPage)));
        foreach (var (name, page) in pages)
        {
            wiki.Add(name[5..], page.Value);
            baseline.Add(name, page.Hash);
        }
        foreach (var name in names.Where(name => name.StartsWith("trame/", StringComparison.Ordinal)))
        {
            var (plot, hash) = Read(name, file => Decode<Plot>(file, SettingPackage.Json));
            if (name != "trame/" + PlotFileName(plot.Id))
                throw AppMessage.Invalid("save.plots");
            plots.Add(plot);
            baseline.Add(name, hash);
        }
        CampaignWiki.ValidatePages(wiki, publicOnly: false);
        ValidateCharacter(data, wiki);
        var loaded = data with { Wiki = wiki, History = history, Plots = plots, CommittedFiles = baseline };
        ValidateProgress(loaded);
        return loaded;
    }

    private static void ValidateCharacter(CampaignData data, IReadOnlyDictionary<string, string> wiki)
    {
        ProtagonistWiki.Validate(wiki, data.Phase is CampaignPhase.Character or CampaignPhase.AwaitingAnswer
            ? null : data.CharacterName, data.Terms);
    }

    private static void ValidateProgress(CampaignData data)
    {
        // A well-formed but incomplete snapshot must never displace a recoverable one.
        var turns = data.History.Turni;
        if (SceneValidation.IsGregorian(data.Setting.Calendar) && data.Scene is { } scene &&
            !SceneValidation.GregorianMonths.Contains(scene.Month))
            throw AppMessage.Invalid("scene.date");
        if (data.Turn < 0 || (data.Turn > 0) != (data.Phase == CampaignPhase.Playing) ||
            (data.Turn == 0) != (data.Scene == null) ||
            (turns.LastOrDefault()?.Turno ?? 0) != data.Turn || turns.LastOrDefault()?.Scene != data.Scene ||
            turns.Count(t => t.Turno > 0) != data.Turn)
            throw AppMessage.Invalid("save.history");
        if (data.PlotIds == null || !data.PlotIds.SequenceEqual(data.Plots.Select(p => p.Id).Order(StringComparer.Ordinal)) ||
            data.FollowedPlots == null || data.ReviewedArcIds == null ||
            data.FollowedPlots.Concat(data.ReviewedArcIds).Except(data.PlotIds).Any() ||
            (data.PendingPremise != null && (data.Phase != CampaignPhase.Opening ||
                string.IsNullOrWhiteSpace(data.PendingPremise) || data.Plots.Any(p => p.Kind == "arc"))))
            throw AppMessage.Invalid("save.plots");
    }

    private static string PlotFileName(string id)
    {
        // The prefix also avoids Windows device names.
        if (id is null || !Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{1,120}\z"))
            throw AppMessage.Invalid("save.plots");
        return $"trama_{id}.json";
    }

    private static void OmitDerivedFields(JsonTypeInfo type)
    {
        foreach (var property in type.Properties)
        {
            // Paths come from the selected directory and plots from their own files.
            if ((type.Type == typeof(CampaignData) && property.Name is "path" or "plots") ||
                (type.Type == typeof(SettingInfo) && property.Name == "path"))
            {
                property.IsRequired = false;
                property.ShouldSerialize = static (_, _) => false;
            }
        }
    }

}
