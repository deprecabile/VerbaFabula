using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using VerbaFabula.Application;
using VerbaFabula.Web;

namespace VerbaFabula.Desktop;

internal sealed record RemotePreferences(string? AdapterId = null, int Port = RemoteNetwork.DefaultPort, bool KeepAwake = true);

// The dialog can exercise the entire workflow without opening sockets or elevating Windows.
internal interface IRemoteAccess
{
    RemotePreferences Preferences { get; }
    IReadOnlyList<RemoteAdapter> GetAdapters();
    bool Running { get; }
    bool Busy { get; }
    string? LocalAddress { get; }
    string? IpAddress { get; }
    string Status { get; }
    event Action? Changed;
    Task StartAsync(RemoteAdapter adapter, RemotePreferences options);
    Task StopAsync();
    Task<FirewallState> CheckFirewallAsync(RemoteAdapter adapter, int port);
    Task ConfigureFirewallAsync(RemoteAdapter? adapter, RemotePreferences options);
    void SetKeepAwake(bool enabled);
    byte[] PublicCa();
    IReadOnlyList<PairedDevice> Devices { get; }
    void Revoke(string id);
    bool PairingActive { get; }
    event Action<PairingRequest>? PairingRequested;
    Task<PairingCode> BeginPairingAsync(byte[] ca, bool direct);
    void Decide(string ticket, bool approve);
    void CancelPairing();
}

// One lifetime per main window. The preferences deliberately contain no auto-start flag.
internal sealed class RemoteAccess : IRemoteAccess, IAsyncDisposable
{
    private readonly Func<IReadOnlyList<RemoteAdapter>> getAdapters;
    private readonly string preferencesPath;
    private readonly Dispatcher dispatcher;
    private readonly SemaphoreSlim lifecycle = new(1, 1);
    private bool disposed;

    public RemoteAccess(IGameSession session, string? userDirectory, Dispatcher dispatcher,
        Func<IReadOnlyList<RemoteAdapter>>? getAdapters = null)
    {
        this.dispatcher = dispatcher;
        this.getAdapters = getAdapters ?? RemoteNetwork.Adapters;
        userDirectory ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VerbaFabula");
        string root = Path.Combine(userDirectory, "remoto");
        preferencesPath = Path.Combine(root, "opzioni.json");
        if (File.Exists(preferencesPath))
        {
            try
            {
                var options = JsonSerializer.Deserialize<RemotePreferences>(File.ReadAllBytes(preferencesPath));
                if (options is null || !RemoteNetwork.ValidPort(options.Port)) throw new JsonException();
                Preferences = options;
            }
            catch (JsonException) { Status = "Configurazione non valida. Scegli di nuovo la rete e la porta."; }
        }
        Server = new RemoteServer(session, root, new RemoteNotes());
        Network = new RemoteNetwork(root);
        Network.NetworkLost += NetworkLost;
    }

    public RemoteServer Server { get; }
    private RemoteNetwork Network { get; }
    public IReadOnlyList<RemoteAdapter> GetAdapters() => getAdapters();
    public bool Running => Server.Running;
    public RemotePreferences Preferences { get; private set; } = new();
    public string? LocalAddress { get; private set; }
    public string? IpAddress { get; private set; }
    public string Status { get; private set; } = "Il server è spento. Puoi giocare sul PC.";
    public bool Busy => lifecycle.CurrentCount == 0;
    public event Action? Changed;

    public IReadOnlyList<PairedDevice> Devices => Server.Devices;
    public void Revoke(string id) => Server.Revoke(id);
    public bool PairingActive => Server.PairingActive;
    public event Action<PairingRequest>? PairingRequested
    {
        add => Server.PairingRequested += value;
        remove => Server.PairingRequested -= value;
    }

    public byte[] PublicCa() => Network.PublicCa();
    public Task<PairingCode> BeginPairingAsync(byte[] ca, bool direct) =>
        direct ? Task.FromResult(Server.BeginPairing()) : Server.BeginGuidedPairingAsync(ca);
    public void Decide(string ticket, bool approve) => Server.Decide(ticket, approve);
    public void CancelPairing() => Server.CancelPairing();

    public Task<FirewallState> CheckFirewallAsync(RemoteAdapter adapter, int port) =>
        Task.Run(() => RemoteNetwork.CheckFirewall(adapter, port));

    public async Task ConfigureFirewallAsync(RemoteAdapter? adapter, RemotePreferences options)
    {
        await Network.FirewallAsync(adapter, options.Port, adapter is not null);
        if (adapter is not null) Save(options);
    }

    public void SetKeepAwake(bool enabled)
    {
        if (Running) Network.KeepAwake(enabled);
        try { Save(Preferences with { KeepAwake = enabled }); }
        catch
        {
            if (Running) Network.KeepAwake(Preferences.KeepAwake);
            throw;
        }
    }

    public void Save(RemotePreferences options)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(preferencesPath)!);
        string temp = preferencesPath + ".tmp";
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(options));
        File.Move(temp, preferencesPath, true);
        Preferences = options;
    }

    public async Task StartAsync(RemoteAdapter adapter, RemotePreferences options)
    {
        await lifecycle.WaitAsync();
        try
        {
            if (disposed || Running) return;
            Save(options);
            await StartCoreAsync(adapter);
        }
        finally
        {
            lifecycle.Release();
            Changed?.Invoke();
        }
    }

    public async Task StopAsync()
    {
        await lifecycle.WaitAsync();
        try
        {
            if (disposed || !Running) return;
            Status = "Arresto del server in corso…";
            Changed?.Invoke();
            await StopCoreAsync();
            Status = "Server arrestato. Puoi continuare a giocare sul PC.";
        }
        finally
        {
            lifecycle.Release();
            Changed?.Invoke();
        }
    }

    private async Task StartCoreAsync(RemoteAdapter adapter)
    {
        Status = "Avvio del server…";
        Changed?.Invoke();
        try
        {
            int port = Preferences.Port;
            var endpoint = await Network.PrepareAsync(adapter, port);
            await Server.StartAsync(adapter.Address, port, endpoint.Host, endpoint.Certificate, Network.Allows);
            IpAddress = RemoteNetwork.HttpsAddress(adapter.Address.ToString(), port);
            try
            {
                await Network.AdvertiseAsync();
                LocalAddress = RemoteNetwork.HttpsAddress(endpoint.Host, port);
                Status = "Tieni il PC acceso e VerbaFabula aperto mentre giochi.";
            }
            catch (InvalidOperationException)
            {
                Status = "Usa l’indirizzo numerico mostrato qui sopra.";
            }
            if (Preferences.KeepAwake)
            {
                try { Network.KeepAwake(true); }
                catch (InvalidOperationException) { Status += " Windows non ha consentito il blocco della sospensione."; }
            }
        }
        catch
        {
            Status = "Avvio non riuscito. Verifica la rete privata e la disponibilità della porta.";
            await StopCoreAsync();
            throw;
        }
    }

    private async Task StopCoreAsync()
    {
        LocalAddress = IpAddress = null;
        Server.CancelPairing();
        try { await Server.StopAsync(); }
        finally { await Network.StopAsync(); }
    }

    private void NetworkLost() => dispatcher.InvokeAsync(RecoverAsync);

    private async Task RecoverAsync()
    {
        await lifecycle.WaitAsync();
        try
        {
            if (disposed || !Running) return;
            Status = "Rete cambiata. Verifica della connessione in corso…";
            Changed?.Invoke();
            await StopCoreAsync();
            var adapter = GetAdapters().FirstOrDefault(x => x.Id == Preferences.AdapterId);
            if (adapter is not null) await StartCoreAsync(adapter);
            else Status = "Server arrestato. La rete privata scelta non è più disponibile.";
        }
        catch (Exception ex) { Status = $"Impossibile ripristinare l’accesso remoto. {ex.Message}"; }
        finally
        {
            lifecycle.Release();
            Changed?.Invoke();
        }
    }

    public async ValueTask DisposeAsync()
    {
        Network.NetworkLost -= NetworkLost;
        await lifecycle.WaitAsync();
        try
        {
            disposed = true;
            try { await Server.DisposeAsync(); }
            finally { await Network.DisposeAsync(); }
        }
        finally { lifecycle.Release(); }
    }
}
