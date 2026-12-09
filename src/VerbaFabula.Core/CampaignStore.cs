using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace VerbaFabula.Core;

public sealed class CampaignStore(string settingsRoot, string savesRoot, string? previousSavesRoot = null)
{
    private readonly string settings = Path.GetFullPath(settingsRoot);
    private readonly string[] catalogs = previousSavesRoot is null
        ? [Path.GetFullPath(savesRoot)]
        : [Path.GetFullPath(savesRoot), Path.GetFullPath(previousSavesRoot)];
    private const string Pointer = "campagna.json";
    private const string HistoryFile = "storico.json";
    private static readonly JsonSerializerOptions HistoryJson = new(SettingPackage.Json)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    private sealed record Head(int Revision, string Folder, string SettingTitle, string CharacterName, DateTimeOffset UpdatedAt);

    public IReadOnlyList<SettingInfo> ListSettings() => Scan(settings, path =>
        SettingPackage.Open(path).Info(Path.GetFileName(path), path)).OrderBy(x => x.Title).ToList();

    public IReadOnlyList<CampaignInfo> ListCampaigns()
    {
        return catalogs.SelectMany(root => Scan(root, ListSettingCampaigns)).SelectMany(entries => entries)
            .OrderBy(x => x.SettingTitle).ThenByDescending(x => x.UpdatedAt).ToList();
    }

    private List<CampaignInfo> ListSettingCampaigns(string path) =>
        Scan(path, folder =>
        {
            var (id, number) = Identify(folder);
            var head = ReadJson<Head>(Path.Combine(folder, Pointer));
            return new CampaignInfo(folder, id, head.SettingTitle, number, head.CharacterName, head.UpdatedAt);
        });

    public CampaignData Create(SettingInfo setting, string? character)
    {
        var source = Path.GetFullPath(setting.Path);
        if (!SamePath(Path.GetDirectoryName(source), settings) || Path.GetFileName(source) != setting.Id)
            throw new InvalidDataException("Ambientazione esterna al catalogo.");
        var pack = SettingPackage.Open(source);
        var parent = Path.Combine(catalogs[0], setting.Id);
        SettingPackage.RejectLink(parent);
        Directory.CreateDirectory(parent);
        var stage = Path.Combine(parent, ".creazione-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            var snapshot = Path.Combine(stage, "ambientazione");
            pack.CopyTo(source, snapshot);
            var copied = SettingPackage.Open(snapshot);
            using var guard = Lock(parent, ".numerazione.lock");
            var number = checked(catalogs.Max(root => LastCampaignNumber(Path.Combine(root, setting.Id))) + 1);
            var path = Path.Combine(parent, $"campagna_{number}");
            var data = new CampaignData
            {
                Path = path, Number = number, Setting = copied.Info(setting.Id, Path.Combine(path, "ambientazione")),
                CharacterInput = string.IsNullOrWhiteSpace(character) ? null : character.Trim(),
                CharacterName = string.IsNullOrWhiteSpace(character) ? copied.DefaultCharacter : "Personaggio personale",
                LocationId = copied.StartLocation, LocationName = copied.StartLocation,
                Wiki = WikiSeed.Pages
            };
            data = Commit(stage, data);
            Directory.Move(stage, path);
            return data;
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }

    public CampaignData Read(string path)
    {
        var (id, number) = Identify(path);
        using var guard = Lock(path);
        var head = ReadJson<Head>(Path.Combine(path, Pointer));
        if (head.Folder != RevisionFolder(head.Revision)) throw new InvalidDataException("Riferimento al turno non valido.");
        var folder = Path.Combine(path, head.Folder);
        SettingPackage.RejectLink(folder);
        var wikiRoot = Path.Combine(folder, "wiki");
        if (!Directory.Exists(wikiRoot))
            throw new InvalidDataException("La wiki manca da questo salvataggio. Le partite precedenti alla wiki richiedono una nuova campagna.");
        var historyPath = PublishHistory(path, folder);
        var snapshot = Path.Combine(path, "ambientazione");
        var data = ReadJson<CampaignData>(Path.Combine(folder, "stato.json"));
        var plots = Directory.EnumerateFiles(Path.Combine(folder, "trame"), "*.json")
            .Order(StringComparer.Ordinal).Select(ReadJson<Plot>).ToList();
        return data with
        {
            Path = Path.GetFullPath(path), Revision = head.Revision, Number = number, UpdatedAt = head.UpdatedAt,
            Setting = SettingPackage.Open(snapshot).Info(id, snapshot), Plots = plots,
            Wiki = CampaignWiki.Read(wikiRoot),
            History = ReadJson<CampaignHistory>(historyPath)
        };
    }

    public CampaignView LoadView(string path) => View(Read(path));

    public CampaignView ClearAdvisorChat(string path, CancellationToken ct)
    {
        var data = Read(path);
        return View(Save(data with { History = data.History.ClearAdvisorChat() }, ct));
    }

    public static CampaignView View(CampaignData data) => new(
        new CampaignInfo(data.Path, data.Setting.Id, data.Setting.Title, data.Number, data.CharacterName, data.UpdatedAt),
        data.Turn, data.WorldTime, data.LocationName, data.Sheet, data.Journal, data.GameChat, data.AdvisorChat,
        data.NeedsOpening || data.NeedsLocation || !data.Plots.Any(p => p.Kind == "arc" && p.Status == "active"));

    public string ReadLore(CampaignData data, bool includePrivate)
    {
        Identify(data.Path);
        var snapshot = Path.Combine(data.Path, "ambientazione");
        return SettingPackage.Open(snapshot).ReadDocuments(snapshot, includePrivate);
    }

    public CampaignData Save(CampaignData data, CancellationToken ct = default)
    {
        Identify(data.Path);
        using var writer = Lock(data.Path, ".turno.lock");
        return SaveRevision(data, ct);
    }

    // A resumed GM conversation advances outside the save file. Serialize writers before
    // sending the action, while still allowing readers to see the last committed revision.
    internal async Task<CampaignData> UpdateAsync(CampaignData data, Func<Task<CampaignData>> update, CancellationToken ct)
    {
        Identify(data.Path);
        using var writer = Lock(data.Path, ".turno.lock");
        CheckRevision(data);
        return SaveRevision(await update(), ct);
    }

    private static void CheckRevision(CampaignData data)
    {
        if (data.Revision != ReadJson<Head>(Path.Combine(data.Path, Pointer)).Revision)
            throw new InvalidOperationException("Questa campagna è stata aggiornata. Riaprila per leggere l’ultimo turno.");
    }

    private static CampaignData SaveRevision(CampaignData data, CancellationToken ct)
    {
        using var guard = Lock(data.Path);
        CheckRevision(data);
        ct.ThrowIfCancellationRequested();
        var result = Commit(data.Path, data, ct);
        // Keep only the committed snapshot. A failed cleanup cannot invalidate a completed turn.
        TryRemoveRevision(Path.Combine(data.Path, RevisionFolder(data.Revision)));
        return result;
    }

    private static CampaignData Commit(string root, CampaignData value, CancellationToken ct = default)
    {
        var data = value with { Revision = checked(value.Revision + 1), UpdatedAt = DateTimeOffset.UtcNow };
        var version = RevisionFolder(data.Revision);
        var folder = Path.Combine(root, version);
        // A crash before publishing the pointer may have left this uncommitted revision here.
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        var next = Path.Combine(root, ".campagna-" + Guid.NewGuid().ToString("N"));
        try
        {
            var historyWrite = Task.Run(() => WriteNew(Path.Combine(folder, HistoryFile), data.History, HistoryJson));
            try { WriteSnapshot(folder, data); }
            finally { historyWrite.GetAwaiter().GetResult(); }
            WriteNew(next, new Head(data.Revision, version, data.Setting.Title, data.CharacterName, data.UpdatedAt));
            ct.ThrowIfCancellationRequested();
            File.Move(next, Path.Combine(root, Pointer), true);
        }
        catch
        {
            TryRemoveRevision(folder);
            File.Delete(next);
            throw;
        }
        PublishHistory(root, folder);
        return data;
    }

    // The committed revision owns the staged transcript until the atomic rename succeeds.
    // A reader after an interruption finishes that same rename under the campaign lock.
    private static string PublishHistory(string root, string folder)
    {
        var staged = Path.Combine(folder, HistoryFile);
        var published = Path.Combine(root, HistoryFile);
        if (File.Exists(staged))
        {
            try { File.Move(staged, published, true); }
            // An editor can hold the user-facing transcript open on Windows.
            // The committed revision already contains the authoritative history.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return staged; }
        }
        return published;
    }

    private static void WriteSnapshot(string folder, CampaignData data)
    {
        CampaignWiki.Write(Path.Combine(folder, "wiki"), data.Wiki, durable: true);
        var plots = Path.Combine(folder, "trame");
        Directory.CreateDirectory(plots);
        foreach (var plot in data.Plots)
        {
            // Prefix also makes Windows device names harmless.
            if (!Regex.IsMatch(plot.Id, @"\A[A-Za-z0-9_-]{1,120}\z")) throw new InvalidDataException("ID trama non valido.");
            WriteNew(Path.Combine(plots, $"trama_{plot.Id}.json"), plot);
        }
        // Resolve paths from the selected save on load, including after transfer to another PC.
        WriteNew(Path.Combine(folder, "stato.json"), data with
        {
            Path = "", Setting = data.Setting with { Path = "" }, Plots = []
        });
    }

    private static string RevisionFolder(int revision) => $"revisione_{revision:D8}";

    private static void TryRemoveRevision(string folder)
    {
        try { Directory.Delete(folder, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private (string Id, int Number) Identify(string path)
    {
        var full = Path.GetFullPath(path);
        var parent = Path.GetDirectoryName(full);
        var number = CampaignNumber(full);
        if (parent is null || number == 0 || !catalogs.Any(root => SamePath(Path.GetDirectoryName(parent), root)))
            throw new InvalidDataException("Percorso di campagna non valido.");
        SettingPackage.RejectLink(parent);
        SettingPackage.RejectLink(full);
        return (Path.GetFileName(parent), number);
    }

    private static bool SamePath(string? left, string right) =>
        string.Equals(Path.TrimEndingDirectorySeparator(left ?? ""), Path.TrimEndingDirectorySeparator(right), StringComparison.OrdinalIgnoreCase);

    private static int LastCampaignNumber(string folder)
    {
        if (!Directory.Exists(folder)) return 0;
        SettingPackage.RejectLink(folder);
        return Directory.EnumerateDirectories(folder).Select(CampaignNumber).DefaultIfEmpty().Max();
    }

    private static int CampaignNumber(string path)
    {
        const string prefix = "campagna_";
        var name = Path.GetFileName(path);
        return name.StartsWith(prefix, StringComparison.Ordinal) &&
            int.TryParse(name.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : 0;
    }

    private static FileStream Lock(string path, string name = ".scrittura.lock")
    {
        for (int attempt = 0; ; attempt++)
        {
            try { return new FileStream(Path.Combine(path, name), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 50) { Thread.Sleep(20); }
        }
    }

    private static List<T> Scan<T>(string root, Func<string, T> read)
    {
        List<T> result = [];
        if (!Directory.Exists(root)) return result;
        foreach (var path in Directory.EnumerateDirectories(root))
        {
            try { SettingPackage.RejectLink(path); result.Add(read(path)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException) { }
        }
        return result;
    }

    private static T ReadJson<T>(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return JsonSerializer.Deserialize<T>(stream, SettingPackage.Json) ?? throw new InvalidDataException($"File vuoto: {path}");
    }

    private static void WriteNew<T>(string path, T data, JsonSerializerOptions? options = null)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, data, options ?? SettingPackage.Json);
        stream.Flush(true);
    }
}
