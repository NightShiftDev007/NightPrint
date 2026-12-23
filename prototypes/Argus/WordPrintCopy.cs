using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace NightPrint;

// Page geometry in twips. These are document text margins, not printer hardware limits.
internal sealed record WordMargins(int Width, int Height, int Left, int Top, int Right, int Bottom, bool Mirror);

internal sealed class WordPrintCopy : IDisposable
{
    const string Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    const string StrictWord = "http://purl.oclc.org/ooxml/wordprocessingml/main";
    public string Input { get; private set; }
    public WordMargins Margins { get; private set; }
    public bool WithoutMarkup => temporary != null;
    string temporary;

    static XDocument Read(ZipArchiveEntry part)
    {
        using var stream = part.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 64_000_000
        });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    static bool ReviewPart(string name) =>
        name.StartsWith("word/comments", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("word/_rels/comments", StringComparison.OrdinalIgnoreCase);

    static WordMargins ReadMargins(XElement section, XNamespace w, bool mirror)
    {
        var size = section.Element(w + "pgSz");
        var margin = section.Element(w + "pgMar");
        int Value(XElement node, string key) => int.TryParse((string)node?.Attribute(w + key), out int v) ? v : -1;
        int width = Value(size, "w"), height = Value(size, "h");
        int left = Value(margin, "left"), top = Value(margin, "top");
        int right = Value(margin, "right"), bottom = Value(margin, "bottom");
        if (left < 0 || right < 0 || top < 0 || bottom < 0 || (long)left + right >= width ||
            (long)top + bottom >= height || Value(margin, "gutter") > 0) return null;
        return new WordMargins(width, height, left, top, right, bottom, mirror);
    }

    // Resolve markup before either converter paginates. Never crop a rendered page:
    // the balloons have already displaced the text by that point.
    static bool FinalizeStory(XDocument xml, XNamespace w)
    {
        bool changed = false;
        foreach (var node in xml.Descendants().Where(e => e.Name.Namespace == w).ToArray())
        {
            if (node.Document == null) continue;
            var parent = node.Parent;
            switch (node.Name.LocalName)
            {
                case "ins": case "moveTo":
                    var inserted = node.Nodes().ToArray();
                    inserted.Remove();
                    node.ReplaceWith(inserted);
                    break;
                case "del": case "moveFrom":
                    if (parent?.Name == w + "trPr" && parent.Parent?.Name == w + "tr")
                        parent.Parent.Remove();
                    else if (parent?.Name == w + "rPr" && parent.Parent?.Name == w + "pPr" &&
                        parent.Parent.Parent is XElement p && p.Name == w + "p" &&
                        p.ElementsAfterSelf().FirstOrDefault() is XElement next && next.Name == w + "p")
                    {
                        // A deleted paragraph mark joins the two paragraphs.
                        node.Remove();
                        var runs = p.Elements().Where(e => e.Name != w + "pPr").ToArray();
                        foreach (var run in runs) run.Remove();
                        var props = next.Element(w + "pPr");
                        if (props == null) next.AddFirst(runs); else props.AddAfterSelf(runs);
                        p.Remove();
                    }
                    else node.Remove();
                    break;
                case "cellDel":
                    if (parent?.Name == w + "tcPr" && parent.Parent?.Name == w + "tc") parent.Parent.Remove();
                    else node.Remove();
                    break;
                case "commentReference": case "commentRangeStart": case "commentRangeEnd":
                case "annotationRef": case "delText": case "delInstrText":
                case "moveFromRangeStart": case "moveFromRangeEnd": case "moveToRangeStart": case "moveToRangeEnd":
                case "customXmlInsRangeStart": case "customXmlInsRangeEnd":
                case "customXmlDelRangeStart": case "customXmlDelRangeEnd":
                case "customXmlMoveFromRangeStart": case "customXmlMoveFromRangeEnd":
                case "customXmlMoveToRangeStart": case "customXmlMoveToRangeEnd":
                case "rPrChange": case "pPrChange": case "sectPrChange": case "tblPrChange":
                case "tblPrExChange": case "tblGridChange": case "trPrChange": case "tcPrChange":
                case "cellIns": case "cellMerge": case "numberingChange":
                    node.Remove();
                    break;
                default: continue;
            }
            changed = true;
        }
        return changed;
    }

    public static WordPrintCopy Prepare(string source)
    {
        var result = new WordPrintCopy { Input = source };
        using var stream = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var package = new ZipArchive(stream, ZipArchiveMode.Read);
        var changes = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
        bool mirror = false;
        XDocument settings = null;
        var sections = new List<XElement>();
        bool marked = package.Entries.Any(e => ReviewPart(e.FullName));
        foreach (var part in package.Entries)
        {
            string path = part.FullName;
            if (!path.StartsWith("word/", StringComparison.OrdinalIgnoreCase) ||
                !path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || ReviewPart(path) ||
                path.IndexOf('/', 5) >= 0) continue;
            var xml = Read(part);
            XNamespace w = xml.Root.Name.Namespace;
            if (w != Word && w != StrictWord) continue;
            if (xml.Root.Name.LocalName == "settings")
            {
                settings = xml;
                var flag = xml.Root.Element(w + "mirrorMargins");
                mirror = flag != null && (string)flag.Attribute(w + "val") is not ("false" or "off" or "0");
                continue;
            }
            if (FinalizeStory(xml, w)) { marked = true; changes.Add(path, xml); }
            if (xml.Root.Name.LocalName == "document") sections.AddRange(xml.Descendants(w + "sectPr"));
        }
        // Mixed sections cannot be mapped to PDF pages from the XML alone.
        var distinct = sections.Select(s => ReadMargins(s, s.Name.Namespace, mirror)).Distinct().ToArray();
        if (distinct.Length == 1) result.Margins = distinct[0];
        if (!marked) return result;

        if (settings != null)
        {
            var w = settings.Root.Name.Namespace;
            settings.Root.Elements(w + "trackRevisions").Remove();
            settings.Root.Elements(w + "revisionView").Remove();
            changes["word/settings.xml"] = settings;
        }
        foreach (var part in package.Entries.Where(e => e.FullName == "[Content_Types].xml" ||
            e.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) && !ReviewPart(e.FullName)))
        {
            var xml = Read(part);
            var refs = xml.Root.Elements().Where(e =>
                ReviewPart(((string)e.Attribute("PartName") ?? "").TrimStart('/')) ||
                ((string)e.Attribute("Type") ?? "").Split('/').Last().StartsWith("comments", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (refs.Length == 0) continue;
            refs.Remove();
            changes.Add(part.FullName, xml);
        }
        string copy = Path.Combine(Path.GetTempPath(), $"PrintPile-{Guid.NewGuid():N}.docx");
        try
        {
            using var target = ZipFile.Open(copy, ZipArchiveMode.Create);
            result.Input = result.temporary = copy;
            foreach (var part in package.Entries)
            {
                if (ReviewPart(part.FullName)) continue;
                using var dest = target.CreateEntry(part.FullName, CompressionLevel.Fastest).Open();
                if (changes.TryGetValue(part.FullName, out var xml)) xml.Save(dest, SaveOptions.DisableFormatting);
                else
                {
                    using var original = part.Open();
                    original.CopyTo(dest);
                }
            }
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    public void Dispose()
    {
        if (temporary == null) return;
        try { File.Delete(temporary); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
