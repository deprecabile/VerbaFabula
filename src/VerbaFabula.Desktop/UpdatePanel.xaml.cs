using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using VerbaFabula.Updates;

namespace VerbaFabula.Desktop;

public partial class UpdatePanel : UserControl
{
    private static readonly Lazy<UpdateChecker> GitHub = new(() => new UpdateChecker(UpdateChecker.CreateClient()));
    private readonly CancellationTokenSource lifetime = new();
    private BuildInfo build = BuildInfo.Current;
    private string directory = "";
    private UpdatePreferences preferences = new();
    private UpdateResult? result;
    private UpdateChecker? checker;
    private Action<Uri> openBrowser = OpenBrowser;
    private bool checking;
    private string? errorKey;

    public UpdatePanel()
    {
        InitializeComponent();
        RefreshLanguage();
    }

    internal void Start(string userDirectory)
    {
        if (build.Release is not null)
            Start(build, userDirectory, GitHub.Value, OpenBrowser);
    }

    internal void Start(BuildInfo info, string userDirectory, UpdateChecker service, Action<Uri> open)
    {
        build = info;
        directory = userDirectory;
        if (build.Release is not null)
        {
            checker = service;
            openBrowser = open;
            preferences = UpdatePreferences.Load(directory);
        }
        RefreshLanguage();
        if (build.Release is not null && preferences.Automatic) _ = CheckAsync();
    }

    internal void Stop()
    {
        Flyout.IsOpen = false;
        lifetime.Cancel();
        lifetime.Dispose();
    }

    private async Task CheckAsync()
    {
        if (checking || checker is null || build.Release is not { } installed) return;
        var token = lifetime.Token;
        checking = true;
        errorKey = null;
        RefreshLanguage();
        try
        {
            var next = await checker.CheckAsync(installed, token);
            if (next.Status == UpdateStatus.Unavailable && result?.Release is not null)
                errorKey = "desktop.updates.unavailable";
            else
                result = next;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            checking = false;
            if (!token.IsCancellationRequested) RefreshLanguage();
        }
    }

    internal void RefreshLanguage()
    {
        var release = result?.Release;
        var notify = release is not null && release.Version.ToString() != preferences.IgnoredVersion;
        var available = Loc.T("desktop.updates.available", ("version", release?.Version));
        var title = Loc.T("desktop.updates.title");
        Indicator.ToolTip = notify ? available : title;
        AutomationProperties.SetHelpText(Indicator, notify ? available : title);
        Indicator.SetResourceReference(ForegroundProperty, notify ? "Accent" : "Muted");
        Badge.Visibility = notify ? Visibility.Visible : Visibility.Collapsed;
        Installed.Text = Loc.T("desktop.updates.installed", ("version", build.Display));
        Controls.Visibility = build.Release is null ? Visibility.Collapsed : Visibility.Visible;
        Automatic.IsChecked = preferences.Automatic;
        Check.IsEnabled = !checking;
        Status.Text = checking ? Loc.T("desktop.updates.checking") : result?.Status switch
        {
            UpdateStatus.Available => available,
            UpdateStatus.Current => Loc.T("desktop.updates.current"),
            UpdateStatus.Unavailable => Loc.T("desktop.updates.unavailable"),
            _ => ""
        };
        Status.Visibility = Status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Actions.Visibility = release is not null && !checking ? Visibility.Visible : Visibility.Collapsed;
        Ignore.Visibility = notify ? Visibility.Visible : Visibility.Collapsed;
        Error.Text = errorKey is null ? "" : Loc.T(errorKey);
        Error.Visibility = errorKey is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Save(UpdatePreferences next)
    {
        if (next.TrySave(directory))
        {
            preferences = next;
            errorKey = null;
        }
        else errorKey = "desktop.updates.saveError";
        RefreshLanguage();
    }

    private void AutomaticClick(object sender, RoutedEventArgs e) =>
        Save(preferences with { Automatic = Automatic.IsChecked == true });

    private void IgnoreClick(object sender, RoutedEventArgs e)
    {
        if (result?.Release is not { } release) return;
        Save(preferences with { IgnoredVersion = release.Version.ToString() });
        if (!Ignore.IsVisible) Download.Focus();
    }

    private async void CheckClick(object sender, RoutedEventArgs e) => await CheckAsync();

    private void DownloadClick(object sender, RoutedEventArgs e) => Open(result?.Release?.Download);

    private void NotesClick(object sender, RoutedEventArgs e) => Open(result?.Release?.Notes);

    private static void OpenBrowser(Uri uri) =>
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();

    private void Open(Uri? uri)
    {
        if (uri is null) return;
        try
        {
            openBrowser(uri);
            Flyout.IsOpen = false;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            errorKey = "desktop.updates.browserError";
            RefreshLanguage();
        }
    }

    private void TogglePanel(object sender, RoutedEventArgs e) => Flyout.IsOpen = !Flyout.IsOpen;

    private void PanelOpened(object? sender, EventArgs e)
    {
        if (!Card.MoveFocus(new TraversalRequest(FocusNavigationDirection.First))) Card.Focus();
    }

    private void PanelKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        Flyout.IsOpen = false;
        Indicator.Focus();
        e.Handled = true;
    }
}
