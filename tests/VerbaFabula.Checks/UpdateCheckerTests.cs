using System.Net;
using VerbaFabula.Updates;

[TestClass, TestCategory("Updates")]
public sealed class UpdateCheckerTests : CheckFixture
{
    private const string ValidRelease = """
        {
            "tag_name":"1.10.0",
            "draft":false,
            "prerelease":false,
            "html_url":"http://example.test/notes",
            "assets":[
                {"name":"verba_fabula.zip", "state":"uploaded",
                 "browser_download_url":"http://example.test/download"}
            ]
        }
        """;

    [TestMethod]
    [DataRow("0.0.0")]
    [DataRow("65534.65534.65534")]
    public void ParseVersionAcceptsCanonicalTags(string tag)
    {
        Assert.AreEqual(new Version(tag), UpdateChecker.ParseVersion(tag));
    }

    [TestMethod]
    [DataRow("1.2")]
    [DataRow("1.2.3.0")]
    [DataRow("01.2.3")]
    [DataRow("1.2.+3")]
    [DataRow("1.2.3 ")]
    [DataRow("v1.2.3")]
    [DataRow("1.2.3-preview")]
    [DataRow("1.2.65535")]
    public void ParseVersionRejectsNonCanonicalTags(string tag)
    {
        Assert.IsNull(UpdateChecker.ParseVersion(tag));
    }

    [TestMethod]
    public async Task AvailableReleaseUsesNumericVersionAndRepositoryUrlsAsync()
    {
        using var client = CreateClient((request, _) =>
        {
            Assert.AreEqual(HttpMethod.Get, request.Method);
            Assert.AreEqual(new Uri("https://api.github.com/repos/deprecabile/VerbaFabula/releases/latest"),
                request.RequestUri);
            Assert.IsNull(request.Headers.Authorization);
            return Respond(ValidRelease);
        });

        var result = await new UpdateChecker(client).CheckAsync(new Version(1, 9, 0), CancellationToken.None);

        Assert.AreEqual(UpdateStatus.Available, result.Status);
        Assert.AreEqual(new UpdateRelease(new Version(1, 10, 0),
            new Uri("https://github.com/deprecabile/VerbaFabula/releases/download/1.10.0/verba_fabula.zip"),
            new Uri("https://github.com/deprecabile/VerbaFabula/releases/tag/1.10.0")), result.Release);
    }

    [TestMethod]
    [DataRow("0.1.0", "0.1.1", UpdateStatus.Available)]
    [DataRow("0.1.1", "0.2.0", UpdateStatus.Available)]
    [DataRow("0.1.0", "1.0.0", UpdateStatus.Available)]
    [DataRow("0.1.9", "0.1.10", UpdateStatus.Available)]
    [DataRow("0.9.9", "0.10.0", UpdateStatus.Available)]
    [DataRow("9.99.99", "10.0.0", UpdateStatus.Available)]
    [DataRow("0.1.0", "0.1.0", UpdateStatus.Current)]
    [DataRow("0.1.1", "0.1.0", UpdateStatus.Current)]
    [DataRow("0.2.0", "0.1.1", UpdateStatus.Current)]
    [DataRow("1.0.0", "0.1.0", UpdateStatus.Current)]
    [DataRow("0.1.10", "0.1.9", UpdateStatus.Current)]
    [DataRow("0.10.0", "0.9.9", UpdateStatus.Current)]
    [DataRow("10.0.0", "9.99.99", UpdateStatus.Current)]
    public async Task ComparesMajorMinorPatchAsync(string installed, string remote, UpdateStatus expected)
    {
        using var client = CreateClient((_, _) => Respond(ValidRelease.Replace("1.10.0", remote, StringComparison.Ordinal)));
        var result = await new UpdateChecker(client).CheckAsync(new Version(installed), CancellationToken.None);
        Assert.AreEqual(expected, result.Status);
        if (expected == UpdateStatus.Available)
            Assert.AreEqual(new Version(remote), result.Release?.Version);
        else
            Assert.IsNull(result.Release);
    }

    [TestMethod]
    [DataRow("1.10.0", "latest")]
    [DataRow("1.10.0", "\\ud800")]
    [DataRow("\"draft\":false", "\"draft\":true,\"draft\":false")]
    [DataRow("\"draft\":false", "\"draft\":true")]
    [DataRow("\"prerelease\":false", "\"prerelease\":true")]
    [DataRow("\"prerelease\":false", "\"prerelease\":null")]
    [DataRow("uploaded", "new")]
    [DataRow("verba_fabula.zip", "another.zip")]
    [DataRow("{", "[")]
    public async Task InvalidReleaseIsUnavailableAsync(string oldValue, string newValue)
    {
        using var client = CreateClient((_, _) => Respond(ValidRelease.Replace(oldValue, newValue, StringComparison.Ordinal)));
        var result = await new UpdateChecker(client).CheckAsync(new Version(1, 0, 0), CancellationToken.None);
        Assert.AreEqual(new UpdateResult(UpdateStatus.Unavailable), result);
    }

    [TestMethod]
    [DataRow(HttpStatusCode.Forbidden)]
    [DataRow(HttpStatusCode.NotFound)]
    [DataRow(HttpStatusCode.Redirect)]
    public async Task HttpFailureIsUnavailableAsync(HttpStatusCode status)
    {
        using var client = CreateClient((_, _) => Respond(ValidRelease, status));
        var result = await new UpdateChecker(client).CheckAsync(new Version(1, 0, 0), CancellationToken.None);
        Assert.AreEqual(new UpdateResult(UpdateStatus.Unavailable), result);
    }

    [TestMethod]
    public async Task OfflineOrTimeoutIsUnavailableAsync()
    {
        using var offline = CreateClient((_, _) => Task.FromException<HttpResponseMessage>(new HttpRequestException()));
        using var timeout = CreateClient((_, _) => Task.FromException<HttpResponseMessage>(new TaskCanceledException()));
        var installed = new Version(1, 0, 0);

        Assert.AreEqual(new UpdateResult(UpdateStatus.Unavailable),
            await new UpdateChecker(offline).CheckAsync(installed, CancellationToken.None));
        Assert.AreEqual(new UpdateResult(UpdateStatus.Unavailable),
            await new UpdateChecker(timeout).CheckAsync(installed, CancellationToken.None));
    }

    [TestMethod]
    public async Task CallerCancellationPropagatesAsync()
    {
        using var cancellation = new CancellationTokenSource();
        using var client = CreateClient((_, token) =>
        {
            cancellation.Cancel();
            return Task.FromCanceled<HttpResponseMessage>(token);
        });

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => new UpdateChecker(client).CheckAsync(new Version(1, 0, 0), cancellation.Token));
    }

    private static Task<HttpResponseMessage> Respond(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });

    private static HttpClient CreateClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) =>
        new(new StubHandler(send));

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
