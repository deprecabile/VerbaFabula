using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Threading;
using VerbaFabula.Application;
using VerbaFabula.Web;

namespace VerbaFabula.Desktop;

// All FlowDocument operations and NotesAutosave callbacks stay on the WPF dispatcher.
internal sealed class RemoteNotes : IRemoteNotes
{
    private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;

    public IRemoteEditor CreateEditor() => new Editor(dispatcher);

    private sealed class Editor(Dispatcher dispatcher) : IRemoteEditor
    {
        private volatile bool readOnly = true;
        public bool ReadOnly => readOnly;
        public NoteParagraph[] Document { get; private set; } = [];
        public event EventHandler? Changed;

        public Task InvokeAsync(Func<Task> action) =>
            dispatcher.CheckAccess() ? action() : dispatcher.InvokeAsync(action).Task.Unwrap();

        public void SetReadOnly(bool value) => readOnly = value;

        public NotesDecision ResolveSaveError(VerbaFabula.Core.AppMessage? details)
        {
            var dialog = new NotesSaveErrorWindow(details) { Owner = System.Windows.Application.Current.MainWindow };
            dialog.ShowDialog();
            return dialog.Retry ? NotesDecision.Retry : dialog.Discard ? NotesDecision.Discard : NotesDecision.Stay;
        }

        public void Replace(NoteParagraph[] document)
        {
            if (readOnly) throw new InvalidOperationException("Note in sola lettura.");
            Document = document;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void LoadDocument(byte[]? rtf)
        {
            if (rtf is null) { Document = []; return; }
            NotesPanel.ValidateRtf(rtf);
            using var stream = new MemoryStream(rtf, writable: false);
            var source = new FlowDocument();
            new TextRange(source.ContentStart, source.ContentEnd).Load(stream, DataFormats.Rtf);
            List<NoteParagraph> result = [];
            ReadBlocks(source.Blocks, result);
            Document = [.. result];
        }

        private static void ReadBlocks(BlockCollection blocks, List<NoteParagraph> result)
        {
            foreach (var block in blocks)
            {
                switch (block)
                {
                    case Section section:
                        ReadBlocks(section.Blocks, result);
                        break;
                    case Paragraph p:
                        result.Add(new(null, ReadRuns(p.Inlines).ToArray()));
                        break;
                    case List list:
                        var kind = list.MarkerStyle switch
                        {
                            TextMarkerStyle.Disc or TextMarkerStyle.Circle or TextMarkerStyle.Square => "bullet",
                            TextMarkerStyle.Decimal => "number",
                            _ => throw Unsupported()
                        };
                        foreach (var item in list.ListItems)
                        {
                            if (item.Blocks.Count != 1 || item.Blocks.FirstBlock is not Paragraph paragraph)
                                throw Unsupported();
                            result.Add(new(kind, ReadRuns(paragraph.Inlines).ToArray()));
                        }
                        break;
                    default:
                        throw Unsupported();
                }
            }
        }

        private static IEnumerable<NoteRun> ReadRuns(InlineCollection inlines, bool underline = false)
        {
            foreach (var inline in inlines)
            {
                bool line = underline;
                if (inline.TextDecorations is { } decorations)
                {
                    if (decorations.Any(d => d.Location != TextDecorationLocation.Underline)) throw Unsupported();
                    line |= decorations.Count != 0;
                }
                switch (inline)
                {
                    case Run run:
                        yield return new(run.Text, run.FontWeight >= FontWeights.Bold,
                            run.FontStyle == FontStyles.Italic || run.FontStyle == FontStyles.Oblique, line);
                        break;
                    case LineBreak:
                        yield return new("\n");
                        break;
                    case Span span when span is not Hyperlink:
                        foreach (var child in ReadRuns(span.Inlines, line)) yield return child;
                        break;
                    default:
                        throw Unsupported();
                }
            }
        }

        private static InvalidDataException Unsupported() =>
            new("Le note contengono elementi che richiedono l’editor del PC.");

        public byte[] CaptureDocument()
        {
            var target = new FlowDocument();
            List? list = null;
            string? kind = null;
            foreach (var block in Document)
            {
                var paragraph = new Paragraph();
                foreach (var run in block.Runs)
                {
                    // A soft break in the browser must survive WPF's RTF writer.
                    bool first = true;
                    foreach (var line in run.Text.AsSpan().EnumerateLines())
                    {
                        if (!first) paragraph.Inlines.Add(new LineBreak());
                        first = false;
                        if (line.Length == 0) continue;
                        var inline = new Run(line.ToString());
                        if (run.Bold) inline.FontWeight = FontWeights.Bold;
                        if (run.Italic) inline.FontStyle = FontStyles.Italic;
                        if (run.Underline) inline.TextDecorations = TextDecorations.Underline;
                        paragraph.Inlines.Add(inline);
                    }
                }
                if (block.List is null)
                    target.Blocks.Add(paragraph);
                else
                {
                    if (kind != block.List)
                    {
                        list = new List { MarkerStyle = block.List == "number" ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc };
                        target.Blocks.Add(list);
                    }
                    list!.ListItems.Add(new ListItem(paragraph));
                }
                kind = block.List;
            }
            if (target.Blocks.Count == 0) target.Blocks.Add(new Paragraph());
            using var stream = new MemoryStream();
            new TextRange(target.ContentStart, target.ContentEnd).Save(stream, DataFormats.Rtf);
            return stream.ToArray();
        }
    }
}
