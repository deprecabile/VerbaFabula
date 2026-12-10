namespace VerbaFabula.Core;

internal sealed record Exchange(string? MessaggioGiocatore, string? MessaggioGm = null, string? MessaggioConsulente = null);
internal sealed record HistoryTurn(int Turno, SceneState? Scene, List<Exchange> Scambi);
internal sealed record CampaignHistory(List<HistoryTurn> Turni)
{
    internal CampaignHistory Append(int turn, Exchange exchange, SceneState? scene = null)
    {
        var turns = Turni.ToList();
        if (turns.Count > 0 && turns[^1].Turno == turn)
            turns[^1] = turns[^1] with { Scambi = [.. turns[^1].Scambi, exchange] };
        else
            turns.Add(new(turn, scene, [exchange]));
        return new(turns);
    }

    internal CampaignHistory ClearAdvisorChat()
    {
        var turns = Turni.Select(turn => turn with
        {
            Scambi = turn.Scambi.Where(exchange => exchange.MessaggioConsulente is null).ToList()
        });
        return new(turns.Where(turn => turn.Scambi.Count > 0).ToList());
    }

    internal List<ChatLine> Chat(bool advisor, bool includeCharacter = true)
    {
        List<ChatLine> lines = [];
        foreach (var turn in Turni.Where(t => includeCharacter || t.Turno > 0))
        foreach (var exchange in turn.Scambi)
        {
            var reply = advisor ? exchange.MessaggioConsulente : exchange.MessaggioGm;
            if (advisor != (exchange.MessaggioConsulente is not null)) continue;
            if (exchange.MessaggioGiocatore is { } player) lines.Add(new("Giocatore", player));
            if (reply != null) lines.Add(new(advisor ? "Consulente" : "Game Master", reply));
        }
        return lines;
    }

}
