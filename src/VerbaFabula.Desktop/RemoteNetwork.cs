using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace VerbaFabula.Desktop;

internal sealed record RemoteEndpoint(string Host, X509Certificate2 Certificate);

internal sealed partial class RemoteNetwork(string dataDir) : IAsyncDisposable
{
    internal const int DefaultPort = 443;
    internal const int AlternativePort = 8443;
    internal static bool ValidPort(int port) => port is DefaultPort or (>= 1024 and <= 65535);

    internal static string HttpsAddress(string host, int port) =>
        new UriBuilder(Uri.UriSchemeHttps, host, port).Uri.GetLeftPart(UriPartial.Authority);

    // Test only the selected IPv4 endpoint, without listening or advertising a service.
    internal static bool PortAvailable(IPAddress address, int port)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)
            { ExclusiveAddressUse = true };
        try
        {
            socket.Bind(new IPEndPoint(address, port));
            return true;
        }
        catch (SocketException ex) when (PortConflict(ex)) { return false; }
    }

    internal static bool PortConflict(Exception error) =>
        error.GetBaseException() is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse or SocketError.AccessDenied };

    private ActiveNetwork? active;
    private bool awake;
    internal event Action? NetworkLost;

    internal async Task<RemoteEndpoint> PrepareAsync(RemoteAdapter adapter, int port)
    {
        if (!ValidPort(port)) throw new ArgumentOutOfRangeException(nameof(port));
        await StopAsync();
        return await Task.Run(async () =>
        {
            Validate(adapter);
            var responder = await Responder.ProbeAsync(adapter, port);
            var name = responder?.Host ?? "verbafabula.local";
            X509Certificate2 certificate;
            try
            {
                Validate(adapter);
                certificate = IssueCertificate(name, adapter.Address);
            }
            catch
            {
                responder?.Dispose();
                throw;
            }
            var network = new ActiveNetwork(adapter, certificate, responder);
            Volatile.Write(ref active, network);
            NetworkChange.NetworkAddressChanged += AddressChanged;
            network.Lifetime.Monitor = MonitorAsync(network);
            return new RemoteEndpoint(name, certificate);
        });
    }

    private static void Validate(RemoteAdapter adapter)
    {
        if (!Adapters().Contains(adapter))
            throw new InvalidOperationException("La rete selezionata non è più disponibile come rete privata.");
    }

    internal async Task AdvertiseAsync()
    {
        var network = active;
        if (network?.Responder is null || network.Token.IsCancellationRequested)
            throw new InvalidOperationException("Nome mDNS non disponibile.");
        try
        {
            await network.Responder.AnnounceAsync(network.Token);
            network.Lifetime.Answers = AnswerAsync(network);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            throw new InvalidOperationException("Impossibile pubblicare il nome mDNS.", ex);
        }
    }

    internal bool Allows(IPAddress address)
    {
        var network = Volatile.Read(ref active);
        if (network is null || network.Token.IsCancellationRequested || !network.Adapter.Contains(address)) return false;
        CheckNetwork(network);
        return !network.Token.IsCancellationRequested && Volatile.Read(ref active) == network;
    }

    private void AddressChanged(object? sender, EventArgs args)
    {
        if (Volatile.Read(ref active) is { } network) CheckNetwork(network, changed: true);
    }

    private async Task MonitorAsync(ActiveNetwork network)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            while (await timer.WaitForNextTickAsync(network.Token).ConfigureAwait(false)) CheckNetwork(network);
        }
        catch (OperationCanceledException) { }
    }

    // Share only an unfinished enumeration. A change notification always
    // starts a fresh check, even if a request is already checking the old IP.
    internal sealed class NetworkValidation(Func<bool> validate)
    {
        private readonly Lock gate = new();
        private Lazy<bool>? current;

        internal Lazy<bool> Next(bool changed = false)
        {
            lock (gate)
            {
                if (changed || current is null || current.IsValueCreated)
                    current = new Lazy<bool>(() =>
                    {
                        try { return validate(); }
                        catch (Exception) { return false; }
                    });
                return current;
            }
        }
    }

    private void CheckNetwork(ActiveNetwork network, bool changed = false)
    {
        if (network.Token.IsCancellationRequested) return;
        if (DateTime.UtcNow >= network.RenewAt || !network.Validation.Next(changed).Value)
            Suspend(network);
    }

    private async Task AnswerAsync(ActiveNetwork network)
    {
        try { await network.Responder!.RunAsync(network.Token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or ObjectDisposedException) { }
        if (!network.Token.IsCancellationRequested) Suspend(network);
    }

    private void Suspend(ActiveNetwork network)
    {
        if (network.Lifetime.Cancel() && Volatile.Read(ref active) == network) NetworkLost?.Invoke();
    }

    // The WPF dispatcher owns the thread-scoped power request throughout its lifetime.
    internal void KeepAwake(bool enabled)
    {
        if (enabled == awake) return;
        const uint continuous = 0x80000000, systemRequired = 1;
        if (SetThreadExecutionState(enabled ? continuous | systemRequired : continuous) == 0 && enabled)
            throw new InvalidOperationException("Impossibile bloccare la sospensione automatica.");
        awake = enabled;
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    internal async Task StopAsync()
    {
        KeepAwake(false);
        if (Interlocked.Exchange(ref active, null) is not { } network) return;
        NetworkChange.NetworkAddressChanged -= AddressChanged;
        bool goodbye = network.Lifetime.Cancel();
        try
        {
            await network.Lifetime.DisposeAsync();
            if (goodbye) network.Responder?.Goodbye();
        }
        finally
        {
            network.Responder?.Dispose();
            network.Certificate.Dispose();
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private sealed class ActiveNetwork(RemoteAdapter adapter, X509Certificate2 certificate, Responder? responder)
    {
        internal RemoteAdapter Adapter { get; } = adapter;
        internal Responder? Responder { get; } = responder;
        internal X509Certificate2 Certificate { get; } = certificate;
        internal DateTime RenewAt { get; } = certificate.NotAfter.ToUniversalTime().AddHours(-12);
        internal NetworkValidation Validation { get; } = new(() => Adapters().Contains(adapter));
        internal NetworkLifetime Lifetime { get; } = new();
        internal CancellationToken Token => Lifetime.Token;
    }

    internal sealed class NetworkLifetime : IAsyncDisposable
    {
        internal Task Monitor { get; set; } = Task.CompletedTask;
        internal Task Answers { get; set; } = Task.CompletedTask;
        private readonly CancellationTokenSource stopped = new();
        private readonly Lock gate = new();
        internal CancellationToken Token { get; }

        internal NetworkLifetime() => Token = stopped.Token;

        internal bool Cancel()
        {
            lock (gate)
            {
                if (Token.IsCancellationRequested) return false;
                stopped.Cancel();
                return true;
            }
        }

        public async ValueTask DisposeAsync()
        {
            Cancel();
            try { await Task.WhenAll(Monitor, Answers).ConfigureAwait(false); }
            finally { lock (gate) stopped.Dispose(); }
        }
    }
}
