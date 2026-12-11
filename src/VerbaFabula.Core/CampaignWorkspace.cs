using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;
using System.Text;
using IOPath = System.IO.Path;

namespace VerbaFabula.Core;

// Each invocation sees only its role's sources and a detached copy of the committed wiki.
internal sealed class CampaignWorkspace(DirectoryInfo root, string lease) : IDisposable
{
    internal string Path => root.FullName;
    internal string WikiRoot => System.IO.Path.Combine(Path, "wiki");

    private static readonly JsonSerializerOptions SourceJson = new(SettingPackage.Json)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    internal static string RootFor(string campaignPath, Guid campaignId)
    {
        var path = IOPath.TrimEndingDirectorySeparator(IOPath.GetFullPath(campaignPath));
        var user = Directory.GetParent(path)!.Parent!.Parent!;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant()));
        return IOPath.Combine(user.FullName, "workspace", $"{campaignId:N}-{Convert.ToHexString(hash.AsSpan(0, 8))}");
    }

    internal static void Remove(string campaignPath, Guid campaignId)
    {
        var rootPath = RootFor(campaignPath, campaignId);
        SettingPackage.RejectLink(rootPath);
        if (Directory.Exists(rootPath)) Directory.Delete(rootPath, true);
    }

    internal static string PathFor(CampaignData data, AgentRole role)
    {
        var name = role switch
        {
            AgentRole.GameMaster when data.Turn == 0 => "preparazione",
            AgentRole.GameMaster => "game-master",
            AgentRole.Author => "autore",
            AgentRole.WikiCurator => "curatore",
            AgentRole.Advisor => "consulente",
            _ => throw new ArgumentOutOfRangeException(nameof(role))
        };
        var basePath = IOPath.Combine(RootFor(data.Path, data.CampaignId), name);
        var path = basePath;
        // A CLI can outlive a crashed game. Never hand its working directory to a new
        // invocation. Normal exits release the lease and keep the same path for resume.
        for (var suffix = 1; File.Exists(path + ".in-uso"); suffix++)
            path = basePath + "-" + suffix;
        return path;
    }

    internal static CampaignWorkspace Open(CampaignData data, AgentRole role)
    {
        var path = PathFor(data, role);
        SettingPackage.RejectLink(path);
        var directory = Directory.CreateDirectory(path);
        var lease = path + ".in-uso";
        using (File.Open(lease, FileMode.CreateNew, FileAccess.Write)) { }
        var workspace = new CampaignWorkspace(directory, lease);
        try
        {
            workspace.Clear();
            workspace.Materialize(data, role);
            return workspace;
        }
        catch
        {
            workspace.Dispose();
            throw;
        }
    }

    private void Materialize(CampaignData data, AgentRole role)
    {
        bool advisor = role == AgentRole.Advisor;
        CampaignWiki.Write(WikiRoot, data.Wiki, publicOnly: advisor);
        if (!advisor)
        {
            SettingPackage.CopyTo(data.Setting.Path, System.IO.Path.Combine(Path, "ambientazione"), data.CharacterInput);
        }
        var sources = root.CreateSubdirectory("fonti").FullName;
        void Write(string name, string content) => File.WriteAllText(System.IO.Path.Combine(sources, name), content);

        Write("diario.md", data.Journal);
        Write("scene.json", Transcript(data.History, advisor: false));
        if (advisor) Write("consulenze.json", Transcript(data.History, advisor: true));
        else Write("trame.json", JsonSerializer.Serialize(data.Plots, SourceJson));
        // Some native file readers have no directory listing tool. Index only this role's view.
        Write("elenco-file.md", string.Join('\n', Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories)
            .Select(file => IOPath.GetRelativePath(Path, file).Replace('\\', '/')).Order(StringComparer.Ordinal)));
    }

    internal IReadOnlyDictionary<string, string> ReadWiki(CampaignData data, string[] removePages)
    {
        var pages = CampaignWiki.Read(WikiRoot);
        if (data.Wiki.Keys.Any(page => !pages.ContainsKey(page)))
            throw new InvalidDataException("Una pagina è scomparsa dalla wiki di lavoro. Riprova l’operazione.");
        if (removePages.Length == 0) return pages;

        // Apply requested deletions to the snapshot in memory, never to arbitrary paths on disk.
        var result = new Dictionary<string, string>(pages, StringComparer.Ordinal);
        foreach (var path in removePages)
        {
            if (path == null || !path.StartsWith("wiki/", StringComparison.Ordinal))
                throw new InvalidDataException("Percorso di rimozione della wiki non valido.");
            var page = path["wiki/".Length..];
            if (CampaignWiki.IsRegister(page) || CampaignWiki.IsCorrectionReport(page) ||
                ProtagonistWiki.IsProtected(page) || page is "pubblica/indice.md" or "privata/indice.md" ||
                !result.Remove(page))
                throw new InvalidDataException("Impossibile rimuovere una pagina protetta o inesistente.");
        }
        return result;
    }

    private static string Transcript(CampaignHistory history, bool advisor)
    {
        // Turn zero remains in the player's transcript, outside the playable conversation.
        var turns = history.Turni.Where(turn => turn.Turno > 0).Select(turn => turn with
        {
            Scambi = turn.Scambi.Where(s => advisor == (s.MessaggioConsulente != null)).ToList()
        }).Where(t => t.Scambi.Count > 0);
        return JsonSerializer.Serialize(turns, SourceJson);
    }

    private void Clear()
    {
        SettingPackage.RejectLink(Path);
        foreach (var entry in root.EnumerateFileSystemInfos())
        {
            if (entry is DirectoryInfo directory)
                directory.Delete(recursive: !entry.Attributes.HasFlag(FileAttributes.ReparsePoint));
            else
                entry.Delete();
        }
    }

    public void Dispose()
    {
        try
        {
            Clear();
            File.Delete(lease);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
