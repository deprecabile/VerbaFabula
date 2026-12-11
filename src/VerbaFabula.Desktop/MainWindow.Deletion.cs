using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using VerbaFabula.Application;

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
        if (!MenuArea.IsEnabled || IsDeleteDialogOpen || sender is not Button { DataContext: CampaignEntry selected } button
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
        if (!IsDeleteDialogOpen || DeleteOverlay.DataContext is not CampaignEntry selected) return;
        CancelDelete();
        if (selected.Equals(SavesList.SelectedItem)) await session.DeleteCampaignAsync(selected.Selection);
    }
}
