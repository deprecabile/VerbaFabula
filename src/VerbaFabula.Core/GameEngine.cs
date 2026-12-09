using System.Text.Json;
using System.Text.RegularExpressions;
using static VerbaFabula.Core.NarrativeProtocol;

namespace VerbaFabula.Core;

public sealed class GameEngine(CampaignStore store, IAgentRunner runner)
{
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
            data.CharacterName, data.Sheet, data.WorldTime, data.LocationName,
            recentScenes = data.GameChat.TakeLast(12), conversation = data.AdvisorChat.TakeLast(12), question
        };
        using var workspace = CampaignWorkspace.Open(data, AgentRole.Advisor);
        var (answer, _) = await AskAsync<AdvisorReply>(workspace, AgentRole.Advisor, NarrativeInstructions.Advisor,
            context, AdvisorSchema, ct);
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
            data.CharacterName, data.CharacterInput, data.Sheet, data.WorldTime,
            data.LocationId, data.LocationName, data.PreparedLocations,
            existingPlots = data.Plots.Select(p => new { p.Id, p.Kind, p.Title, p.Status, p.LocationId }),
            relevantHistory = data.Plots.Where(p => p.Kind == "arc" || p.LocationId == data.LocationId),
            generateArc = needArc, generateLocal = needLocal
        };
        const string shape = """
            Genera esattamente un elemento kind=arc se generateArc è true, altrimenti zero.
            Genera due o tre elementi kind=local se generateLocal è true, altrimenti zero.
            Usa title per il titolo privato. In notes conserva tutti i dettagli per il GM, inclusi
            i PNG, le motivazioni, i tempi (breve o lunga), gli indizi, le svolte e le alternative.
            """;
        using var workspace = CampaignWorkspace.Open(data, AgentRole.Author);
        var (response, _) = await AskAsync<AuthorReply>(workspace, AgentRole.Author, NarrativeInstructions.Author + "\n" + shape,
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
            data.CharacterInput, data.CharacterName, data.Sheet, data.WorldTime,
            data.Turn, data.LocationId, data.LocationName, data.PreparedLocations,
            recentScenes = continuing ? null : data.GameChat.TakeLast(16),
            plotIndex = data.Plots.Select(p => new { p.Id, p.Kind, p.Title, p.Status, p.LocationId }),
            scenePlots = data.Plots.Where(p => p.Status == "active" &&
                (p.Kind == "arc" || p.LocationId == data.LocationId || data.FollowedPlots.Contains(p.Id))),
            action
        };
        const string shape = """
            Lo stato e le trame di questo messaggio descrivono l'ultimo salvataggio.
            Se un tentativo precedente è in conflitto con il salvataggio, segui il salvataggio.
            Quando lore e recentScenes sono null, usa l'ambientazione e il dialogo già presenti nella conversazione.
            Se opening=true presenta il protagonista e la prima scena nel luogo iniziale. Usa la
            scheda del pacchetto quando characterInput è vuoto; altrimenti usa il personaggio personale
            e, solo se manca un dato essenziale, chiedilo prima di aprire la scena.
            Se opening=true e action contiene la risposta a un chiarimento, completa la scheda usando
            quella risposta e il colloquio iniziale, poi presenta la prima scena giocabile.
            clarify=true indica una domanda indispensabile al giocatore: narra solo la domanda,
            lascia vuoti gli altri campi testuali e usa una lista di aggiornamenti vuota.
            Per un turno risolto, narration è il racconto pubblico. characterName, worldTime,
            locationId e locationName descrivono lo stato dopo la scena. locationId identifica il centro
            abitato o la zona, in lettere minuscole ASCII, numeri e trattini; locationName il punto
            preciso. Conserva l'ID passando da una via all'altra nella stessa città. importantLocation
            è true per una zona che merita occasioni locali. sheet è l'intera scheda pubblica
            aggiornata con inventario completo, risorse, capacità e condizioni. journalEntry è una
            nuova nota pubblica sui fatti rilevanti e sulle missioni scoperte (può essere vuota).
            In plotUpdates includi solo le trame toccate, con l'ID esatto. notes sostituisce le note
            private della trama e ne conserva premesse, indizi, sviluppi e progressi; stringa vuota
            mantiene le note precedenti. discovered=true quando il personaggio ha incontrato la pista.
            Scrivi un journalEntry pubblico per ogni nuova scoperta e per la conclusione di ogni
            incarico conosciuto, limitandoti a ciò che il personaggio ne sa.
            Usa resolved o abandoned se la trama è chiusa; anche un arco divenuto impossibile si chiude.
            """;
        using var workspace = CampaignWorkspace.Open(data, AgentRole.GameMaster);
        var (response, session) = await AskAsync<TurnReply>(workspace, AgentRole.GameMaster, NarrativeInstructions.GameMaster + "\n" + shape,
            SceneContext(false), TurnSchema, ct, new AgentConversation(data.GameMasterSession,
                data.GameMasterSession is null ? null : JsonSerializer.Serialize(SceneContext(true), Json)));
        RequireText(response.Narration, "narrazione");
        var turn = response.Clarify ? data.Turn : data.Turn + 1;
        var history = data.History.Append(turn, new(action, MessaggioGm: response.Narration));
        ct.ThrowIfCancellationRequested();
        if (response.Clarify)
            return data with { History = history, GameMasterSession = session, NeedsOpening = false };

        RequireText(response.CharacterName, "nome del personaggio");
        RequireText(response.WorldTime, "tempo di gioco");
        RequireText(response.LocationName, "luogo");
        RequireText(response.Sheet, "scheda del personaggio");
        if (!Regex.IsMatch(response.LocationId, @"\A[a-z0-9]+(?:-[a-z0-9]+)*\z"))
            throw new InvalidDataException("Il Game Master ha restituito un identificatore luogo non valido.");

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
            NeedsOpening = false, Turn = turn, WorldTime = response.WorldTime,
            CharacterName = response.CharacterName, Sheet = response.Sheet, Journal = journal,
            LocationId = response.LocationId, LocationName = response.LocationName,
            NeedsLocation = response.ImportantLocation && !data.PreparedLocations.Contains(response.LocationId),
            Wiki = wiki, History = history, GameMasterSession = session, Plots = plots, FollowedPlots = followed
        };
    }

    private async Task<(T Reply, AgentSession? Session)> AskAsync<T>(CampaignWorkspace workspace, AgentRole role, string instructions, object context,
        string schema, CancellationToken ct, AgentConversation? conversation = null)
    {
        ct.ThrowIfCancellationRequested();
        var request = new AgentRequest(role, NarrativeInstructions.Common + "\n" + instructions,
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
