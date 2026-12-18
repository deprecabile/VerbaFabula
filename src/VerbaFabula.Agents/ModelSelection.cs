namespace VerbaFabula.Agents;

public sealed record CliModelChoice(string? Id, CliModel? Model);

public sealed record CliEffortChoice(string? Id, bool Configured = false);

public static class ModelSelection
{
    public static bool IsUnavailable(RoleOptions options, IReadOnlyList<CliModel> catalog) =>
        catalog.Count != 0 && options.Model != null &&
        !catalog.Any(model => model.Id == options.Model &&
            (options.ReasoningEffort == null || model.Efforts.Contains(options.ReasoningEffort)));

    public static IReadOnlyList<CliModelChoice> Models(IReadOnlyList<CliModel> catalog, string? configured)
    {
        List<CliModelChoice> choices = [new(null, null)];
        choices.AddRange(catalog.Select(model => new CliModelChoice(model.Id, model)));
        if (configured is not null && choices.All(choice => choice.Id != configured))
            choices.Add(new(configured, null));
        return choices;
    }

    public static IReadOnlyList<CliEffortChoice> Efforts(CliModelChoice model, string? configured)
    {
        List<CliEffortChoice> choices = [new(null)];
        if (model.Model is { } entry)
            choices.AddRange(entry.Efforts.Select(effort => new CliEffortChoice(effort)));
        if (configured is not null && choices.All(choice => choice.Id != configured))
            choices.Add(new(configured, Configured: true));
        return choices;
    }
}
