using System.Text.Json;
using VerbaFabula.Core;

namespace VerbaFabula.Agents;

public sealed record CliModel(string Id, string Name, IReadOnlyList<string> Efforts);

internal static class ModelCatalog
{
    internal static async Task<IReadOnlyList<CliModel>> ReadAsync(CliProvider provider, string executable,
        string[] arguments, Func<string, List<CliModel>> parse, CancellationToken ct,
        Func<int, CliDiagnostic>? diagnose = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var work = Directory.CreateTempSubdirectory("verbafabula-modelli-");
        try
        {
            var start = CliProcess.StartInfo(executable, work.FullName);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            var result = await CliProcess.RunAsync(provider, start, "", timeout.Token);
            if (result.ExitCode != 0)
            {
                var diagnostic = diagnose?.Invoke(result.ExitCode) ??
                    new CliDiagnostic(CliFailure.Unknown, result.ExitCode);
                throw new AppException(CliDiagnostics.Failure(provider, diagnostic, catalog: true));
            }

            List<CliModel> models;
            try { models = parse(result.Output); }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                throw new AppException(new("agents.catalogInvalid", ("provider", provider.ToString())), e);
            }
            if (models.Count == 0)
                throw new AppException(new("agents.catalogEmpty", ("provider", provider.ToString())));
            return models;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AppException(new("agents.catalogTimeout", ("provider", provider.ToString())));
        }
        finally
        {
            try { work.Delete(recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
