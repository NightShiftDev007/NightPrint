using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    // Lossless RGB print copy. Only one rendered side and its compression buffer are held at a time.
    sealed class PrintPdf : IDisposable
    {
        readonly FileStream stream;
        readonly List<long> offsets = new() { 0,0,0 };
        readonly List<int> pages = new();
        readonly List<(string Title,int Page)> marks = new();

        internal PrintPdf(string path)
        {
            stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            Write("%PDF-1.7\n");
        }
        void Write(string text) => stream.Write(Encoding.ASCII.GetBytes(text));
        int Reserve() { offsets.Add(0); return offsets.Count-1; }
        void Begin(int id) { offsets[id] = stream.Position; Write($"{id} 0 obj\n"); }
        void Object(int id, string value) { Begin(id); Write(value + "\nendobj\n"); }

        public void Add(BitmapSource bitmap, double mmW, double mmH, string title)
        {
            int page = Reserve(), image = Reserve(), content = Reserve(), length = Reserve();
            pages.Add(page);
            if (title != null) marks.Add((title, page));
            string w = (mmW*72/25.4).ToString("0.###",CultureInfo.InvariantCulture);
            string h = (mmH*72/25.4).ToString("0.###",CultureInfo.InvariantCulture);
            Object(page, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {w} {h}] /Resources << /XObject << /Im {image} 0 R >> >> /Contents {content} 0 R >>");
            string draw = $"q {w} 0 0 {h} 0 0 cm /Im Do Q\n";
            Object(content, $"<< /Length {draw.Length} >>\nstream\n{draw}endstream");
            Begin(image);
            Write($"<< /Type /XObject /Subtype /Image /Width {bitmap.PixelWidth} /Height {bitmap.PixelHeight} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {length} 0 R >>\nstream\n");
            long start = stream.Position;
            var rgb = new FormatConvertedBitmap(bitmap, PixelFormats.Rgb24, null, 0);
            int stride = bitmap.PixelWidth*3;
            var buffer = new byte[stride*32];
            using (var z = new ZLibStream(stream, CompressionLevel.Fastest,true))
            for (int y = 0; y < bitmap.PixelHeight; y += 32)
            {
                int count = Math.Min(32, bitmap.PixelHeight-y);
                rgb.CopyPixels(new Int32Rect(0,y,bitmap.PixelWidth,count), buffer,stride,0);
                z.Write(buffer,0,stride*count);
            }
            long bytes = stream.Position - start;
            Write("\nendstream\nendobj\n");
            Object(length, bytes.ToString(CultureInfo.InvariantCulture));
        }
        public void Complete()
        {
            var outline = "";
            if (marks.Count > 0)
            {
                int root = Reserve();
                var nodes = marks.Select(_ => Reserve()).ToArray();
                outline = $" /Outlines {root} 0 R /PageMode /UseOutlines";
                Object(root,$"<< /Type /Outlines /First {nodes[0]} 0 R /Last {nodes[^1]} 0 R /Count {nodes.Length} >>");
                for (int i=0;i<nodes.Length;i++)
                {
                    var text = Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(marks[i].Title));
                    var links = (i > 0 ? $" /Prev {nodes[i-1]} 0 R" : "") + (i+1 < nodes.Length ? $" /Next {nodes[i+1]} 0 R" : "");
                    Object(nodes[i],$"<< /Title <FEFF{text}> /Parent {root} 0 R{links} /Dest [{marks[i].Page} 0 R /Fit] >>");
                }
            }
            Object(1,$"<< /Type /Catalog /Pages 2 0 R{outline} >>");
            Object(2,$"<< /Type /Pages /Count {pages.Count} /Kids [{string.Join(" ",pages.Select(p => p + " 0 R"))}] >>");
            long xref = stream.Position;
            if (xref >= 10000000000L) throw new IOException("输出文件超过 10 GB，请分批导出。");
            Write($"xref\n0 {offsets.Count}\n0000000000 65535 f \n");
            foreach (long offset in offsets.Skip(1)) Write($"{offset:0000000000} 00000 n \n");
            Write($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
            stream.Flush();
        }
        public void Dispose() => stream.Dispose();
    }

    enum PdfMode { Native, PrintImage, Original }

    static bool CanCopy(RunPlan job) => job.Doc.Ext == ".pdf" && job.Doc.File != null &&
        job.Doc.Skipped.Count == 0 && job.Order.Pages.Count(p => p >= 0) == job.Doc.Count;

    async Task WritePdf(string target, RunPlan[] jobs, bool front, bool bookmarks, bool overwrite, Action progress,
        PdfMode mode = PdfMode.PrintImage, List<string> notices = null, CancellationToken cancellation = default, bool recognize = false)
    {
        if (docs.Concat(jobs.Select(j => j.Doc)).Any(d => d.File != null && string.Equals(Path.GetFullPath(d.File), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)))
            throw new IOException("不能覆盖队列中的原文件，请另选名称。");
        var working = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            int count = 0;
            if (mode == PdfMode.Original)
            {
                if (jobs.Length != 1 || !CanCopy(jobs[0]))
                    throw new InvalidOperationException("原件副本要求选择完整 PDF，不能合并或排除页面。");
                var doc = jobs[0].Doc;
                doc.RequireUnchanged();
                progress?.Invoke();
                await using (var input = File.OpenRead(doc.File))
                await using (var copy = new FileStream(working,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    await input.CopyToAsync(copy,cancellation);
                doc.RequireUnchanged();
                count = doc.Count;
            }
            else if (mode == PdfMode.Native)
            {
                await Task.Run(() =>
                {
                    using var native = new NativePdf();
                    using var ocr = recognize ? new OfflineOcr(cancellation) : null;
                    native.Compose(jobs,front,bookmarks,side => Dispatcher.Invoke(() => RenderSide(side,200)), () =>
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (progress != null) Dispatcher.Invoke(progress);
                    }, ocr, preferences.English);
                    cancellation.ThrowIfCancellationRequested();
                    count = native.Count;
                    native.Save(working);
                    notices?.AddRange(native.Notices);
                },cancellation);
            }
            else
            {
                using var pdf = new PrintPdf(working);
                foreach (var side in Sides(jobs,front))
                {
                    progress?.Invoke();
                    var d = side.Run.Doc;
                    if (d.File != null) d.RequireUnchanged();
                    if (d.Placeholder) throw new IOException("演示文件没有完整的排版，请在本机模式重新添加。");
                    var size = Dimensions(side);
                    var bitmap = RenderSide(side, 200);
                    var title = bookmarks && !side.Pad && side.Index == 0 && side.Copy == 1 ? d.Name : null;
                    await Task.Run(() => pdf.Add(bitmap,size.Width,size.Height,title));
                    count++;
                }
                pdf.Complete();
            }
            cancellation.ThrowIfCancellationRequested();
            if (count == 0 || count != (mode == PdfMode.Original ? jobs[0].Doc.Count : Sides(jobs,front).Count()))
                throw new IOException("输出面数与打印计划不一致。");
            lock (Document.PdfGate)
                if (PdfRaster.PageCount(working,mode == PdfMode.Original ? jobs[0].Doc.PdfPassword : null) != count)
                    throw new IOException("PDF 输出页数校验失败。");
            cancellation.ThrowIfCancellationRequested();
            File.Move(working,target,overwrite);
        }
        finally { if (File.Exists(working)) File.Delete(working); }
    }

    void ExportDialog(bool separate)
    {
        if (busy || ReviewPageDraft(() => ExportDialog(separate)) || !CheckRanges(docs)) return;
        var chosen = docs.Where(d => d.Included).ToList();
        if (chosen.Count == 0) { Message("导出 PDF","请先勾选文件。"); return; }
        OpenDialog("导出 PDF",570);
        Note(preferences.English ? $"{chosen.Count} files in queue order" : $"按队列顺序导出 {chosen.Count} 个文件");
        if (chosen.Any(d => d.File == null)) Note("演示模式会导出示例内容。");
        NoteHiddenSelections(chosen);
        var mode = Dropdown("输出方式", new[] { Local("导出合并 PDF"), Local("分别导出 PDF") }, separate ? 1 : 0);
        bool hasPdf = chosen.Any(d => d.File != null && d.IsPagePreview);
        bool canRecognize = hasPdf || chosen.Any(d => d.File != null && d.Picture);
        bool originals = chosen.All(d => d.Ext == ".pdf" && d.File != null && d.Skipped.Count == 0 && PageTotal(d,Effective(d)) == d.Count);
        var formats = new List<string> { Local("保留文字与交互"), Local("打印图像版 · 200 dpi") };
        if (originals) formats.Add(Local("原件副本 · 保留签名"));
        var format = Dropdown("PDF 类型",formats,canRecognize ? 0 : 1);
        var hint = T("",13,"Sub");
        hint.TextWrapping = TextWrapping.Wrap;
        hint.LineHeight = 21;
        hint.Margin = new Thickness(2,6,0,8);
        ContentStack.Children.Add(hint);
        CheckBox Check(string title,bool active)
        {
            var box = new CheckBox { Content = Local(title), IsChecked = active, Margin = new Thickness(2,5,0,4) };
            ContentStack.Children.Add(box);
            return box;
        }
        var recognize = Check("离线 OCR  ·  识别扫描页和图片",false);
        var help = T("简体中文和英文，自动跳过已有文字的页面。原图保留，文字可搜索、复制。",12,"Sub");
        help.Margin = new Thickness(30,0,0,6);
        help.TextWrapping = TextWrapping.Wrap;
        ContentStack.Children.Add(help);
        var include = Check("按打印份数重复页面",false);
        var front = Check("每个文件和每份从正面开始（按需补白）",false);
        var marks = Check("用文件名生成书签",true);
        var permission = Check("确认导出无签名、不可编辑的图像副本",false);
        var name = new TextBox { Width = 245, MaxLength = 90, Text = $"NightPrint-{DateTime.Now:yyyyMMdd-HHmm}" };
        ControlRow("文件名 / 批量前缀",name);
        int lastOutput = mode.SelectedIndex;
        void Explain()
        {
            var selected = (PdfMode)format.SelectedIndex;
            bool copy = selected == PdfMode.Original;
            if (copy) { lastOutput = mode.SelectedIndex; mode.SelectedIndex = 1; }
            else if (!mode.IsEnabled) mode.SelectedIndex = lastOutput;
            mode.IsEnabled = !copy;
            recognize.Visibility = help.Visibility = selected == PdfMode.Native && canRecognize ? Visibility.Visible : Visibility.Collapsed;
            include.Visibility = front.Visibility = marks.Visibility = copy ? Visibility.Collapsed : Visibility.Visible;
            permission.Visibility = selected == PdfMode.PrintImage && hasPdf ? Visibility.Visible : Visibility.Collapsed;
            hint.Text = Local(selected switch
            {
                PdfMode.Native => "保留 PDF 原色、文字、矢量、常用链接和表单。",
                PdfMode.Original => "每个 PDF 原样复制一份，保留签名、加密和全部页面。忽略打印排版与份数。",
                _ => "按打印颜色和排版生成图像，不保留文字层、可点击链接、可编辑表单和数字签名。"
            });
            if (selected == PdfMode.Native && chosen.Any(d => d.File != null && d.IsPagePreview && Effective(d).Color == ColorMode.BlackWhite))
                hint.Text += "\n" + Local("已设置黑白打印。需要黑白 PDF 时请选择打印图像版。");
            if (!copy && originals) hint.Text += "\n" + Local("如需保留数字签名，请选原件副本。");
            if (!copy && chosen.Any(d => d.PdfPassword != null)) hint.Text += "\n" + Local("输出副本不带原 PDF 的密码保护。");
        }
        format.SelectionChanged += (_,_) => Explain();
        Explain();
        DialogFooter.Children.Add(ActionButton("取消", CloseDialog));
        Finish("选择位置并导出", async () =>
        {
            var selected = (PdfMode)format.SelectedIndex;
            bool useOcr = selected == PdfMode.Native && canRecognize && recognize.IsChecked == true;
            bool split = mode.SelectedIndex == 1;
            if (permission.Visibility == Visibility.Visible && permission.IsChecked != true) { permission.Focus(); return; }
            var notices = new List<string>();
            string prefix = name.Text.Trim();
            if (prefix.Length == 0 || prefix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            { name.Focus(); return; }
            using var cancel = new CancellationTokenSource();
            int done = 0, written = 0;
            try
            {
                var jobs = OutputPlan(chosen,selected != PdfMode.Original && include.IsChecked == true);
                string destination;
                if (split)
                {
                    var picker = new OpenFolderDialog { Title = "选择 PDF 输出目录" };
                    if (picker.ShowDialog(this) != true) return;
                    destination = picker.FolderName;
                }
                else
                {
                    var picker = new SaveFileDialog { FileName = prefix, Filter = "PDF|*.pdf", DefaultExt = ".pdf", OverwritePrompt = true };
                    if (picker.ShowDialog(this) != true) return;
                    destination = picker.FileName;
                    if (!destination.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)) throw new IOException("请使用 .pdf 扩展名");
                }
                BeginWork(useOcr ? "正在离线识别并导出…" : "正在导出 PDF…");
                var state = T("");
                ContentStack.Children.Add(state);
                Finish("停止导出",cancel.Cancel);
                foreach (var group in split ? jobs.Select(j => new[] { j }) : new[] { jobs })
                {
                    string path = destination;
                    if (split)
                    {
                        string stem = Path.Combine(destination, $"{prefix}-{written+1:D3}-{Path.GetFileNameWithoutExtension(group[0].Doc.Name)}");
                        path = stem + ".pdf";
                        for (int i=2;File.Exists(path);i++) path = stem + $"-{i}.pdf";
                    }
                    await WritePdf(path, group, front.IsChecked == true, marks.IsChecked == true, !split, () =>
                    {
                        cancel.Token.ThrowIfCancellationRequested();
                        state.Text = selected == PdfMode.Original ? $"正在复制第 {written+1} 个文件" :
                            $"已完成 {written} 个文件   ·   正在校验或写入第 {++done} 面";
                    },selected,notices,cancel.Token,useOcr);
                    written++;
                }
                EndWork();
                Message("导出完成",string.Join("\n",new[] { $"{written} 个 PDF",destination }.Concat(notices.Distinct())));
            }
            catch (Exception ex)
            {
                if (busy) EndWork();
                string fallback = selected == PdfMode.Native && ex is InvalidDataException ?
                    "\n" + Local("如需保留完整原件，请仅勾选完整 PDF 后选择原件副本。") : "";
                Message(ex is OperationCanceledException ? "已停止导出" : "导出失败", $"已保存 {written} 个文件。\n" + ex.Message + fallback);
            }
        });
        var export = (Button)DialogFooter.Children[^1];
        void EnableExport() => export.IsEnabled = permission.Visibility != Visibility.Visible || permission.IsChecked == true;
        permission.Click += (_,_) => EnableExport();
        format.SelectionChanged += (_,_) => EnableExport();
        EnableExport();
    }
}
