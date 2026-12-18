using VerbaFabula.Core;

namespace VerbaFabula.Agents;

public sealed class ConfiguredAgentRunner(AgentPreferencesStore store) : IAgentRunner, ICampaignModelPlanner
{
    public async Task<IReadOnlyList<CampaignModelCheck>> PlanModelChecksAsync(
        IReadOnlyList<AgentRole> roles, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (cli, profile) = store.ResolveActive();
        var models = await store.ReadModelsAsync(cli, profile.Executable, true, ct).ConfigureAwait(false);
        var selected = roles.Distinct().Select(role =>
        {
            var options = profile.Roles[role];
            var model = options.Model == null ? models.FirstOrDefault(m => m.IsDefault)
                : models.FirstOrDefault(m => m.Id == options.Model);
            return (Role: role, Options: options, Model: model);
        }).ToArray();

        // Check the whole selection before spending quota on the first request.
        var missing = selected.Where(s => ModelSelection.IsUnavailable(s.Options, models)).Select(s => s.Role).ToArray();
        if (missing.Length != 0)
            throw CheckFailure(missing, new("agents.modelUnavailable", ("provider", cli.Name)));

        var checks = new List<CampaignModelCheck>();
        foreach (var group in selected.GroupBy(s => s.Model?.ResolvedId ?? s.Options.Model, StringComparer.Ordinal))
        {
            var first = group.First();
            var shared = group.Select(s => s.Role).ToArray();
            // Catalogs preserve the CLI's ordering from lowest to highest effort.
            // Omit the option for a model that has no advertised level.
            var options = new RoleOptions(first.Options.Model, first.Model?.Efforts.FirstOrDefault())
            {
                ResolvedModel = first.Model?.ResolvedId
            };
            var probe = profile with { Roles = profile.Roles.SetItem(first.Role, options) };
            checks.Add(new(shared, new ModelCheckRunner(cli, probe, shared)));
        }
        return checks;
    }

    private sealed class ModelCheckRunner(CliDefinition cli, CliProfile profile, AgentRole[] roles) : IAgentRunner
    {
        public async Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
        {
            try
            {
                var result = await cli.RunAsync(profile, request, ct).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(result.Output))
                    throw new AppException(new("agents.responseMissing", ("provider", cli.Name)));
                return result;
            }
            catch (AppException ex)
            {
                ct.ThrowIfCancellationRequested();
                throw CheckFailure(roles, ex.Error);
            }
        }
    }

    private static AppException CheckFailure(AgentRole[] roles, AppMessage cause)
    {
        var code = cause.Code == "agents.extraUsageDisabled" ? "agents.checkPlan" : "agents.checkFailed";
        var messages = roles.Select(role => new AppMessage(code, ("role", role.ToString())));
        return new AppException(AppMessage.Join([.. messages, cause])!);
    }

    public async Task<AgentResult> RunAsync(AgentRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (cli, profile) = store.ResolveActive();
        var options = profile.Roles[request.Role];
        if (options.Model != null)
        {
            var models = await store.ReadModelsAsync(cli, profile.Executable, false, ct).ConfigureAwait(false);
            if (ModelSelection.IsUnavailable(options, models))
                throw new AppException(new("agents.modelUnavailable", ("provider", cli.Name)));
            var selected = models.Single(m => m.Id == options.Model);
            if (selected.ResolvedId is { } target)
                profile = profile with { Roles = profile.Roles.SetItem(request.Role, options with { ResolvedModel = target }) };
        }
        return await cli.RunAsync(profile, request, ct).ConfigureAwait(false);
    }
}
