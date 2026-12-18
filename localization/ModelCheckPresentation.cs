using VerbaFabula.Core;

namespace VerbaFabula.Localization;

internal static class ModelCheckPresentation
{
    // Both clients use the same public role labels. Never forward provider diagnostics or arbitrary arguments.
    internal static string? Format(AppMessage message, Func<string, string> text)
    {
        if (message.Code is not ("agents.checkPlan" or "agents.checkFailed")) return null;
        var role = message.Arguments.GetValueOrDefault("role") switch
        {
            nameof(AgentRole.GameMaster) => "speaker.gm",
            nameof(AgentRole.Advisor) => "speaker.advisor",
            nameof(AgentRole.Author) => "settings.ai.author",
            nameof(AgentRole.WikiCurator) => "settings.ai.curator",
            nameof(AgentRole.Translator) => "settings.ai.translator",
            nameof(AgentRole.PgCreator) => "pg.role",
            _ => null
        };
        return role == null ? null : text(message.Code).Replace("{role}", text(role), StringComparison.Ordinal);
    }
}
