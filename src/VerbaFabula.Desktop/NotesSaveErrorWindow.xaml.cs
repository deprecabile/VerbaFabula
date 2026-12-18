using System.Windows;
using VerbaFabula.Core;

namespace VerbaFabula.Desktop;

public partial class NotesSaveErrorWindow : Window
{
    public bool Retry { get; private set; }
    public bool Discard { get; private set; }

    public NotesSaveErrorWindow(AppMessage? details)
    {
        InitializeComponent();
        Details.Text = Loc.Text(details);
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
        if (MessageBox.Show(this, Loc.T("desktop.notes.discardConfirm"),
            Loc.T("desktop.notes.discardTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            != MessageBoxResult.Yes) return;
        Discard = true;
        Close();
    }
}
