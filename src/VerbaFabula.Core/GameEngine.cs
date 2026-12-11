using System.Security.Cryptography;
using System.Text.Json;
using static VerbaFabula.Core.NarrativeProtocol;

namespace VerbaFabula.Core;

public sealed partial class GameEngine(CampaignStore store, IAgentRunner runner, NarrativeInstructions? prompts = null,
    string? settingsPath = null)
{
    private readonly NarrativeInstructions instructions = prompts ?? new(Path.Combine(AppContext.BaseDirectory, "prompts"));

    private readonly string configuration = Path.GetFullPath(settingsPath ?? Path.Combine(AppContext.BaseDirectory, "gioco.settings.json"));

    public event Action<string, CampaignView?>? Progress;

    private static object WikiContext(CampaignData data, bool publicOnly = false)
    {
        var context = new Dictionary<string, object>
        {
            ["publicIndex"] = data.Wiki["pubblica/indice.md"],
            ["characterIndex"] = data.Wiki[ProtagonistWiki.Index],
            ["locationPages"] = data.Wiki.Keys
                .Where(path => !publicOnly || path.StartsWith("pubblica/", StringComparison.Ordinal))
                .Where(path => path.EndsWith($"/{data.LocationId}.md", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith($"/{data.LocationId}/indice.md", StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.Ordinal).Select(path => "wiki/" + path).ToArray()
        };
        if (!publicOnly) context["privateIndex"] = data.Wiki["privata/indice.md"];
        return context;
    }

    public async Task<CampaignView> CreateAsync(SettingInfo setting, string? character, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return await PrepareScenesAsync(store.Create(setting, character), ct);
    }

    public Task<CampaignView> PrepareAsync(string path, CancellationToken ct) =>
        PrepareScenesAsync(store.Read(path), ct, resuming: true);

    public async Task<CampaignView> AdviseAsync(string path, string question, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        var data = store.Read(path);
        return CampaignStore.View(await store.UpdateAsync(data, () => AskAdvisorAsync(data, question, ct), ct));
    }

    private async Task<CampaignData> AskAdvisorAsync(CampaignData data, string question, CancellationToken ct)
    {
        var context = new
        {
            world = data.Setting.Title, wiki = WikiContext(data, publicOnly: true),
            data.CharacterName, data.Scene, data.LocationId, data.LocationName,
            data.Setting.Calendar, data.Setting.StartYear,
            recentScenes = RecentScenes(data, 12), conversation = data.AdvisorChat.TakeLast(12), question
        };
        using var workspace = CampaignWorkspace.Open(data, AgentRole.Advisor);
        ct.ThrowIfCancellationRequested();
        var request = new AgentRequest(AgentRole.Advisor, instructions.Read(AgentRole.Advisor),
            JsonSerializer.Serialize(context, Json), OutputSchema: null, WorkspacePath: workspace.Path);
        var result = await runner.RunAsync(request, ct);
        RequireText(result.Output, "risposta del Consulente");
        ct.ThrowIfCancellationRequested();
        return data with
        {
            History = data.History.Append(data.Turn, new(question, MessaggioConsulente: result.Output))
        };
    }

    public async Task<CampaignView> ActAsync(string path, string action, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        var data = store.Read(path);
        if (data.Phase == CampaignPhase.AwaitingAnswer)
        {
            data = await DefineCharacterAsync(data, action, ct);
            return await PrepareScenesAsync(data, ct);
        }
        if (CampaignStore.View(data).NeedsPreparation)
        {
            var ready = await PrepareScenesAsync(data, ct);
            if (ready.NeedsPreparation || ready.Notice is not null || ready.Phase != CampaignPhase.Playing)
                return ready;
            data = store.Read(path);
        }
        var beforeTurn = data.Turn;
        data = await PlaySceneAsync(data, action, ct);
        return data.Turn == beforeTurn ? CampaignStore.View(data) : await PrepareScenesAsync(data, ct);
    }

    // Each completed stage is durable. A retry after arriving in a town resumes at its plots.
    private async Task<CampaignView> PrepareScenesAsync(CampaignData data, CancellationToken ct, bool resuming = false)
    {
        string? notice = data.ReviewWarning;
        // A failed curator must not permanently block a new arc. On an explicit retry,
        // use the last committed wiki if the review fails again and leave it pending.
        bool retryingReview = resuming && data.PendingWikiReview;
        try
        {
            if (data.Phase == CampaignPhase.Character)
                data = await DefineCharacterAsync(data, null, ct);
            if (data.Phase == CampaignPhase.AwaitingAnswer)
                return CampaignStore.View(data);

            if (data.Phase == CampaignPhase.Opening)
            {
                data = await PreparePlotsAsync(data, ct);
                Progress?.Invoke("Il Game Master sta aprendo la prima scena…", null);
                data = await PlaySceneAsync(data, null, ct);
                notice = data.ReviewWarning;
            }

            if (data.PendingWikiReview)
            {
                Progress?.Invoke("Il Curatore sta aggiornando la wiki…", CampaignStore.View(data));
                try
                {
                    data = await ReviewWikiAsync(data, ct);
                }
                catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or OperationCanceledException))
                {
                    notice = JoinNotice(notice, $"Revisione della wiki rinviata. {ex.Message}");
                    if (!retryingReview && UnreviewedArcs(data.Plots, data).Any())
                        return CampaignStore.View(data) with { Notice = notice + " Riprendi la preparazione prima del nuovo arco." };
                }
            }
            ct.ThrowIfCancellationRequested();
            data = await PreparePlotsAsync(data, ct);
            return CampaignStore.View(data) with { Notice = notice };
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            var current = CampaignStore.View(store.Read(data.Path));
            var reason = ex is OperationCanceledException ? "Operazione annullata." : ex.Message;
            return current with
            {
                Interruption = ex is OperationCanceledException ? PreparationInterruption.Cancelled : PreparationInterruption.Failed,
                Notice = JoinNotice(notice, "Partita salvata. " + reason +
                    (current.NeedsPreparation ? " Puoi riprendere la preparazione." : ""))
            };
        }
    }

    private static string JoinNotice(string? previous, string message) =>
        previous is null ? message : previous + " " + message;

    private static IEnumerable<ChatLine> RecentScenes(CampaignData data, int count) =>
        data.History.Chat(advisor: false, includeCharacter: false).TakeLast(count);

    private Task<CampaignData> DefineCharacterAsync(CampaignData data, string? answer, CancellationToken ct)
    {
        Progress?.Invoke("Il Game Master sta preparando la scheda del personaggio…", null);
        return UpdateGameMasterAsync(data, async data =>
        {
            using var workspace = CampaignWorkspace.Open(data, AgentRole.GameMaster);
            var context = new Dictionary<string, object?>
            {
                ["phase"] = "character", ["world"] = data.Setting.Title, ["wiki"] = WikiContext(data),
                ["locationId"] = data.LocationId, ["scene"] = data.Scene, ["turn"] = data.Turn,
                ["startYear"] = data.Setting.StartYear, ["calendar"] = data.Setting.Calendar,
                ["characterConversation"] = data.GameChat, ["answer"] = answer
            };
            if (data.CharacterInput is { } input)
                context["characterInput"] = input;
            else
                context["defaultProfile"] = File.ReadAllText(Path.Combine(workspace.Path, "ambientazione", SettingPackage.CharacterFile));
            var session = data.PreparationSession;
            // One repair request for the entire draft, in the same detached workspace.
            for (int attempt = 0; ; attempt++)
            {
                var (reply, nextSession) = await AskAsync<CharacterReply>(workspace, AgentRole.GameMaster,
                    context, CharacterSchema, ct, new AgentConversation(session), instructions.ReadCharacterCreation());
                ct.ThrowIfCancellationRequested();
                session = nextSession;
                if (reply.Clarify)
                {
                    RequireText(reply.Question, "chiarimento sul personaggio");
                    return data with
                    {
                        Phase = CampaignPhase.AwaitingAnswer, PreparationSession = session,
                        History = data.History.Append(0, new(answer, MessaggioGm: reply.Question))
                    };
                }
                var pages = CampaignWiki.Read(workspace.WikiRoot);
                if (data.Wiki.Keys.Union(pages.Keys, StringComparer.Ordinal).Any(path =>
                    !path.StartsWith(ProtagonistWiki.Prefix, StringComparison.Ordinal) &&
                    data.Wiki.GetValueOrDefault(path) != pages.GetValueOrDefault(path)))
                    throw new InvalidDataException("Durante la creazione puoi modificare solo la scheda del protagonista.");
                var errors = ProtagonistWiki.ValidationErrors(pages, reply.CharacterName).ToList();
                if (string.IsNullOrWhiteSpace(reply.CharacterName)) errors.Add("Manca il nome del personaggio.");
                if (errors.Count != 0)
                {
                    if (attempt > 0)
                        throw new InvalidDataException("Scheda incompleta. " + string.Join(" ", errors));
                    context["validationErrors"] = errors;
                    context["characterName"] = reply.CharacterName;
                    Progress?.Invoke("Il Game Master sta completando le sezioni mancanti…", null);
                    continue;
                }
                return data with
                {
                    Phase = CampaignPhase.Opening, PreparationSession = session,
                    CharacterName = reply.CharacterName,
                    Wiki = CampaignWiki.RecordChanges(data.Wiki, pages, 0, null, AgentRole.GameMaster),
                    History = answer is null ? data.History : data.History.Append(0, new(answer))
                };
            }
        }, ct);
    }

    private async Task<CampaignData> PreparePlotsAsync(CampaignData data, CancellationToken ct)
    {
        bool needArc = !data.Plots.Any(p => p.Kind == "arc" && p.Status == "active");
        bool needLocal = data.NeedsLocation && !data.PreparedLocations.Contains(data.LocationId);
        if (!needArc && !needLocal) return data;
        if (data.Turn == 0 && needArc && data.PendingPremise == null)
            data = await store.UpdateAsync(data, () => ChoosePremiseAsync(data, ct), ct);
        return await store.UpdateAsync(data, () => GeneratePlotsAsync(data, needArc, needLocal, ct), ct);
    }

    private static object AuthorContext(CampaignData data, bool needArc, bool needLocal, bool ideation) =>
        new
        {
            phase = ideation ? "ideation" : "plots", premise = data.PendingPremise,
            world = data.Setting.Title, wiki = WikiContext(data), data.CampaignId, data.Turn,
            characterConversation = data.Turn != 0 ? null : data.History.Turni.FirstOrDefault(t => t.Turno == 0)?.Scambi
                .Where(e => e.MessaggioConsulente is null),
            recentScenes = RecentScenes(data, 12),
            data.CharacterName, characterInput = data.Turn == 0 ? data.CharacterInput : null, data.Scene,
            data.Setting.Calendar, data.Setting.StartYear,
            data.LocationId, data.LocationName, data.PreparedLocations,
            existingPlots = data.Plots.Select(p => new { p.Id, p.Kind, p.Title, p.Status, p.LocationId }),
            relevantHistory = data.Plots.Where(p => p.Kind == "arc" || p.LocationId == data.LocationId),
            generateArc = needArc, generateLocal = needLocal
        };

    private async Task<CampaignData> ChoosePremiseAsync(CampaignData data, CancellationToken ct)
    {
        Progress?.Invoke("L’Autore sta immaginando sei possibili avventure…", null);
        using var workspace = CampaignWorkspace.Open(data, AgentRole.Author);
        var (reply, _) = await AskAsync<PremiseReply>(workspace, AgentRole.Author,
            AuthorContext(data, false, false, ideation: true), PremiseSchema, ct, prompt: instructions.ReadIdeation());
        var ideas = reply.Premises.Select(idea => idea?.Trim()).ToArray();
        if (ideas.Length != 6 || ideas.Any(string.IsNullOrWhiteSpace) ||
            ideas.Distinct(StringComparer.OrdinalIgnoreCase).Count() != ideas.Length)
            throw new InvalidDataException("L’Autore deve proporre sei premesse distinte e non vuote.");
        return data with { PendingPremise = ideas[RandomNumberGenerator.GetInt32(ideas.Length)] };
    }

    private async Task<CampaignData> GeneratePlotsAsync(CampaignData data, bool needArc, bool needLocal, CancellationToken ct)
    {
        Progress?.Invoke("L’Autore sta preparando le avventure…", null);
        using var workspace = CampaignWorkspace.Open(data, AgentRole.Author);
        var (response, _) = await AskAsync<AuthorReply>(workspace, AgentRole.Author,
            AuthorContext(data, needArc, needLocal, ideation: false), AuthorSchema, ct);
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
        return data with
        {
            Plots = plots, NeedsLocation = false, PendingPremise = null,
            PreparedLocations = needLocal ? [.. data.PreparedLocations, data.LocationId] : data.PreparedLocations
        };
    }

    private Task<CampaignData> PlaySceneAsync(CampaignData data, string? action, CancellationToken ct) =>
        UpdateGameMasterAsync(data, current => ResolveSceneAsync(current, action, ct), ct);

    private async Task<CampaignData> ResolveSceneAsync(CampaignData data, string? action, CancellationToken ct)
    {
        object SceneContext(bool continuing) => new
        {
            phase = "scene", world = data.Setting.Title, wiki = WikiContext(data), opening = data.Turn == 0,
            data.CharacterName, data.Scene,
            data.Setting.Calendar, data.Setting.StartYear,
            data.Turn, data.LocationId, data.LocationName, data.PreparedLocations,
            recentScenes = continuing ? null : RecentScenes(data, 16),
            plotIndex = data.Plots.Select(p => new { p.Id, p.Kind, p.Title, p.Status, p.LocationId }),
            scenePlots = data.Plots.Where(p => p.Status == "active" &&
                (p.Kind == "arc" || p.LocationId == data.LocationId || data.FollowedPlots.Contains(p.Id))),
            action
        };
        using var workspace = CampaignWorkspace.Open(data, AgentRole.GameMaster);
        bool opening = data.Phase == CampaignPhase.Opening;
        var previous = opening ? data.PreparationSession : data.GameMasterSession;
        var (response, session) = await AskAsync<TurnReply>(workspace, AgentRole.GameMaster,
            SceneContext(false), TurnSchema, ct, new AgentConversation(previous,
                previous is null ? null : JsonSerializer.Serialize(SceneContext(true), Json)));
        RequireText(response.Narration, "narrazione");
        var exchange = new Exchange(action, MessaggioGm: response.Narration);
        ct.ThrowIfCancellationRequested();
        if (response.Clarify)
        {
            if (data.Phase == CampaignPhase.Opening)
                throw new InvalidDataException("La scheda è pronta. Il Game Master deve aprire la prima scena.");
            if (response.Scene is not null)
                throw new InvalidDataException("Una richiesta di chiarimento deve avere scene impostato a null.");
            return data with
            {
                History = data.History.Append(data.Turn, exchange),
                GameMasterSession = session
            };
        }

        RequireText(response.CharacterName, "nome del personaggio");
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
        var wiki = CampaignWiki.RecordChanges(data.Wiki, workspace.ReadWiki(data, response.RemovePages), turn, scene, AgentRole.GameMaster);
        var interval = ReviewInterval(out var warning);
        bool review = data.PendingWikiReview || turn % interval == 0 || UnreviewedArcs(plots, data).Any();
        ct.ThrowIfCancellationRequested();
        return data with
        {
            Phase = CampaignPhase.Playing, Turn = turn, Scene = scene,
            PendingWikiReview = review, ReviewWarning = warning,
            CharacterName = response.CharacterName, Journal = journal,
            NeedsLocation = response.ImportantLocation && !data.PreparedLocations.Contains(scene.LocationId),
            Wiki = wiki, History = history, PreparationSession = null, GameMasterSession = opening ? null : session,
            Plots = plots, FollowedPlots = followed
        };
    }

    private async Task<(T Reply, AgentSession? Session)> AskAsync<T>(CampaignWorkspace workspace, AgentRole role, object context,
        string schema, CancellationToken ct, AgentConversation? conversation = null, string? prompt = null)
    {
        ct.ThrowIfCancellationRequested();
        var request = new AgentRequest(role, prompt ?? instructions.Read(role),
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
