using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using BatchPrintCN;
using PdfSharp.Pdf;

namespace NightPrint;

public partial class Desk
{
    void ReviewPrintArea(string folder, Action<string,int,int> capture)
    {
        static void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Print area: " + label);
        }
        Document Form(int number)
        {
            var path = Path.Combine(folder, $"费用报销单-{number}.pdf");
            using (var pdf = new PdfDocument())
            {
                var page = pdf.AddPage();
                page.Size = PdfSharp.PageSize.A4;
                // Full-size mock form, with a footer inside the old 5 mm reference band.
                string content = $"0.35 G 0.9 w 30 180 535 610 re S 30 740 m 565 740 l S " +
                    $"30 685 m 565 685 l S 30 580 m 565 580 l S 450 730 38 38 re S " +
                    $"0 g 290 7 {10+number} 3 re f";
                page.Contents.AppendContent().CreateStream(Encoding.ASCII.GetBytes(content));
                pdf.Save(path);
            }
            return Document.Prepare(path);
        }
        var forms = new[] { Form(1),Form(2) };
        var options = new PrintOptions();
        var metrics = new System.Drawing.RectangleF(16.166666f,16.166666f,794.5f,1137);
        var a4 = PrintableBounds(metrics,210,297).Value;
        var rotated = PrintableBounds(metrics,297,210).Value;
        Check(a4.Left > 4 && a4.Right < 206 && rotated.Width > 288 && rotated.Height > 201, "printer orientation");
        Check(PrintableBounds(new System.Drawing.RectangleF(float.NaN,0,0,0),210,297) == null, "invalid driver data");
        var issues = ScanJobs(forms.Select(d => (d,options)).ToArray(),null,true,1,2,CancellationToken.None);
        Check(forms.All(d => d.Scan?.HasOverflow == true && !SourceWarning(d)), "reproduce original near-edge flag");
        Check(issues.Count == 0, "auto fit should continue without an edge warning");
        var original = current;
        var previousDevice = deviceName;
        SwitchMode(true);
        deviceName = "A4 测试设备（离线）";
        docs.AddRange(forms);
        current = forms[0];
        RefreshAll();
        Check(sourceEdgeLayers.Count == 0, "no source reference band on ordinary preview");
        InspectLayout(current);
        Check(sourceEdgeLayers.Count > 0, "source reference band in explicit inspection");
        HidePages();
        Check(sourceEdgeLayers.Count == 0, "remove reference band on close");
        ShowChecks(forms.ToList(),issues);
        capture("check-fitted-forms",1180,760);
        CloseDialog();
        var doc = forms[0];
        var raster = PdfRaster.Rasterize(doc.File,0,42);
        var sheet = new Rect(0,0,210,297);
        var page = StandardFace(new Side(new RunPlan(doc,options,new SheetOrder(new[]{0},1),1),1,0));
        FitQueueFace(page,a4,0,0);
        var bitmap = RenderFace(page,plain,300);
        int stride = bitmap.PixelWidth * 4;
        var pixels = new byte[bitmap.PixelHeight * stride];
        bitmap.CopyPixels(pixels,stride,0);
        int lowest = -1;
        for (int y = bitmap.PixelHeight-1; y >= 0 && lowest < 0; y--)
            for (int x = 0; x < bitmap.PixelWidth; x++)
                if (pixels[y*stride+x*4] < 120) { lowest = y; break; }
        double inkBottom = (lowest+1)*page.Height/bitmap.PixelHeight;
        Check(inkBottom > 285 && inkBottom <= a4.Bottom, "footer rendered inside printer bounds");
        File.WriteAllText(Path.Combine(folder,"print-area.txt"),
            FormattableString.Invariant($"Footer bottom margin {page.Height-inkBottom:F2} mm, device bottom margin {page.Height-a4.Bottom:F2} mm"));
        foreach (var mode in new[] { ScaleMode.FitPage,ScaleMode.ShrinkOnly,ScaleMode.StretchFill })
        {
            options.Scale = mode;
            foreach (int count in new[] { 1, 2, 4 })
            {
                var run = new RunPlan(doc,options,new SheetOrder(Enumerable.Repeat(0,count).ToArray(),count),1);
                var face = StandardFace(new Side(run,1,0));
                var area = face.Width > face.Height ? rotated : a4;
                FitQueueFace(face,area,1,-1);
                foreach (var slot in face.Cells)
                {
                    var cell = slot.Bounds;
                    cell.Offset(1,-1);
                    Check(area.Contains(cell) && !InkOutside(raster,cell,area,options,0), "fit with offset");
                }
            }
        }
        options.Scale = ScaleMode.None;
        Check(InkOutside(raster,sheet,a4,options,0), "footer outside real printer bounds");
        Check(!InkOutside(raster,sheet,sheet,options,0), "borderless printer");
        options.Scale = ScaleMode.Custom;
        options.ScalePercent = 90;
        Check(!InkOutside(raster,sheet,a4,options,0), "custom reduction");
        options.ScalePercent = 120;
        var cropped = ScanJobs(new[] { (doc,options) },null,true,1,1,CancellationToken.None);
        Check(cropped.Count == 1 && !cropped[0].Error && cropped[0].Text.Contains("裁切"), "custom enlargement");
        forms[1].Enabled = false;
        doc.Overrides = new() { Scale = ScaleMode.Custom, ScalePercent = 120 };
        RefreshAll();
        ShowChecks(new() { doc },cropped);
        capture("check-custom-crop",1180,760);
        CloseDialog();
        docs.Clear();
        deviceName = previousDevice;
        SwitchMode(false);
        current = original;
        RefreshAll();
        foreach (var file in forms) file.ReleasePreview();
    }
}
