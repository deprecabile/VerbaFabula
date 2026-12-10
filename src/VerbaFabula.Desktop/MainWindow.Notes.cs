using System.Windows;
using VerbaFabula.Core;

namespace VerbaFabula.Desktop;

public partial class MainWindow
{
    private NotesAutosave? notesAutosave;
    private bool leavingCampaign;

    private bool CanFocusChat(ChatPanel panel) =>
        !closeWhenFinished && !leavingCampaign && panel.IsVisible && !NotesTab.IsSelected;

    private async Task OpenNotesAsync(string path, CancellationToken ct)
    {
        SideTabs.SelectedIndex = 0;
        Notes.IsEnabled = true;
        try
        {
            var content = await store.LoadNotesAsync(path, ct);
            ct.ThrowIfCancellationRequested();
            Notes.LoadDocument(content);
            SetNotesStatus(content is null ? "Note personali · Escluse dalle richieste IA" : "Note salvate", false);
            notesAutosave = new NotesAutosave(Notes.CaptureDocument, bytes => store.SaveNotesAsync(path, bytes), SetNotesStatus);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Never attach autosave to a blank document after an unsuccessful import.
            Notes.LoadDocument(null);
            Notes.IsEnabled = false;
            SetNotesStatus($"Impossibile aprire note.rtf. Il file è rimasto intatto. {ex.Message}", true);
        }
    }

    private void SetNotesStatus(string text, bool error)
    {
        NotesTab.Header = error ? "Note ⚠" : "Note";
        Notes.SetStatus(text, error);
    }

    private async void SavePendingNotes(object? sender, EventArgs e)
    {
        if (!leavingCampaign && notesAutosave is { HasPendingChanges: true } pending)
            await pending.FlushAsync();
    }

    private async Task LeaveCampaignAsync()
    {
        if (leavingCampaign || activeRequest is not null) return;
        leavingCampaign = true;
        SessionArea.IsEnabled = GameNav.IsEnabled = false;
        UpdateControls();
        // Let WPF finish its Closing event before a successful flush can call Close again.
        await Task.Yield();
        bool stay = false;
        try
        {
            if (notesAutosave is { } pending)
            {
                while (!await pending.FlushAsync(retryOnError: false))
                {
                    var dialog = new NotesSaveErrorWindow(pending.LastError?.Message) { Owner = this };
                    dialog.ShowDialog();
                    if (dialog.Discard) break;
                    if (dialog.Retry) continue;
                    stay = true;
                    closeWhenFinished = false;
                    pending.ScheduleRetry();
                    break;
                }
            }
        }
        finally
        {
            leavingCampaign = false;
            SessionArea.IsEnabled = GameNav.IsEnabled = true;
            UpdateControls();
        }

        if (stay)
        {
            SelectPage(showJournal: false);
            NotesTab.IsSelected = true;
            Notes.UpdateLayout();
            Notes.FocusEditor();
        }
        else if (closeWhenFinished)
        {
            ReleaseSession();
            Close();
        }
        else OpenMenu();
    }
}
