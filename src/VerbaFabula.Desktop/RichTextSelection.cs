using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace VerbaFabula.Desktop;

// RichTextBox paints its selection over the document, ignoring SelectionTextBrush.
// Let WPF clip a second drawing of the visible glyphs to the native selection shape.
// Never change the document, undo history, clipboard contents or saved RTF.
internal static class RichTextSelection
{
    internal static void Attach(RichTextBox box)
    {
        bool pending = false;
        box.SelectionChanged += (_, _) =>
        {
            if (box.Selection.IsEmpty)
                Reset();
            else if (box.SelectionBrush is not DrawingBrush)
                Refresh();
        };
        box.Loaded += (_, _) => Refresh();
        box.Unloaded += (_, _) => Reset();
        box.SizeChanged += (_, _) => Refresh();
        box.TextChanged += (_, _) =>
        {
            // Replacing a FlowDocument can leave an empty selection without a SelectionChanged event.
            Reset();
            Refresh();
        };
        box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => Refresh()));

        void Reset()
        {
            if (box.SelectionBrush is DrawingBrush)
                box.SelectionBrush = (Brush)box.FindResource("RichTextSelection");
        }

        void Refresh()
        {
            if (pending || !box.IsLoaded || box.Selection.IsEmpty) return;
            // A drag only changes the clip. Rebuild once after layout if the text itself moved.
            pending = true;
            box.Dispatcher.InvokeAsync(() =>
            {
                pending = false;
                if (!box.IsLoaded || box.Selection.IsEmpty) return;
                if (box.Template?.FindName("PART_ContentHost", box) is ScrollViewer { Content: FrameworkElement view }
                    && view.ActualWidth > 0 && view.ActualHeight > 0)
                    box.SelectionBrush = CreateBrush(box, view);
                else
                    Reset();
            }, DispatcherPriority.Loaded);
        }
    }

    private static DrawingBrush CreateBrush(RichTextBox box, FrameworkElement view)
    {
        var bounds = new Rect(view.RenderSize);
        var ink = (Brush)box.FindResource("TextSelectionInk");
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            context.DrawRectangle((Brush)box.FindResource("TextSelection"), null, bounds);
            DrawVisibleText(view, view, bounds, context, ink);
        }
        return new DrawingBrush(drawing)
        {
            ViewboxUnits = BrushMappingMode.Absolute,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = bounds,
            Viewport = bounds
        };
    }

    private static void DrawVisibleText(Visual visual, Visual view, Rect bounds, DrawingContext context, Brush ink)
    {
        var transform = visual.TransformToAncestor(view);
        if (!transform.TransformBounds(VisualTreeHelper.GetDescendantBounds(visual)).IntersectsWith(bounds)) return;
        if (VisualTreeHelper.GetDrawing(visual) is { } drawing && transform is Transform position)
        {
            context.PushTransform(position);
            DrawGlyphs(drawing, context, ink);
            context.Pop();
        }
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
            if (VisualTreeHelper.GetChild(visual, i) is Visual child)
                DrawVisibleText(child, view, bounds, context, ink);
    }

    private static void DrawGlyphs(Drawing drawing, DrawingContext context, Brush ink)
    {
        if (drawing is GlyphRunDrawing run)
            context.DrawGlyphRun(ink, run.GlyphRun);
        else if (drawing is DrawingGroup group)
        {
            context.PushTransform(group.Transform);
            foreach (var child in group.Children)
                DrawGlyphs(child, context, ink);
            context.Pop();
        }
    }
}
