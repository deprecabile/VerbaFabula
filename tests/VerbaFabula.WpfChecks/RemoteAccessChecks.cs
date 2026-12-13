using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using VerbaFabula.Application;
using VerbaFabula.Desktop;
using VerbaFabula.Web;

internal static class RemoteAccessChecks
{
    internal static async Task RunAsync(string temp, IGameSession session)
    {
        var home = Path.Combine(temp, "test-remoto");
        RemoteAdapter network = new("rete", "Rete simulata", IPAddress.Parse("192.0.2.1"), 24);
        var dispatcher = Dispatcher.CurrentDispatcher;
        RemoteAccessWindow.VerifyQrCode();
        CheckPorts();
        await using (var access = new RemoteAccess(session, home, dispatcher, () => []))
        {
            if (access.Running || access.Preferences.Port != 443 || Directory.Exists(home))
                throw new InvalidOperationException("L’accesso remoto deve partire disattivato senza creare una CA.");
            var dialog = new RemoteAccessWindow(access);
            dialog.ApplyTemplate();
            if (dialog.Advanced.IsExpanded || !dialog.FirewallHint.Text.Contains("8080") || dialog.Awake.IsChecked != true)
                throw new InvalidOperationException("Guida QR non selezionata all’apertura.");
            dialog.Port.Text = "8080";
            if (!dialog.FirewallHint.Text.Contains("8081"))
                throw new InvalidOperationException("Porta della guida sovrapposta a HTTPS.");
            dialog.Port.Text = "443";
            if (dialog.Pair.IsEnabled || !dialog.Message.Text.Contains("rete privata"))
                throw new InvalidOperationException("Stato con rete privata assente non valido.");
            dialog.Awake.IsChecked = false;
            dialog.Awake.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            dialog.Close();
        }

        await using (var access = new RemoteAccess(session, home, dispatcher, () => [network]))
        {
            bool alternativeFree = true;
            var dialog = new RemoteAccessWindow(access, (address, port) =>
                address.Equals(network.Address) && port == 8443 && alternativeFree);
            dialog.ApplyTemplate();
            if (dialog.Awake.IsChecked != false || access.Preferences.KeepAwake)
                throw new InvalidOperationException("La disattivazione del blocco sospensione non è stata ricordata.");
            if (dialog.Port.Text != "443" || !Equals(dialog.Adapters.SelectedItem, network))
                throw new InvalidOperationException("Porta HTTPS standard non ripristinata.");
            dialog.Toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (dialog.Alternative.Visibility != Visibility.Visible || dialog.Port.Text != "443" || access.Running)
                throw new InvalidOperationException("Porta alternativa non proposta.");
            dialog.Alternative.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (dialog.Port.Text != "8443" || dialog.Alternative.Visibility != Visibility.Collapsed ||
                access.Preferences.Port != 443 || access.Running)
                throw new InvalidOperationException("La scelta della porta deve precedere l’avvio e il salvataggio.");
            alternativeFree = false;
            dialog.Port.Text = "443";
            dialog.Toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (dialog.Alternative.Visibility != Visibility.Collapsed || !dialog.Message.Text.Contains("8443"))
                throw new InvalidOperationException("Proposta una porta alternativa non disponibile.");
            dialog.Close();
            access.Save(new(network.Id, 9443, true));
        }

        await using (var access = new RemoteAccess(session, home, dispatcher, () => [network]))
        {
            var dialog = new RemoteAccessWindow(access);
            dialog.ApplyTemplate();
            if (dialog.Port.Text != "9443" || !Equals(dialog.Adapters.SelectedItem, network) ||
                dialog.Awake.IsChecked != true || access.Running)
                throw new InvalidOperationException("Ripristino delle preferenze di accesso remoto non valido.");
            dialog.Port.Text = "99999";
            dialog.Toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (access.Running || access.Preferences.Port != 9443 || !dialog.Message.Text.Contains("65535"))
                throw new InvalidOperationException("Porta non valida accettata.");
            dialog.Close();
        }
        await CheckWorkflowAsync(network);
        Console.WriteLine("OK accesso remoto WPF, QR, firewall, più dispositivi e preferenze.");
    }

    private static async Task CheckWorkflowAsync(RemoteAdapter network)
    {
        static void Check(bool success, string scenario)
        {
            if (!success) throw new InvalidOperationException("Accesso remoto: " + scenario);
        }

        static void Click(Button button)
        {
            Check(button.IsVisible && button.IsEnabled, "comando irraggiungibile " + button.Name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        var rules = RemoteNetwork.RequiredRules(8080);
        Check(rules[1].Port == 8081 &&
            RemoteNetwork.MatchesAddresses(rules[2], network.Subnet, "224.0.0.251/32,LocalSubnet", "192.0.2.0/255.255.255.0") &&
            !RemoteNetwork.MatchesAddresses(rules[0], network.Subnet, "LocalSubnet", "192.0.2.0/23") &&
            !RemoteNetwork.MatchesAddresses(rules[0], network.Subnet, "*", "192.0.2.0/24"), "regole e maschere del firewall");

        var access = new SimulatedAccess(network);
        var dialog = new RemoteAccessWindow(access, (_, _) => true)
        {
            ShowActivated = false, Opacity = 0
        };
        dialog.Show();
        try
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            var primary = dialog.FindResource("Primary");
            Check(dialog.Pair.Style == primary && dialog.Toggle.IsVisible && !dialog.Authorized.IsVisible &&
                !dialog.Advanced.IsExpanded && !dialog.NetworkOptions.IsVisible, "primo avvio");
            Click(dialog.Pair);
            Check(dialog.Permission.IsVisible && !access.Running, "firewall prima dell’avvio");
            Click(dialog.Configure);
            Check(dialog.Permission.IsVisible && !access.Running && dialog.Message.Text.Contains("Riprova"), "annullamento UAC");
            Click(dialog.Skip);
            Check(access.Starts == 1 && dialog.Pairing.IsVisible && dialog.Qr.Source != null && !access.Direct &&
                dialog.PairFingerprint.Text.Length == 64 && dialog.Pin.Text == "" && dialog.ExportUsb.IsVisible &&
                dialog.PairInstructions.Text.Contains("USB"), "QR con guida non disponibile");
            Click(dialog.ShowPin);
            Check(dialog.Pin.Text == "012345", "codice con zero iniziale");
            Click(dialog.DismissButton);
            Check(access.Running && !access.PairingActive && dialog.Toggle.IsVisible && dialog.Qr.Source == null &&
                dialog.Pin.Text == "" && dialog.PairFingerprint.Text == "", "annulla solo il QR");
            Click(dialog.Toggle);
            access.Firewall = FirewallState.Unknown;
            Click(dialog.Toggle);
            Check(dialog.Permission.IsVisible, "firewall non verificabile");
            Click(dialog.DismissButton);
            Check(!access.Running && dialog.Options.IsVisible, "annullamento prima dell’avvio");

            access.Firewall = FirewallState.Ready;
            Click(dialog.Toggle);
            Check(access.Running && !access.PairingActive && access.Starts == 2 && access.Configurations == 1,
                "avvio senza QR né elevazione");
            Click(dialog.Pair);
            access.Request();
            await Dispatcher.Yield(DispatcherPriority.Background);
            Check(dialog.Confirmation.IsVisible && !dialog.Pairing.IsVisible && dialog.DeviceName.Text == "Tablet", "conferma dedicata");
            Click(dialog.Reject);
            Check(access.Running && access.Devices.Count == 0, "rifiuto");
            access.AddPhone();
            Click(dialog.Pair);
            access.Request();
            await Dispatcher.Yield(DispatcherPriority.Background);
            Click(dialog.Approve);
            Check(access.Starts == 2 && access.Devices is [{ Connected: true }, { Name: "Tablet" }] &&
                dialog.Devices.Items.Count == 2, "secondo dispositivo senza riavvio");
            Click(dialog.Toggle);
            Check(dialog.Toggle.Style == primary && dialog.Pair.IsVisible && dialog.Actions.Children[0] == dialog.Toggle,
                "avvio prioritario con dispositivi autorizzati");
            access.Firewall = FirewallState.Incomplete;
            access.AcceptElevation = true;
            Click(dialog.Pair);
            Click(dialog.Configure);
            Check(access.Running && access.Configurations == 2 && access.Starts == 3 && dialog.Pairing.IsVisible,
                "configurazione seguita da avvio e QR");

            access.CancelPairing();
            await Task.Delay(1150);
            Check(dialog.Options.IsVisible && dialog.Message.Text.Contains("scaduto") && access.Running, "scadenza QR");
            dialog.Advanced.IsExpanded = true;
            dialog.UpdateLayout();
            Click(dialog.DirectHttps);
            Check(access.Direct && dialog.Pairing.IsVisible && !dialog.Pin.IsVisible, "QR diretto");
            dialog.Width = dialog.MinWidth;
            dialog.MaxHeight = 450;
            dialog.QrHelp.IsExpanded = true;
            await Dispatcher.Yield(DispatcherPriority.Background);
            Check(dialog.Body.ScrollableHeight > 0 && dialog.DismissButton.IsVisible, "QR su schermo piccolo");
            access.LoseNetwork();
            Check(!dialog.Pairing.IsVisible && !access.PairingActive && !dialog.Pair.IsEnabled, "perdita della rete");
            access.Revoke("phone");
            access.Revoke("tablet");
            Check(!dialog.Authorized.IsVisible && dialog.Pair.Style == primary, "revoca dell’ultimo dispositivo");
        }
        finally { dialog.Close(); }
    }

    private sealed class SimulatedAccess(RemoteAdapter network) : IRemoteAccess
    {
        private readonly List<PairedDevice> devices = [];
        private bool offline;
        public int Starts { get; private set; }
        public int Configurations { get; private set; }
        public bool AcceptElevation { get; set; }
        public bool Direct { get; private set; }
        public FirewallState Firewall { get; set; } = FirewallState.Incomplete;
        public RemotePreferences Preferences { get; private set; } = new();
        public IReadOnlyList<RemoteAdapter> GetAdapters() => offline ? [] : [network];
        public bool Running { get; private set; }
        public bool Busy { get; private set; }
        public string? LocalAddress => Running ? "https://verbafabula.local" : null;
        public string? IpAddress => Running ? "https://192.0.2.1" : null;
        public string Status => Running ? "Tieni il PC acceso e VerbaFabula aperto mentre giochi." : "Il server è spento. Puoi giocare sul PC.";
        public event Action? Changed;
        public Task StartAsync(RemoteAdapter adapter, RemotePreferences options)
        {
            Starts++;
            Running = true;
            Preferences = options;
            Changed?.Invoke();
            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            Running = false;
            Changed?.Invoke();
            return Task.CompletedTask;
        }

        public void LoseNetwork()
        {
            Busy = true;
            Changed?.Invoke();
            offline = true;
            Busy = Running = false;
            Changed?.Invoke();
        }

        public Task<FirewallState> CheckFirewallAsync(RemoteAdapter adapter, int port) => Task.FromResult(Firewall);
        public Task ConfigureFirewallAsync(RemoteAdapter? adapter, RemotePreferences options)
        {
            Configurations++;
            if (!AcceptElevation) throw new InvalidOperationException("Annullato.");
            Firewall = FirewallState.Ready;
            return Task.CompletedTask;
        }

        public void SetKeepAwake(bool enabled) => Preferences = Preferences with { KeepAwake = enabled };
        public byte[] PublicCa() => [1, 2, 3];
        public IReadOnlyList<PairedDevice> Devices => devices;
        public void AddPhone() => devices.Add(new("phone", "Smartphone", DateTimeOffset.UtcNow, true));
        public void Revoke(string id)
        {
            devices.RemoveAll(d => d.Id == id);
            Changed?.Invoke();
        }
        public bool PairingActive { get; private set; }
        public event Action<PairingRequest>? PairingRequested;
        public void Request() => PairingRequested?.Invoke(new("request", "Tablet"));
        public Task<PairingCode> BeginPairingAsync(byte[] ca, bool direct)
        {
            Direct = direct;
            PairingActive = true;
            return Task.FromResult(new PairingCode("000000000000", "012345", DateTimeOffset.UtcNow.AddMinutes(10)));
        }

        public void Decide(string ticket, bool approve)
        {
            if (approve) devices.Add(new("tablet", "Tablet", DateTimeOffset.UtcNow, false));
            CancelPairing();
        }
        public void CancelPairing() => PairingActive = false;
    }

    private static void CheckPorts()
    {
        if (!RemoteNetwork.ValidPort(443) || !RemoteNetwork.ValidPort(1024) || !RemoteNetwork.ValidPort(65535) ||
            RemoteNetwork.ValidPort(80) || RemoteNetwork.ValidPort(1023) || RemoteNetwork.ValidPort(65536))
            throw new InvalidOperationException("Intervallo porte HTTPS non valido.");
        if (RemoteNetwork.HttpsAddress("verbafabula.local", 443) != "https://verbafabula.local" ||
            RemoteNetwork.HttpsAddress("192.0.2.1", 443) != "https://192.0.2.1" ||
            RemoteNetwork.HttpsAddress("verbafabula-2.local", 8443) != "https://verbafabula-2.local:8443")
            throw new InvalidOperationException("Porta errata nell’indirizzo di associazione.");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        if (RemoteNetwork.PortAvailable(IPAddress.Loopback, port))
            throw new InvalidOperationException("Porta occupata indicata come libera.");
        listener.Stop();
        if (!RemoteNetwork.PortAvailable(IPAddress.Loopback, port))
            throw new InvalidOperationException("Porta ancora occupata dopo l’arresto.");
    }
}
