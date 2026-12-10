using System.Windows;

namespace VerbaFabula.Desktop;

public partial class NotesSaveErrorWindow : Window
{
    public bool Retry { get; private set; }
    public bool Discard { get; private set; }

    public NotesSaveErrorWindow(string? details)
    {
        InitializeComponent();
        Details.Text = details;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        NativeTitleBar.Apply(this);
    }

    private void RetryClick(object sender, RoutedEventArgs e)
    {
        Retry = true;
        Close();
    }

    private void DiscardClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Vuoi perdere tutte le modifiche alle note dall’ultimo salvataggio?",
            "Scartare le modifiche?", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            != MessageBoxResult.Yes) return;
        Discard = true;
        Close();
    }
}
