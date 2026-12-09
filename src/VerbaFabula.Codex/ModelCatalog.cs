using System.Text.Json;

namespace VerbaFabula.Codex;

public sealed record CliModel(string Id, string Name, IReadOnlyList<string> Efforts);

public static class ModelCatalog
{
    public static async Task<IReadOnlyList<CliModel>> ReadAsync(CliProvider provider, string executable, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var work = Directory.CreateTempSubdirectory("verbafabula-modelli-");
        try
        {
            var start = CliProcess.StartInfo(provider == CliProvider.Antigravity
                ? AntigravityAgentRunner.ResolveExecutable(executable) : executable, work.FullName);
            if (provider == CliProvider.Codex) start.ArgumentList.Add("debug");
            start.ArgumentList.Add("models");
            var result = await CliProcess.RunAsync(start, "", timeout.Token);
            if (result.ExitCode != 0) throw new InvalidDataException($"Catalogo {provider} non disponibile. Verifica l’installazione e l’accesso alla CLI.");
            var models = provider == CliProvider.Codex ? ParseCodex(result.Output) : ParseAntigravity(result.Output);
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

    private static List<CliModel> ParseCodex(string output)
    {
        using var doc = JsonDocument.Parse(output);
        var models = new List<CliModel>();
        foreach (var model in doc.RootElement.GetProperty("models").EnumerateArray())
        {
            if (model.TryGetProperty("visibility", out var visibility) && visibility.GetString() != "list") continue;
            var id = model.GetProperty("slug").GetString();
            if (string.IsNullOrWhiteSpace(id)) continue;
            var levels = model.GetProperty("supported_reasoning_levels").EnumerateArray()
                .Select(level => level.GetProperty("effort").GetString()).OfType<string>().ToList();
            models.Add(new(id, model.GetProperty("display_name").GetString() ?? id, levels));
        }
        return models;
    }

    private static List<CliModel> ParseAntigravity(string output)
    {
        string[] levels = ["none", "low", "medium", "high", "xhigh", "max"];
        var models = new Dictionary<string, CliModel>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Trim().Split('\t', 2, StringSplitOptions.TrimEntries);
            if (fields.Length != 2 || fields.Any(string.IsNullOrWhiteSpace)) continue;
            var id = fields[0];
            var name = fields[1];
            var effort = levels.FirstOrDefault(level => id.EndsWith("-" + level, StringComparison.OrdinalIgnoreCase));
            if (effort != null)
            {
                id = id[..^(effort.Length + 1)];
                if (name.EndsWith("(" + effort + ")", StringComparison.OrdinalIgnoreCase))
                    name = name[..^(effort.Length + 2)].TrimEnd();
            }
            var supported = models.TryGetValue(id, out var existing) ? existing.Efforts : [];
            if (effort != null) supported = levels.Where(level => level == effort || supported.Contains(level)).ToArray();
            models[id] = new(id, name, supported);
        }
        return models.Values.ToList();
    }
}
