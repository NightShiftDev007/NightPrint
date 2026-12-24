using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;
using BatchPrintCN;

namespace NightPrint;

internal sealed partial class Document
{
    public string Name, File;
    public PerFileOverride Overrides;
    internal string PdfPassword;
    public OverflowScan Scan;
    public bool SourceWide;
    public SourceLayoutFinding SourceLayout;
    public string Error, InvalidRange;
    public bool AutoRotate = true;
    public int Angle(PrintOptions options)
    {
        if (!Picture || !AutoRotate) return Rotation;
        bool horizontal = Photo == null || Photo.PixelWidth > Photo.PixelHeight;
        return options.Orientation == OrientationMode.Auto || horizontal == (options.Orientation == OrientationMode.Landscape) ? 0 : 90;
    }
    public string Ext => Path.GetExtension(Name).ToLowerInvariant();
    public bool Excel => Ext is ".xls" or ".xlsx" or ".ods";
    public bool Picture => Ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".tif" or ".tiff" or ".gif" or ".jpe" or ".jfif" or ".webp" or ".emf" or ".wmf";
    public bool Placeholder => File != null && !Picture && !IsPagePreview;
    public string[] Sheets;
    public int WorkbookSheetCount { get; private set; }
    public int Count, Page, Copies = 1, Rotation, Fit;
    public bool Enabled = true;
    public HashSet<int> Skipped = new();
    public int Selected => Count - Skipped.Count;
    public bool Included => Enabled && Selected > 0;
    public int Sides => Included ? Selected * Copies : 0;
    public int Paper(bool duplex) => !Included ? 0 : (duplex ? (Selected + 1) / 2 : Selected) * Copies;
    public string Label(int i) => !SheetDemo || Sheets == null ? $"第 {i + 1} 页" : Sheets[i];
    public BitmapSource Photo;
    public double NaturalWidth, NaturalHeight;

    public Document(string name, int pages, int copies = 1, string[] sheets = null)
    {
        Name = name;
        Count = pages;
        Copies = copies;
        Sheets = sheets;
    }

    public static List<Document> Samples() => new()
    {
        new("2026 年度经营分析报告.pdf", 12),
        new("第四季度销售明细.xlsx", 4, 2, new[] { "销售汇总", "华北区", "华东区", "华南区" }),
        new("项目合作协议（终稿）.docx", 8, 2),
        new("品牌视觉升级方案.pptx", 18),
        new("差旅报销单.pdf", 3),
        new("北京分公司费用预算.xlsx", 3, 1, new[] { "预算概览", "采购费用", "行政费用" }),
        new("年会活动现场.jpg", 1),
        new("会议纪要与行动清单.docx", 5)
    };

    public static Document Open(string path, string password = null)
    {
        var info = new FileInfo(path);
        var d = new Document(Path.GetFileName(path), 1) { File = path, checkedAt = info.LastWriteTimeUtc, checkedLength = info.Length };
        if (d.Ext == ".pdf")
        {
            using var pdf = PdfiumFile.Open(path, password);
            d.Count = pdf.PageCount;
            if (d.Count > 0) { var first = pdf.GetPageSizePt(0); d.SourceWide = first.Width > first.Height; }
            d.PdfPassword = password;
        }
        else if (d.Picture)
        {
            using var stream = System.IO.File.OpenRead(path);
            var metadata = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            d.NaturalWidth = metadata.PixelWidth / (metadata.DpiX > 0 ? metadata.DpiX : 96);
            d.NaturalHeight = metadata.PixelHeight / (metadata.DpiX > 0 ? metadata.DpiX : 96);
            stream.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.DecodePixelWidth = 1280;
            image.EndInit();
            image.Freeze();
            d.Photo = image;
        }
        else if (d.Ext == ".xlsx")
        {
            using var archive = ZipFile.OpenRead(path);
            using var xml = archive.GetEntry("xl/workbook.xml")?.Open() ?? throw new InvalidDataException();
            using var reader = XmlReader.Create(xml, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 4_000_000
            });
            var sheets = XDocument.Load(reader).Descendants().Where(e => e.Name.LocalName == "sheet").ToArray();
            d.WorkbookSheetCount = sheets.Length;
            d.Sheets = sheets.Where(e => ((string)e.Attribute("state") ?? "visible") == "visible")
                .Select(e => (string)e.Attribute("name")).Where(s => !string.IsNullOrEmpty(s)).ToArray();
            d.Count = d.Sheets.Length;
        }
        else if (d.Ext is not (".doc" or ".docx" or ".ppt" or ".pptx" or ".xls" or ".txt" or ".odt" or ".ods" or ".odp" or ".rtf" or ".csv"))
            throw new NotSupportedException();
        if (d.Count < 1) throw new InvalidDataException();
        return d;
    }
}
