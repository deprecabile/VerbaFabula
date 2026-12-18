using System.Diagnostics;
using System.Text.Json;
using VerbaFabula.Core;

namespace VerbaFabula.Agents;

public enum CliModelKind { Listed, Alias, Version }

public sealed record CliModel(string Id, string Name, IReadOnlyList<string> Efforts)
{
    public CliModelKind Kind { get; init; } = CliModelKind.Listed;
    public string? ResolvedId { get; init; }
    public bool IsDefault { get; init; }
}

internal static class ModelCatalog
{
    internal static async Task<IReadOnlyList<CliModel>> ReadAsync(CliProvider provider, string executable,
        string[] arguments, Func<string, List<CliModel>> parse, CancellationToken ct,
        Func<int, CliDiagnostic>? diagnose = null, string input = "",
        Func<string, string, ProcessStartInfo>? startInfo = null,
        Func<string, CancellationToken, Task>? prepare = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var work = Directory.CreateTempSubdirectory("verbafabula-modelli-");
        try
        {
            timeout.Token.ThrowIfCancellationRequested();
            if (prepare != null) await prepare(work.FullName, timeout.Token).ConfigureAwait(false);
            var start = (startInfo ?? CliProcess.StartInfo)(executable, work.FullName);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            var result = await CliProcess.RunAsync(provider, start, input, timeout.Token).ConfigureAwait(false);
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
                throw new AppException(new("agents.catalogInvalid", ("provider", provider.ToString())));
            }
            if (models.Count == 0)
                throw new AppException(new("agents.catalogEmpty", ("provider", provider.ToString())));
            if (models.Any(m => InvalidToken(m.Id) || string.IsNullOrWhiteSpace(m.Name) || m.Name.Any(char.IsControl) ||
                m.Efforts.Any(InvalidToken)) || models.DistinctBy(m => m.Id).Count() != models.Count)
                throw new AppException(new("agents.catalogInvalid", ("provider", provider.ToString())));
            return models.AsReadOnly();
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

    internal static bool InvalidToken(string value) =>
        string.IsNullOrWhiteSpace(value) || value.StartsWith('-') || value.Any(char.IsControl);
}
