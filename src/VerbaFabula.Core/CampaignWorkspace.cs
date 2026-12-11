using System.Security.Cryptography;
using System.Text;
using IOPath = System.IO.Path;

namespace VerbaFabula.Core;

// Each invocation sees only its role's sources and a detached copy of the committed wiki.
internal sealed class CampaignWorkspace(DirectoryInfo root, string lease) : IDisposable
{
    internal string Path => root.FullName;
    internal string WikiRoot => System.IO.Path.Combine(Path, "wiki");

    private const string AdvisorView = "consulente";

    internal static string RootFor(string campaignPath, Guid campaignId)
    {
        var path = IOPath.TrimEndingDirectorySeparator(IOPath.GetFullPath(campaignPath));
        var user = Directory.GetParent(path)!.Parent!.Parent!;
        return IOPath.Combine(user.FullName, "workspace", WorkspaceKey(path, campaignId));
    }

    internal static string WorkspaceKey(string campaignPath, Guid campaignId)
    {
        var path = IOPath.TrimEndingDirectorySeparator(IOPath.GetFullPath(campaignPath));
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant()));
        return $"{campaignId:N}-{Convert.ToHexString(hash.AsSpan(0, 8))}";
    }

    internal static void Remove(string campaignPath, Guid campaignId)
    {
        var rootPath = RootFor(campaignPath, campaignId);
        SettingPackage.RejectLink(rootPath);
        if (Directory.Exists(rootPath)) DeleteEntry(new DirectoryInfo(rootPath));
    }

    internal static void ClearAdvisorHistory(CampaignData data)
    {
        var path = RootFor(data.Path, data.CampaignId);
        SettingPackage.RejectLink(path);
        if (!Directory.Exists(path)) return;

        foreach (var view in new DirectoryInfo(path).EnumerateDirectories())
        {
            if (!IsAdvisorView(view.Name)) continue;
            SettingPackage.RejectLink(view.FullName);
            var sources = new DirectoryInfo(IOPath.Combine(view.FullName, "fonti"));
            SettingPackage.RejectLink(sources.FullName);
            if (!sources.Exists) continue;

            // A process may have died while replacing the transcript, leaving its
            // temporary copy in a leased view which will never be synchronized again.
            foreach (var entry in sources.EnumerateFileSystemInfos())
                if (entry.Name.Equals("consulenze.json", StringComparison.OrdinalIgnoreCase) ||
                    FileContent.IsReplacementTemp(entry.Name))
                    DeleteEntry(entry);
        }
    }

    private static bool IsAdvisorView(string name) =>
        name.Equals(AdvisorView, StringComparison.OrdinalIgnoreCase) ||
        (name.StartsWith(AdvisorView + "-", StringComparison.OrdinalIgnoreCase) &&
         name[(AdvisorView.Length + 1)..] is { Length: > 0 } suffix && suffix.All(char.IsAsciiDigit));

    internal static string PathFor(CampaignData data, AgentRole role)
    {
        var name = role switch
        {
            AgentRole.GameMaster when data.Turn == 0 => "preparazione",
            AgentRole.GameMaster => "game-master",
            AgentRole.Author => "autore",
            AgentRole.WikiCurator => "curatore",
            AgentRole.Advisor => AdvisorView,
            _ => throw new ArgumentOutOfRangeException(nameof(role))
        };
        var basePath = IOPath.Combine(RootFor(data.Path, data.CampaignId), name);
        var path = basePath;
        // A CLI can outlive a crashed game. Never hand its working directory to a new
        // invocation. Normal exits release the lease and keep the same path for resume.
        for (var suffix = 1; HasLease(path); suffix++)
            path = basePath + "-" + suffix;
        return path;
    }

    private static bool HasLease(string path)
    {
        var leasePath = path + ".in-uso";
        return IOPath.Exists(leasePath) || new FileInfo(leasePath).LinkTarget != null;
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
            CampaignFileSync.Instance.SyncWorkspace(data, role, path);
            return workspace;
        }
        catch
        {
            workspace.Dispose();
            throw;
        }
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

    internal static void DeleteEntry(FileSystemInfo entry)
    {
        if (entry is DirectoryInfo directory && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            foreach (var child in directory.EnumerateFileSystemInfos())
                DeleteEntry(child);
        }
        entry.Delete();
    }

    public void Dispose()
    {
        try
        {
            File.Delete(lease);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
