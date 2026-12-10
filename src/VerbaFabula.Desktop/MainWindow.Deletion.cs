using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using VerbaFabula.Core;

namespace VerbaFabula.Desktop;

public partial class MainWindow
{
    private Button? deleteOrigin;
    private bool IsDeleteDialogOpen => DeleteOverlay.Visibility == Visibility.Visible;

    private static bool IsDeleteButtonSource(DependencyObject source)
    {
        for (var node = source; node is Visual and not ListBoxItem; node = VisualTreeHelper.GetParent(node))
            if (node is Button { Name: "DeleteCampaignButton" }) return true;
        return false;
    }

    private void DeleteCampaignClick(object sender, RoutedEventArgs e)
    {
        if (!MenuArea.IsEnabled || IsDeleteDialogOpen || sender is not Button { DataContext: CampaignInfo selected } button
            || !selected.Equals(SavesList.SelectedItem)) return;

        deleteOrigin = button;
        DeleteOverlay.DataContext = selected;
        DeleteOverlay.Visibility = Visibility.Visible;
        UpdateControls();
        CancelDeleteButton.Focus();
    }

    private void DeleteOverlayKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: CancelDelete(); break;
            case Key.PageDown: DeleteDetails.PageDown(); break;
            case Key.PageUp: DeleteDetails.PageUp(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void DeleteOverlayMouseDown(object sender, MouseButtonEventArgs e)
    {
        // A second click on the bin must never activate a control that just appeared underneath it.
        if (e.ClickCount > 1) e.Handled = true;
        else if (e.OriginalSource == DeleteOverlay)
        {
            e.Handled = true;
            CancelDelete();
        }
    }

    private void CancelDeleteClick(object sender, RoutedEventArgs e) => CancelDelete();

    private void CancelDelete()
    {
        DeleteOverlay.Visibility = Visibility.Collapsed;
        DeleteOverlay.DataContext = null;
        UpdateControls();
        deleteOrigin?.Focus();
        deleteOrigin = null;
    }

    private async void ConfirmDeleteClick(object sender, RoutedEventArgs e)
    {
        if (!IsDeleteDialogOpen || DeleteOverlay.DataContext is not CampaignInfo selected) return;
        CancelDelete();
        if (!selected.Equals(SavesList.SelectedItem) || deleting || activeRequest is not null || campaign is not null) return;

        deleting = true;
        UpdateControls();
        SetStatus("Eliminazione della campagna…");
        string? error = null;
        try
        {
            try { await Task.Run(() => store.DeleteCampaign(selected)); }
            catch (Exception ex)
            {
                error = $"Eliminazione non completata. {ex.Message}";
                if (ex is System.IO.IOException or UnauthorizedAccessException)
                    error += " Chiudi eventuali file aperti e premi «Aggiorna elenco».";
            }

            // A failed cleanup can still remove the entry from the catalog.
            ShowSaves(await Task.Run(store.ListCampaigns), clearSelection: true);
        }
        catch (Exception ex)
        {
            SavesList.ItemsSource = null;
            NoSaves.Visibility = Visibility.Collapsed;
            error = $"{error} Impossibile leggere le campagne salvate. {ex.Message}".TrimStart();
        }
        finally
        {
            deleting = false;
            SetStatus(error);
            UpdateControls();
            if (closeWhenFinished && error is null) Close();
            closeWhenFinished = false;
        }
    }
}
