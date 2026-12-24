using System;
using System.IO;
using System.Linq;
using BatchPrintCN;

namespace NightPrint;

internal sealed partial class Document
{
    // A converted file is private to one queue entry. Never delete the source file.
    public string Converted { get; private set; }
    public string PrintablePath => Converted ?? File;
    public string[] SelectedSheets { get; private set; }
    public WordMargins TextMargins { get; private set; }
    public bool WordWithoutMarkup { get; private set; }
    public bool IsPagePreview => Converted != null || Ext == ".pdf";
    public bool SheetDemo => Excel && Converted == null;
    public string State;
    public string Engine = "";
    DateTime checkedAt;
    long checkedLength;

    public static Document Prepare(string path, string engine = "auto", string password = null, int worksheetFit = 0)
    {
        var source = new FileInfo(path);
        var modified = source.LastWriteTimeUtc;
        long length = source.Length;
        Document doc;
        if (Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            lock (PdfGate) doc = Open(path, password);
        }
        else doc = Open(path, password);
        doc.checkedAt = modified;
        doc.checkedLength = length;
        doc.RequireUnchanged();
        if (doc.Placeholder)
        {
            int fit = doc.Excel ? worksheetFit : 0;
            bool fast = engine == "quick" && doc.Ext == ".xlsx";
            try { doc.ConvertOffice(null, fit, fast ? "minipdf" : engine == "quick" ? "auto" : engine); }
            catch (IOException) when (fast && EngineDetector.HasCom)
            {
                // A failed fast conversion shares the same native Office limit as legacy files.
                OfficeSlot.Wait();
                try { doc.ConvertOffice(null, fit, "com"); }
                finally { OfficeSlot.Release(); }
            }
        }
        return doc;
    }

    internal void Inspect()
    {
        if (!IsPagePreview || Scan != null) return;
        RequireUnchanged();
        lock (PdfGate) Scan = PageOverflowScanner.Scan(PrintablePath, PdfPassword);
        SourceLayout = SourceLayoutProbe.Probe(File, FileClassifier.GetKind(File) ?? DocKind.Pdf);
    }

    internal void RequireUnchanged()
    {
        if (File == null) throw new InvalidOperationException("示例文件仅用于演示。");
        var info = new FileInfo(File);
        if (!info.Exists || info.Length != checkedLength || info.LastWriteTimeUtc != checkedAt)
            throw new IOException($"文件已修改或移除，请重新添加 {Name}。");
    }

    static bool MiniSupported(string path) => Path.GetExtension(path).ToLowerInvariant() is ".docx" or ".xlsx" or ".pptx";

    public void ConvertOffice(string[] names, int fit, string engine = "auto")
    {
        RequireUnchanged();
        var next = Cached(names, fit, engine == "minipdf") ?? BuildLayout(names, fit, engine);
        try { ApplyLayout(next); }
        catch { if (next != ActiveLayout) DeleteTemp(next.Path); throw; }
    }

    Layout BuildLayout(string[] names, int fit, string engine)
    {
        RequireUnchanged();
        using var word = Ext == ".docx" ? WordPrintCopy.Prepare(File) : null;
        TextMargins = word?.Margins;
        WordWithoutMarkup = word?.WithoutMarkup == true;
        var job = FileClassifier.CreateJob(word?.Input ?? File);
        if (job == null || !OfficeComPrinter.CanHandle(job)) throw new InvalidDataException("文件格式不正确。");
        if (names != null && (names.Length == 0 || Sheets == null || names.Any(n => !Sheets.Contains(n))))
            throw new InvalidDataException("工作表不存在，请重新选择。");
        job.WorksheetNames = names;
        job.WorksheetFit = fit;
        string detail = null;
        string output = OfficeComPrinter.ConvertToPdfForPreview(job, engine, line => detail = line);
        if (string.IsNullOrEmpty(output) && engine == "auto" && MiniSupported(File) &&
            OfficeComPrinter.ResolveEngine(engine, File).StartsWith("com", StringComparison.OrdinalIgnoreCase))
        {
            engine = "minipdf";
            FileLogger.Write("本机 Office 转换不可用，改用 MiniPdf：" + Name);
            output = OfficeComPrinter.ConvertToPdfForPreview(job, engine, line => detail = line);
        }
        if (string.IsNullOrEmpty(output))
            throw new IOException(detail ?? "转换失败，请检查 Office 或 WPS。");
        try
        {
            RequireUnchanged();
            string label = engine == "minipdf" ? "MiniPdf" : job.Diag?.EngineName ?? "Office 转 PDF（自动）";
            return ReadLayout(output, label, names, fit, job.VisibleSheets, Excel, job.WorkbookSheetCount);
        }
        catch
        {
            DeleteTemp(output);
            throw;
        }
    }

    public PrintJob ToJob(PrintOptions options = null)
    {
        RequireUnchanged();
        if (InvalidRange != null || !Included || Placeholder || Copies is < 1 or > 99)
            throw new InvalidOperationException($"{Name} 未准备好。");
        var job = FileClassifier.CreateJob(PrintablePath);
        if (job == null || job.Kind is not (DocKind.Pdf or DocKind.Image))
            throw new InvalidDataException($"{Name} 无法读取打印内容。");
        job.Override = Overrides;
        job.DisplayName = Name;
        job.Copies = Copies;
        job.RotationDegrees = options == null ? Rotation : Angle(EffectiveOptions.Resolve(options, Overrides));
        if (job.Kind == DocKind.Pdf)
        {
            lock (PdfGate)
                if (PdfRaster.PageCount(PrintablePath, PdfPassword) != Count) throw new IOException($"{Name} 页数已改变，请重新添加。");
            job.PageIndexes = Enumerable.Range(0, Count).Where(i => !Skipped.Contains(i)).ToArray();
            if (job.PageIndexes.Length == 0) throw new InvalidOperationException($"{Name} 未选择页面。");
        }
        return job;
    }

    static void DeleteTemp(string file)
    {
        if (file == null) return;
        try { System.IO.File.Delete(file); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public void ReleasePreview()
    {
        lock (cacheLock)
        {
            released = true;
            foreach (var entry in layouts.Values) DeleteTemp(entry.Path);
            layouts.Clear();
            ActiveLayout = null;
            Converted = null;
        }
        PdfPassword = null;
    }
}
