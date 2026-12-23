using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    // The pager and the sheet renderer share the exact same page order as the print job.
    sealed record SheetOrder(int[] Pages, int PerSide)
    {
        public int Sides => (Pages.Length + PerSide - 1) / PerSide;
        public int SideFor(int page) => Math.Max(0, Array.IndexOf(Pages, page)) / PerSide;
        public int FirstPage(int side) => Pages.Skip(side * PerSide).Take(PerSide).FirstOrDefault(p => p >= 0, -1);
    }

    SheetOrder OrderFor(Document doc)
    {
        if (doc == null || doc.Picture || !doc.Included) return null;
        var opt = Effective(doc);
        int count = opt.Booklet ? 2 : opt.PagesPerSheet;
        if (count <= 1) return null;
        var indices = Enumerable.Range(0, doc.Count).Where(i => !doc.Skipped.Contains(i)).ToArray();
        var pages = PrintPlan.PageSequence(doc.Count, null, indices, opt);
        return pages.Length == 0 ? null : new SheetOrder(pages, count);
    }

    FrameworkElement PrintPreview(Document doc) => PrintPreview(doc, OrderFor(doc), null);

    FrameworkElement PrintPreview(Document doc, SheetOrder plan, int? side)
    {
        if (plan == null) return PageVisual(doc, doc.Page, false);
        var order = plan.Pages;
        int count = plan.PerSide;
        int first = (side ?? plan.SideFor(doc.Page)) * count;
        BatchPrinter.ComputeGrid(count, out int cols, out int rows, out _);
        var horizontal = Landscape(doc);
        double width = horizontal ? 840 : 840 * Ratio;
        double height = horizontal ? 840 * Ratio : 840;
        var sheet = new System.Windows.Controls.Primitives.UniformGrid
        {
            Rows = rows, Columns = cols, Width = width, Height = height, Background = System.Windows.Media.Brushes.White
        };
        for (int i = first; i < first + count; i++)
        {
            var tile = new Border { Padding = new Thickness(5) };
            if (i < order.Length && order[i] >= 0)
                tile.Child = PageVisual(doc, order[i], false, width / cols - 10, height / rows - 10);
            sheet.Children.Add(tile);
        }
        sheet.ToolTip = $"第 {first / count + 1} 面  ·  " +
            string.Join(" / ", order.Skip(first).Take(count).Select(index => index < 0 ? "空白" : $"第 {index + 1} 页"));
        return sheet;
    }
}
