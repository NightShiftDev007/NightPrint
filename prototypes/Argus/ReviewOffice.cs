using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    // Create a small document in a private test directory. Never call PrintDocument.Print.
    void ReviewOffice(string folder, Action<string, int, int> capture)
    {
        var scratch = Directory.CreateTempSubdirectory("PrintPileReview-");
        string source = Path.Combine(scratch.FullName, "本机转换测试.docx");
        string marked = Path.Combine(scratch.FullName, "含批注和修订的合同.docx");
        Document doc = null, final = null;
        try
        {
            void WriteWord(string path, bool review)
            {
                using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
                void Add(string path, string xml)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(path).Open());
                    writer.Write(xml);
                }
                string parts = review ? """<Override PartName="/word/comments.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.comments+xml"/>""" : "";
                Add("[Content_Types].xml", $"""
                    <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                      <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                      <Default Extension="xml" ContentType="application/xml"/>
                      <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
                      {parts}
                    </Types>
                    """);
                Add("_rels/.rels", """
                    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                      <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
                    </Relationships>
                    """);
                string lines = string.Concat(Enumerable.Range(1, 140).Select(i =>
                    $"<w:p><w:r><w:t>PrintPile   /   Document preview test     {i:000}</w:t></w:r></w:p>"));
                const string title = "<w:r><w:t>FINAL CONTRACT</w:t></w:r>";
                string opening = title;
                if (review)
                {
                    Add("word/_rels/document.xml.rels", """
                        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                          <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/comments" Target="comments.xml"/>
                        </Relationships>
                        """);
                    Add("word/comments.xml", """
                        <w:comments xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                          <w:comment w:id="8" w:author="Tester"><w:p><w:r><w:t>COMMENT ONLY</w:t></w:r></w:p></w:comment>
                        </w:comments>
                        """);
                    opening = $"""
                        <w:del w:id="1"><w:r><w:delText>OLD DRAFT</w:delText></w:r></w:del>
                        <w:commentRangeStart w:id="8"/><w:ins w:id="2">{title}</w:ins><w:commentRangeEnd w:id="8"/>
                        <w:r><w:rPr><w:rPrChange w:id="3"><w:rPr><w:b/></w:rPr></w:rPrChange></w:rPr><w:commentReference w:id="8"/></w:r>
                        """;
                }
                Add("word/document.xml", $"""
                    <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                      <w:body><w:p>{opening}</w:p>{lines}<w:sectPr><w:pgSz w:w="11906" w:h="16838"/>
                      <w:pgMar w:left="1332" w:right="1332" w:top="1191" w:bottom="1191"/></w:sectPr></w:body>
                    </w:document>
                    """);
            }
            WriteWord(source, false);
            File.Copy(source, Path.Combine(folder, "签到表.docx"), true);
            WriteWord(marked, true);
            var original = File.ReadAllBytes(marked);
            string copy;
            using (var print = WordPrintCopy.Prepare(marked))
            {
                copy = print.Input;
                if (!print.WithoutMarkup || copy == marked || print.Margins?.Left != 1332)
                    throw new InvalidDataException("Expected private final Word copy");
                using var test = ZipFile.OpenRead(copy);
                if (test.GetEntry("word/comments.xml") != null) throw new InvalidDataException("Comment part retained");
                using var reader = new StreamReader(test.GetEntry("word/document.xml").Open());
                var xml = reader.ReadToEnd();
                if (!xml.Contains("FINAL CONTRACT") || xml.Contains("OLD DRAFT") || xml.Contains("w:comment") ||
                    xml.Contains("w:rPrChange") || xml.Contains("w:ins"))
                    throw new InvalidDataException("Word review markup not resolved");
            }
            if (File.Exists(copy)) throw new InvalidDataException("Word copy leaked");
            doc = Document.Prepare(source, "minipdf");
            final = Document.Prepare(marked, "minipdf");
            if (doc.WordWithoutMarkup || !final.WordWithoutMarkup || !original.SequenceEqual(File.ReadAllBytes(marked)) ||
                final.ToJob().FilePath != final.Converted || final.Count != doc.Count)
                throw new InvalidDataException("Unexpected Word print data");
            for (int i = 0; i < final.Count; i++)
            {
                var expected = PdfRaster.Rasterize(doc.PrintablePath, i, 96);
                var actual = PdfRaster.Rasterize(final.PrintablePath, i, 96);
                if (expected.Width != actual.Width || expected.Height != actual.Height || !expected.Pixels.SequenceEqual(actual.Pixels))
                    throw new InvalidDataException($"Unexpected markup or pagination on page {i + 1}");
            }
            docs.Add(final);
            Select(final);
            Totals();
            capture("wordFinal", 1360, 856);
            if (WordNote.Visibility != System.Windows.Visibility.Visible) throw new InvalidDataException("Missing Word preview note");
            Remove(final);
            if (doc.Count < 2 || doc.Placeholder) throw new InvalidDataException("Office conversion");
            doc.Skipped.Add(0);
            doc.Copies = 2;
            doc.Page = 1;
            docs.Add(doc);
            Select(doc);
            Totals();
            var job = doc.ToJob();
            var pages = PrintPlan.PageSequence(doc.Count, null, job.PageIndexes, CurrentOptions());
            if (job.Kind != DocKind.Pdf || job.FilePath != doc.Converted || pages.Length != doc.Count - 1 || pages[0] != 1)
                throw new InvalidDataException("PDF page selection");
            capture("office", 1180, 760);
            var pdfSource=Document.Prepare(Path.Combine(folder,"invoice.pdf"));
            var photo=Document.Prepare(Path.Combine(folder,"ocr-input.png"));
            try
            {
                var combined=MakeStudio(Kit.Grid,new[]{doc,pdfSource,photo});
                combined.Items=combined.Items.GroupBy(p=>p.Doc).Select(g=>g.First()).ToList();
                combined.Settings.CopiesMode=1;
                combined.Faces=Compose(combined);
                if(combined.Faces.Count!=1 || combined.Current.Sources.Count()!=3)throw new InvalidDataException("Office/PDF/image cross-layout");
                var rendered=RenderFace(combined.Current,combined.Settings,120);
                var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rendered));
                using var image=File.Create(Path.Combine(folder,"mixed-physical.png"));
                encoder.Save(image);
                RunSheetSta(()=>
                {
                    var surface=RenderFace(combined.Current,combined.Settings,110);
                    if(!surface.IsFrozen)throw new InvalidDataException("STA rendering");
                }).GetAwaiter().GetResult();
            }
            finally{photo.ReleasePreview();pdfSource.ReleasePreview();}
            doc.Scan = PageOverflowScanner.Scan(doc.PrintablePath);
            doc.SourceLayout = SourceLayoutProbe.Probe(doc.File, FileClassifier.GetKind(doc.File) ?? DocKind.Pdf);
            if (!doc.Scan.Scanned) throw new InvalidOperationException(doc.Scan.Error);
            InspectLayout(doc);
            capture("inspection", 1180, 760);
            HidePages();
            var cancelled = new BatchPrinter("Review only", CurrentOptions(), null, null) { CancelRequested = true };
            if (cancelled.Run(new[] { job }).Remaining.Count != 1) throw new InvalidOperationException("Stop queue");
            File.AppendAllText(source, "modified");
            try { doc.ToJob(); throw new InvalidOperationException("Stale job accepted"); }
            catch (IOException) { }
            string temporary = doc.Converted;
            Remove(doc);
            if (File.Exists(temporary)) throw new IOException("Temporary preview not removed");
        }
        finally
        {
            doc?.ReleasePreview();
            final?.ReleasePreview();
            File.Delete(marked);
            File.Delete(source);
            scratch.Delete();
        }
    }
}
