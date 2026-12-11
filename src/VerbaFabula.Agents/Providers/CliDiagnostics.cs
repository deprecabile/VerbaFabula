namespace VerbaFabula.Agents;

internal enum CliFailure { Unknown, InvalidArguments, Authentication, RequestLimit, Resources, Canceled, Interrupted }

internal readonly record struct CliDiagnostic(CliFailure Kind, string? Reference = null);

internal static class CliDiagnostics
{
    internal static string Failure(CliProvider provider, CliDiagnostic diagnostic, string? fallback = null) =>
        diagnostic.Kind switch
        {
            CliFailure.InvalidArguments => $"{provider} non ha accettato gli argomenti di avvio.",
            CliFailure.Authentication => $"{provider} richiede l’accesso.",
            CliFailure.RequestLimit => $"{provider} ha raggiunto il limite delle richieste. Riprova più tardi.",
            CliFailure.Resources => $"{provider} ha esaurito le risorse disponibili. Riprova più tardi.",
            CliFailure.Canceled => $"{provider} ha annullato la richiesta.",
            CliFailure.Interrupted => $"{provider} ha interrotto la richiesta.",
            _ => WithReference(fallback ?? $"{provider} non ha completato la richiesta", diagnostic.Reference)
        };

    private static string WithReference(string message, string? reference) =>
        reference is null ? $"{message}." : $"{message} (codice {reference}).";

    internal static string Timeout(CliProvider provider, int seconds) =>
        $"{provider} ha superato il limite di {seconds} {(seconds == 1 ? "secondo" : "secondi")}.";
}
