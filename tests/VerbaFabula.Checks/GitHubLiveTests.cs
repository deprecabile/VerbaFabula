using System.Net;
using VerbaFabula.Updates;

[TestClass, TestCategory("Live"), TestCategory("GitHub")]
[MemberCondition(typeof(LiveConditions), nameof(LiveConditions.GitHub))]
public sealed class GitHubLiveTests : CheckFixture
{
    [TestMethod]
    public async Task LatestGitHubReleaseAsync()
    {
        using var client = UpdateChecker.CreateClient();
        var checker = new UpdateChecker(client);
        var latest = await FindLatestAsync(checker);
        var installed = await checker.CheckAsync(latest.Version, CancellationToken.None);
        Assert.AreEqual(new UpdateResult(UpdateStatus.Current), installed,
            $"La versione pubblicata {latest.Version} non deve proporre un aggiornamento a se stessa.");
    }

    [TestMethod]
    public async Task GitHubReleaseLinksAsync()
    {
        using var client = UpdateChecker.CreateClient();
        var latest = await FindLatestAsync(new UpdateChecker(client));
        client.DefaultRequestHeaders.UserAgent.ParseAdd("VerbaFabula");
        using var notes = new HttpRequestMessage(HttpMethod.Head, latest.Notes);
        using var page = await client.SendAsync(notes, HttpCompletionOption.ResponseHeadersRead);
        Assert.AreEqual(HttpStatusCode.OK, page.StatusCode, $"Pagina novità {latest.Version}.");

        // Check the download entry point without following the signed URL or transferring the archive.
        using var download = new HttpRequestMessage(HttpMethod.Head, latest.Download);
        using var archive = await client.SendAsync(download, HttpCompletionOption.ResponseHeadersRead);
        Assert.IsTrue(archive.StatusCode == HttpStatusCode.OK ||
            (archive.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect
             && archive.Headers.Location is { IsAbsoluteUri: true, Scheme: "https" }),
            $"Archivio {latest.Version} non disponibile (HTTP {(int)archive.StatusCode}).");
    }

    private static async Task<UpdateRelease> FindLatestAsync(UpdateChecker checker)
    {
        var result = await checker.CheckAsync(new Version(0, 0, 0), CancellationToken.None);
        Assert.AreEqual(UpdateStatus.Available, result.Status,
            "GitHub non ha restituito una release stabile valida con verba_fabula.zip. Verificare rete e limiti API.");
        Assert.IsNotNull(result.Release);
        Console.WriteLine($"Release stabile GitHub {result.Release.Version}");
        return result.Release;
    }
}
