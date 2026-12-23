using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    sealed record RunPlan(Document Doc, PrintOptions Options, SheetOrder Order, int Copies)
    {
        public bool Duplex => Options.Duplex != DuplexMode.Simplex;
        public int Sheets => Duplex ? (Order.Sides + 1) / 2 : Order.Sides;
    }
    sealed record Side(RunPlan Run, int Copy, int Index, bool Pad = false)
    {
        public int[] Pages => Pad ? Array.Empty<int>() :
            Run.Order.Pages.Skip(Index * Run.Order.PerSide).Take(Run.Order.PerSide).Where(p => p >= 0).ToArray();
    }

    RunPlan[] OutputPlan(IEnumerable<Document> files, bool copies)
    {
        return files.Where(d => d.Included).Select(d =>
        {
            var opt = Effective(d);
            if (d.InvalidRange != null || PageTotal(d, opt) <= 0)
                throw new InvalidOperationException(d.Name + " 的页码与奇偶设置没有交集或页码无效。");
            var indices = Enumerable.Range(0, d.Count).Where(i => !d.Skipped.Contains(i)).ToArray();
            var pages = d.Picture ? indices : PrintPlan.PageSequence(d.Count, null, indices, opt);
            int perSide = d.Picture ? 1 : opt.Booklet ? 2 : opt.PagesPerSheet;
            return new RunPlan(d, opt, new SheetOrder(pages, perSide), copies ? d.Copies : 1);
        }).ToArray();
    }

    static IEnumerable<Side> Sides(IEnumerable<RunPlan> jobs, bool front)
    {
        Side prior = null;
        int n = 0;
        foreach (var job in jobs)
        for (int copy = 1; copy <= job.Copies; copy++)
        {
            if (front && n % 2 != 0)
            {
                yield return prior with { Pad = true };
                n++;
            }
            for (int i = 0; i < job.Order.Sides; i++)
            {
                prior = new Side(job, copy, i);
                n++;
                yield return prior;
            }
        }
    }

    static (double Width, double Height) Dimensions(Side side)
    {
        var o = side.Run.Options;
        var d = side.Run.Doc;
        bool landscape = o.Orientation == OrientationMode.Landscape;
        if (o.Orientation == OrientationMode.Auto)
        {
            if (side.Run.Order.PerSide > 1) BatchPrinter.ComputeGrid(side.Run.Order.PerSide, out _, out _, out landscape);
            else if (d.Picture) landscape = (d.Photo == null || d.Photo.PixelWidth > d.Photo.PixelHeight) ^ (d.Angle(o) is 90 or 270);
            else if (d.File != null && d.IsPagePreview)
            {
                lock (Document.PdfGate)
                {
                    if (!PdfRaster.PageSize(d.PrintablePath, side.Run.Order.FirstPage(side.Index), out double x, out double y, d.PdfPassword))
                        throw new InvalidOperationException(d.Name + " 无法读取页面尺寸");
                    landscape = x > y;
                }
            }
        }
        return SheetSize(o.PaperDisplayName,landscape);
    }

    // Unit-independent: preview uses millimetres and PDF composition uses points.
    static (double W,double H) ScaledSize(double cw, double ch, double naturalW, double naturalH, PrintOptions opt)
    {
        if (opt.EffectiveScale == ScaleMode.StretchFill) return (cw,ch);
        double factor = Math.Min(cw/naturalW, ch/naturalH);
        if (opt.EffectiveScale == ScaleMode.None) factor = 1;
        if (opt.EffectiveScale == ScaleMode.ShrinkOnly) factor = Math.Min(1, factor);
        if (opt.EffectiveScale == ScaleMode.Custom) factor *= opt.ScalePercent / 100d;
        return (naturalW * factor,naturalH * factor);
    }

    // Render one physical side at a time. Coordinates are millimetres; no preview overlays enter the PDF.
    BitmapSource RenderSide(Side side, int dpi) => RenderFace(StandardFace(side),plain,dpi);

    (BitmapSource Bitmap,double W,double H) ReadLeaf(Document doc,int page,int dpi)
    {
        BitmapSource source;
        double naturalW, naturalH;
        if (doc.IsPagePreview && doc.File != null)
        {
            PageRaster data;
            lock (Document.PdfGate) data = PdfRaster.Rasterize(doc.PrintablePath, page, dpi, doc.PdfPassword);
            if (data == null) throw new InvalidOperationException($"{doc.Name} 第 {page+1} 页无法读取");
            source = BitmapSource.Create(data.Width, data.Height, 96, 96, PixelFormats.Bgr32, null, data.Pixels, data.Stride);
            naturalW = data.WidthPt * 25.4 / 72; naturalH = data.HeightPt * 25.4 / 72;
        }
        else if (doc.Photo != null)
        {
            source = dpi < 100 ? doc.Photo : BitmapFrame.Create(new Uri(doc.File), BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
            naturalW = doc.NaturalWidth * 25.4; naturalH = doc.NaturalHeight * 25.4;
        }
        else
        {
            var drawing = SamplePage(doc,page);
            var v = new DrawingVisual();
            using (var g = v.RenderOpen()) g.DrawImage(drawing, new Rect(0,0,594,840));
            var sample = new RenderTargetBitmap(594,840,96,96,PixelFormats.Pbgra32);
            sample.Render(v);
            source = sample;
            naturalW = 210; naturalH = 297;
        }
        return (source,naturalW,naturalH);
    }

    void Locate(Document d, int? page = null)
    {
        CloseDialog();
        if (!VisibleDocs().Contains(d)) Query.Clear();
        if (page != null) d.Page = page.Value;
        current = d;
        marked.Clear();
        RefreshAll();
        Reveal(d);
    }

    void BatchView() => ShowBatch(0);
    void ShowBatch(int start)
    {
        if (busy || ReviewPageDraft(BatchView) || !CheckRanges(docs)) return;
        try
        {
            var jobs = OutputPlan(docs, true);
            if (jobs.Length == 0) { Message("整批预览", "请先勾选需要打印的文件。"); return; }
            int total = jobs.Sum(j => j.Sheets*j.Copies);
            start = Math.Clamp(start,0,(total-1)/4*4);
            OpenDialog("整批预览", 880);
            Note($"共 {total} 张纸   ·   第 {start+1}–{Math.Min(total,start+4)} 张   ·   点击纸面定位文件，选页可排除单个原始页面。");
            NoteHiddenSelections(jobs.Select(x => x.Doc).ToList());
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            ContentStack.Children.Add(grid);
            int cursor = 0;
            foreach (var run in jobs)
            {
                int span = run.Copies * run.Sheets;
                for (int pos = Math.Max(0, start-cursor); pos < span && cursor+pos < start+4; pos++)
                {
                    int copy = 1 + pos/run.Sheets, sheet = pos%run.Sheets;
                    var d = run.Doc;
                    var card = new StackPanel();
                    var title = T($"{cursor+pos+1:D2}   {d.Name}   ·   第 {copy} 份", 13, "Ink", true);
                    title.ToolTip = title.Text;
                    card.Children.Add(title);
                    var pair = Line();
                    pair.HorizontalAlignment = Center;
                    card.Children.Add(pair);
                    for (int face = 0; face < (run.Duplex ? 2 : 1); face++)
                    {
                        var side = new Side(run, copy, sheet * (run.Duplex ? 2 : 1) + face);
                        bool pad = side.Index >= run.Order.Sides;
                        var pages = side.Pages;
                        var stack = new StackPanel();
                        stack.Children.Add(new Border { Width = 140, Height = 142, Child = pad ? null : new Image { Source = RenderSide(side, 28) } });
                        var text = T((face == 0 ? "正面" : "背面") + "  " + (pages.Length == 0 ? "留白" : string.Join(",", pages.Select(p => p+1))), 12, "Sub");
                        text.Width = 144;
                        text.TextAlignment = TextAlignment.Center;
                        text.ToolTip = text.Text;
                        stack.Children.Add(text);
                        var button = Btn(stack, () => Locate(d, pages.Length == 0 ? null : pages[0]));
                        pair.Children.Add(button);
                    }
                    var actions = Line(Btn(T("选页",12,"Blue"), () => { Locate(d); ChoosePages(); }));
                    actions.HorizontalAlignment = Center;
                    var indexes = Enumerable.Range(sheet * (run.Duplex ? 2 : 1) * run.Order.PerSide,
                        (run.Duplex ? 2 : 1)*run.Order.PerSide).Where(i => i < run.Order.Pages.Length)
                        .Select(i => run.Order.Pages[i]).Where(i => i >= 0).ToArray();
                    if (indexes.Length <= 2)
                    foreach (int page in indexes) actions.Children.Add(Btn(T($"排除第 {page+1} 页",12,"Sub"), () =>
                    {
                        SkipPages(d,new[] { page });
                        RefreshAll();
                        ShowBatch(start);
                    }, "对该文件的每一份生效"));
                    card.Children.Add(actions);
                    var box = Box(card, new Thickness(10,8,10,4), "Stripe");
                    box.Margin = new Thickness(4);
                    grid.Children.Add(box);
                }
                cursor += span;
                if (cursor >= start+4) break;
            }
            var prev = ActionButton("上一组", () => ShowBatch(start-4));
            prev.IsEnabled = start > 0;
            var next = ActionButton("下一组", () => ShowBatch(start+4));
            next.IsEnabled = start+4 < total;
            DialogFooter.Children.Add(prev);
            DialogFooter.Children.Add(next);
            DialogFooter.Children.Add(ActionButton("导出 PDF", () => ExportDialog(false)));
            Finish("打印检查", () => ReviewChecks());
        }
        catch (Exception ex) { Message("整批预览失败", ex.Message); }
    }
}
