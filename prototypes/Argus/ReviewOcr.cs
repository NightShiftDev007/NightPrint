using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    static void CreateOcrImage(string file)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,1500,2000));
            void Draw(string value,string face,double y,int size)
            {
                var text = new FormattedText(value,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                    new Typeface(face),size,Brushes.Black,1);
                dc.DrawText(text,new Point(130,y));
            }
            Draw("批量打印测试","Microsoft YaHei",160,92);
            Draw("OFFLINE PRINT 2026","Arial",380,75);
            Draw("INVOICE 123456","Arial",550,72);
        }
        var bitmap = new RenderTargetBitmap(1500,2000,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        png.Save(stream);
    }

    void ReviewOcr(string folder,Action<string,int,int> capture,Action<Task> wait,Document native)
    {
        string PathFor(string file) => Path.Combine(folder,file);
        CreateOcrImage(PathFor("ocr-input.png"));
        var picture = Document.Prepare(PathFor("ocr-input.png"));
        Document mixed = null;
        var previous = docs.ToArray();
        var saved = current;
        try
        {
            static void Check(string s,string test)
            {
                string plain = string.Concat(s.Where(c => !char.IsWhiteSpace(c)));
                if (!plain.Contains("打印") || !plain.Contains("2026") || !plain.Contains("123456"))
                    throw new InvalidDataException("OCR " + test + " failed: " + s);
            }
            void Export(string file,Document[] sources,bool recognize,bool front = false)
            {
                var jobs = OutputPlan(sources,true);
                wait(WritePdf(PathFor(file),jobs,front,true,true,null,PdfMode.Native,recognize:recognize));
            }
            docs.Clear();
            docs.Add(picture);
            current = picture;
            RefreshAll();
            capture("ocr-preview",1000,650);
            ExportDialog(false);
            var ocr = ContentStack.Children.OfType<CheckBox>().First(c => c.Content.ToString().Contains("OCR"));
            if (ocr.Visibility != Visibility.Visible) throw new InvalidOperationException("Missing image OCR option");
            ocr.IsChecked = true;
            capture("ocr-export",1000,650);
            CloseDialog();
            using (var reader = new OfflineOcr(CancellationToken.None))
            {
                var original = reader.Read(native,0);
                if (!original.Existing || !original.Text.Contains("invoice 013")) throw new InvalidDataException("Missing text layer");
                var result = reader.Read(picture,0);
                Check(result.Text,"image");
                string txt = PathFor("离线识别.txt");
                SaveOcrText(picture,txt,result.Text);
                if (File.ReadAllText(txt) != result.Text) throw new InvalidDataException("OCR text round trip");
                try { SaveOcrText(picture,picture.File,result.Text); throw new InvalidDataException("Source overwritten"); }
                catch (IOException ex) when (ex.Message == Local("请另选 TXT 文件名。")) { }
                ShowText(picture,0,result);
                capture("ocr-text",1000,650);
                CloseDialog();
            }

            // A scan, an inserted blank back and two pages with a real text layer.
            Export("ocr-mixed-input.pdf",new[] { picture,native },false,true);
            mixed = Document.Prepare(PathFor("ocr-mixed-input.pdf"));
            if (mixed.Count != 4 || PdfRaster.PageText(mixed.File,0).Length != 0)
                throw new InvalidDataException("Expected image-only first page");
            using (var reader = new OfflineOcr(new CancellationToken(true)))
            {
                try { reader.Read(mixed,0); throw new InvalidDataException("OCR ignored cancellation"); }
                catch (OperationCanceledException) { }
            }
            Export("ocr-searchable.pdf",new[] { mixed,picture },true);
            string output = PathFor("ocr-searchable.pdf");
            Check(PdfRaster.PageText(output,0),"scanned page");
            Check(PdfRaster.PageText(output,4),"photo page");
            using (var reader = new OfflineOcr(CancellationToken.None))
            {
                var searchable = Document.Prepare(output);
                try { if (!reader.Read(searchable,0).Existing) throw new InvalidDataException("Repeated OCR on searchable scan"); }
                finally { searchable.ReleasePreview(); }
            }
            if (PdfRaster.PageText(output,1).Length != 0 || PdfRaster.PageText(output,2) != PdfRaster.PageText(mixed.File,2))
                throw new InvalidDataException("Blank page or existing text changed");
            for (int i=0;i<mixed.Count;i++)
            {
                var before = PdfRaster.Rasterize(mixed.File,i,72);
                var after = PdfRaster.Rasterize(output,i,72);
                if (before == null || after == null || !before.Pixels.SequenceEqual(after.Pixels))
                    throw new InvalidDataException("OCR changed visual content " + i);
            }
            mixed.Skipped = new(){1,3};
            mixed.Rotation = 90;
            mixed.Overrides = new() { PagesPerSheet = 2 };
            mixed.Copies = 2;
            Export("ocr-layout.pdf",new[] { mixed },true);
            if (PdfRaster.PageCount(PathFor("ocr-layout.pdf")) != 2) throw new InvalidDataException("OCR copies");
            for (int i=0;i<2;i++) Check(PdfRaster.PageText(PathFor("ocr-layout.pdf"),i),"rotated N-up");
        }
        finally
        {
            picture.ReleasePreview();
            mixed?.ReleasePreview();
            docs.Clear();
            docs.AddRange(previous);
            current = saved;
            RefreshAll();
        }
    }
}
