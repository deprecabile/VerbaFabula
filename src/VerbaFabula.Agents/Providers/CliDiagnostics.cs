using VerbaFabula.Core;

namespace VerbaFabula.Agents;

internal enum CliFailure { Unknown, InvalidArguments, Authentication, RequestLimit, Resources, Canceled, Interrupted }

internal readonly record struct CliDiagnostic(CliFailure Kind, int? Reference = null);

internal static class CliDiagnostics
{
    internal static AppMessage Failure(CliProvider provider, CliDiagnostic diagnostic, bool catalog = false)
    {
        if (diagnostic is { Kind: CliFailure.Unknown, Reference: int exitCode })
            return new(catalog ? "agents.catalogExit" : "agents.requestExit",
                ("provider", provider.ToString()), ("exitCode", exitCode));

        var code = diagnostic.Kind switch
        {
            CliFailure.InvalidArguments => "agents.invalidArguments",
            CliFailure.Authentication => "agents.authentication",
            CliFailure.RequestLimit => "agents.requestLimit",
            CliFailure.Resources => "agents.resources",
            CliFailure.Canceled => "agents.canceled",
            CliFailure.Interrupted => "agents.interrupted",
            _ => catalog ? "agents.catalogFailed" : "agents.requestFailed"
        };
        return new(code, ("provider", provider.ToString()));
    }

    internal static AppMessage Timeout(CliProvider provider, int seconds) =>
        new("agents.timeout", ("provider", provider.ToString()), ("count", seconds));
}
