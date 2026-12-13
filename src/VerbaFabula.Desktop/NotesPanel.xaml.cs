using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using VerbaFabula.Application;

namespace VerbaFabula.Desktop;

public partial class NotesPanel : UserControl, INotesEditor
{
    private bool loading;

    public event EventHandler? Changed;
    public event EventHandler? EditorLostFocus;

    public NotesPanel()
    {
        InitializeComponent();
        RichTextSelection.Attach(NotesEditor);
        DataObject.AddPastingHandler(NotesEditor, OnPasting);
    }

    public void SetReadOnly(bool value) => NotesEditor.IsReadOnly = value;

    Task INotesEditor.InvokeAsync(Func<Task> action) =>
        Dispatcher.CheckAccess() ? action() : Dispatcher.InvokeAsync(action).Task.Unwrap();

    NotesDecision INotesEditor.ResolveSaveError(string? details)
    {
        var dialog = new NotesSaveErrorWindow(details) { Owner = Window.GetWindow(this) };
        dialog.ShowDialog();
        return dialog.Retry ? NotesDecision.Retry : dialog.Discard ? NotesDecision.Discard : NotesDecision.Stay;
    }

    public void LoadDocument(byte[]? rtf)
    {
        var document = new FlowDocument(new Paragraph()) { PagePadding = new Thickness(0) };
        if (rtf is not null)
        {
            ValidateRtf(rtf);
            using var stream = new MemoryStream(rtf, writable: false);
            new TextRange(document.ContentStart, document.ContentEnd).Load(stream, DataFormats.Rtf);
        }

        loading = true;
        try
        {
            NotesEditor.IsUndoEnabled = false;
            NotesEditor.Document = document;
            NotesEditor.ScrollToHome();
        }
        finally
        {
            NotesEditor.IsUndoEnabled = true;
            loading = false;
        }
    }

    public byte[] CaptureDocument()
    {
        using var stream = new MemoryStream();
        var document = NotesEditor.Document;
        new TextRange(document.ContentStart, document.ContentEnd).Save(stream, DataFormats.Rtf);
        return stream.ToArray();
    }

    public void SetStatus(string text, bool error = false)
    {
        StatusText.Foreground = (Brush)FindResource(error ? "Accent" : "Muted");
        if (StatusText.Text == text)
            return;

        StatusText.Text = text;
        UIElementAutomationPeer.CreatePeerForElement(StatusText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    public void FocusEditor() => NotesEditor.Focus();

    private void OnNotesChanged(object sender, TextChangedEventArgs e)
    {
        if (!loading)
            Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnEditorLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!NotesEditor.IsKeyboardFocusWithin)
            EditorLostFocus?.Invoke(this, EventArgs.Empty);
    }

    private static void OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (!e.IsDragDrop && e.DataObject.TryGetData(DataFormats.Rtf, out string? rtf))
        {
            try
            {
                ValidateRtf(Encoding.Latin1.GetBytes(rtf));
                e.FormatToApply = DataFormats.Rtf;
                return;
            }
            catch (InvalidDataException) { /* Fall back to the plain text representation. */ }
        }
        if (!e.IsDragDrop && e.DataObject.GetDataPresent(DataFormats.UnicodeText))
            e.FormatToApply = DataFormats.UnicodeText;
        else
            e.CancelCommand();
    }

    internal static void ValidateRtf(ReadOnlySpan<byte> rtf)
    {
        if (!rtf.StartsWith("{\\rtf1"u8) || rtf.Length < 7 || char.IsAsciiLetterOrDigit((char)rtf[6]))
            throw new InvalidDataException("Il formato degli appunti non è valido.");

        // WPF can recover partial RTF. Require the complete outer group before importing it.
        int depth = 1;
        for (int index = 6; index < rtf.Length; index++)
        {
            byte current = rtf[index];
            if (current == (byte)'\\' && index + 1 < rtf.Length)
            {
                int start = ++index;
                while (index < rtf.Length && char.IsAsciiLetter((char)rtf[index]))
                    index++;

                if (index == start)
                    continue;

                ReadOnlySpan<byte> word = rtf[start..index];
                if (word.SequenceEqual("bin"u8) || word.SequenceEqual("pict"u8) || word.SequenceEqual("object"u8))
                    throw new InvalidDataException("Gli appunti contengono elementi incorporati non supportati.");

                index--;
            }
            else if (current == (byte)'{')
            {
                depth++;
            }
            else if (current == (byte)'}' && --depth == 0)
            {
                foreach (byte trailing in rtf[(index + 1)..])
                {
                    if (trailing is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
                        throw new InvalidDataException("Il formato degli appunti non è valido.");
                }

                return;
            }
        }

        throw new InvalidDataException("Il documento degli appunti è incompleto.");
    }
}
