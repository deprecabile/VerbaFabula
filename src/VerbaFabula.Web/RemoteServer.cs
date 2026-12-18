using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading.Channels;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VerbaFabula.Application;
using VerbaFabula.Core;

namespace VerbaFabula.Web;

public sealed partial class RemoteServer : IAsyncDisposable
{
    private readonly IGameSession session;
    private readonly IRemoteNotes notes;
    private readonly TimeProvider clock;
    private readonly SemaphoreSlim lifecycle = new(1);
    private volatile WebApplication? app;
    private CancellationTokenSource? lifetime;
    private Task? cleanup;
    private bool paused;

    public RemoteServer(IGameSession session, string dataDir, IRemoteNotes notes, TimeProvider? clock = null)
    {
        this.session = session;
        this.notes = notes;
        this.clock = clock ?? TimeProvider.System;
        devicesFile = Path.Combine(dataDir, "dispositivi.json");
        credentials = File.Exists(devicesFile)
            ? JsonSerializer.Deserialize<List<Credential>>(File.ReadAllBytes(devicesFile))
                ?? throw new AppException(new AppMessage("web.server.devicesInvalid"))
            : [];
        if (credentials.Any(d => d is null || d.Id is not { Length: 32 } || d.Hash is not { Length: 64 } ||
                string.IsNullOrWhiteSpace(d.Name) || d.Name.Length > 60 || d.Expires == default) ||
            credentials.DistinctBy(d => d.Id).Count() != credentials.Count ||
            credentials.DistinctBy(d => d.Hash).Count() != credentials.Count)
            throw new AppException(new AppMessage("web.server.devicesInvalid"));
        credentials.RemoveAll(d => d.Expires <= Now);
    }

    public bool Running => app is not null;
    public bool Paused
    {
        get { lock (gate) return paused; }
        set { lock (gate) paused = value; }
    }

    public async Task StartAsync(IPAddress address, int port, string host, X509Certificate2 certificate,
        Func<IPAddress, bool> allow)
    {
        await lifecycle.WaitAsync();
        try
        {
            if (Running) throw new AppException(new AppMessage("web.server.alreadyRunning"));
            if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) || port is < 1 or > 65535)
                throw new AppException(new AppMessage("web.server.invalidEndpoint"));
            VerifyAssets();
            // No inherited URLs, wwwroot, appsettings or automatic request logging.
            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(RemoteServer).Assembly.GetName().Name,
                EnvironmentName = Environments.Production
            });
            builder.Logging.ClearProviders();
            builder.WebHost.UseKestrel(options =>
            {
                options.AddServerHeader = false;
                options.Limits.MaxRequestBodySize = 2 * 1024 * 1024;
                options.Limits.MaxConcurrentConnections = 64;
                options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
                options.Listen(address, port, o => o.UseHttps(certificate));
            });
            builder.Services.AddRouting();
            builder.Services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = 429;
                options.OnRejected = (context, _) => new ValueTask(
                    Error(429, "web.client.rateLimited").ExecuteAsync(context.HttpContext));
                options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, (IPAddress?, bool)>(ctx =>
                {
                    var pair = ctx.Request.Path.StartsWithSegments("/api/pairing/request");
                    return RateLimitPartition.GetFixedWindowLimiter((ctx.Connection.RemoteIpAddress, pair),
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = pair ? 15 : 600, Window = TimeSpan.FromMinutes(1)
                        });
                });
            });
            var web = builder.Build();
            var stop = new CancellationTokenSource();
            try
            {
                var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    { new HostString(host, port).ToString(), new HostString(address.ToString(), port).ToString() };
                if (port == 443) { hosts.Add(host); hosts.Add(address.ToString()); }
                web.Use(async (ctx, next) =>
                {
                    try
                    {
                        var request = ctx.Request;
                        var headers = ctx.Response.Headers;
                        headers.CacheControl = "no-store";
                        headers.ContentSecurityPolicy = "default-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
                        headers.XContentTypeOptions = "nosniff";
                        headers["Referrer-Policy"] = "same-origin";
                        if (stop.IsCancellationRequested || !hosts.Contains(request.Host.ToString()) || !request.IsHttps ||
                            !ValidOrigin(request, port))
                        {
                            ctx.Response.StatusCode = 403;
                            return;
                        }
                        await next(ctx);
                    }
                    catch (OperationCanceledException) { ctx.Abort(); }
                    catch (Exception ex)
                    {
                        if (ctx.Response.HasStarted) ctx.Abort();
                        else await Error(ex is BadHttpRequestException bad ? bad.StatusCode : 500,
                            "web.error.requestFailed").ExecuteAsync(ctx);
                    }
                });
                web.UseRateLimiter();
                web.Use(async (ctx, next) =>
                {
                    if (ctx.Connection.RemoteIpAddress is not { } peer || !allow(peer))
                    {
                        ctx.Response.StatusCode = 403;
                        return;
                    }
                    if (ctx.Request.Path.StartsWithSegments("/api") &&
                        !ctx.Request.Path.StartsWithSegments("/api/pairing"))
                    {
                        if (Authenticate(ctx.Request) is not { } device)
                        {
                            await Error(401, "web.error.pairRequired").ExecuteAsync(ctx);
                            return;
                        }
                        ctx.Items[typeof(Credential)] = device;
                    }
                    await next(ctx);
                });
                foreach (var (path, asset) in Assets.Value)
                    if (!path.StartsWith("/setup.", StringComparison.Ordinal))
                    {
                        if (path is "/" or "/index.html" or "/manifest.webmanifest")
                            web.MapGet(path, () => LocalizedAsset(path));
                        else web.MapGet(path, () => Results.Bytes(asset.Bytes, asset.Type));
                    }
                web.MapGet("/api/pairing/locale", (string? since) => Results.Json(Localization.BrowserText(since)));
                web.MapPost("/api/pairing/request", RequestPair);
                web.MapPost("/api/pairing/claim", Claim);
                web.MapGet("/api/state", (Guid? since) =>
                    Results.Json(StateUpdates.Project(session.ReadUpdate(since))));
                web.MapGet("/api/events", (HttpContext ctx) => StreamAsync(ctx, stop.Token));
                web.MapGet("/api/results/{id:guid}", (HttpContext ctx, Guid id) => Result(Device(ctx).Id, id));
                MapCommands(web);
                MapCreator(web);
                web.MapPost("/api/notes/{action}", HandleNotesAsync);
                await web.StartAsync();
                endpoint = new(address, port, host, allow);
                lifetime = stop;
                app = web;
                cleanup = CleanupAsync(stop.Token);
            }
            catch
            {
                stop.Cancel();
                await web.DisposeAsync();
                stop.Dispose();
                throw;
            }
        }
        finally { lifecycle.Release(); }
    }

    private static bool ValidOrigin(HttpRequest request, int port)
    {
        var origin = request.Headers.Origin.ToString();
        var expected = "https://" + (port == 443 ? request.Host.Host : request.Host.Value);
        if (origin.Length != 0 && !string.Equals(origin, expected, StringComparison.OrdinalIgnoreCase)) return false;
        if (!HttpMethods.IsPost(request.Method)) return true;
        return origin.Length > 0 && request.Headers["X-VerbaFabula"] == "1" && request.HasJsonContentType();
    }

    private static Credential Device(HttpContext ctx) => (Credential)ctx.Items[typeof(Credential)]!;
    private IResult Error(int status, string code) =>
        Results.Json(new { message = Localization.Text(code), messageCode = code }, statusCode: status);
    private static IResult Accepted() => Results.Json(new { }, statusCode: 202);

    private async Task StreamAsync(HttpContext ctx, CancellationToken stop)
    {
        var device = Device(ctx);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop, ctx.RequestAborted, device.Revoked.Token);
        var ct = cancel.Token;
        var remaining = device.Expires - Now;
        if (remaining <= TimeSpan.Zero) { ctx.Response.StatusCode = 401; return; }
        if (remaining < TimeSpan.FromDays(30)) cancel.CancelAfter(remaining);
        var changes = Channel.CreateBounded<long>(new BoundedChannelOptions(1)
            { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        void Notify(GameSessionState state) => changes.Writer.TryWrite(state.Version);
        session.StateChanged += Notify;
        Interlocked.Increment(ref device.Streams);
        try
        {
            ctx.Response.ContentType = "text/event-stream";
            Notify(session.Current);
            using var timer = clock.CreateTimer(_ => changes.Writer.TryWrite(session.Current.Version), null,
                TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
            long last = -1;
            await foreach (var version in changes.Reader.ReadAllAsync(ct))
            {
                if (Now >= device.Expires) break;
                var message = version > last ? $"data: {version}\n\n" : ":\n\n";
                last = Math.Max(last, version);
                await ctx.Response.WriteAsync(message, ct);
                await ctx.Response.Body.FlushAsync(ct);
            }
        }
        finally
        {
            session.StateChanged -= Notify;
            Interlocked.Decrement(ref device.Streams);
        }
    }

    public async Task StopAsync()
    {
        await lifecycle.WaitAsync();
        try
        {
            if (app is not { } web) return;
            lock (gate)
            {
                app = null;
                endpoint = null;
                ResetPairing();
                approvals.Clear();
            }
            var stop = lifetime!;
            try
            {
                await Task.WhenAll(stop.CancelAsync(), cleanup!, closingSetup, web.StopAsync(TimeSpan.FromSeconds(4)));
            }
            finally
            {
                try { await web.DisposeAsync(); }
                finally
                {
                    stop.Dispose();
                    ReleaseCreatorTabs(all: true);
                    await ReleaseAllNotesAsync();
                }
            }
        }
        finally { lifecycle.Release(); }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
