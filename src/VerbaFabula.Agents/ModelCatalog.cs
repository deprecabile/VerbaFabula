using System.Text.Json;

namespace VerbaFabula.Agents;

public sealed record CliModel(string Id, string Name, IReadOnlyList<string> Efforts);

internal static class ModelCatalog
{
    internal static async Task<IReadOnlyList<CliModel>> ReadAsync(CliProvider provider, string executable,
        string[] arguments, Func<string, List<CliModel>> parse, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var work = Directory.CreateTempSubdirectory("verbafabula-modelli-");
        try
        {
            var start = CliProcess.StartInfo(executable, work.FullName);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            var result = await CliProcess.RunAsync(start, "", timeout.Token);
            if (result.ExitCode != 0) throw new InvalidDataException($"Catalogo {provider} non disponibile. Verifica l’installazione e l’accesso alla CLI.");
            var models = parse(result.Output);
            if (models.Count == 0) throw new InvalidDataException($"La CLI {provider} non ha restituito modelli selezionabili.");
            return models;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"Tempo scaduto durante la lettura del catalogo {provider}.");
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException)
        {
            throw new InvalidDataException($"Formato del catalogo {provider} non riconosciuto.", e);
        }
        finally
        {
            try { work.Delete(recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
