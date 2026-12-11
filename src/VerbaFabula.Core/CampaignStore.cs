using System.Globalization;
using System.Text.Json;

namespace VerbaFabula.Core;

public sealed class CampaignStore(string settingsRoot, string savesRoot)
{
    private readonly string settings = Path.GetFullPath(settingsRoot);
    private readonly string saves = Path.GetFullPath(savesRoot);
    private static readonly ICampaignFileSync Files = CampaignFileSync.Instance;
    private const string NotesFile = "note.rtf";
    private const string WriterLock = ".turno.lock";

    public IReadOnlyList<SettingInfo> ListSettings(Action<string>? report = null) => Scan(settings, path =>
        SettingPackage.Open(path).Info(Path.GetFileName(path), path), report).OrderBy(x => x.Title).ToList();

    public IReadOnlyList<CampaignInfo> ListCampaigns() => ListCampaigns(null);

    public IReadOnlyList<CampaignInfo> ListCampaigns(Action<string>? report)
    {
        return Scan(saves, path => Scan(path, ReadInfo, report)).SelectMany(entries => entries)
            .OrderBy(x => x.SettingTitle).ThenByDescending(x => x.UpdatedAt).ToList();
    }

    private CampaignInfo ReadInfo(string folder)
    {
        var (id, number) = Identify(folder);
        RequireState(folder);
        using var session = SessionLock(folder);
        using var guard = Lock(folder);
        return Info(Files.ReadState(folder, includeContents: false), folder, id, number);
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
            data = Files.SaveState(stage, data, CancellationToken.None);
            session = SessionLock(path);
            try
            {
                CampaignWorkspaceLink.Ensure(path, data.CampaignId, stage);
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
    // The game session keeps its shared handle until the player returns to the menu.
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
            CheckSelection(campaign, Files.ReadState(path, includeContents: false), path, id, number);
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
                var data = Files.ReadState(path);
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
        var data = Files.ReadState(path);
        var snapshot = Path.Combine(path, "ambientazione");
        var setting = SettingPackage.OpenManifest(snapshot, includeDefaultCharacter: data.CharacterInput is null).Info(id, snapshot);
        CampaignWorkspaceLink.Ensure(path, data.CampaignId);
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
        path = Path.GetFullPath(path);
        Identify(path);
        RequireState(path);
        using var session = SessionLock(path);
        using var writer = Lock(path, WriterLock);
        var data = Read(path);
        ct.ThrowIfCancellationRequested();
        // Remove the disposable projection first. If the commit fails it can be rebuilt.
        CampaignWorkspace.ClearAdvisorHistory(data);
        return View(SaveRevision(data with { History = data.History.ClearAdvisorChat() }, ct));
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
            Files.EnsureCurrent(data);
        var saved = SaveRevision(await update(), ct);
        committed?.Invoke();
        return saved;
    }

    private static CampaignData SaveRevision(CampaignData data, CancellationToken ct)
    {
        using var guard = Lock(data.Path);
        return Files.SaveState(data.Path, data, ct);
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
        if (!StateDirectoryExists(Path.Combine(path, "stato")))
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
                if (report != null && (CampaignNumber(path) > 0 || File.Exists(Path.Combine(path, SettingPackage.Manifest))))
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
}
