using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BatchPrintCN;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;

namespace NightPrint;

public partial class Desk
{
    // Content streams remain PDF drawing instructions. Annotations live outside the
    // page stream, so they need their own coordinates and a new destination map.
    sealed partial class NativePdf : IDisposable
    {
        readonly PdfDocument output = new() { Version = 17 };
        readonly List<string> notices = new();
        readonly PdfArray fields;
        readonly PdfDictionary fonts;
        public NativePdf()
        {
            fields = new PdfArray(output);
            fonts = new PdfDictionary(output);
        }

        public void Dispose() => output.Dispose();
        public int Count => output.PageCount;
        public IEnumerable<string> Notices => notices.Distinct();
        void Warn(string text) { if (!notices.Contains(text)) notices.Add(text); }

        public void Save(string path)
        {
            CompleteOcrFont();
            if (fields.Elements.Count > 0)
            {
                var form = new PdfDictionary(output);
                var resources = new PdfDictionary(output);
                resources.Elements["/Font"] = fonts;
                form.Elements["/Fields"] = fields;
                form.Elements["/DR"] = resources;
                output.Internals.Catalog.Elements["/AcroForm"] = Indirect(form);
            }
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            output.Save(stream,false);
        }

        static PdfItem Resolve(PdfItem item) => item is PdfReference r ? r.Value : item;
        static PdfDictionary Dict(PdfItem item) => Resolve(item) as PdfDictionary;
        static PdfArray ArrayOf(PdfItem item) => Resolve(item) as PdfArray;
        static string TextOf(PdfItem item) => Resolve(item) switch
        {
            PdfString s => s.Value, PdfStringObject s => s.Value,
            PdfName n => n.Value, PdfNameObject n => n.Value, _ => null
        };

        PdfReference Indirect(PdfObject value)
        {
            if (!value.IsIndirect) output.Internals.AddObject(value);
            return value.Reference;
        }
        PdfArray Numbers(params double[] values) => new(output, values.Select(v => (PdfItem)new PdfReal(v)).ToArray());
        static string F(double n) => n.ToString("0.#######",System.Globalization.CultureInfo.InvariantCulture);

        // Each source owns its object numbers. Keep shared fonts, masks and XObjects
        // shared across pages/copies, without pulling in omitted pages or actions.
        readonly Dictionary<int, PdfReference> imported = new();
        PdfItem Import(PdfItem item, int depth = 0)
        {
            if (depth > 128) throw new InvalidDataException("PDF 资源嵌套过深。");
            var value = Resolve(item);
            if (value is not PdfObject obj) return value?.Clone() ?? PdfNull.Value;
            int id = obj.Reference?.ObjectNumber ?? 0;
            if (id != 0 && imported.TryGetValue(id,out var prior)) return prior;
            PdfObject copy = obj switch
            {
                PdfDictionary => new PdfDictionary(output),
                PdfArray => new PdfArray(output),
                _ => obj.Clone()
            };
            if (id != 0) imported[id] = Indirect(copy);
            if (obj is PdfDictionary dict)
            {
                var dest = (PdfDictionary)copy;
                if (TextOf(dict.Elements["/Type"]) is "/Page" or "/Pages" or "/Catalog")
                    throw new InvalidDataException("页面资源引用了其他页面。请改用打印图像版或原件副本。");
                foreach (string key in dict.Elements.Keys)
                {
                    if (key is "/AA" or "/JavaScript" or "/JS" or "/OpenAction" || key == "/Length" && dict.Stream != null) continue;
                    dest.Elements[key] = Import(dict.Elements[key],depth+1);
                }
                if (dict.Stream != null) dest.CreateStream(dict.Stream.Value);
            }
            else if (obj is PdfArray array)
                foreach (var child in array.Elements.Items) ((PdfArray)copy).Elements.Add(Import(child,depth+1));
            return id != 0 ? copy.Reference : copy;
        }

        readonly record struct Box(double X, double Y, double W, double H)
        {
            public string Clip => $"{F(X)} {F(Y)} {F(W)} {F(H)} re W n";
            public Box Intersect(Box other) => new(Math.Max(X,other.X),Math.Max(Y,other.Y),
                Math.Min(X+W,other.X+other.W)-Math.Max(X,other.X),Math.Min(Y+H,other.Y+other.H)-Math.Max(Y,other.Y));
        }

        readonly record struct Placement(PdfPage Target, Box Clip, int Rotation, double A, double B, double C, double D, double E, double F0)
        {
            public string Command => $"{F(A)} {F(B)} {F(C)} {F(D)} {F(E)} {F(F0)} cm";
            public Box Map(Box b)
            {
                double x = A*b.X+C*b.Y+E, y = B*b.X+D*b.Y+F0;
                double dx = A*b.W+C*b.H, dy = B*b.W+D*b.H;
                return new Box(Math.Min(x,x+dx), Math.Min(y,y+dy), Math.Abs(dx),Math.Abs(dy)).Intersect(Clip);
            }
        }

        static Placement Place(PdfPage target, Box cell, PdfRectangle crop, int rotation, PrintOptions o, double userUnit)
        {
            bool turn = rotation is 90 or 270;
            double w = turn ? crop.Height : crop.Width, h = turn ? crop.Width : crop.Height;
            if (!(w > 0 && h > 0 && userUnit > 0)) throw new InvalidDataException("PDF 页面尺寸无效。");
            var size = ScaledSize(cell.W,cell.H,w*userUnit,h*userUnit,o);
            double x = cell.X + (cell.W-size.W)/2, y = cell.Y + (cell.H-size.H)/2;
            double sx = size.W/w, sy = size.H/h;
            var clip = cell.Intersect(new Box(x,y,size.W,size.H));
            return rotation switch
            {
                0 => new(target,clip,0,sx,0,0,sy,x-sx*crop.X1,y-sy*crop.Y1),
                90 => new(target,clip,90,0,-sy,sx,0,x-sx*crop.Y1,y+sy*crop.X2),
                180 => new(target,clip,180,-sx,0,0,-sy,x+sx*crop.X2,y+sy*crop.Y2),
                270 => new(target,clip,270,0,sy,-sx,0,x+sx*crop.Y2,y-sy*crop.X1),
                _ => throw new InvalidDataException("无法处理此页面旋转角度。")
            };
        }

        readonly Dictionary<int,PdfReference> forms = new();
        PdfReference PageForm(PdfPage page, int index, PdfRectangle crop)
        {
            if (forms.TryGetValue(index,out var existing)) return existing;
            var form = new PdfDictionary(output);
            form.Elements.SetName("/Type","/XObject");
            form.Elements.SetName("/Subtype","/Form");
            form.Elements["/BBox"] = Numbers(crop.X1,crop.Y1,crop.X2,crop.Y2);
            if (page.Elements["/Resources"] is { } res) form.Elements["/Resources"] = Import(res);
            if (page.Elements["/Group"] is { } group) form.Elements["/Group"] = Import(group);
            var content = page.Contents.CreateSingleContent();
            var bytes = content.Stream?.Value ?? Array.Empty<byte>();
            form.CreateStream(bytes);
            form.Stream.Zip();
            return forms[index] = Indirect(form);
        }

        PdfReference Picture(BitmapSource bitmap)
        {
            var image = new PdfDictionary(output);
            image.Elements.SetName("/Type","/XObject");
            image.Elements.SetName("/Subtype","/Image");
            image.Elements.SetName("/ColorSpace","/DeviceRGB");
            image.Elements.SetInteger("/BitsPerComponent",8);
            image.Elements.SetInteger("/Width",bitmap.PixelWidth);
            image.Elements.SetInteger("/Height",bitmap.PixelHeight);
            int stride = bitmap.PixelWidth*3;
            var pixels = new byte[stride*bitmap.PixelHeight];
            new FormatConvertedBitmap(bitmap, PixelFormats.Rgb24,null,0).CopyPixels(pixels,stride,0);
            image.CreateStream(pixels);
            image.Stream.Zip();
            return Indirect(image);
        }

        static PdfDocument OpenSource(Document doc)
        {
            if (!doc.IsPagePreview || doc.File == null) return null;
            var pdf = PdfReader.Open(doc.PrintablePath,doc.PdfPassword,PdfDocumentOpenMode.Import);
            try
            {
                var access = pdf.SecuritySettings;
                if (access.IsEncrypted &&
                    (!access.PermitAssembleDocument || !access.PermitExtractContent || !access.PermitModifyDocument))
                    throw new InvalidDataException("原文件限制内容提取或修改，请选择原件副本。");
                var catalog = pdf.Internals.Catalog;
                var acro = Dict(catalog.Elements["/AcroForm"]);
                if (acro?.Elements["/XFA"] != null) throw new InvalidDataException("动态 XFA 表单请使用原件副本。");
                if (catalog.Elements["/Perms"] != null || (acro?.Elements.GetInteger("/SigFlags") & 1) == 1 ||
                    pdf.Internals.GetAllObjects().OfType<PdfDictionary>().Any(d =>
                        TextOf(d.Elements["/Type"]) == "/Sig" || d.Elements.ContainsKey("/ByteRange") && d.Elements.ContainsKey("/Contents")))
                    throw new InvalidDataException("检测到数字签名。请选「原件副本」保留签名，或明确选择不含签名的打印图像版。");
                return pdf;
            }
            catch { pdf.Dispose(); throw; }
        }

        public void Compose(RunPlan[] jobs, bool front, bool bookmarks, Func<Side,BitmapSource> raster, Action progress, OfflineOcr ocr = null, bool english = false)
        {
            PdfDocument source = null;
            RunPlan currentRun = null;
            var placements = new Dictionary<(int Copy,int Page),Placement>();
            int file = 0;
            void FinishSource()
            {
                if (source == null) return;
                using var finished = source;
                source = null;
                CopyAnnotations(finished,placements,file);
            }
            try
            {
                foreach (var side in Sides(jobs,front))
                {
                    progress?.Invoke();
                    var run = side.Run;
                    var doc = run.Doc;
                    if (doc.File != null) doc.RequireUnchanged();
                    if (doc.Placeholder) throw new IOException("请在本机模式添加文档以生成完整排版。");
                    if (!ReferenceEquals(run,currentRun))
                    {
                        FinishSource();
                        currentRun = run;
                        placements.Clear();
                        pageText.Clear();
                        forms.Clear();
                        imported.Clear();
                        file++;
                        source = OpenSource(doc);
                    }
                    var (mmW,mmH) = Dimensions(side);
                    double width = mmW*72/25.4, height = mmH*72/25.4;
                    var page = output.AddPage();
                    page.MediaBox = new PdfRectangle(new PdfSharp.Drawing.XRect(0,0,width,height));
                    if (bookmarks && !side.Pad && side.Copy == 1 && side.Index == 0) output.Outlines.Add(doc.Name,page);
                    if (side.Pad) continue;
                    var objects = new PdfDictionary(output);
                    page.Resources.Elements["/XObject"] = objects;
                    var drawing = new StringBuilder();
                    if (source == null)
                    {
                        objects.Elements["/Img"] = Picture(raster(side));
                        drawing.Append($"q {F(width)} 0 0 {F(height)} 0 0 cm /Img Do Q\n");
                        if (ocr != null && doc.File != null && doc.Picture)
                        {
                            var image = SourceBox(doc.NaturalWidth*72,doc.NaturalHeight*72);
                            var position = Place(page,new Box(0,0,width,height),image,doc.Angle(run.Options),run.Options,1);
                            AddOcr(ocr,doc,0,position,image.Width,image.Height,drawing);
                        }
                    }
                    else
                    {
                        int perSide = run.Order.PerSide;
                        BatchPrinter.ComputeGrid(perSide,out int cols,out int rows,out _);
                        double pad = perSide == 1 ? 0 : 4.32;
                        for (int k = 0; k < perSide; k++)
                        {
                            int offset = side.Index*perSide+k;
                            if (offset >= run.Order.Pages.Length || run.Order.Pages[offset] < 0) continue;
                            int index = run.Order.Pages[offset];
                            var src = source.Pages[index];
                            var crop = src.EffectiveCropBoxReadOnly;
                            var cell = new Box((k%cols)*width/cols+pad,height-(k/cols+1)*height/rows+pad,
                                width/cols-2*pad,height/rows-2*pad);
                            var place = Place(page,cell,crop,((src.Rotate+doc.Angle(run.Options))%360+360)%360,run.Options,
                                src.Elements.ContainsKey("/UserUnit") ? src.Elements.GetReal("/UserUnit") : 1);
                            placements.Add((side.Copy,index),place);
                            objects.Elements["/S"+k] = PageForm(src,index,crop);
                            drawing.Append($"q {place.Clip.Clip} {place.Command} /S{k} Do Q\n");
                            if (ocr != null)
                            {
                                // PDFium already applies the PDF's own page rotation when rendering.
                                bool rotated = src.Rotate % 180 != 0;
                                var visual = rotated ? SourceBox(crop.Height,crop.Width) : SourceBox(crop.Width,crop.Height);
                                var position = Place(page,cell,visual,doc.Angle(run.Options),run.Options,
                                    src.Elements.ContainsKey("/UserUnit") ? src.Elements.GetReal("/UserUnit") : 1);
                                AddOcr(ocr,doc,index,position,visual.Width,visual.Height,drawing);
                            }
                        }
                    }
                    page.Contents.AppendContent().CreateStream(Encoding.ASCII.GetBytes(drawing.ToString()));
                }
                FinishSource();
                if (ocr != null) DescribeRecognition(english);
            }
            finally { source?.Dispose(); }
        }
    }
}
