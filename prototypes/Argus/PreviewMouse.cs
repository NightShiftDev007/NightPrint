using System;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    Document viewportDocument;
    Vector pageOffset;
    Point? dragPointer;

    void SetUpPreviewMouse()
    {
        Pan.PreviewMouseWheel += (_, e) =>
        {
            if (current == null || e.Delta == 0) return;
            ZoomWheel(e.Delta, e.GetPosition(Pan));
            e.Handled = true;
        };
        Pan.MouseLeftButtonDown += (_, e) =>
        {
            if (current == null) return;
            Pan.Focus();
            e.Handled = true;
            if (e.ClickCount == 2)
            {
                SetZoom(0);
                return;
            }
            if (!Pan.CaptureMouse()) return;
            dragPointer = e.GetPosition(Pan);
            Pan.Cursor = Cursors.SizeAll;
        };
        Pan.MouseMove += (_, e) =>
        {
            if (dragPointer == null) return;
            if (e.LeftButton != MouseButtonState.Pressed) { EndPan(); return; }
            DragPage(e.GetPosition(Pan));
            e.Handled = true;
        };
        Pan.MouseLeftButtonUp += (_, e) =>
        {
            if (dragPointer == null) return;
            DragPage(e.GetPosition(Pan));
            EndPan();
            e.Handled = true;
        };
        Pan.LostMouseCapture += (_, _) => EndPan();
        Pan.IsVisibleChanged += (_, _) => { if (!Pan.IsVisible) EndPan(); };
        Deactivated += (_, _) => EndPan();
        PanX.Scroll += (_, e) => PositionPage(new Vector(-e.NewValue, pageOffset.Y));
        PanY.Scroll += (_, e) => PositionPage(new Vector(pageOffset.X, -e.NewValue));
    }

    void ResetPreviewMouse()
    {
        EndPan();
        if (viewportDocument != current)
        {
            viewportDocument = current;
            pageOffset = default;
            zoom = 0;
        }
        if (current == null) PanX.Visibility = PanY.Visibility = Visibility.Collapsed;
    }

    void EndPan()
    {
        dragPointer = null;
        if (Pan.IsMouseCaptured) Pan.ReleaseMouseCapture();
        Pan.Cursor = current == null ? Cursors.Arrow : Cursors.Hand;
    }

    void DragPage(Point pointer)
    {
        if (dragPointer is not Point last) return;
        PositionPage(pageOffset + (pointer - last));
        dragPointer = pointer;
    }

    // The paper centre is relative to the viewport centre. Dragging only moves
    // the existing visual, never re-rasterizes a PDF or changes print settings.
    void PositionPage(Vector offset)
    {
        double width = Viewport.ActualWidth, height = Viewport.ActualHeight;
        if (current == null || width <= 0 || height <= 0 || !double.IsFinite(Paper.Width)) return;
        double x = PositionAxis(PanX, width, Paper.Width, offset.X);
        double y = PositionAxis(PanY, height, Paper.Height, offset.Y);
        pageOffset = new Vector(x, y);
        PagePosition.X = (width - Paper.Width) / 2 + x;
        PagePosition.Y = (height - Paper.Height) / 2 + y;
    }

    static double PositionAxis(ScrollBar bar, double viewport, double page, double offset)
    {
        // Even at the extremes keep at least half of the smaller span visible.
        double limit = Math.Max(viewport, page) / 2;
        offset = Math.Clamp(offset, -limit, limit);
        bar.Visibility = page > viewport ? Visibility.Visible : Visibility.Collapsed;
        bar.Minimum = -limit;
        bar.Maximum = limit;
        bar.ViewportSize = viewport;
        bar.LargeChange = viewport * .85;
        bar.Value = -offset;
        return offset;
    }

    double PreviewPercent => Math.Min(Paper.Width, Paper.Height) * 25.4 / 96 * 100 /
        PaperShortSide(Effective(current));

    void ZoomStep(int steps)
    {
        double actual = PreviewPercent;
        // Compact previews can fit below the first toolbar stop (25%).
        SetZoom(steps < 0 && actual <= 25.01 ? actual / 1.2 : PreviewWindow.NextZoom(actual, steps));
    }

    void ZoomWheel(int delta, Point pointer)
    {
        if (current == null || delta == 0) return;
        // Proportional deltas also work on high-resolution wheels and touchpads.
        SetZoom(PreviewPercent * Math.Pow(1.2, delta / 120d), pointer);
    }

    void SetZoom(double value, Point? anchor = null)
    {
        if (current == null || !double.IsFinite(value) || !double.IsFinite(Paper.Width) || Paper.Width <= 0) return;
        EndPan();
        if (value == 0)
        {
            zoom = 0;
            Fit();
            return;
        }
        double old = PreviewPercent;
        zoom = Math.Clamp(value, 5, 400);
        double factor = zoom / old;
        var center = new Point(Viewport.ActualWidth / 2, Viewport.ActualHeight / 2);
        Vector pivot = (anchor ?? center) - center;
        Paper.Width *= factor;
        Paper.Height *= factor;
        percent.Text = $"{zoom:0}%";
        PositionPage(pivot + (pageOffset - pivot) * factor);
    }
}
