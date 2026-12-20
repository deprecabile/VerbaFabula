using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using VerbaFabula.Desktop;
using VerbaFabula.Updates;

internal static class UpdatePanelChecks
{
    internal static async Task RunAsync(string temp)
    {
        var directory = Path.Combine(temp, "updates");
        var handler = new GitHubStub();
        using var client = new HttpClient(handler);
        var checker = new UpdateChecker(client);
        var build = new BuildInfo(new Version(0, 1, 4), "0.1.4");
        var links = new List<Uri>();
        var dev = new UpdatePanel();
        dev.Start(new BuildInfo(null, "DEV"), directory, checker, links.Add);
        if (handler.Calls != 0 || dev.Controls.Visibility != Visibility.Collapsed || !dev.Installed.Text.Contains("DEV"))
            throw new InvalidOperationException("La build DEV deve mostrare solo la versione.");
        dev.Stop();

        var panel = new UpdatePanel();
        panel.Start(build, directory, checker, links.Add);
        Click(panel.Check);
        if (handler.Calls != 1 || panel.Check.IsEnabled)
            throw new InvalidOperationException("Controllo duplicato o bloccante all’avvio.");
        await FinishAsync(panel, handler, "0.1.5");
        AssertAvailable(panel, true);
        Click(panel.Check);
        handler.Fail();
        await WaitForCheckAsync(panel);
        AssertAvailable(panel, true);
        if (panel.Error.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Errore di rete manuale non segnalato.");
        Click(panel.Ignore);
        AssertAvailable(panel, false);
        panel.Stop();

        panel = new UpdatePanel();
        panel.Start(build, directory, checker, links.Add);
        await FinishAsync(panel, handler, "0.1.5");
        AssertAvailable(panel, false);
        Click(panel.Download);
        Click(panel.Notes);
        if (links.Count != 2 || links[0].AbsolutePath != "/deprecabile/VerbaFabula/releases/download/0.1.5/verba_fabula.zip"
            || links[1].AbsolutePath != "/deprecabile/VerbaFabula/releases/tag/0.1.5")
            throw new InvalidOperationException("Collegamenti della versione ignorata errati.");
        Click(panel.Check);
        await FinishAsync(panel, handler, "0.1.6");
        AssertAvailable(panel, true);
        panel.Automatic.IsChecked = false;
        Click(panel.Automatic);
        panel.Stop();

        panel = new UpdatePanel();
        panel.Start(build, directory, checker, links.Add);
        if (handler.Calls != 4 || panel.Automatic.IsChecked != false)
            throw new InvalidOperationException("Controllo automatico non disattivato.");
        Click(panel.Check);
        panel.Stop();
        if (handler.Calls != 5 || !handler.LastToken.IsCancellationRequested)
            throw new InvalidOperationException("Controllo manuale non annullato alla chiusura.");
        Console.WriteLine("OK aggiornamenti WPF, DEV, controllo singolo, preferenze, browser simulato e annullamento.");
    }

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    internal static async Task CheckPopupAsync(UpdatePanel panel)
    {
        panel.Card.Opacity = 0;
        Click(panel.Indicator);
        await Dispatcher.Yield(DispatcherPriority.Background);
        if (!panel.Flyout.IsOpen || !panel.Card.IsVisible)
            throw new InvalidOperationException("Pannello aggiornamenti non aperto.");
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(panel.Card),
            Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        panel.Card.RaiseEvent(key);
        if (!key.Handled || panel.Flyout.IsOpen)
            throw new InvalidOperationException("Esc non chiude il pannello aggiornamenti.");
        panel.Card.Opacity = 1;
    }

    private static async Task FinishAsync(UpdatePanel panel, GitHubStub handler, string tag)
    {
        handler.Complete(tag);
        await WaitForCheckAsync(panel);
        if (!panel.Status.Text.Contains(tag, StringComparison.Ordinal))
            throw new InvalidOperationException($"Versione assente nel pannello ({tag}).");
    }

    private static async Task WaitForCheckAsync(UpdatePanel panel)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!panel.Check.IsEnabled) await Task.Delay(1, timeout.Token);
        await Dispatcher.Yield(DispatcherPriority.Background);
    }

    private static void AssertAvailable(UpdatePanel panel, bool notify)
    {
        if (panel.Actions.Visibility != Visibility.Visible ||
            (panel.Badge.Visibility == Visibility.Visible) != notify ||
            (panel.Ignore.Visibility == Visibility.Visible) != notify ||
            !Equals(panel.Indicator.Foreground, panel.FindResource(notify ? "Accent" : "Muted")))
            throw new InvalidOperationException("Stato dell’avviso di aggiornamento errato.");
    }

    private sealed class GitHubStub : HttpMessageHandler
    {
        private TaskCompletionSource<HttpResponseMessage> response = null!;
        internal int Calls { get; private set; }
        internal CancellationToken LastToken { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            LastToken = token;
            response = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return response.Task.WaitAsync(token);
        }

        internal void Fail() => response.SetException(new HttpRequestException());

        internal void Complete(string tag) => response.SetResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""
                {"tag_name":"{{tag}}","draft":false,"prerelease":false,
                 "assets":[{"name":"verba_fabula.zip","state":"uploaded"}]}
                """)
        });
    }
}
