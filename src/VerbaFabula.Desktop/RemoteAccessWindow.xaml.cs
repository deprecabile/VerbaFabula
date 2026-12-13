using System.ComponentModel;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using QRCoder;
using VerbaFabula.Web;

namespace VerbaFabula.Desktop;

internal partial class RemoteAccessWindow : Window
{
    private enum Page { Home, Firewall, Scan, Confirm }
    private enum Intent { Start, Pair, Direct }
    private sealed record Launch(Intent Intent, RemoteAdapter Adapter, RemotePreferences Options);
    private sealed record Device(string Id, string Name, string Detail);

    private readonly IRemoteAccess access;
    private readonly Func<IPAddress, int, bool> portAvailable;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Page page;
    private Launch? pending;
    private PairingCode? pairing;
    private PairingRequest? request;
    private bool working;
    private bool Busy => access.Busy || working;

    internal RemoteAccessWindow(IRemoteAccess access, Func<IPAddress, int, bool>? portAvailable = null)
    {
        this.access = access;
        this.portAvailable = portAvailable ?? RemoteNetwork.PortAvailable;
        InitializeComponent();
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height);
        SizeChanged += FitExpandedWindow;
        Port.Text = access.Preferences.Port.ToString();
        Awake.IsChecked = access.Preferences.KeepAwake;
        LoadNetworks();
        Render();
        ShowStatus();
        access.Changed += Changed;
        access.PairingRequested += PairingRequested;
        timer.Tick += Tick;
        timer.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        NativeTitleBar.Apply(this);
    }

    private void FitExpandedWindow(object sender, SizeChangedEventArgs e)
    {
        // Expanding a section keeps the top edge fixed even when the footer would go off screen.
        if (SizeToContent != SizeToContent.Height || WindowState != WindowState.Normal ||
            e.NewSize.Height <= e.PreviousSize.Height) return;
        var area = SystemParameters.WorkArea;
        if (area.Contains(Left + ActualWidth / 2, Top) && Top + ActualHeight > area.Bottom)
            Top = Math.Max(area.Top, area.Bottom - ActualHeight);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (Busy) e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        timer.Stop();
        access.Changed -= Changed;
        access.PairingRequested -= PairingRequested;
        EndPairing();
        base.OnClosed(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !Busy && !Adapters.IsDropDownOpen)
        {
            e.Handled = true;
            Dismiss();
        }
        base.OnPreviewKeyDown(e);
    }

    private void DismissClick(object sender, RoutedEventArgs e) => Dismiss();

    private void Dismiss()
    {
        if (page == Page.Home) { Close(); return; }
        bool cancelPairing = pairing is not null;
        EndPairing();
        Navigate(Page.Home);
        if (cancelPairing && access.Running) Notify("Associazione annullata. Il server è ancora attivo.");
        else ShowStatus();
    }

    private void Navigate(Page next)
    {
        page = next;
        if (next != Page.Firewall) pending = null;
        Alternative.Visibility = Visibility.Collapsed;
        Render();
        Body.ScrollToTop();
        if (next == Page.Confirm) Reject.Focus();
    }

    private void LoadNetworks()
    {
        var networks = access.GetAdapters();
        var previous = Adapters.SelectedItem as RemoteAdapter;
        string? selected = access.Running ? access.Preferences.AdapterId : previous?.Id ?? access.Preferences.AdapterId;
        Adapters.ItemsSource = networks;
        Adapters.SelectedItem = networks.FirstOrDefault(x => x == previous && x.Id == selected) ??
            networks.FirstOrDefault(x => x.Id == selected) ?? (networks.Count == 1 ? networks[0] : null);
        NetworkOptions.Visibility = Adapters.SelectedItem is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ChangeNetworkClick(object sender, RoutedEventArgs e)
    {
        NetworkOptions.Visibility = Visibility.Visible;
        NetworkSummary.Visibility = Visibility.Collapsed;
        Adapters.Focus();
        Adapters.IsDropDownOpen = Adapters.Items.Count > 0;
    }

    private void RefreshClick(object sender, RoutedEventArgs e)
    {
        LoadNetworks();
        Render();
        ShowStatus();
    }

    private void Changed()
    {
        if (access.Busy && pairing is not null)
        {
            EndPairing();
            Navigate(Page.Home);
        }
        if (!access.Busy) LoadNetworks();
        Render();
        ShowStatus();
    }

    private void Render()
    {
        bool active = access.Running;
        bool selected = Adapters.SelectedItem is RemoteAdapter;
        ServerState.Text = Busy ? "In corso…" : active ? "●  Attivo" : "Spento";
        ServerState.Foreground = (Brush)FindResource(active ? "Cool" : "Muted");
        Body.IsEnabled = DismissButton.IsEnabled = Alternative.IsEnabled = !Busy;
        Options.Visibility = page == Page.Home ? Visibility.Visible : Visibility.Collapsed;
        Permission.Visibility = page == Page.Firewall ? Visibility.Visible : Visibility.Collapsed;
        Pairing.Visibility = page == Page.Scan ? Visibility.Visible : Visibility.Collapsed;
        Confirmation.Visibility = page == Page.Confirm ? Visibility.Visible : Visibility.Collapsed;
        DismissButton.Visibility = page == Page.Confirm ? Visibility.Collapsed : Visibility.Visible;
        DismissButton.Content = page switch
        {
            Page.Home => "Chiudi",
            Page.Firewall => "Annulla",
            _ => "Annulla associazione"
        };
        NetworkOptions.IsEnabled = Port.IsEnabled = RefreshAdvanced.IsEnabled = !active;
        ChangeNetwork.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
        NetworkSummary.Visibility = NetworkOptions.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        Toggle.Content = active ? "A_rresta server" : "A_vvia server";
        Toggle.IsEnabled = Pair.IsEnabled = DirectHttps.IsEnabled = active || selected;
        ConfigureFirewall.IsEnabled = selected;
        Addresses.Visibility = Help.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        IpRow.Visibility = access.LocalAddress is null ? Visibility.Collapsed : Visibility.Visible;
        HostUrl.Text = access.LocalAddress ?? access.IpAddress;
        IpUrl.Text = access.IpAddress;
        UpdateDevices();
    }

    private void UpdateDevices()
    {
        var devices = access.Devices.Select(d => new Device(d.Id, d.Name, d.Connected ? "Connesso" :
            $"Ultimo accesso {d.LastAccess.LocalDateTime:dd/MM/yyyy HH:mm}")).ToArray();
        if (Devices.ItemsSource is not Device[] current || !devices.SequenceEqual(current)) Devices.ItemsSource = devices;
        bool known = devices.Length > 0;
        bool startFirst = !access.Running && known;
        Authorized.Visibility = known ? Visibility.Visible : Visibility.Collapsed;
        if ((Actions.Children[0] == Toggle) != startFirst)
        {
            Actions.Children.Remove(Toggle);
            Actions.Children.Insert(startFirst ? 0 : 1, Toggle);
        }
        Pair.Style = startFirst ? (Style)FindResource(typeof(Button)) : (Style)FindResource("Primary");
        Toggle.Style = access.Running ? (Style)FindResource("DangerButton") :
            startFirst ? (Style)FindResource("Primary") : (Style)FindResource(typeof(Button));
        Headline.Text = access.Running ? "Apri VerbaFabula sul tuo dispositivo" :
            known ? "Torna a giocare dal tuo dispositivo" : "Gioca da un altro dispositivo";
        Intro.Text = access.Running
            ? "Apri questo indirizzo nel browser. Per collegare un nuovo dispositivo scegli «Associa con QR»."
            : known ? "Avvia il server e riapri VerbaFabula nel browser che hai già autorizzato."
            : "Collega il dispositivo alla stessa rete del PC. «Associa con QR» avvia il server e ti guida nella prima connessione.";
    }

    private void ShowStatus()
    {
        if (!access.Running && !Busy && Adapters.SelectedItem is null)
            Notify(Adapters.Items.Count == 0
                ? "Nessuna rete privata disponibile. Controlla la connessione in Windows e scegli «Aggiorna reti»."
                : "Scegli la rete privata a cui è collegato il dispositivo.", true);
        else Notify(access.Status);
    }

    private void Notify(string text, bool error = false)
    {
        Message.Foreground = (Brush)FindResource(error ? "DangerInk" : "Muted");
        Message.Text = text;
    }

    private void EndpointChanged(object sender, RoutedEventArgs e)
    {
        if (FirewallHint is null) return;
        var adapter = Adapters.SelectedItem as RemoteAdapter;
        NetworkName.Text = adapter is null ? "" : $"Rete privata · {adapter.NetworkName}";
        EndpointHint.Text = adapter?.Label;
        bool selected = adapter is not null;
        if (!access.Running)
            Toggle.IsEnabled = Pair.IsEnabled = DirectHttps.IsEnabled = ConfigureFirewall.IsEnabled = selected;
        FirewallHint.Text = int.TryParse(Port.Text, out int port) && RemoteNetwork.ValidPort(port)
            ? $"Consenti HTTPS, mDNS e la guida HTTP temporanea (porta {RemoteServer.SetupPortFor(port)}) sulla rete privata."
            : "Scegli la porta 443 oppure una porta tra 1024 e 65535.";
        Alternative.Visibility = Visibility.Collapsed;
        if (!Busy && page == Page.Home) ShowStatus();
    }

    private bool TrySelection(out RemoteAdapter adapter, out RemotePreferences options)
    {
        adapter = (RemoteAdapter)Adapters.SelectedItem;
        options = access.Preferences;
        if (adapter is null)
        {
            LoadNetworks();
            Render();
            ShowStatus();
            return false;
        }
        if (!int.TryParse(Port.Text, out int port) || !RemoteNetwork.ValidPort(port))
        {
            EditPort("Scegli la porta 443 oppure una porta tra 1024 e 65535.");
            return false;
        }
        options = new(adapter.Id, port, Awake.IsChecked == true);
        return CheckPort(adapter, port);
    }

    private void EditPort(string message)
    {
        Advanced.IsExpanded = true;
        Dispatcher.InvokeAsync(() =>
        {
            if (page != Page.Home || !Port.IsVisible || Busy) return;
            Port.BringIntoView();
            Port.Focus();
        }, DispatcherPriority.Loaded);
        Notify(message, true);
    }

    private bool CheckPort(RemoteAdapter adapter, int port)
    {
        Alternative.Visibility = Visibility.Collapsed;
        if (access.Running || portAvailable(adapter.Address, port)) return true;
        if (page == Page.Firewall) Navigate(Page.Home);
        if (port == RemoteNetwork.DefaultPort && portAvailable(adapter.Address, RemoteNetwork.AlternativePort))
        {
            Alternative.Visibility = Visibility.Visible;
            Notify("La porta 443 è occupata. Puoi usare la 8443 oppure scegliere un’altra porta nelle opzioni avanzate.", true);
        }
        else EditPort(port == RemoteNetwork.DefaultPort
            ? "Le porte 443 e 8443 non sono disponibili. Scegli un’altra porta HTTPS."
            : $"La porta {port} non è disponibile. Scegli un’altra porta HTTPS.");
        return false;
    }

    private void AlternativeClick(object sender, RoutedEventArgs e)
    {
        Port.Text = RemoteNetwork.AlternativePort.ToString();
        Body.ScrollToTop();
        Notify("Porta 8443 selezionata. Scegli «Avvia server» o «Associa con QR» per continuare.");
    }

    private async void ToggleClick(object sender, RoutedEventArgs e)
    {
        if (access.Running) await RunAsync(access.StopAsync);
        else await RunAsync(() => LaunchAsync(Intent.Start));
    }

    private async void PairClick(object sender, RoutedEventArgs e) =>
        await RunAsync(() => LaunchAsync(sender == DirectHttps ? Intent.Direct : Intent.Pair));

    private async Task RunAsync(Func<Task> operation)
    {
        if (Busy) return;
        working = true;
        Render();
        try { await operation(); }
        catch (Exception ex) { Notify(ex.Message, true); }
        finally
        {
            working = false;
            Render();
        }
    }

    private async Task LaunchAsync(Intent intent)
    {
        if (access.Running)
        {
            if (intent != Intent.Start) await OpenPairingAsync(intent);
            return;
        }
        if (!TrySelection(out var adapter, out var options)) return;
        var launch = new Launch(intent, adapter, options);
        Notify("Verifica della rete in corso…");
        var state = await access.CheckFirewallAsync(adapter, options.Port);
        if (state == FirewallState.Ready)
        {
            await StartAsync(launch);
            return;
        }
        pending = launch;
        PermissionReason.Text = state == FirewallState.Unknown
            ? $"Non è stato possibile verificare le autorizzazioni per «{adapter.NetworkName}»."
            : $"Mancano alcune autorizzazioni per la rete «{adapter.NetworkName}».";
        Navigate(Page.Firewall);
        Notify("Se continui senza modifiche, il dispositivo potrebbe non riuscire a collegarsi.");
    }

    private async void ContinueClick(object sender, RoutedEventArgs e)
    {
        if (pending is not { } launch) return;
        await RunAsync(async () =>
        {
            if (sender == Configure)
            {
                if (!CheckLaunch(launch)) return;
                Notify("Attendo la conferma di Windows…");
                try { await access.ConfigureFirewallAsync(launch.Adapter, launch.Options); }
                catch (Exception ex)
                {
                    Notify($"{ex.Message} Riprova o continua senza modifiche.", true);
                    return;
                }
            }
            await StartAsync(launch);
        });
    }

    private bool CheckLaunch(Launch launch)
    {
        if (!access.GetAdapters().Contains(launch.Adapter))
        {
            LoadNetworks();
            Navigate(Page.Home);
            Notify("La rete è cambiata. Controlla la rete privata e riprova.", true);
            return false;
        }
        return CheckPort(launch.Adapter, launch.Options.Port);
    }

    private async Task StartAsync(Launch launch)
    {
        Navigate(Page.Home);
        if (!CheckLaunch(launch)) return;
        try { await access.StartAsync(launch.Adapter, launch.Options); }
        catch (Exception ex) when (RemoteNetwork.PortConflict(ex))
        {
            if (CheckPort(launch.Adapter, launch.Options.Port)) throw;
            return;
        }
        ShowStatus();
        if (access.Running && !access.Busy && launch.Intent != Intent.Start)
            await OpenPairingAsync(launch.Intent);
    }

    private void AwakeClick(object sender, RoutedEventArgs e)
    {
        try
        {
            access.SetKeepAwake(Awake.IsChecked == true);
            Notify("Preferenza di sospensione salvata.");
        }
        catch (Exception ex)
        {
            Awake.IsChecked = access.Preferences.KeepAwake;
            Notify(ex.Message, true);
        }
    }

    private void ExportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Esporta il certificato pubblico della CA di VerbaFabula",
            FileName = "VerbaFabula-CA.crt", DefaultExt = ".crt", Filter = "Certificato pubblico (*.crt)|*.crt"
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var ca = access.PublicCa();
            File.WriteAllBytes(dialog.FileName, ca);
            Fingerprint.Text = Convert.ToHexString(SHA256.HashData(ca));
            Certificate.Visibility = Visibility.Visible;
            Notify("Certificato pubblico esportato. Installalo solo sui tuoi dispositivi. Una CA attendibile può certificare anche altri siti.");
        }
        catch (Exception ex) { Notify($"Esportazione non riuscita. {ex.Message}", true); }
    }

    private async void FirewallClick(object sender, RoutedEventArgs e)
    {
        await RunAsync(async () =>
        {
            RemoteAdapter? adapter = null;
            var options = access.Preferences;
            if (sender != RemoveFirewall && !TrySelection(out adapter, out options)) return;
            Notify("Attendo la conferma di Windows…");
            await access.ConfigureFirewallAsync(adapter, options);
            Notify(adapter is null ? "Regole del firewall di VerbaFabula rimosse." :
                "Regole del firewall configurate per la rete scelta.");
        });
    }

    private void CopyClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TextBlock link }) return;
        try
        {
            Clipboard.SetText(link.Text);
            Notify("Indirizzo copiato.");
        }
        catch (Exception) { Notify("Appunti non disponibili. Riprova tra poco.", true); }
    }

    private void RevokeClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Device device }) return;
        if (MessageBox.Show(this, $"Revocare l’accesso di «{device.Name}»? Per ricollegarlo servirà una nuova associazione.",
            "Revoca accesso", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        try
        {
            access.Revoke(device.Id);
            UpdateDevices();
            Notify("Accesso revocato.");
        }
        catch (Exception ex) { Notify($"Revoca non riuscita. {ex.Message}", true); }
    }

    private async Task OpenPairingAsync(Intent intent)
    {
        Notify("Preparazione del QR…");
        try
        {
            var ca = access.PublicCa();
            pairing = await access.BeginPairingAsync(ca, intent == Intent.Direct);
            if (access.Busy || !access.PairingActive || !IsVisible)
            {
                EndPairing();
                ShowStatus();
                return;
            }
            QrHelp.IsExpanded = false;
            UseIp.IsChecked = access.LocalAddress is null;
            UseIp.IsEnabled = access.LocalAddress is not null;
            PairFingerprint.Text = Convert.ToHexString(SHA256.HashData(ca));
            Identifier.Text = $"ID manuale  {pairing.Id}";
            PairInstructions.Text = pairing.Guided
                ? "Apri il link nel browser e segui la guida. Se installi il certificato, torna alla stessa scheda e scegli «Continua in HTTPS»."
                : intent == Intent.Direct
                    ? "Apri il link nel browser del dispositivo su cui hai già installato il certificato di questo PC."
                    : "La guida non è disponibile. Se ti serve il certificato, esportalo qui sotto e trasferiscilo via USB prima di aprire questo QR.";
            RefreshQr();
            Navigate(Page.Scan);
            Notify("Lascia aperta questa finestra. In attesa della richiesta dal dispositivo…");
            Tick(null, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            EndPairing();
            Navigate(Page.Home);
            Notify($"Impossibile preparare l’associazione. {ex.Message}", true);
        }
    }

    private void ShowPinClick(object sender, RoutedEventArgs e)
    {
        if (pairing is null || !access.PairingActive) return;
        Pin.Text = pairing.Code;
        Pin.Visibility = Visibility.Visible;
        ShowPin.Visibility = Visibility.Collapsed;
    }

    private void UseIpClick(object sender, RoutedEventArgs e) => RefreshQr();

    private void RefreshQr()
    {
        var address = (UseIp.IsChecked == true ? access.IpAddress : access.LocalAddress)
            ?? throw new InvalidOperationException("Indirizzo HTTPS non disponibile.");
        Link.Text = address;
        Pin.Text = "";
        Pin.Visibility = Visibility.Collapsed;
        ShowPin.Visibility = Visibility.Visible;
        Qr.Source = DrawQr(pairing!.QrUrl(address));
    }

    internal static void VerifyQrCode()
    {
        DrawQr("https://verbafabula.local/#pair=000000000000");
        DrawQr("http://verbafabula.local:8080/configura/00000000000000000000000000000000/#pair=000000000000");
    }

    private static BitmapSource DrawQr(string url)
    {
        using var code = QRCodeGenerator.GenerateQrCode(url, QRCodeGenerator.ECCLevel.M);
        int size = code.ModuleMatrix.Count;
        int stride = (size + 7) / 8;
        byte[] pixels = new byte[size * stride];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                if (code.ModuleMatrix[y][x]) pixels[y * stride + x / 8] |= (byte)(128 >> (x % 8));
        var app = System.Windows.Application.Current;
        var palette = new BitmapPalette([((SolidColorBrush)app.FindResource("Ink")).Color,
            ((SolidColorBrush)app.FindResource("Ground")).Color]);
        return BitmapSource.Create(size, size, 96, 96, PixelFormats.Indexed1, palette, pixels, stride);
    }

    private void PairingRequested(PairingRequest value) => Dispatcher.InvokeAsync(() =>
    {
        if (page != Page.Scan || !access.PairingActive || !IsVisible) return;
        request = value;
        DeviceName.Text = value.Name;
        Navigate(Page.Confirm);
        Notify("Verifica il nome del dispositivo prima di autorizzarlo.");
    });

    private void DecideClick(object sender, RoutedEventArgs e)
    {
        if (request is null) return;
        bool accepted = sender == Approve && access.PairingActive;
        access.Decide(request.Ticket, accepted);
        EndPairing();
        Navigate(Page.Home);
        Notify(accepted ? "Richiesta autorizzata. Attendi la conferma sul dispositivo." : "Associazione rifiutata o scaduta.");
    }

    private void EndPairing()
    {
        if (pairing is not null) access.CancelPairing();
        pairing = null;
        request = null;
        Pin.Text = Identifier.Text = DeviceName.Text = PairFingerprint.Text = Link.Text = Expiration.Text = "";
        Qr.Source = null;
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (pairing is null) UpdateDevices();
        else if (!access.PairingActive)
        {
            EndPairing();
            Navigate(Page.Home);
            Notify("Codice scaduto o troppi tentativi. Scegli «Associa con QR» per riprovare.", true);
        }
        else
        {
            var left = pairing.Expires - DateTimeOffset.UtcNow;
            Expiration.Text = $"Scade tra {left.Minutes} min {left.Seconds:00} s";
        }
    }
}
