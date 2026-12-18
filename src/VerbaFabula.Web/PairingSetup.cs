using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VerbaFabula.Core;

namespace VerbaFabula.Web;

public sealed partial class RemoteServer
{
    private sealed record Endpoint(IPAddress Address, int Port, string Host, Func<IPAddress, bool> Allow);
    private Endpoint? endpoint;
    private WebApplication? setup;
    private Task closingSetup = Task.CompletedTask;

    public static int SetupPortFor(int httpsPort) => httpsPort == 8080 ? 8081 : 8080;

    public Task<PairingCode> BeginGuidedPairingAsync(byte[] publicCa) =>
        BeginGuidedPairingAsync(publicCa, null);

    // An isolated listener has no game routes, authorization cookies or access to campaign files.
    internal async Task<PairingCode> BeginGuidedPairingAsync(byte[] publicCa, int? testPort)
    {
        using var ca = X509CertificateLoader.LoadCertificate(publicCa);
        if (!ca.Extensions.OfType<X509BasicConstraintsExtension>().Any(c => c.CertificateAuthority))
            throw new AppException(new AppMessage("web.server.invalidCa"));
        var bytes = ca.RawData;
        await lifecycle.WaitAsync();
        try
        {
            var target = endpoint ?? throw new AppException(new AppMessage("web.server.notRunning"));
            int port = testPort ?? SetupPortFor(target.Port);
            // BeginPairing initiates shutdown of any previous guide under gate.
            var code = BeginPairing();
            await closingSetup;
            string path = "/configura/" + Secret(16) + "/";
            var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(RemoteServer).Assembly.GetName().Name,
                EnvironmentName = Environments.Production
            });
            builder.Logging.ClearProviders();
            builder.WebHost.UseKestrel(options =>
            {
                options.AddServerHeader = false;
                options.Limits.MaxConcurrentConnections = 16;
                options.Limits.MaxRequestBodySize = 0;
                options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(5);
                options.Listen(target.Address, port);
            });
            var web = builder.Build();
            var hostName = new HostString(target.Host, port);
            var ipName = new HostString(target.Address.ToString(), port);
            web.Run(async ctx =>
            {
                var request = ctx.Request;
                var headers = ctx.Response.Headers;
                headers.CacheControl = "no-store";
                headers.ContentSecurityPolicy = "default-src 'none'; style-src 'self'; script-src 'self'; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'; form-action 'none'";
                headers.XContentTypeOptions = "nosniff";
                headers["Referrer-Policy"] = "no-referrer";
                headers["Cross-Origin-Resource-Policy"] = "same-origin";
                var resource = request.Path.Value;
                if (!HttpMethods.IsGet(request.Method) || (request.Host != hostName && request.Host != ipName) ||
                    resource is null || !resource.StartsWith(path, StringComparison.Ordinal) ||
                    ctx.Connection.RemoteIpAddress is not { } peer || !target.Allow(peer))
                {
                    ctx.Response.StatusCode = 404;
                    return;
                }
                lock (gate)
                {
                    if (setup != web || pairing is null || pairing.Expires <= Now || !Running)
                    {
                        ctx.Response.StatusCode = 410;
                        return;
                    }
                }
                var name = resource[path.Length..];
                if (name == "VerbaFabula-CA.crt")
                {
                    headers.ContentDisposition = "attachment; filename=\"VerbaFabula-CA.crt\"";
                    ctx.Response.ContentType = "application/x-x509-ca-cert";
                    await ctx.Response.Body.WriteAsync(bytes, ctx.RequestAborted);
                    return;
                }
                if (name == "")
                {
                    string host = request.Host == ipName ? target.Address.ToString() : target.Host;
                    var origin = new UriBuilder(Uri.UriSchemeHttps, host, target.Port).Uri.GetLeftPart(UriPartial.Authority);
                    var page = Localization.Render(Encoding.UTF8.GetString(Assets.Value["/setup.html"].Bytes), origin);
                    ctx.Response.ContentType = "text/html; charset=utf-8";
                    await ctx.Response.WriteAsync(page, ctx.RequestAborted);
                    return;
                }
                if (name == "locale")
                {
                    await Results.Json(Localization.BrowserText(request.Query["since"], setup: true)).ExecuteAsync(ctx);
                    return;
                }
                if (name is "setup.css" or "palette.css" or "setup.js" or "locale.js")
                {
                    var asset = Assets.Value["/" + name];
                    ctx.Response.ContentType = asset.Type;
                    await ctx.Response.Body.WriteAsync(asset.Bytes, ctx.RequestAborted);
                    return;
                }
                ctx.Response.StatusCode = 404;
            });

            try
            {
                await web.StartAsync();
                lock (gate)
                {
                    if (pairing == code)
                    {
                        setup = web;
                        return pairing = code with { SetupPort = port, SetupPath = path };
                    }
                }
                throw new AppException(new AppMessage("web.server.pairInterrupted"));
            }
            catch (Exception ex) when (ex is IOException or SocketException)
            {
                // A port conflict must not prevent direct HTTPS pairing with manual certificate transfer.
                await DisposeSetupAsync(web.DisposeAsync);
                lock (gate)
                    if (pairing != code) throw new AppException(new AppMessage("web.server.pairInterrupted"));
                return code;
            }
            catch
            {
                await DisposeSetupAsync(web.DisposeAsync);
                throw;
            }
        }
        finally { lifecycle.Release(); }
    }

    // Called under gate. Deny new downloads immediately, then release the socket off the WPF thread.
    private void CloseSetup()
    {
        if (setup is not { } web) return;
        setup = null;
        closingSetup = Task.Run(() => ShutdownSetupAsync(
            () => web.StopAsync(TimeSpan.FromSeconds(2)), web.DisposeAsync));
    }

    internal static async Task ShutdownSetupAsync(Func<Task> stop, Func<ValueTask> dispose)
    {
        try { await stop(); }
        catch (OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceWarning("Tempo di arresto della guida QR scaduto.");
        }
        catch (Exception)
        {
            System.Diagnostics.Trace.TraceWarning("Errore durante l’arresto della guida QR.");
        }
        finally { await DisposeSetupAsync(dispose); }
    }

    private static async Task DisposeSetupAsync(Func<ValueTask> dispose)
    {
        try { await dispose(); }
        catch (Exception)
        {
            System.Diagnostics.Trace.TraceWarning("Impossibile confermare la chiusura della guida QR.");
        }
    }
}
