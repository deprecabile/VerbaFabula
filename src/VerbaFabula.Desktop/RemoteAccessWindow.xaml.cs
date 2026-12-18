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
    private sealed record Device(string Id, string Name, string Detail)
    {
        public string RevokeLabel => Loc.T("remote.revoke") + " " + Name;
    }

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
        if (cancelPairing && access.Running) Notify(Loc.T("remote.pairCancel"));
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
        ServerState.Text = Busy ? Loc.T("remote.busy") : active ? Loc.T("remote.on") : Loc.T("remote.off");
        ServerState.Foreground = (Brush)FindResource(active ? "Cool" : "Muted");
        Body.IsEnabled = DismissButton.IsEnabled = Alternative.IsEnabled = !Busy;
        Options.Visibility = page == Page.Home ? Visibility.Visible : Visibility.Collapsed;
        Permission.Visibility = page == Page.Firewall ? Visibility.Visible : Visibility.Collapsed;
        Pairing.Visibility = page == Page.Scan ? Visibility.Visible : Visibility.Collapsed;
        Confirmation.Visibility = page == Page.Confirm ? Visibility.Visible : Visibility.Collapsed;
        DismissButton.Visibility = page == Page.Confirm ? Visibility.Collapsed : Visibility.Visible;
        DismissButton.Content = page switch
        {
            Page.Home => Loc.T("remote.close"),
            Page.Firewall => Loc.T("remote.cancel"),
            _ => Loc.T("remote.cancelPair")
        };
        NetworkOptions.IsEnabled = Port.IsEnabled = RefreshAdvanced.IsEnabled = !active;
        ChangeNetwork.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
        NetworkSummary.Visibility = NetworkOptions.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        Toggle.Content = active ? Loc.T("remote.stop") : Loc.T("remote.start");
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
        var devices = access.Devices.Select(d => new Device(d.Id, d.Name, d.Connected ? Loc.T("remote.connected") :
            Loc.T("remote.last", ("date", d.LastAccess.LocalDateTime)))).ToArray();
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
        Headline.Text = access.Running ? Loc.T("remote.open") :
            known ? Loc.T("remote.resume") : Loc.T("remote.play");
        Intro.Text = access.Running
            ? Loc.T("remote.openHelp")
            : known ? Loc.T("remote.resumeHelp")
            : Loc.T("remote.playHelp");
    }

    private void ShowStatus()
    {
        if (!access.Running && !Busy && Adapters.SelectedItem is null)
            Notify(Adapters.Items.Count == 0
                ? Loc.T("remote.noNetworks")
                : Loc.T("remote.select"), true);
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
        NetworkName.Text = adapter is null ? "" : Loc.T("remote.selected", ("name", adapter.NetworkName));
        EndpointHint.Text = adapter?.Label;
        bool selected = adapter is not null;
        if (!access.Running)
            Toggle.IsEnabled = Pair.IsEnabled = DirectHttps.IsEnabled = ConfigureFirewall.IsEnabled = selected;
        FirewallHint.Text = int.TryParse(Port.Text, out int port) && RemoteNetwork.ValidPort(port)
            ? Loc.T("remote.allow", ("port", RemoteServer.SetupPortFor(port)))
            : Loc.T("remote.portRange");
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
            EditPort(Loc.T("remote.portRange"));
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
            Notify(Loc.T("remote.busyPort"), true);
        }
        else EditPort(port == RemoteNetwork.DefaultPort
            ? Loc.T("remote.unavailable")
            : Loc.T("remote.otherPort", ("port", port)));
        return false;
    }

    private void AlternativeClick(object sender, RoutedEventArgs e)
    {
        Port.Text = RemoteNetwork.AlternativePort.ToString();
        Body.ScrollToTop();
        Notify(Loc.T("remote.chosen"));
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
        catch (Exception ex) { Notify(RemoteFailure.Describe(ex), true); }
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
        Notify(Loc.T("remote.checking"));
        var state = await access.CheckFirewallAsync(adapter, options.Port);
        if (state == FirewallState.Ready)
        {
            await StartAsync(launch);
            return;
        }
        pending = launch;
        PermissionReason.Text = state == FirewallState.Unknown
            ? Loc.T("remote.checkFailed", ("name", adapter.NetworkName))
            : Loc.T("remote.permissions", ("name", adapter.NetworkName));
        Navigate(Page.Firewall);
        Notify(Loc.T("remote.skipWarning"));
    }

    private async void ContinueClick(object sender, RoutedEventArgs e)
    {
        if (pending is not { } launch) return;
        await RunAsync(async () =>
        {
            if (sender == Configure)
            {
                if (!CheckLaunch(launch)) return;
                Notify(Loc.T("remote.waitWindows"));
                try { await access.ConfigureFirewallAsync(launch.Adapter, launch.Options); }
                catch (Exception ex)
                {
                    Notify(Loc.T("remote.retry", ("reason", RemoteFailure.Describe(ex))), true);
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
            Notify(Loc.T("remote.changed"), true);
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
            Notify(Loc.T("remote.saved"));
        }
        catch (Exception ex)
        {
            Awake.IsChecked = access.Preferences.KeepAwake;
            Notify(RemoteFailure.Describe(ex), true);
        }
    }

    private void ExportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = Loc.T("remote.exportTitle"),
            FileName = "VerbaFabula-CA.crt", DefaultExt = ".crt", Filter = Loc.T("remote.exportFilter")
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var ca = access.PublicCa();
            File.WriteAllBytes(dialog.FileName, ca);
            Fingerprint.Text = Convert.ToHexString(SHA256.HashData(ca));
            Certificate.Visibility = Visibility.Visible;
            Notify(Loc.T("remote.exported"));
        }
        catch (Exception ex) { Notify(Loc.T("remote.exportError", ("reason", RemoteFailure.Describe(ex))), true); }
    }

    private async void FirewallClick(object sender, RoutedEventArgs e)
    {
        await RunAsync(async () =>
        {
            RemoteAdapter? adapter = null;
            var options = access.Preferences;
            if (sender != RemoveFirewall && !TrySelection(out adapter, out options)) return;
            Notify(Loc.T("remote.waitWindows"));
            await access.ConfigureFirewallAsync(adapter, options);
            Notify(adapter is null ? Loc.T("remote.removed") :
                Loc.T("remote.configured"));
        });
    }

    private void CopyClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: TextBlock link }) return;
        try
        {
            Clipboard.SetText(link.Text);
            Notify(Loc.T("remote.copied"));
        }
        catch (Exception) { Notify(Loc.T("remote.clipboard"), true); }
    }

    private void RevokeClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Device device }) return;
        if (MessageBox.Show(this, Loc.T("remote.revokeConfirm", ("name", device.Name)),
            Loc.T("remote.revokeTitle"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        try
        {
            access.Revoke(device.Id);
            UpdateDevices();
            Notify(Loc.T("remote.revoked"));
        }
        catch (Exception ex) { Notify(Loc.T("remote.revokeError", ("reason", RemoteFailure.Describe(ex))), true); }
    }

    private async Task OpenPairingAsync(Intent intent)
    {
        Notify(Loc.T("remote.preparing"));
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
            Identifier.Text = Loc.T("remote.id", ("id", pairing.Id));
            PairInstructions.Text = pairing.Guided
                ? Loc.T("remote.instructions")
                : intent == Intent.Direct
                    ? Loc.T("remote.installed")
                    : Loc.T("remote.noGuide");
            RefreshQr();
            Navigate(Page.Scan);
            Notify(Loc.T("remote.waiting"));
            Tick(null, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            EndPairing();
            Navigate(Page.Home);
            Notify(Loc.T("remote.pairingError", ("reason", RemoteFailure.Describe(ex))), true);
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
            ?? throw new RemoteFailure("remote.noAddress");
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
        Notify(Loc.T("remote.verifyName"));
    });

    private void DecideClick(object sender, RoutedEventArgs e)
    {
        if (request is null) return;
        bool accepted = sender == Approve && access.PairingActive;
        access.Decide(request.Ticket, accepted);
        EndPairing();
        Navigate(Page.Home);
        Notify(accepted ? Loc.T("remote.authorized") : Loc.T("remote.rejected"));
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
            Notify(Loc.T("remote.expired"), true);
        }
        else
        {
            var left = pairing.Expires - DateTimeOffset.UtcNow;
            Expiration.Text = Loc.T("remote.expires", ("min", left.Minutes), ("sec", left.Seconds));
        }
    }
}
