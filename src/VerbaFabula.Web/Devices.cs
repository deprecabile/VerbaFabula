using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace VerbaFabula.Web;

public sealed record PairingCode(string Id, string Code, DateTimeOffset Expires)
{
    internal string? SetupPath { get; init; }
    internal int SetupPort { get; init; }
    public bool Guided => SetupPath != null;

    public string QrUrl(string httpsAddress)
    {
        var url = new UriBuilder(httpsAddress) { Fragment = "pair=" + Id };
        if (Guided)
        {
            url.Scheme = Uri.UriSchemeHttp;
            url.Port = SetupPort;
            url.Path = SetupPath!;
        }
        return url.Uri.AbsoluteUri;
    }
}
public sealed record PairingRequest(string Ticket, string Name);
public sealed record PairedDevice(string Id, string Name, DateTimeOffset LastAccess, bool Connected);

public sealed partial class RemoteServer
{
    private const string Cookie = "__Host-VerbaFabula";
    private sealed record Credential(string Id, string Name, string Hash, DateTimeOffset Expires, DateTimeOffset LastAccess)
    {
        internal readonly CancellationTokenSource Revoked = new();
        internal int Streams;
        public DateTimeOffset LastAccess { get; set; } = LastAccess;
        internal DateTimeOffset LastSaved = LastAccess;
    }

    private readonly Lock gate = new();
    private readonly string devicesFile;
    private readonly List<Credential> credentials;
    private PairingCode? pairing;
    private PairingRequest? pending;
    private readonly Dictionary<string, (string Name, DateTimeOffset Expires)> approvals = [];
    private ITimer? expiry;
    private int failures;
    private DateTimeOffset Now => clock.GetUtcNow();

    public event Action<PairingRequest>? PairingRequested;
    public bool PairingActive { get { lock (gate) return pairing?.Expires > Now; } }

    public IReadOnlyList<PairedDevice> Devices
    {
        get
        {
            lock (gate)
                return credentials.Where(d => d.Expires > Now)
                    .Select(d => new PairedDevice(d.Id, d.Name, d.LastAccess, d.Streams > 0)).ToArray();
        }
    }

    private void SaveDevices(IEnumerable<Credential> devices)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(devicesFile)!);
        var tmp = devicesFile + ".tmp";
        File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(devices.Where(d => d.Expires > Now)));
        File.Move(tmp, devicesFile, true);
    }

    private static string Secret(int bytes) => Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes));

    public PairingCode BeginPairing()
    {
        lock (gate)
        {
            if (!Running) throw new InvalidOperationException("Avvia prima il server.");
            ResetPairing();
            foreach (var expired in approvals.Where(a => a.Value.Expires <= Now).Select(a => a.Key).ToArray())
                approvals.Remove(expired);
            failures = 0;
            var duration = TimeSpan.FromMinutes(10);
            pairing = new(Secret(6), RandomNumberGenerator.GetInt32(1000000).ToString("D6"), Now + duration);
            expiry = clock.CreateTimer(id =>
            {
                lock (gate)
                    if (pairing?.Id == (string?)id) ResetPairing();
            }, pairing.Id, duration, Timeout.InfiniteTimeSpan);
            return pairing;
        }
    }

    public void CancelPairing()
    {
        lock (gate) ResetPairing();
    }

    private void ResetPairing()
    {
        CloseSetup();
        expiry?.Dispose();
        expiry = null;
        pairing = null;
        pending = null;
    }

    public void Decide(string ticket, bool approve)
    {
        lock (gate)
        {
            if (pending?.Ticket != ticket) return;
            // A second QR can open before the first browser polls for its approved ticket.
            if (approve && pairing?.Expires > Now)
                approvals[ticket] = (pending.Name, pairing.Expires);
            ResetPairing();
        }
    }

    public void Revoke(string id)
    {
        lock (gate)
        {
            var device = credentials.Find(d => d.Id == id);
            if (device is null) return;
            SaveDevices(credentials.Where(d => d != device));
            credentials.Remove(device);
            _ = device.Revoked.CancelAsync();
        }
    }

    private sealed record PairInput(string Id, string Code, string Name);
    private IResult RequestPair(PairInput input)
    {
        PairingRequest request;
        lock (gate)
        {
            if (pairing is null || pairing.Expires <= Now || pending != null ||
                !string.Equals(input.Id, pairing.Id, StringComparison.OrdinalIgnoreCase))
                return Error(403, "Associazione non disponibile. Richiedi un nuovo codice sul PC.");
            if (input.Code != pairing.Code)
            {
                if (++failures >= 5) ResetPairing();
                return Error(403, "Codice errato o scaduto.");
            }
            if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 60 || input.Name.Any(char.IsControl))
                return Error(400, "Indica un nome valido per il dispositivo.");
            request = pending = new(Secret(32), input.Name.Trim());
        }
        PairingRequested?.Invoke(request);
        return Results.Json(new { request.Ticket });
    }

    private sealed record ClaimInput(string Ticket);
    private IResult Claim(HttpContext ctx, ClaimInput input)
    {
        lock (gate)
        {
            if (pending != null && pending.Ticket == input.Ticket && pairing?.Expires > Now) return Accepted();
            if (input.Ticket is not { Length: 64 } || !approvals.TryGetValue(input.Ticket, out var approval) ||
                approval.Expires <= Now || !Running)
                return Error(403, "Associazione rifiutata o scaduta.");
            var token = Secret(32);
            var device = new Credential(Secret(16), approval.Name, Hash(token), Now.AddDays(180), Now);
            SaveDevices(credentials.Append(device));
            credentials.Add(device);
            approvals.Remove(input.Ticket);
            ctx.Response.Cookies.Append(Cookie, token, new CookieOptions
            {
                Path = "/", Expires = device.Expires, HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict
            });
            return Results.Json(new { });
        }
    }

    private static string Hash(string secret) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(secret)));

    private bool Authorized(Credential device) =>
        Running && !device.Revoked.IsCancellationRequested && device.Expires > Now;

    private Credential? Authenticate(HttpRequest request)
    {
        if (request.Cookies[Cookie] is not { Length: 64 } token) return null;
        var hash = Hash(token);
        lock (gate)
        {
            var device = credentials.Find(d => CryptographicOperations.FixedTimeEquals(
                MemoryMarshal.AsBytes(d.Hash.AsSpan()), MemoryMarshal.AsBytes(hash.AsSpan())) && d.Expires > Now);
            if (device is null) return null;
            device.LastAccess = Now;
            if (Now - device.LastSaved >= TimeSpan.FromMinutes(1))
            {
                try { SaveDevices(credentials); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Access time is informational. Pairing and revocation still require a durable write.
                }
                device.LastSaved = Now;
            }
            return device;
        }
    }
}
