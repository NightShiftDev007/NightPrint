using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using BatchPrintCN;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace NightPrint;

public partial class Desk
{
    static void ExamplePdf(string path)
    {
        using var pdf = new PdfDocument();
        var first = pdf.AddPage();
        var second = pdf.AddPage();
        var font = new PdfDictionary(pdf);
        font.Elements.SetName("/Type","/Font");
        font.Elements.SetName("/Subtype","/Type1");
        font.Elements.SetName("/BaseFont","/Helvetica");
        pdf.Internals.AddObject(font);
        var fonts = new PdfDictionary(pdf);
        fonts.Elements["/Helv"] = font.Reference;
        var resources = new PdfDictionary(pdf);
        resources.Elements["/Font"] = fonts;
        foreach (var page in new[] { first,second })
        {
            page.Resources.Elements["/Font"] = fonts;
            var text = page == first ? "Searchable invoice 013" : "Payment details 042";
            page.Contents.AppendContent().CreateStream(Encoding.ASCII.GetBytes(
                $"BT /Helv 24 Tf 50 740 Td ({text}) Tj ET\n0.1 0.3 0.8 rg 50 714 350 3 re f\n"));
        }
        var items = new PdfArray(pdf);
        first.Elements["/Annots"] = items;
        PdfDictionary Annot(string kind,int x,int y,int width)
        {
            var a = new PdfDictionary(pdf);
            a.Elements.SetName("/Subtype",kind);
            a.Elements.SetName("/Type","/Annot");
            a.Elements.SetRectangle("/Rect",new PdfRectangle(new PdfSharp.Drawing.XRect(x,y,width,32)));
            a.Elements["/P"] = first.Reference;
            pdf.Internals.AddObject(a);
            items.Elements.Add(a.Reference);
            return a;
        }
        var url = new PdfDictionary(pdf);
        url.Elements.SetName("/S","/URI");
        url.Elements.SetString("/URI","https://example.org/invoice");
        Annot("/Link",50,734,132).Elements["/A"] = url;
        Annot("/Link",186,734,120).Elements["/Dest"] = new PdfArray(pdf,new PdfItem[] { second.Reference,new PdfName("/Fit") });
        var field = Annot("/Widget",50,640,215);
        field.Elements.SetName("/FT","/Tx");
        field.Elements.SetString("/T","invoice");
        field.Elements.SetString("/V","INV-013");
        field.Elements.SetString("/DA","/Helv 15 Tf 0 g");
        var normal = new PdfDictionary(pdf);
        normal.Elements.SetName("/Type","/XObject");
        normal.Elements.SetName("/Subtype","/Form");
        normal.Elements["/Resources"] = resources;
        normal.Elements.SetRectangle("/BBox",new PdfRectangle(new PdfSharp.Drawing.XRect(0,0,215,32)));
        normal.CreateStream(Encoding.ASCII.GetBytes("0.9 0.95 1 rg 0 0 215 32 re f 0 g BT /Helv 15 Tf 5 8 Td (INV-013) Tj ET"));
        pdf.Internals.AddObject(normal);
        var ap = new PdfDictionary(pdf);
        ap.Elements["/N"] = normal.Reference;
        field.Elements["/AP"] = ap;
        var form = new PdfDictionary(pdf);
        form.Elements["/Fields"] = new PdfArray(pdf,new PdfItem[] { field.Reference });
        form.Elements["/DR"] = resources;
        pdf.Internals.Catalog.Elements["/AcroForm"] = form;
        pdf.Save(path);
    }

    void ReviewNativePdf(string folder,Action<string,int,int> capture,Action<Task> wait)
    {
        string PathFor(string name) => Path.Combine(folder,name + ".pdf");
        string input = PathFor("invoice");
        ExamplePdf(input);
        var d = Document.Prepare(input);
        try
        {
            ReviewOcr(folder,capture,wait,d);
            var previous = docs.ToArray();
            docs.Clear();
            docs.Add(d);
            current = d;
            RefreshAll();
            ExportDialog(false);
            var choices = ContentStack.Children.OfType<System.Windows.Controls.DockPanel>()
                .SelectMany(row => row.Children.OfType<System.Windows.Controls.ComboBox>()).ToList();
            var action = (System.Windows.Controls.Button)DialogFooter.Children[^1];
            if (choices[1].SelectedIndex != 0 || !action.IsEnabled) throw new InvalidDataException("Native export default");
            capture("native-dialog",1000,650);
            choices[1].SelectedIndex = 1;
            if (action.IsEnabled) throw new InvalidDataException("Missing flatten confirmation");
            choices[1].SelectedIndex = 2;
            if (choices[0].SelectedIndex != 1 || choices[0].IsEnabled || !action.IsEnabled)
                throw new InvalidDataException("Original must be separate");
            capture("copy-dialog",1000,650);
            choices[1].SelectedIndex = 0;
            if (!choices[0].IsEnabled || choices[0].SelectedIndex != 0) throw new InvalidDataException("Output mode lost");
            CloseDialog();
            docs.Clear();
            docs.AddRange(previous);
            current = previous[0];
            RefreshAll();
            var o = CurrentOptions();
            o.Orientation = OrientationMode.Portrait;
            o.Color = ColorMode.Color;
            d.Overrides = WatchRules.TemplateToOverride(o);
            RunPlan[] Jobs() => OutputPlan(new[] { d },true);
            void Write(string name, PdfMode mode = PdfMode.Native) =>
                wait(WritePdf(PathFor(name),Jobs(),false,true,true,null,mode));
            Write("invoice-copy",PdfMode.Original);
            if (!File.ReadAllBytes(input).SequenceEqual(File.ReadAllBytes(PathFor("invoice-copy"))))
                throw new InvalidDataException("Original copy bytes changed.");
            d.Copies = 2;
            Write("native");
            using (var result = PdfReader.Open(PathFor("native"),PdfDocumentOpenMode.Import))
            {
                if (result.PageCount != 4 || result.Internals.Catalog.Elements.GetDictionary("/AcroForm").Elements.GetArray("/Fields").Elements.Count != 2 ||
                    result.Pages[0].Elements.GetArray("/Annots").Elements.Count != 3 ||
                    result.Pages[2].Elements.GetArray("/Annots").Elements.Count != 3)
                    throw new InvalidDataException("Native links or AcroForm missing.");
            }
            d.Copies = 1;
            d.Skipped.Add(1);
            Write("subset");
            using (var result = PdfReader.Open(PathFor("subset"),PdfDocumentOpenMode.Import))
                if (result.PageCount != 1 || result.Pages[0].Elements.GetArray("/Annots").Elements.Count != 2)
                    throw new InvalidDataException("Retained a link to an omitted page.");
            d.Skipped.Clear();
            d.Rotation = 90;
            d.Overrides.PagesPerSheet = 2;
            Write("native-rotated");
            if (PdfRaster.PageCount(PathFor("native-rotated")) != 1) throw new InvalidDataException("Native N-up mismatch.");
        }
        finally { d.ReleasePreview(); }
    }
}
