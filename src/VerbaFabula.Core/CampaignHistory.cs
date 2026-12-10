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
            Scambi = turn.Scambi.Where(exchange => exchange.MessaggioGm is not null)
                .Select(exchange => exchange with { MessaggioConsulente = null }).ToList()
        });
        return new(turns.Where(turn => turn.Scambi.Count > 0).ToList());
    }

    internal List<ChatLine> Chat(bool advisor)
    {
        List<ChatLine> lines = [];
        foreach (var turn in Turni)
        foreach (var exchange in turn.Scambi)
        {
            var reply = advisor ? exchange.MessaggioConsulente : exchange.MessaggioGm;
            if (reply is null) continue;
            if (exchange.MessaggioGiocatore is { } player) lines.Add(new("Giocatore", player));
            lines.Add(new(advisor ? "Consulente" : "Game Master", reply));
        }
        return lines;
    }

}
