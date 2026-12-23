using System;
using System.Drawing.Printing;
using System.Linq;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    static readonly PaperKind[] kinds = { PaperKind.A4, PaperKind.A3, PaperKind.A5, PaperKind.Letter, PaperKind.B5, PaperKind.Legal };
    PrintOptions advanced = new();
    bool shortEdge, autoOrientation;

    PrintOptions CurrentOptions()
    {
        var result = advanced.Clone();
        result.PaperDisplayName = sizes[paper];
        result.Paper = kinds[paper];
        result.Duplex = !duplex ? DuplexMode.Simplex : shortEdge ? DuplexMode.ShortEdge : DuplexMode.LongEdge;
        result.Color = color ? ColorMode.Color : ColorMode.BlackWhite;
        result.Orientation = autoOrientation ? OrientationMode.Auto : wide ? OrientationMode.Landscape : OrientationMode.Portrait;
        return result;
    }

    void SetOptions(PrintOptions options)
    {
        advanced = options.Clone();
        paper = Math.Max(0, Array.IndexOf(kinds, options.Paper));
        duplex = options.Duplex != DuplexMode.Simplex;
        shortEdge = options.Duplex == DuplexMode.ShortEdge;
        color = options.Color == ColorMode.Color;
        autoOrientation = options.Orientation == OrientationMode.Auto;
        wide = options.Orientation == OrientationMode.Landscape;
    }

    PrintOptions Effective(Document doc) => EffectiveOptions.Resolve(CurrentOptions(), doc?.Overrides);
    static int PageTotal(Document doc, PrintOptions opt)
    {
        if (doc.Picture || opt.Booklet || opt.PageParity == PageParityMode.All) return doc.Selected;
        int bit = opt.PageParity == PageParityMode.Odd ? 0 : 1;
        return (doc.Count + 1 - bit) / 2 - doc.Skipped.Count(i => i % 2 == bit);
    }

    int PrintedPages(Document doc) => doc.Included && doc.InvalidRange == null ? PageTotal(doc, Effective(doc)) * doc.Copies : 0;
    int PaperCount(Document doc)
    {
        if (!doc.Included || doc.InvalidRange != null) return 0;
        var options = Effective(doc);
        int sides = doc.Picture ? 1 : PrintPlan.OutputPageCount(PageTotal(doc, options), options);
        return (options.Duplex == DuplexMode.Simplex ? sides : (sides + 1) / 2) * doc.Copies;
    }
}
