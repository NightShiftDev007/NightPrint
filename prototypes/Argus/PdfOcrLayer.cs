using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Drawing;

namespace NightPrint;

public partial class Desk
{
    sealed partial class NativePdf
    {
        readonly Dictionary<int,OfflineOcr.Result> pageText = new();
        readonly Dictionary<Rune,int> codes = new();
        PdfReference ocrFont;
        int recognized, existing, empty;

        // Each selected source page is read once per file, even for repeated copies.
        void AddOcr(OfflineOcr ocr, Document doc, int index, Placement placement, double width, double height, StringBuilder commands)
        {
            if (ocr == null || doc.File == null) return;
            if (!pageText.TryGetValue(index,out var result))
            {
                result = ocr.Read(doc,index);
                pageText[index] = result;
                if (result.Existing) existing++;
                else if (result.Lines.Count == 0) empty++;
                else recognized++;
            }
            if (result.Lines.Count == 0) return;
            if (ocrFont == null) ocrFont = Indirect(new PdfDictionary(output));
            var resources = placement.Target.Resources;
            var fontsOnPage = resources.Elements.GetDictionary("/Font");
            if (fontsOnPage == null) resources.Elements["/Font"] = fontsOnPage = new PdfDictionary(output);
            fontsOnPage.Elements["/LocalOCR"] = ocrFont;
            commands.Append($"q {placement.Clip.Clip} {placement.Command} BT /LocalOCR 1 Tf 3 Tr\n");
            foreach (var line in result.Lines)
            {
                double left = line.Left*width, bottom = (1-line.Top-line.Height)*height;
                double w = line.Width*width, h = line.Height*height;
                // PDF clipping only hides glyphs visually. Never emit text from
                // outside a cell cropped by the user's print scale.
                var visible = placement.Map(new Box(left,bottom,w,h));
                double area = Math.Abs(placement.A*placement.D-placement.B*placement.C)*w*h;
                if (visible.W<=0 || visible.H<=0 || visible.W*visible.H < area*.9999) continue;
                var hex = new StringBuilder();
                foreach (var rune in line.Text.EnumerateRunes())
                {
                    if (Rune.IsControl(rune)) continue;
                    if (!codes.TryGetValue(rune,out int id))
                    {
                        id = codes.Count+1;
                        if (id > 65535) throw new IOException("OCR 字符种类过多，请分批导出。");
                        codes.Add(rune,id);
                    }
                    hex.Append(id.ToString("X4"));
                }
                if (hex.Length == 0) continue;
                // The embedded glyphless font has an advance of half an em.
                commands.Append($"{F(8*w/hex.Length)} 0 0 {F(h)} {F(left)} {F(bottom)} Tm <{hex}> Tj\n");
            }
            commands.Append("ET Q\n");
        }

        void DescribeRecognition(bool english)
        {
            Warn(english ? $"Offline OCR: {recognized} recognized, {existing} already searchable, {empty} with no text detected." :
                $"离线 OCR  ·  识别 {recognized} 页，已有文字 {existing} 页，未识别到文字 {empty} 页。");
        }

        // Tesseract's tiny glyphless TrueType font and a per-export ToUnicode map
        // keep the visible scan intact while making Chinese and Latin text selectable.
        void CompleteOcrFont()
        {
            if (ocrFont == null) return;
            PdfReference StreamObject(byte[] data,bool fontFile = false)
            {
                var stream = new PdfDictionary(output);
                if (fontFile) stream.Elements.SetInteger("/Length1",data.Length);
                stream.CreateStream(data);
                stream.Stream.Zip();
                return Indirect(stream);
            }
            var map = new StringBuilder("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n" +
                "/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n" +
                "/CMapName /LocalOCR-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
            var gids = new byte[(codes.Count+1)*2];
            foreach (var chunk in codes.Chunk(100))
            {
                map.Append($"{chunk.Length} beginbfchar\n");
                foreach (var (rune,id) in chunk)
                {
                    gids[2*id+1] = 1;
                    var unicode = Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(rune.ToString()));
                    map.Append($"<{id:X4}> <{unicode}>\n");
                }
                map.Append("endbfchar\n");
            }
            map.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
            var descriptor = new PdfDictionary(output);
            descriptor.Elements.SetName("/Type","/FontDescriptor");
            descriptor.Elements.SetName("/FontName","/GlyphLessFont");
            descriptor.Elements.SetInteger("/Flags",5);
            descriptor.Elements["/FontBBox"] = Numbers(0,-1,500,1000);
            descriptor.Elements.SetInteger("/Ascent",1000);
            descriptor.Elements.SetInteger("/CapHeight",1000);
            descriptor.Elements.SetInteger("/Descent",-1);
            descriptor.Elements.SetInteger("/ItalicAngle",0);
            descriptor.Elements.SetInteger("/StemV",80);
            descriptor.Elements["/FontFile2"] = StreamObject(File.ReadAllBytes(Path.Combine(OfflineOcr.DataFolder,"pdf.ttf")),true);
            var system = new PdfDictionary(output);
            system.Elements.SetString("/Registry","Adobe");
            system.Elements.SetString("/Ordering","Identity");
            system.Elements.SetInteger("/Supplement",0);
            var cid = new PdfDictionary(output);
            cid.Elements.SetName("/Type","/Font");
            cid.Elements.SetName("/Subtype","/CIDFontType2");
            cid.Elements.SetName("/BaseFont","/GlyphLessFont");
            cid.Elements.SetInteger("/DW",500);
            cid.Elements["/CIDSystemInfo"] = system;
            cid.Elements["/CIDToGIDMap"] = StreamObject(gids);
            cid.Elements["/FontDescriptor"] = Indirect(descriptor);
            var root = (PdfDictionary)ocrFont.Value;
            root.Elements.SetName("/Type","/Font");
            root.Elements.SetName("/Subtype","/Type0");
            root.Elements.SetName("/BaseFont","/GlyphLessFont");
            root.Elements.SetName("/Encoding","/Identity-H");
            root.Elements["/DescendantFonts"] = new PdfArray(output,new PdfItem[]{Indirect(cid)});
            root.Elements["/ToUnicode"] = StreamObject(Encoding.ASCII.GetBytes(map.ToString()));
        }

        static PdfRectangle SourceBox(double width,double height) => new(new XRect(0,0,width,height));
    }
}
