using System.Text.Json;
using static VerbaFabula.Core.NarrativeProtocol;

namespace VerbaFabula.Core;

public sealed class GameEngine(CampaignStore store, IAgentRunner runner, NarrativeInstructions? prompts = null)
{
    private readonly NarrativeInstructions instructions = prompts ?? new(Path.Combine(AppContext.BaseDirectory, "prompts"));

    public async Task<CampaignView> CreateAsync(SettingInfo setting, string? character, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return await PrepareScenesAsync(store.Create(setting, character), ct);
    }

    public Task<CampaignView> PrepareAsync(string path, CancellationToken ct) =>
        PrepareScenesAsync(store.Read(path), ct);

    public async Task<CampaignView> AdviseAsync(string path, string question, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        var data = store.Read(path);
        var context = new
        {
            publicLore = store.ReadLore(data, includePrivate: false),
            data.CharacterName, data.Sheet, data.Scene, data.WorldTime, data.LocationId, data.LocationName,
            data.Setting.Calendar, data.Setting.StartYear,
            recentScenes = data.GameChat.TakeLast(12), conversation = data.AdvisorChat.TakeLast(12), question
        };
        using var workspace = CampaignWorkspace.Open(data, AgentRole.Advisor);
        var (answer, _) = await AskAsync<AdvisorReply>(workspace, AgentRole.Advisor, context, AdvisorSchema, ct);
        RequireText(answer.Reply, "risposta del Consulente");
        ct.ThrowIfCancellationRequested();
        return CampaignStore.View(store.Save(data with
        {
            History = data.History.Append(data.Turn, new(question, MessaggioConsulente: answer.Reply))
        }, ct));
    }

    public async Task<CampaignView> ActAsync(string path, string action, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        var data = store.Read(path);
        if (CampaignStore.View(data).NeedsPreparation)
        {
            var ready = await PrepareScenesAsync(data, ct);
            if (ready.NeedsPreparation || ready.Notice is not null)
                return ready;
            data = store.Read(path);
        }
        data = await PlaySceneAsync(data, action, ct);
        return await PrepareScenesAsync(data, ct);
    }

    // Each completed stage is durable. A retry after arriving in a town resumes at its plots.
    private async Task<CampaignView> PrepareScenesAsync(CampaignData data, CancellationToken ct)
    {
        try
        {
            data = await PreparePlotsAsync(data, ct);
            if (data.NeedsOpening)
            {
                data = await PlaySceneAsync(data, null, ct);
                data = await PreparePlotsAsync(data, ct);
            }
            return CampaignStore.View(data);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            var current = CampaignStore.View(store.Read(data.Path));
            var reason = ex is OperationCanceledException ? "Operazione annullata." : ex.Message;
            return current with { Notice = "Partita salvata. " + reason +
                (current.NeedsPreparation ? " Puoi riprendere la preparazione." : "") };
        }
    }

    private async Task<CampaignData> PreparePlotsAsync(CampaignData data, CancellationToken ct)
    {
        bool needArc = !data.Plots.Any(p => p.Kind == "arc" && p.Status == "active");
        bool needLocal = data.NeedsLocation && !data.PreparedLocations.Contains(data.LocationId);
        if (!needArc && !needLocal) return data;

        var context = new
        {
            lore = store.ReadLore(data, includePrivate: true),
            data.CharacterName, data.CharacterInput, data.Sheet, data.Scene, data.WorldTime,
            data.Setting.Calendar, data.Setting.StartYear,
            data.LocationId, data.LocationName, data.PreparedLocations,
            existingPlots = data.Plots.Select(p => new { p.Id, p.Kind, p.Title, p.Status, p.LocationId }),
            relevantHistory = data.Plots.Where(p => p.Kind == "arc" || p.LocationId == data.LocationId),
            generateArc = needArc, generateLocal = needLocal
        };
        using var workspace = CampaignWorkspace.Open(data, AgentRole.Author);
        var (response, _) = await AskAsync<AuthorReply>(workspace, AgentRole.Author,
            context, AuthorSchema, ct);
        var drafts = response.Plots;
        if (drafts.Any(p => p is null || p.Kind is not ("arc" or "local"))
            || drafts.Count(p => p.Kind == "arc") != (needArc ? 1 : 0)
            || (needLocal ? drafts.Count(p => p.Kind == "local") is < 2 or > 3 : drafts.Any(p => p.Kind == "local")))
            throw new InvalidDataException("L'autore ha restituito una selezione di trame incompleta.");

        var plots = data.Plots.ToList();
        foreach (var draft in drafts)
        {
            RequireText(draft.Title, "titolo della trama");
            RequireText(draft.Notes, "contenuto della trama");
            var id = $"{draft.Kind}-{Guid.NewGuid():N}";
            plots.Add(new Plot(id, draft.Title, draft.Kind, data.LocationId, "active", draft.Notes));
        }
        ct.ThrowIfCancellationRequested();
        return store.Save(data with
        {
            Plots = plots, NeedsLocation = false,
            PreparedLocations = needLocal ? [.. data.PreparedLocations, data.LocationId] : data.PreparedLocations
        }, ct);
    }

    private Task<CampaignData> PlaySceneAsync(CampaignData data, string? action, CancellationToken ct) =>
        store.UpdateAsync(data, () => ResolveSceneAsync(data, action, ct), ct);

    private async Task<CampaignData> ResolveSceneAsync(CampaignData data, string? action, CancellationToken ct)
    {
        object SceneContext(bool continuing) => new
        {
            lore = continuing ? null : store.ReadLore(data, includePrivate: true), opening = data.Turn == 0,
            data.CharacterInput, data.CharacterName, data.Sheet, data.Scene, data.WorldTime,
            data.Setting.Calendar, data.Setting.StartYear,
            data.Turn, data.LocationId, data.LocationName, data.PreparedLocations,
            recentScenes = continuing ? null : data.GameChat.TakeLast(16),
            plotIndex = data.Plots.Select(p => new { p.Id, p.Kind, p.Title, p.Status, p.LocationId }),
            scenePlots = data.Plots.Where(p => p.Status == "active" &&
                (p.Kind == "arc" || p.LocationId == data.LocationId || data.FollowedPlots.Contains(p.Id))),
            action
        };
        using var workspace = CampaignWorkspace.Open(data, AgentRole.GameMaster);
        var (response, session) = await AskAsync<TurnReply>(workspace, AgentRole.GameMaster,
            SceneContext(false), TurnSchema, ct, new AgentConversation(data.GameMasterSession,
                data.GameMasterSession is null ? null : JsonSerializer.Serialize(SceneContext(true), Json)));
        RequireText(response.Narration, "narrazione");
        var exchange = new Exchange(action, MessaggioGm: response.Narration);
        ct.ThrowIfCancellationRequested();
        if (response.Clarify)
        {
            if (response.Scene is not null)
                throw new InvalidDataException("Una richiesta di chiarimento deve avere scene impostato a null.");
            return data with
            {
                History = data.History.Append(data.Turn, exchange),
                GameMasterSession = session, NeedsOpening = false
            };
        }

        RequireText(response.CharacterName, "nome del personaggio");
        RequireText(response.Sheet, "scheda del personaggio");
        var scene = SceneValidation.Validate(response.Scene, data.Scene, data.Setting, opening: data.Turn == 0);
        var turn = data.Turn + 1;
        var history = data.History.Append(turn, exchange, scene);

        var plots = data.Plots.ToList();
        var followed = data.FollowedPlots.ToList();
        var seen = new HashSet<string>();
        foreach (var update in response.PlotUpdates)
        {
            if (update is null || !seen.Add(update.Id) || update.Status is not ("active" or "resolved" or "abandoned"))
                throw new InvalidDataException("Il Game Master ha restituito un aggiornamento trama non valido.");
            int index = plots.FindIndex(p => p.Id == update.Id && p.Status == "active");
            if (index < 0) throw new InvalidDataException("Il Game Master ha indicato una trama sconosciuta o chiusa.");
            var old = plots[index];
            bool wasKnown = followed.Contains(old.Id);
            if (((update.Discovered && !wasKnown) || (wasKnown && update.Status != "active"))
                && string.IsNullOrWhiteSpace(response.JournalEntry))
                throw new InvalidDataException("Manca la nota pubblica per una missione scoperta o conclusa.");
            plots[index] = old with { Status = update.Status, Notes = string.IsNullOrWhiteSpace(update.Notes) ? old.Notes : update.Notes };
            if (update.Discovered && !wasKnown) followed.Add(old.Id);
        }
        var journal = string.IsNullOrWhiteSpace(response.JournalEntry) ? data.Journal
            : string.Join("\n\n", new[] { data.Journal, response.JournalEntry.Trim() }.Where(s => s.Length > 0));
        var wiki = CampaignWiki.Read(workspace.WikiRoot);
        ct.ThrowIfCancellationRequested();
        return data with
        {
            NeedsOpening = false, Turn = turn, Scene = scene,
            CharacterName = response.CharacterName, Sheet = response.Sheet, Journal = journal,
            LegacyLocationId = null, LegacyLocationName = null, LegacyWorldTime = null,
            NeedsLocation = response.ImportantLocation && !data.PreparedLocations.Contains(scene.LocationId),
            Wiki = wiki, History = history, GameMasterSession = session, Plots = plots, FollowedPlots = followed
        };
    }

    private async Task<(T Reply, AgentSession? Session)> AskAsync<T>(CampaignWorkspace workspace, AgentRole role, object context,
        string schema, CancellationToken ct, AgentConversation? conversation = null)
    {
        ct.ThrowIfCancellationRequested();
        var request = new AgentRequest(role, instructions.Read(role),
            JsonSerializer.Serialize(context, Json), schema, conversation, workspace.Path);
        var result = await runner.RunAsync(request, ct);
        try
        {
            return (JsonSerializer.Deserialize<T>(result.Output, Json) ?? throw new JsonException(), result.Session);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Il modello ha restituito una risposta incompleta o non valida.", ex);
        }
    }

    private static void RequireText(string? value, string field)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException($"Risposta incompleta: {field}.");
    }
}
