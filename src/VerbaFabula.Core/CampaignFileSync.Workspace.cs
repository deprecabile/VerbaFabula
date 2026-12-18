using System.Text.Json;
using System.Text.Json.Serialization;

namespace VerbaFabula.Core;

internal sealed partial class CampaignFileSync
{
    private static readonly JsonSerializerOptions WorkspaceJson = new(SettingPackage.Json)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public void SyncWorkspace(CampaignData data, AgentRole role, string path)
    {
        SyncFiles(path, WorkspaceFiles(data, role));
    }

    internal static void SyncFiles(string path, Dictionary<string, FileContent> files)
    {
        SettingPackage.RejectLink(path);
        var directories = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in files.Keys)
        {
            for (int slash = name.IndexOf('/'); slash >= 0; slash = name.IndexOf('/', slash + 1))
                directories.Add(name[..slash]);
        }

        var root = Directory.CreateDirectory(path);
        RemoveUnexpectedWorkspaceEntries(root, "", files, directories);
        ForFiles(files, entry =>
        {
            var (name, content) = entry;
            var file = Path.Combine(path, name);
            if (!File.Exists(file))
                content.WriteNew(file);
            else if (!content.Matches(file))
                content.Replace(file);
        });
    }

    private static void RemoveUnexpectedWorkspaceEntries(DirectoryInfo directory, string prefix,
        Dictionary<string, FileContent> files, HashSet<string> directories)
    {
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            var name = prefix + entry.Name;
            if (!entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                if (entry is DirectoryInfo child && directories.Contains(name))
                {
                    RemoveUnexpectedWorkspaceEntries(child, name + "/", files, directories);
                    continue;
                }
                if (entry is FileInfo && files.ContainsKey(name))
                    continue;
            }
            CampaignWorkspace.DeleteEntry(entry);
        }
    }

    private static Dictionary<string, FileContent> WorkspaceFiles(CampaignData data, AgentRole role)
    {
        var files = new Dictionary<string, FileContent>(StringComparer.Ordinal);
        bool advisor = role == AgentRole.Advisor;
        CampaignWiki.ValidatePages(data.Wiki, publicOnly: advisor);
        foreach (var (name, content) in data.Wiki)
        {
            if (!advisor || name.StartsWith("pubblica/", StringComparison.Ordinal))
                files.Add("wiki/" + name, FileContent.Text(content));
        }
        if (!advisor)
        {
            var (_, manifest, character, pages) = SettingPackage.Snapshot(data.Setting.Path, data.CharacterInput);
            files.Add("ambientazione/" + SettingPackage.Manifest, FileContent.Text(manifest));
            files.Add("ambientazione/" + SettingPackage.CharacterFile, FileContent.Text(character));
            foreach (var (name, content) in pages)
                files.Add("ambientazione/wiki/" + name, FileContent.Text(content));
        }

        files.Add("fonti/diario.md", FileContent.Text(data.Journal));
        files.Add("fonti/scene.json", WorkspaceTranscript(data.History, advisor: false));
        if (advisor) files.Add("fonti/consulenze.json", WorkspaceTranscript(data.History, advisor: true));
        else files.Add("fonti/trame.json", FileContent.Json(data.Plots, WorkspaceJson));

        // Produce the index from the role's intended files, independent of temporary files on disk.
        files.Add("fonti/elenco-file.md", FileContent.Text(string.Join('\n', files.Keys.Order(StringComparer.Ordinal))));
        return files;
    }

    private static FileContent WorkspaceTranscript(CampaignHistory history, bool advisor)
    {
        // Turn zero remains in the player's transcript, outside the playable conversation.
        var turns = history.Turni.Where(turn => turn.Turno > 0).Select(turn => turn with
        {
            Scambi = turn.Scambi.Where(s => advisor == (s.MessaggioConsulente != null)).ToList()
        }).Where(t => t.Scambi.Count > 0);
        return FileContent.Json(turns, WorkspaceJson);
    }
}
