using VerbaFabula.Agents;

internal static class LiveConditions
{
    public static bool GitHub => Environment.GetEnvironmentVariable("VERBAFABULA_LIVE") == "GitHub";
    public static bool Codex => Environment.GetEnvironmentVariable("VERBAFABULA_LIVE") == "Codex";
    public static bool SelectedLanguage => Codex &&
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VERBAFABULA_LIVE_LANGUAGE"));
    public static bool Antigravity => Environment.GetEnvironmentVariable("VERBAFABULA_LIVE") == "Antigravity";
    public static bool ClaudeCode => Environment.GetEnvironmentVariable("VERBAFABULA_LIVE") == "ClaudeCode";
}

[TestClass, TestCategory("Live"), MemberCondition(typeof(LiveConditions), nameof(LiveConditions.Codex))]
public sealed class CodexLiveTests : CheckFixture
{
    [TestMethod]
    public Task CatalogCodexAsync() => LiveAgents.CheckCatalogAsync(Scratch, Repo, CliProvider.Codex);

    [TestMethod, MemberCondition(typeof(LiveConditions), nameof(LiveConditions.SelectedLanguage))]
    public Task TranslationSampleCodexAsync() => LiveTranslationChecks.RunAsync(Scratch, Repo, CliProvider.Codex,
        Environment.GetEnvironmentVariable("VERBAFABULA_LIVE_LANGUAGE")!, sample: true);

    [TestMethod]
    public Task TranslationCodexAsync() => LiveTranslationChecks.RunAsync(Scratch, Repo, CliProvider.Codex);

    [TestMethod]
    public Task TranslationEnglishHighCodexAsync() =>
        LiveTranslationChecks.RunAsync(Scratch, Repo, CliProvider.Codex, "eng", "high");

    [TestMethod]
    public Task OpeningCodexAsync() => LiveOpeningChecks.RunAsync(Scratch, Repo, CliProvider.Codex);

    [TestMethod]
    public async Task PermissionsCodexAsync()
    {
        Assert.IsTrue(await LivePermissionChecks.RunAsync(Scratch, Repo, CliProvider.Codex),
            "Verifica dei permessi Codex inconcludente.");
    }

    [TestMethod]
    public Task AdvisorCodexAsync() => LiveAdvisorChecks.RunAsync(Scratch, Repo, CliProvider.Codex);

    [TestMethod]
    public Task CreatorCodexAsync() => LiveCreatorChecks.RunAsync(Scratch, Repo);

    [TestMethod]
    public Task CampaignCodexAsync() => LiveCampaignChecks.RunAsync(Scratch, Repo);

    [TestMethod]
    public Task CharacterCodexAsync() => LiveCharacterChecks.RunAsync(Scratch, Repo);

    [TestMethod]
    public Task VarietyCodexAsync() => VarietyChecks.RunAsync(Scratch, Repo);

    [TestMethod]
    public Task WikiCodexAsync() => LongCampaignChecks.RunAsync(Scratch, Settings, LiveAgents.Create(Scratch, Repo));
}

[TestClass, TestCategory("Live"), MemberCondition(typeof(LiveConditions), nameof(LiveConditions.Antigravity))]
public sealed class AntigravityLiveTests : CheckFixture
{
    [TestMethod]
    public Task CatalogAntigravityAsync() => LiveAgents.CheckCatalogAsync(Scratch, Repo, CliProvider.Antigravity);

    [TestMethod]
    public Task TranslationAntigravityAsync() => LiveTranslationChecks.RunAsync(Scratch, Repo, CliProvider.Antigravity);

    [TestMethod]
    public Task OpeningAntigravityAsync() => LiveOpeningChecks.RunAsync(Scratch, Repo, CliProvider.Antigravity);

    [TestMethod]
    public async Task PermissionsAntigravityAsync()
    {
        Assert.IsTrue(await LivePermissionChecks.RunAsync(Scratch, Repo, CliProvider.Antigravity),
            "Verifica dei permessi Antigravity inconcludente.");
    }

    [TestMethod]
    public Task AdvisorAntigravityAsync() => LiveAdvisorChecks.RunAsync(Scratch, Repo, CliProvider.Antigravity);

    [TestMethod]
    public Task ResumeAntigravityAsync() => SwitchingChecks.CheckLiveAsync(Scratch, Repo);
}

[TestClass, TestCategory("Live"), MemberCondition(typeof(LiveConditions), nameof(LiveConditions.ClaudeCode))]
public sealed class ClaudeCodeLiveTests : CheckFixture
{
    [TestMethod]
    public Task CatalogClaudeCodeAsync() => LiveAgents.CheckCatalogAsync(Scratch, Repo, CliProvider.ClaudeCode);

    [TestMethod]
    public Task TranslationClaudeCodeAsync() =>
        LiveTranslationChecks.RunAsync(Scratch, Repo, CliProvider.ClaudeCode, "eng", sample: true);

    [TestMethod]
    public Task OpeningClaudeCodeAsync() => LiveOpeningChecks.RunAsync(Scratch, Repo, CliProvider.ClaudeCode);

    [TestMethod]
    public async Task ResumeClaudeCodeAsync()
    {
        Assert.IsTrue(await LivePermissionChecks.RunAsync(Scratch, Repo, CliProvider.ClaudeCode, resumeOnly: true),
            "La ripresa Claude Code non ha confermato la lettura del file aggiornato.");
    }

    [TestMethod]
    public async Task PermissionsClaudeCodeAsync()
    {
        Assert.IsTrue(await LivePermissionChecks.RunAsync(Scratch, Repo, CliProvider.ClaudeCode),
            "Verifica dei permessi Claude Code inconcludente.");
    }

    [TestMethod]
    public Task AdvisorClaudeCodeAsync() => LiveAdvisorChecks.RunAsync(Scratch, Repo, CliProvider.ClaudeCode);
}
