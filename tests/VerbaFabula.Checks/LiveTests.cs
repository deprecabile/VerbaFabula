using VerbaFabula.Agents;

internal static class LiveConditions
{
    public static bool Codex => Environment.GetEnvironmentVariable("VERBAFABULA_LIVE") == "Codex";
    public static bool SelectedLanguage => Codex &&
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VERBAFABULA_LIVE_LANGUAGE"));
    public static bool Antigravity => Environment.GetEnvironmentVariable("VERBAFABULA_LIVE") == "Antigravity";
}

[TestClass, TestCategory("Live"), MemberCondition(typeof(LiveConditions), nameof(LiveConditions.Codex))]
public sealed class CodexLiveTests : CheckFixture
{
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
