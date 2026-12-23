using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BatchPrintCN;
using Tesseract;

namespace NightPrint;

// The recognizer and its results are scoped to one preview request or export.
// Never write page images, passwords or extracted text into the queue journal.
internal sealed class OfflineOcr : IDisposable
{
    internal record Line(string Text, double Left, double Top, double Width, double Height);
    internal record Result(string Text, List<Line> Lines, bool Existing);

    internal static string DataFolder => Path.Combine(AppContext.BaseDirectory, "tessdata");
    readonly CancellationToken cancel;
    TesseractEngine engine;
    public OfflineOcr(CancellationToken cancel) => this.cancel = cancel;

    public void Dispose() => engine?.Dispose();

    static TesseractEngine Start(string language)
    {
        foreach (var name in language.Split('+'))
            if (!File.Exists(Path.Combine(DataFolder,name+".traineddata")))
                throw new FileNotFoundException("缺少本地识别模型，请检查程序目录中的 tessdata 文件夹。");
        try
        {
            return new TesseractEngine(DataFolder,language,EngineMode.LstmOnly);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("无法初始化本地 OCR，请检查 x64 引擎、VC++ 运行库及 tessdata 模型文件。",ex);
        }
    }

    public Result Read(Document doc, int page, bool force = false)
    {
        cancel.ThrowIfCancellationRequested();
        doc.RequireUnchanged();
        BitmapSource image;
        if (doc.Picture)
        {
            using var stream = File.OpenRead(doc.File);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            var photo = doc.Photo;
            if (photo.PixelHeight > photo.PixelWidth) bitmap.DecodePixelHeight = 3000;
            else bitmap.DecodePixelWidth = 3000;
            bitmap.EndInit();
            image = bitmap;
        }
        else
        {
            PageRaster raster;
            lock (Document.PdfGate)
            {
                if (!force)
                {
                    string existing = PdfRaster.PageText(doc.PrintablePath,page,doc.PdfPassword);
                    if (!string.IsNullOrWhiteSpace(existing)) return new Result(existing,new(),true);
                }
                cancel.ThrowIfCancellationRequested();
                raster = PdfRaster.Rasterize(doc.PrintablePath,page,240,doc.PdfPassword);
            }
            if (raster == null) throw new IOException($"第 {page+1} 页无法渲染。");
            image = BitmapSource.Create(raster.Width,raster.Height,96,96,PixelFormats.Bgr32,null,raster.Pixels,raster.Stride);
        }
        cancel.ThrowIfCancellationRequested();
        using var pix = GreyImage(image);
        engine ??= Start("chi_sim+eng");
        var result = Recognize(pix,PageSegMode.Auto);
        if (result.Lines.Count == 0) result = Recognize(pix,PageSegMode.SparseText);
        doc.RequireUnchanged();
        return result;
    }

    // Composite transparency over white. Leptonica stores 8-bit pixels MSB first
    // inside each 32-bit word, with rows padded to whole words.
    static Pix GreyImage(BitmapSource bitmap)
    {
        int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
        var pixels = new FormatConvertedBitmap(bitmap,PixelFormats.Pbgra32,null,0);
        int stride = (w+3)/4*4;
        var grey = new byte[stride*h];
        var block = new byte[4*w*32];
        for (int top=0;top<h;top+=32)
        {
            int rows = Math.Min(32,h-top);
            pixels.CopyPixels(new System.Windows.Int32Rect(0,top,w,rows),block,4*w,0);
            for (int y=0;y<rows;y++)
            for (int x=0;x<w;x++)
            {
                int i = 4*(y*w+x);
                int luma = (29*block[i]+150*block[i+1]+77*block[i+2]+128)>>8;
                grey[(y+top)*stride+x] = (byte)Math.Min(255,luma+255-block[i+3]);
            }
        }
        var pix = Pix.Create(w,h,8);
        try
        {
            var data = pix.GetData();
            Marshal.Copy(grey,0,data.Data,grey.Length);
            if (BitConverter.IsLittleEndian) data.EndianByteSwap();
            pix.XRes = pix.YRes = 240;
            return pix;
        }
        catch { pix.Dispose(); throw; }
    }

    // Tesseract sometimes inserts spaces between adjacent Han characters.
    static readonly Regex HanSpace = new(@"(?<=[\u3400-\u9fff]) +(?=[\u3400-\u9fff])");

    Result Recognize(Pix pix,PageSegMode segmentation)
    {
        cancel.ThrowIfCancellationRequested();
        using var page = engine.Process(pix,segmentation);
        using var cursor = page.GetIterator();
        const PageIteratorLevel level = PageIteratorLevel.TextLine;
        cursor.Begin();
        var lines = new List<Line>();
        do
        {
            cancel.ThrowIfCancellationRequested();
            var text = HanSpace.Replace(cursor.GetText(level)?.Trim() ?? "","").Normalize();
            if (text.Length == 0 || !cursor.TryGetBoundingBox(level,out var rect) || rect.Width<=0 || rect.Height<=0) continue;
            lines.Add(new Line(text, (double)rect.X1/pix.Width,(double)rect.Y1/pix.Height,
                (double)rect.Width/pix.Width,(double)rect.Height/pix.Height));
        } while (cursor.Next(level));
        return new Result(string.Join(Environment.NewLine,lines.Select(line => line.Text)),lines,false);
    }
}
