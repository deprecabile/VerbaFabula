using System.Text.Json;
using System.Text.Json.Serialization;

namespace VerbaFabula.Core;

// Each invocation sees only its role's sources and a detached copy of the committed wiki.
internal sealed class CampaignWorkspace : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("verbafabula-campagna-");
    internal string Path => root.FullName;
    internal string WikiRoot => System.IO.Path.Combine(Path, "wiki");

    private static readonly JsonSerializerOptions SourceJson = new(SettingPackage.Json)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    internal static CampaignWorkspace Open(CampaignData data, AgentRole role)
    {
        var workspace = new CampaignWorkspace();
        try
        {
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

    public void Dispose()
    {
        try { root.Delete(recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
