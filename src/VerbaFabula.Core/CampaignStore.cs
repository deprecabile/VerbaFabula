using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace VerbaFabula.Core;

public sealed class CampaignStore(string settingsRoot, string savesRoot)
{
    private readonly string settings = Path.GetFullPath(settingsRoot);
    private readonly string saves = Path.GetFullPath(savesRoot);
    private const string Pointer = "campagna.json";
    private const int CampaignFormat = 3;
    private const string HistoryFile = "storico.json";
    private const string NotesFile = "note.rtf";
    private static readonly JsonSerializerOptions HistoryJson = new(SettingPackage.Json)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    private sealed record Head(int Revision, string Folder, string SettingTitle, string CharacterName, DateTimeOffset UpdatedAt,
        int FormatVersion);

    public IReadOnlyList<SettingInfo> ListSettings(Action<string>? report = null) => Scan(settings, path =>
        SettingPackage.Open(path).Info(Path.GetFileName(path), path), report).OrderBy(x => x.Title).ToList();

    public IReadOnlyList<CampaignInfo> ListCampaigns()
    {
        return Scan(saves, path => Scan(path, ReadInfo)).SelectMany(entries => entries)
            .OrderBy(x => x.SettingTitle).ThenByDescending(x => x.UpdatedAt).ToList();
    }

    private CampaignInfo ReadInfo(string folder)
    {
        var (id, number) = Identify(folder);
        var pointer = Path.Combine(folder, Pointer);
        SettingPackage.RejectLink(pointer);
        var head = ReadJson<Head>(pointer);
        if (head.Revision <= 0 || head.Folder != RevisionFolder(head.Revision) || head.UpdatedAt == default)
            throw new InvalidDataException("Riferimento al turno non valido.");
        return new CampaignInfo(folder, id, head.SettingTitle, number, head.CharacterName, head.UpdatedAt)
            { IsCompatible = head.FormatVersion == CampaignFormat };
    }

    public CampaignData Create(SettingInfo setting, string? character)
    {
        var data = Create(setting, character, out var session);
        session.Dispose();
        return data;
    }

    public CampaignData Create(SettingInfo setting, string? character, out IDisposable session)
    {
        var source = Path.GetFullPath(setting.Path);
        if (!SamePath(Path.GetDirectoryName(source), settings) || Path.GetFileName(source) != setting.Id)
            throw new InvalidDataException("Ambientazione esterna al catalogo.");
        SettingPackage.OpenManifest(source);
        var parent = Path.Combine(saves, setting.Id);
        SettingPackage.RejectLink(saves);
        SettingPackage.RejectLink(parent);
        Directory.CreateDirectory(parent);
        var stage = Path.Combine(parent, ".creazione-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            var snapshot = Path.Combine(stage, "ambientazione");
            var input = string.IsNullOrWhiteSpace(character) ? null : character;
            var copied = SettingPackage.CopyTo(source, snapshot, input);
            using var guard = Lock(parent, ".numerazione.lock");
            var number = checked(LastCampaignNumber(parent) + 1);
            var path = Path.Combine(parent, $"campagna_{number}");
            var data = new CampaignData
            {
                Path = path, Number = number, Setting = copied.Info(setting.Id, Path.Combine(path, "ambientazione")),
                CharacterInput = input,
                CharacterName = copied.DefaultCharacter ?? "Personaggio personale",
                CampaignId = Guid.NewGuid(), Wiki = WikiSeed.Create(snapshot)
            };
            data = Commit(stage, data);
            session = SessionLock(path);
            try
            {
                Directory.Move(stage, path);
                return data;
            }
            catch
            {
                session.Dispose();
                throw;
            }
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }

    // The lock lives beside the save so it can stay open across the directory rename.
    // A game window keeps its shared handle until the player returns to the menu.
    private static FileStream SessionLock(string path, bool exclusive = false)
    {
        var file = Path.Combine(Path.GetDirectoryName(path)!, $".{Path.GetFileName(path)}.sessione.lock");
        SettingPackage.RejectLink(file);
        try
        {
            return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                exclusive ? FileShare.None : FileShare.ReadWrite);
        }
        catch (IOException ex) when (exclusive && (ex.HResult & 0xffff) == 32)
        {
            throw new InvalidOperationException("La campagna è in uso. Chiudila prima di eliminarla.", ex);
        }
    }

    public IDisposable AcquireSession(CampaignInfo campaign)
    {
        var path = Path.GetFullPath(campaign.Path);
        Identify(path);
        var session = SessionLock(path);
        try
        {
            CheckSelection(campaign, path);
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    private void CheckSelection(CampaignInfo campaign, string path)
    {
        if (ReadInfo(path) != campaign)
            throw new InvalidOperationException("La campagna è cambiata. Aggiorna l’elenco e selezionala di nuovo.");
    }

    public void DeleteCampaign(CampaignInfo campaign)
    {
        var path = Path.GetFullPath(campaign.Path);
        Identify(path);
        var parent = Path.GetDirectoryName(path)!;
        var removed = Path.Combine(parent, ".eliminazione-" + Guid.NewGuid().ToString("N"));
        using (Lock(parent, ".numerazione.lock"))
        using (SessionLock(path, exclusive: true))
        {
            // Probe the existing writer/reader locks too. Windows needs all handles
            // inside the directory closed before moving it out of the catalog.
            using (Lock(path, ".turno.lock"))
            using (Lock(path))
            {
                CheckSelection(campaign, path);
                RejectLinkedEntries(path);
            }
            Directory.Move(path, removed);
        }
        try { Directory.Delete(removed, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Campagna rimossa dall’elenco. Impossibile eliminare tutti i file in {removed}.", ex);
        }
    }

    private static void RejectLinkedEntries(string path)
    {
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(path));
        while (pending.TryPop(out var folder))
        {
            foreach (var entry in folder.EnumerateFileSystemInfos())
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidDataException("La campagna contiene un collegamento su disco.");
                if (entry is DirectoryInfo child) pending.Push(child);
            }
        }
    }

    public CampaignData Read(string path)
    {
        var (id, number) = Identify(path);
        using var session = SessionLock(path);
        using var guard = Lock(path);
        var head = ReadJson<Head>(Path.Combine(path, Pointer));
        if (head.FormatVersion != CampaignFormat)
            throw new InvalidDataException("Formato di campagna incompatibile. Avvia una nuova partita.");
        if (head.Folder != RevisionFolder(head.Revision)) throw new InvalidDataException("Riferimento al turno non valido.");
        var folder = Path.Combine(path, head.Folder);
        SettingPackage.RejectLink(folder);
        var wikiRoot = Path.Combine(folder, "wiki");
        if (!Directory.Exists(wikiRoot))
            throw new InvalidDataException("La wiki manca da questo salvataggio. Le partite precedenti alla wiki richiedono una nuova campagna.");
        var snapshot = Path.Combine(path, "ambientazione");
        var data = ReadJson<CampaignData>(Path.Combine(folder, "stato.json"));
        var wiki = CampaignWiki.Read(wikiRoot);
        ValidateCharacter(data, wiki);
        var setting = SettingPackage.OpenManifest(snapshot, includeDefaultCharacter: data.CharacterInput is null).Info(id, snapshot);
        var historyPath = PublishHistory(path, folder);
        var plots = Directory.EnumerateFiles(Path.Combine(folder, "trame"), "*.json")
            .Order(StringComparer.Ordinal).Select(ReadJson<Plot>).ToList();
        return data with
        {
            Path = Path.GetFullPath(path), Revision = head.Revision, Number = number, UpdatedAt = head.UpdatedAt,
            Setting = setting, Plots = plots,
            Wiki = wiki,
            History = ReadJson<CampaignHistory>(historyPath)
        };
    }

    public CampaignView LoadView(string path) => View(Read(path));

    public Task<byte[]?> LoadNotesAsync(string path, CancellationToken ct = default) =>
        Task.Run<byte[]?>(async () =>
        {
            var campaignPath = Path.GetFullPath(path);
            Identify(campaignPath);
            using var session = SessionLock(campaignPath);
            var file = Path.Combine(campaignPath, NotesFile);
            try
            {
                RejectNotesLink(file);
                await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read,
                    FileShare.Read | FileShare.Delete, bufferSize: 4096, useAsync: true);
                using var content = new MemoryStream();
                await stream.CopyToAsync(content, ct);
                return content.ToArray();
            }
            catch (FileNotFoundException) { return null; }
        }, ct);

    public Task SaveNotesAsync(string path, byte[] content, CancellationToken ct = default) =>
        Task.Run(async () =>
        {
            ArgumentNullException.ThrowIfNull(content);
            var campaignPath = Path.GetFullPath(path);
            Identify(campaignPath);
            using var session = SessionLock(campaignPath);
            var file = Path.Combine(campaignPath, NotesFile);
            RejectNotesLink(file);
            var next = Path.Combine(campaignPath, ".note-" + Guid.NewGuid().ToString("N"));
            var created = false;
            try
            {
                await using (var stream = new FileStream(next, FileMode.CreateNew, FileAccess.Write,
                    FileShare.None, bufferSize: 4096, useAsync: true))
                {
                    created = true;
                    await stream.WriteAsync(content, ct);
                    stream.Flush(flushToDisk: true);
                }
                RejectNotesLink(file);
                ct.ThrowIfCancellationRequested();
                File.Move(next, file, overwrite: true);
            }
            catch
            {
                if (created)
                {
                    try { File.Delete(next); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                throw;
            }
        }, ct);

    private static void RejectNotesLink(string path)
    {
        try
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException($"Collegamento non ammesso: {path}");
        }
        catch (FileNotFoundException) { }
    }

    public CampaignView ClearAdvisorChat(string path, CancellationToken ct)
    {
        var data = Read(path);
        return View(Save(data with { History = data.History.ClearAdvisorChat() }, ct));
    }

    public static CampaignView View(CampaignData data) => new(
        new CampaignInfo(data.Path, data.Setting.Id, data.Setting.Title, data.Number, data.CharacterName, data.UpdatedAt),
        data.Turn, data.LocationName, data.Journal, data.GameChat, data.AdvisorChat,
        data.Phase != CampaignPhase.AwaitingAnswer && (data.Phase != CampaignPhase.Playing || data.NeedsLocation ||
            !data.Plots.Any(p => p.Kind == "arc" && p.Status == "active")), data.Scene)
    {
        Phase = data.Phase, PendingWikiReview = data.PendingWikiReview,
        CharacterSections = ProtagonistWiki.Sections(data.Wiki)
    };

    public CampaignData Save(CampaignData data, CancellationToken ct = default)
    {
        Identify(data.Path);
        using var session = SessionLock(data.Path);
        using var writer = Lock(data.Path, ".turno.lock");
        return SaveRevision(data, ct);
    }

    // A resumed GM conversation advances outside the save file. Serialize writers before
    // sending the action, while still allowing readers to see the last committed revision.
    internal async Task<CampaignData> UpdateAsync(CampaignData data, Func<Task<CampaignData>> update, CancellationToken ct)
    {
        Identify(data.Path);
        using var session = SessionLock(data.Path);
        using var writer = Lock(data.Path, ".turno.lock");
        CheckRevision(data);
        return SaveRevision(await update(), ct);
    }

    private static void CheckRevision(CampaignData data)
    {
        var head = ReadJson<Head>(Path.Combine(data.Path, Pointer));
        if (head.FormatVersion != CampaignFormat)
            throw new InvalidDataException("Formato di campagna incompatibile. Avvia una nuova partita.");
        if (data.Revision != head.Revision || data.UpdatedAt != head.UpdatedAt)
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

    private static void ValidateCharacter(CampaignData data, IReadOnlyDictionary<string, string> wiki)
    {
        if (!Enum.IsDefined(data.Phase) || string.IsNullOrWhiteSpace(data.CharacterName))
            throw new InvalidDataException("Fase della campagna o nome del protagonista non valido.");
        ProtagonistWiki.Validate(wiki, data.Phase is CampaignPhase.Character or CampaignPhase.AwaitingAnswer
            ? null : data.CharacterName);
    }

    private static CampaignData Commit(string root, CampaignData value, CancellationToken ct = default)
    {
        ValidateCharacter(value, value.Wiki);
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
            WriteNew(next, new Head(data.Revision, version, data.Setting.Title, data.CharacterName, data.UpdatedAt, CampaignFormat));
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
        if (parent is null || number == 0 || !SamePath(Path.GetDirectoryName(parent), saves))
            throw new InvalidDataException("Percorso di campagna non valido.");
        SettingPackage.RejectLink(saves);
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
        var file = Path.Combine(path, name);
        SettingPackage.RejectLink(file);
        for (int attempt = 0; ; attempt++)
        {
            try { return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 50) { Thread.Sleep(20); }
        }
    }

    private static List<T> Scan<T>(string root, Func<string, T> read, Action<string>? report = null)
    {
        List<T> result = [];
        if (!Directory.Exists(root)) return result;
        foreach (var path in Directory.EnumerateDirectories(root))
        {
            try { SettingPackage.RejectLink(path); result.Add(read(path)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
            {
                if (report != null && File.Exists(Path.Combine(path, SettingPackage.Manifest)))
                    report($"{Path.GetFileName(path)} — {ex.Message}");
            }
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
