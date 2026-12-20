using System.Globalization;
using System.Text.Json;

namespace VerbaFabula.Updates;

public enum UpdateStatus
{
    Available,
    Current,
    Unavailable
}

public sealed record UpdateRelease(Version Version, Uri Download, Uri Notes);

public sealed record UpdateResult(UpdateStatus Status, UpdateRelease? Release = null);

public sealed class UpdateChecker(HttpClient client)
{
    private const string Repository = "deprecabile/VerbaFabula";
    private const string Archive = "verba_fabula.zip";

    public static HttpClient CreateClient() => new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseDefaultCredentials = false
    })
    {
        Timeout = TimeSpan.FromSeconds(5),
        MaxResponseContentBufferSize = 1024 * 1024
    };

    public static Version? ParseVersion(string? tag)
    {
        if (tag is null || tag.Length > 17 ||
            !Version.TryParse(tag, out var version) ||
            version.Build < 0 || version.Revision >= 0 ||
            version.Major > 65534 || version.Minor > 65534 || version.Build > 65534)
        {
            return null;
        }

        var canonical = string.Create(CultureInfo.InvariantCulture,
            $"{version.Major}.{version.Minor}.{version.Build}");
        return tag == canonical ? version : null;
    }

    public async Task<UpdateResult> CheckAsync(Version installed, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://api.github.com/repos/{Repository}/releases/latest");
        request.Headers.UserAgent.ParseAdd("VerbaFabula");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");

        try
        {
            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var document = await JsonDocument.ParseAsync(stream,
                    new JsonDocumentOptions { AllowDuplicateProperties = false }, ct).ConfigureAwait(false);
                UpdateRelease? release;
                try { release = ReadRelease(document.RootElement); }
                // GetString decodes strings lazily and rejects unpaired surrogates.
                catch (InvalidOperationException) { return new UpdateResult(UpdateStatus.Unavailable); }
                if (release is not null)
                {
                    return release.Version > installed
                        ? new UpdateResult(UpdateStatus.Available, release)
                        : new UpdateResult(UpdateStatus.Current);
                }
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException)
        {
            ct.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // HttpClient also uses cancellation to report its timeout.
        }

        return new UpdateResult(UpdateStatus.Unavailable);
    }

    private static UpdateRelease? ReadRelease(JsonElement release)
    {
        if (release.ValueKind != JsonValueKind.Object ||
            !release.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
            !release.TryGetProperty("prerelease", out var prerelease) || prerelease.ValueKind != JsonValueKind.False ||
            !release.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String ||
            ParseVersion(tag.GetString()) is not { } version ||
            !release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var found = false;
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object ||
                !asset.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String ||
                name.GetString() != Archive)
            {
                continue;
            }

            if (found || !asset.TryGetProperty("state", out var state) ||
                state.ValueKind != JsonValueKind.String || state.GetString() != "uploaded")
            {
                return null;
            }

            found = true;
        }

        if (!found)
        {
            return null;
        }

        var releaseRoot = $"https://github.com/{Repository}/releases";
        var safeTag = tag.GetString();
        return new UpdateRelease(version,
            new Uri($"{releaseRoot}/download/{safeTag}/{Archive}"),
            new Uri($"{releaseRoot}/tag/{safeTag}"));
    }
}
