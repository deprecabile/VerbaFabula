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
        var lore = SettingPackage.Open(data.Setting.Path);
        lore.CopyLore(data.Setting.Path, System.IO.Path.Combine(Path, "ambientazione"), includePrivate: !advisor);
        var sources = root.CreateSubdirectory("fonti").FullName;
        void Write(string name, string content) => File.WriteAllText(System.IO.Path.Combine(sources, name), content);

        Write("scheda.md", data.Sheet);
        Write("diario.md", data.Journal);
        Write("scene.json", Transcript(data.History, advisor: false));
        if (advisor) Write("consulenze.json", Transcript(data.History, advisor: true));
        else Write("trame.json", JsonSerializer.Serialize(data.Plots, SourceJson));
    }

    private static string Transcript(CampaignHistory history, bool advisor)
    {
        var turns = history.Turni.Select(turn => new HistoryTurn(turn.Turno, turn.Scambi
            .Where(s => advisor ? s.MessaggioConsulente != null : s.MessaggioGm != null).ToList()))
            .Where(t => t.Scambi.Count > 0);
        return JsonSerializer.Serialize(turns, SourceJson);
    }

    public void Dispose()
    {
        try { root.Delete(recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
