using System;
using System.Drawing.Printing;
using System.Linq;
using System.Windows;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    static bool FitsPrintableArea(PrintOptions options) =>
        options.EffectiveScale is ScaleMode.FitPage or ScaleMode.ShrinkOnly or ScaleMode.StretchFill;

    // GDI reports hundredths of an inch. Some drivers return portrait metrics
    // for landscape as well. In that case use the larger margin of each pair
    // so either rotation is safe, including for asymmetric feed margins.
    static Rect? PrintableBounds(System.Drawing.RectangleF area, double width, double height)
    {
        double x = area.X * .254, y = area.Y * .254, w = area.Width * .254, h = area.Height * .254;
        if (!double.IsFinite(x+y+w+h) || w <= 0 || h <= 0) return null;
        if ((w > h) != (width > height) && (w > width + 1 || h > height + 1))
        {
            double horizontal = Math.Max(y, width - y - h);
            double vertical = Math.Max(x, height - x - w);
            if (w > height + 1 || h > width + 1 || 2*horizontal >= width || 2*vertical >= height) return null;
            x = horizontal; y = vertical;
            w = width - 2*x; h = height - 2*y;
        }
        var bounds = Rect.Intersect(new Rect(0,0,width,height), new Rect(x,y,w,h));
        return bounds.Width > 0 && bounds.Height > 0 ? bounds : null;
    }

    static Rect? DeviceBounds(string name, PrintOptions options, double width, double height)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        try
        {
            var printer = new PrinterSettings { PrinterName = name };
            var page = printer.DefaultPageSettings;
            page.PaperSize = printer.PaperSizes.Cast<PaperSize>().First(p => p.Kind == options.Paper);
            if (!string.IsNullOrWhiteSpace(options.PaperSourceName))
                page.PaperSource = printer.PaperSources.Cast<PaperSource>().First(p => p.SourceName == options.PaperSourceName);
            page.Landscape = width > height;
            page.Color = options.Color == ColorMode.Color;
            return PrintableBounds(page.PrintableArea,width,height);
        }
        catch (Exception) { return null; }
    }

    // Only the normal queue uses automatic device margins. Tool layouts have
    // explicit millimetre positions, and direct PDF exports have no printer.
    static void FitQueueFace(Face face, Rect area, double dx, double dy)
    {
        if (!FitsPrintableArea(face.Options)) return;
        area.Inflate(-Math.Abs(dx), -Math.Abs(dy));
        if (area.IsEmpty || area.Width <= 0 || area.Height <= 0)
            throw new InvalidOperationException("校准偏移超出可打印区域，请检查打印机校准。");
        for (int i = 0; i < face.Cells.Count; i++)
        {
            var cell = face.Cells[i];
            var b = cell.Bounds;
            double sx = area.Width/face.Width, sy = area.Height/face.Height;
            face.Cells[i] = cell with { Bounds = new Rect(area.X + sx*b.X, area.Y + sy*b.Y, sx*b.Width, sy*b.Height) };
        }
    }

    // Project the visible ink into the actual page slot. A source-page edge
    // alone says nothing about clipping after scaling, rotation or imposition.
    static bool InkOutside(PageRaster image, Rect cell, Rect printable, PrintOptions options, int angle)
    {
        int w = image.Width, h = image.Height;
        int left = w, top = h, right = 0, bottom = 0;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int p = y*image.Stride + x*4;
            if (image.Pixels[p] >= 245 && image.Pixels[p+1] >= 245 && image.Pixels[p+2] >= 245) continue;
            left = Math.Min(left,x); top = Math.Min(top,y);
            right = Math.Max(right,x+1); bottom = Math.Max(bottom,y+1);
        }
        if (right <= left || bottom <= top) return false;
        double l = (double)left/w, t = (double)top/h, r = (double)right/w, b = (double)bottom/h;
        double nw = image.WidthPt * 25.4 / 72, nh = image.HeightPt * 25.4 / 72;
        if (angle is 90 or 270) (nw,nh) = (nh,nw);
        (l,t,r,b) = angle switch
        {
            90 => (1-b,l,1-t,r), 180 => (1-r,1-b,1-l,1-t), 270 => (t,1-r,b,1-l), _ => (l,t,r,b)
        };
        var target = TargetRect(plain,cell,nw,nh,options,0,0);
        var visible = Rect.Intersect(cell,printable);
        if (visible.IsEmpty) return true;
        visible.Inflate(OverflowScan.ToleranceMm,OverflowScan.ToleranceMm);
        return !visible.Contains(new Rect(target.Left + l*target.Width, target.Top + t*target.Height,
            (r-l)*target.Width, (b-t)*target.Height));
    }
}
