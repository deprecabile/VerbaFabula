using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;

namespace VerbaFabula.Core;

public sealed class CampaignStore(string settingsRoot, string savesRoot)
{
    private readonly string settings = Path.GetFullPath(settingsRoot);
    private readonly string saves = Path.GetFullPath(savesRoot);
    private const string State = "stato";
    private const string NextState = ".stato-nuovo";
    private const string PreviousState = ".stato-precedente";
    private const string DeferredState = ".stato-confermato";
    private const string PreviousDeferredState = ".stato-confermato-precedente";
    private const string MetadataFile = "campagna.json";
    private const string HistoryFile = "storico.json";
    private const string NotesFile = "note.rtf";
    private const string WriterLock = ".turno.lock";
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
        RequireState(folder);
        using var session = SessionLock(folder);
        using var guard = Lock(folder);
        return Info(ReadCommitted(folder), folder, id, number);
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
            var path = Path.Combine(parent, CampaignFolder(number));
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
        finally { TryRemoveTree(stage); }
    }

    // The lock lives beside the save so it can stay open across the directory rename.
    // A game window keeps its shared handle until the player returns to the menu.
    private static FileStream SessionLock(string path, bool exclusive = false)
    {
        var file = Path.Combine(Path.GetDirectoryName(path)!, $".{Path.GetFileName(path)}.sessione.lock");
        SettingPackage.RejectLink(file);
        try
        {
            return OpenRegularFile(file, FileMode.OpenOrCreate, FileAccess.ReadWrite,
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
        var (id, number) = Identify(path);
        RequireState(path);
        var session = SessionLock(path);
        try
        {
            using var guard = Lock(path);
            CheckSelection(campaign, ReadCommitted(path), path, id, number);
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    private static void CheckSelection(CampaignInfo campaign, CampaignData data, string path, string id, int number)
    {
        if (Info(data, path, id, number) != campaign)
            throw new InvalidOperationException("La campagna è cambiata. Aggiorna l’elenco e selezionala di nuovo.");
    }

    public void DeleteCampaign(CampaignInfo campaign)
    {
        var path = Path.GetFullPath(campaign.Path);
        var (id, number) = Identify(path);
        RequireState(path);
        var parent = Path.GetDirectoryName(path)!;
        var removed = Path.Combine(parent, ".eliminazione-" + Guid.NewGuid().ToString("N"));
        Guid campaignId;
        using (Lock(parent, ".numerazione.lock"))
        using (SessionLock(path, exclusive: true))
        {
            // Close the handles inside the campaign before renaming its directory on Windows.
            using (Lock(path, WriterLock))
            using (Lock(path))
            {
                var data = ReadCommitted(path, cleanUp: false);
                CheckSelection(campaign, data, path, id, number);
                campaignId = data.CampaignId;
            }
            RejectLinkedEntries(path);
            Directory.Move(path, removed);
        }
        try { CampaignWorkspace.Remove(path, campaignId); }
        finally
        {
            try { RemoveTree(removed); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                throw new IOException($"Campagna rimossa dall’elenco. Impossibile eliminare tutti i file in {removed}.", ex);
            }
        }
    }

    private static void RejectLinkedEntries(string path)
    {
        SettingPackage.RejectLink(path);
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(path));
        while (pending.TryPop(out var folder))
        {
            foreach (var entry in folder.EnumerateFileSystemInfos())
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidDataException("La campagna contiene un collegamento su disco.");
                if (entry is DirectoryInfo child) pending.Push(child);
                else using (OpenRegularFile(entry.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { }
            }
        }
    }

    public CampaignData Read(string path)
    {
        path = Path.GetFullPath(path);
        var (id, number) = Identify(path);
        RequireState(path);
        using var session = SessionLock(path);
        using var guard = Lock(path);
        var data = ReadCommitted(path, includeContents: true);
        var snapshot = Path.Combine(path, "ambientazione");
        var setting = SettingPackage.OpenManifest(snapshot, includeDefaultCharacter: data.CharacterInput is null).Info(id, snapshot);
        return data with { Path = path, Number = number, Setting = setting };
    }

    public CampaignView LoadView(string path) => View(Read(path));

    public Task<byte[]?> LoadNotesAsync(string path, CancellationToken ct = default) =>
        Task.Run<byte[]?>(async () =>
        {
            var campaignPath = Path.GetFullPath(path);
            Identify(campaignPath);
            RequireState(campaignPath);
            using var session = SessionLock(campaignPath);
            var file = Path.Combine(campaignPath, NotesFile);
            try
            {
                await using var stream = OpenRegularFile(file, FileMode.Open, FileAccess.Read,
                    FileShare.Read | FileShare.Delete, FileOptions.Asynchronous);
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
            RequireState(campaignPath);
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
        try { using var file = OpenRegularFile(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
        catch (FileNotFoundException) { }
    }

    public CampaignView ClearAdvisorChat(string path, CancellationToken ct)
    {
        var data = Read(path);
        return View(Save(data with { History = data.History.ClearAdvisorChat() }, ct));
    }

    public static CampaignView View(CampaignData data) => new(
        Info(data, data.Path, data.Setting.Id, data.Number),
        data.Turn, data.LocationName, data.Journal, data.GameChat, data.AdvisorChat,
        data.Phase != CampaignPhase.AwaitingAnswer && (data.Phase != CampaignPhase.Playing || data.NeedsLocation ||
            !data.Plots.Any(p => p.Kind == "arc" && p.Status == "active")), data.Scene)
    {
        Phase = data.Phase, PendingWikiReview = data.PendingWikiReview,
        CharacterSections = ProtagonistWiki.Sections(data.Wiki)
    };

    private static CampaignInfo Info(CampaignData data, string path, string id, int number) =>
        new(path, id, data.Setting.Title, number, data.CharacterName, data.UpdatedAt) { CampaignId = data.CampaignId };

    public CampaignData Save(CampaignData data, CancellationToken ct = default)
    {
        Identify(data.Path);
        RequireState(data.Path);
        using var session = SessionLock(data.Path);
        using var writer = Lock(data.Path, WriterLock);
        return SaveRevision(data, ct);
    }

    // A resumed GM conversation advances outside the save file. Serialize writers before
    // sending the action, while still allowing readers to see the last committed revision.
    internal async Task<CampaignData> UpdateAsync(CampaignData data, Func<Task<CampaignData>> update, CancellationToken ct,
        Action? committed = null)
    {
        Identify(data.Path);
        RequireState(data.Path);
        using var session = SessionLock(data.Path);
        using var writer = Lock(data.Path, WriterLock);
        using (Lock(data.Path))
        {
            CheckRevision(data, ReadCommitted(data.Path));
            RequireStagingSpace(data.Path);
        }
        var saved = SaveRevision(await update(), ct);
        committed?.Invoke();
        return saved;
    }

    private static void CheckRevision(CampaignData data, CampaignData current)
    {
        if (data.CampaignId != current.CampaignId || data.Revision != current.Revision || data.UpdatedAt != current.UpdatedAt)
            throw new InvalidOperationException("Questa campagna è stata aggiornata. Riaprila per leggere l’ultimo turno.");
    }

    private static CampaignData SaveRevision(CampaignData data, CancellationToken ct)
    {
        using var guard = Lock(data.Path);
        CheckRevision(data, ReadCommitted(data.Path));
        ct.ThrowIfCancellationRequested();
        return Commit(data.Path, data, ct);
    }

    private static void ValidateCharacter(CampaignData data, IReadOnlyDictionary<string, string> wiki)
    {
        if (!Enum.IsDefined(data.Phase) || string.IsNullOrWhiteSpace(data.CharacterName))
            throw new InvalidDataException("Fase della campagna o nome del protagonista non valido.");
        ProtagonistWiki.Validate(wiki, data.Phase is CampaignPhase.Character or CampaignPhase.AwaitingAnswer
            ? null : data.CharacterName);
    }

    private static void RequireStagingSpace(string root)
    {
        if (StateDirectoryExists(Path.Combine(root, NextState)) || StateDirectoryExists(Path.Combine(root, PreviousState)) ||
            StateDirectoryExists(Path.Combine(root, PreviousDeferredState)))
            throw new IOException("Impossibile liberare le cartelle temporanee del salvataggio.");
    }

    private static CampaignData Commit(string root, CampaignData value, CancellationToken ct = default)
    {
        ValidateCharacter(value, value.Wiki);
        var data = value with
        {
            Revision = checked(value.Revision + 1), UpdatedAt = DateTimeOffset.UtcNow,
            PlotIds = value.Plots.Select(plot => plot.Id).Order(StringComparer.Ordinal).ToArray()
        };
        ValidateProgress(data);
        var state = Path.Combine(root, State);
        var next = Path.Combine(root, NextState);
        var previous = Path.Combine(root, PreviousState);
        var deferred = Path.Combine(root, DeferredState);
        RequireStagingSpace(root);
        Directory.CreateDirectory(next);
        try
        {
            WriteSnapshot(next, data);
            ct.ThrowIfCancellationRequested();
            if (StateDirectoryExists(deferred))
                Publish(next, deferred, Path.Combine(root, PreviousDeferredState));
            else
                Publish(next, state, previous, deferred);
        }
        finally { TryRemoveTree(next); }
        return data;
    }

    private static void Publish(string source, string destination, string backup, string? deferred = null)
    {
        if (StateDirectoryExists(destination))
        {
            RejectLinkedEntries(destination);
            try { Directory.Move(destination, backup); }
            catch (Exception ex) when (OperatingSystem.IsWindows() && (ex is IOException or UnauthorizedAccessException) &&
                (ex.HResult & 0xffff) is 5 or 32 or 33 && deferred != null)
            {
                // An open Markdown file can block renaming its parent on Windows. Commit
                // the full snapshot beside it, or leave an already committed one in place.
                if (source != deferred) Directory.Move(source, deferred);
                return;
            }
        }
        try { Directory.Move(source, destination); }
        catch
        {
            if (StateDirectoryExists(backup)) Directory.Move(backup, destination);
            throw;
        }
        TryRemoveTree(backup);
    }

    private static CampaignData ReadCommitted(string root, bool includeContents = false, bool cleanUp = true)
    {
        var state = Path.Combine(root, State);
        var previous = Path.Combine(root, PreviousState);
        var next = Path.Combine(root, NextState);
        var deferred = Path.Combine(root, DeferredState);
        var backup = Path.Combine(root, PreviousDeferredState);
        var restoring = !StateDirectoryExists(state);
        if (restoring && !StateDirectoryExists(previous))
            throw new InvalidDataException("Stato della campagna mancante.");

        var folder = restoring ? previous : state;
        var data = ReadMetadata(folder);
        var confirmed = StateDirectoryExists(deferred) ? deferred : StateDirectoryExists(backup) ? backup : null;
        if (confirmed != null)
        {
            var latest = ReadMetadata(confirmed);
            if (latest.CampaignId != data.CampaignId || latest.Revision <= data.Revision)
                throw new InvalidDataException("Lo stato confermato non corrisponde alla campagna.");
            data = ReadContents(confirmed, latest);
            RejectLinkedEntries(confirmed);
        }

        // Validate the chosen state before restoring it or discarding a remaining snapshot.
        var hasDebris = Path.Exists(previous) || Path.Exists(next);
        if (confirmed == null && (includeContents || restoring || (cleanUp && hasDebris)))
            data = ReadContents(folder, data);

        if (restoring)
        {
            RejectLinkedEntries(previous);
            Directory.Move(previous, state);
        }
        if (cleanUp && hasDebris)
        {
            TryRemoveTree(next);
            if (!restoring) TryRemoveTree(previous);
        }
        if (cleanUp && confirmed != null)
        {
            if (confirmed == backup) Directory.Move(backup, deferred);
            else TryRemoveTree(backup);
            // Never promote while an older fallback could be mistaken for the current turn.
            if (!StateDirectoryExists(backup) && !StateDirectoryExists(previous))
                Publish(deferred, state, previous, deferred);
        }
        return data;
    }

    private static CampaignData ReadMetadata(string folder)
    {
        var data = ReadJson<CampaignData>(Path.Combine(folder, MetadataFile), MetadataJson);
        if (data.Revision <= 0 || data.UpdatedAt == default || data.CampaignId == Guid.Empty ||
            string.IsNullOrWhiteSpace(data.Setting?.Title) || string.IsNullOrWhiteSpace(data.CharacterName) ||
            !Enum.IsDefined(data.Phase))
            throw new InvalidDataException("Dati della campagna non validi.");
        return data;
    }

    private static CampaignData ReadContents(string folder, CampaignData data)
    {
        var wikiRoot = Path.Combine(folder, "wiki");
        if (!StateDirectoryExists(wikiRoot))
            throw new InvalidDataException("La wiki manca da questo salvataggio.");
        var wiki = CampaignWiki.Read(wikiRoot);
        ValidateCharacter(data, wiki);
        var history = ReadJson<CampaignHistory>(Path.Combine(folder, HistoryFile));
        if (history.Turni is null || history.Turni.Any(turn => turn is null || turn.Scambi is null ||
            turn.Scambi.Any(exchange => exchange is null)))
            throw new InvalidDataException("Storico della campagna non valido.");
        var plotsRoot = Path.Combine(folder, "trame");
        if (!StateDirectoryExists(plotsRoot))
            throw new InvalidDataException("Le trame mancano da questo salvataggio.");
        var plots = new List<Plot>();
        foreach (var file in Directory.EnumerateFileSystemEntries(plotsRoot).Order(StringComparer.Ordinal))
        {
            var plot = ReadJson<Plot>(file);
            if (Path.GetFileName(file) != PlotFileName(plot.Id))
                throw new InvalidDataException("Nome del file di trama non valido.");
            plots.Add(plot);
        }
        var loaded = data with { Wiki = wiki, History = history, Plots = plots };
        ValidateProgress(loaded);
        return loaded;
    }

    private static void ValidateProgress(CampaignData data)
    {
        // A well-formed but incomplete snapshot must never displace a recoverable one.
        var turns = data.History.Turni;
        if (data.Turn < 0 || (data.Turn > 0) != (data.Phase == CampaignPhase.Playing) ||
            (data.Turn == 0) != (data.Scene == null) ||
            (turns.LastOrDefault()?.Turno ?? 0) != data.Turn || turns.LastOrDefault()?.Scene != data.Scene ||
            turns.Count(t => t.Turno > 0) != data.Turn)
            throw new InvalidDataException("Storico della campagna non coerente con la scena salvata.");
        if (data.PlotIds == null || !data.PlotIds.SequenceEqual(data.Plots.Select(p => p.Id).Order(StringComparer.Ordinal)) ||
            data.FollowedPlots == null || data.ReviewedArcIds == null ||
            data.FollowedPlots.Concat(data.ReviewedArcIds).Except(data.PlotIds).Any() ||
            (data.PendingPremise != null && (data.Phase != CampaignPhase.Opening ||
                string.IsNullOrWhiteSpace(data.PendingPremise) || data.Plots.Any(p => p.Kind == "arc"))))
            throw new InvalidDataException("Trame della campagna incomplete o non coerenti.");
    }

    private static void WriteSnapshot(string folder, CampaignData data)
    {
        CampaignWiki.Write(Path.Combine(folder, "wiki"), data.Wiki, durable: true);
        var plots = Path.Combine(folder, "trame");
        Directory.CreateDirectory(plots);
        foreach (var plot in data.Plots)
            WriteNew(Path.Combine(plots, PlotFileName(plot.Id)), plot);
        WriteNew(Path.Combine(folder, HistoryFile), data.History, HistoryJson);
        WriteNew(Path.Combine(folder, MetadataFile), data, MetadataJson);
    }

    private static string PlotFileName(string id)
    {
        // The prefix also avoids Windows device names.
        if (id is null || !Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{1,120}\z"))
            throw new InvalidDataException("ID trama non valido.");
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

    private static bool StateDirectoryExists(string path)
    {
        SettingPackage.RejectLink(path);
        try
        {
            if (!File.GetAttributes(path).HasFlag(FileAttributes.Directory))
                throw new InvalidDataException($"Cartella della campagna non valida: {path}");
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private static void RequireState(string path)
    {
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException(path);
        var state = Path.Combine(path, State);
        // The second probe covers a publication between the first two checks.
        if (!Path.Exists(state) && !Path.Exists(Path.Combine(path, PreviousState)) && !Path.Exists(state))
            throw new InvalidDataException("Stato della campagna mancante.");
    }

    private static void RemoveTree(string folder)
    {
        if (!StateDirectoryExists(folder)) return;
        RejectLinkedEntries(folder);
        Directory.Delete(folder, recursive: true);
    }

    private static void TryRemoveTree(string folder)
    {
        try { RemoveTree(folder); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
    }

    private (string Id, int Number) Identify(string path)
    {
        var full = Path.GetFullPath(path);
        var parent = Path.GetDirectoryName(full);
        var number = CampaignNumber(full);
        if (parent is null || number == 0 || !SamePath(Path.GetDirectoryName(parent), saves))
            throw new InvalidDataException("Percorso di campagna non valido.");
        SettingPackage.RejectLink(full);
        return (Path.GetFileName(parent), number);
    }

    private static bool SamePath(string? left, string right) =>
        string.Equals(Path.TrimEndingDirectorySeparator(left ?? ""), Path.TrimEndingDirectorySeparator(right), StringComparison.OrdinalIgnoreCase);

    private static int LastCampaignNumber(string folder)
    {
        if (!Directory.Exists(folder)) return 0;
        SettingPackage.RejectLink(folder);
        return Directory.EnumerateFileSystemEntries(folder).Select(CampaignNumber).DefaultIfEmpty().Max();
    }

    private static string CampaignFolder(int number) => "campagna_" + number.ToString(CultureInfo.InvariantCulture);

    private static int CampaignNumber(string path)
    {
        const string prefix = "campagna_";
        var name = Path.GetFileName(path);
        return name.StartsWith(prefix, StringComparison.Ordinal) &&
            int.TryParse(name.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n) &&
            n > 0 && name == CampaignFolder(n) ? n : 0;
    }

    private static FileStream Lock(string path, string name = ".scrittura.lock")
    {
        var file = Path.Combine(path, name);
        for (int attempt = 0; ; attempt++)
        {
            try { return OpenRegularFile(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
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

    private static FileStream OpenRegularFile(string path, FileMode mode, FileAccess access, FileShare share,
        FileOptions options = FileOptions.None)
    {
        SettingPackage.RejectLink(path);
        var stream = new FileStream(path, mode, access, share, bufferSize: 4096, options);
        try
        {
            CampaignWiki.RequireSingleLink(stream, $"Collegamento fisico non ammesso: {path}");
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static T ReadJson<T>(string path, JsonSerializerOptions? options = null)
    {
        using var stream = OpenRegularFile(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return JsonSerializer.Deserialize<T>(stream, options ?? SettingPackage.Json) ??
            throw new InvalidDataException($"File vuoto: {path}");
    }

    private static void WriteNew<T>(string path, T data, JsonSerializerOptions? options = null)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, data, options ?? SettingPackage.Json);
        stream.Flush(true);
    }
}
