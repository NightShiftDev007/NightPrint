using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BatchPrintCN;

namespace NightPrint;

internal sealed partial class Document
{
    // PDFium is process-global. Only file conversion runs in parallel, in isolated workers.
    internal static readonly object PdfGate = new();
    internal static readonly SemaphoreSlim FastSlots = new(2);
    internal static readonly SemaphoreSlim OfficeSlot = new(1);

    internal sealed record Layout(string Path, string Engine, string[] Names, int Fit, int Pages,
        bool Wide, string[] Visible, BitmapSource Thumbnail, byte[] Sample, int WorkbookSheetCount)
    {
        public bool Quick => Engine.StartsWith("MiniPdf", StringComparison.OrdinalIgnoreCase);
        public string Key => LayoutKey(Names, Fit, Quick);
        public bool SameFirstPage(Layout other) => other != null && Pages == other.Pages &&
            Thumbnail != null && Thumbnail.PixelWidth == other.Thumbnail?.PixelWidth &&
            Sample != null && other.Sample != null && Sample.SequenceEqual(other.Sample);
    }

    public Layout ActiveLayout { get; private set; }
    readonly Dictionary<string, Layout> layouts = new();
    readonly Dictionary<string, Task<Layout>> running = new();
    readonly object cacheLock = new();
    bool released;
    string previewGroup;
    bool Wanted(string[] names) => previewGroup == null || previewGroup == LayoutKey(names, 0, true) ||
        (ActiveLayout != null && LayoutKey(ActiveLayout.Names, 0, true) == LayoutKey(names, 0, true));

    static string LayoutKey(string[] names, int fit, bool quick) =>
        (quick ? "Q" : "N") + fit + ":" + (names == null ? "" : string.Join("\0", names));

    public Layout Cached(string[] names, int fit, bool quick)
    {
        lock (cacheLock)
        {
            string key = LayoutKey(names, fit, quick);
            if (!layouts.TryGetValue(key, out var value)) return null;
            if (System.IO.File.Exists(value.Path)) return value;
            layouts.Remove(key);
            return null;
        }
    }

    public Task<Layout> RequestLayout(string[] names, int fit, bool quick)
    {
        RequireUnchanged();
        string key = LayoutKey(names, fit, quick);
        lock (cacheLock)
        {
            if (released) throw new ObjectDisposedException(Name);
            if (Cached(names, fit, quick) is Layout ready) return Task.FromResult(ready);
            if (running.TryGetValue(key, out var pending)) return pending;
            // Always start outside the calling stack, including native WPS automation.
            return running[key] = Task.Run(async () =>
            {
                var slots = quick ? FastSlots : OfficeSlot;
                await slots.WaitAsync().ConfigureAwait(false);
                try
                {
                    lock (cacheLock)
                    {
                        if (released) throw new ObjectDisposedException(Name);
                        if (!Wanted(names)) throw new OperationCanceledException();
                    }
                    var layout = BuildLayout(names, fit, quick ? "minipdf" : "com");
                    lock (cacheLock)
                    {
                        if (released || !Wanted(names))
                        {
                            DeleteTemp(layout.Path);
                            throw new OperationCanceledException();
                        }
                        layouts[key] = layout;
                        return layout;
                    }
                }
                finally
                {
                    slots.Release();
                    lock (cacheLock) running.Remove(key);
                }
            });
        }
    }

    public void TrimLayouts(string[] keep)
    {
        lock (cacheLock)
        {
            previewGroup = LayoutKey(keep, 0, true);
            foreach (var pair in layouts.ToArray())
            {
                var old = pair.Value;
                if (Wanted(old.Names) || Pinned.Contains(old)) continue;
                layouts.Remove(pair.Key);
                DeleteTemp(old.Path);
            }
        }
    }

    static Layout ReadLayout(string path, string engine, string[] names, int fit, string[] visible, bool excel, int sheetCount)
    {
        lock (PdfGate)
        {
            int pages = PdfRaster.PageCount(path);
            if (pages <= 0) throw new InvalidDataException("转换后的 PDF 无有效页面。");
            bool wide = PdfRaster.PageSize(path, 0, out double w, out double h) && w > h;
            var raster = excel ? PdfRaster.Rasterize(path, 0, 17) : null;
            BitmapSource thumb = null;
            if (raster != null)
            {
                thumb = BitmapSource.Create(raster.Width, raster.Height, 96, 96, PixelFormats.Bgr32, null, raster.Pixels, raster.Stride);
                thumb.Freeze();
            }
            return new Layout(path, engine, names, fit, pages, wide, visible, thumb, raster?.Pixels, sheetCount);
        }
    }

    public void ApplyLayout(Layout next)
    {
        RequireUnchanged();
        if (next == ActiveLayout) return;
        lock (cacheLock)
        {
            if (released || !System.IO.File.Exists(next.Path)) throw new IOException("预览已失效，请重新排版。");
            ActiveLayout = layouts[next.Key] = next;
        }
        SetLayoutFields(next);
    }

    void SetLayoutFields(Layout next)
    {
        Converted = next.Path;
        Engine = next.Engine;
        SelectedSheets = next.Names;
        Fit = next.Fit;
        if (next.Visible?.Length > 0) Sheets = next.Visible;
        if (next.WorkbookSheetCount > 0) WorkbookSheetCount = next.WorkbookSheetCount;
        Count = next.Pages;
        Page = 0;
        SourceWide = next.Wide;
        Skipped = new();
        InvalidRange = State = Error = null;
        SourceLayout = null;
        Scan = null;
    }

    // This view borrows the cache entry. Only ApplyLayout changes the job and its page range.
    public Document PreviewLayout(Layout next)
    {
        var view = new Document(Name, next.Pages, Copies, Sheets)
        {
            File = File, Rotation = Rotation, Overrides = Overrides, Enabled = Enabled
        };
        view.SetLayoutFields(next);
        return view;
    }
}
