using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;

namespace NightPrint;

public partial class Desk
{
    sealed partial class NativePdf
    {
        static PdfItem Inherited(PdfDictionary widget,string key)
        {
            for (int i=0; widget != null && i<64; i++,widget=Dict(widget.Elements["/Parent"]))
                if (widget.Elements[key] is { } value) return value;
            return null;
        }

        static Dictionary<string,PdfItem> Destinations(PdfDocument source)
        {
            var result = new Dictionary<string,PdfItem>(StringComparer.Ordinal);
            var catalog = source.Internals.Catalog;
            if (Dict(catalog.Elements["/Dests"]) is { } old)
                foreach (var key in old.Elements.Keys) result[key.TrimStart('/')] = old.Elements[key];
            var visited = new HashSet<PdfDictionary>();
            void ReadNames(PdfDictionary node,int depth)
            {
                if (node == null || depth > 64 || !visited.Add(node)) return;
                if (ArrayOf(node.Elements["/Names"]) is { } pairs)
                    for (int i=0; i+1<pairs.Elements.Count; i+=2)
                        if (TextOf(pairs.Elements[i]) is string name) result[name] = pairs.Elements[i+1];
                if (ArrayOf(node.Elements["/Kids"]) is { } kids)
                    foreach (var child in kids.Elements.Items) ReadNames(Dict(child),depth+1);
            }
            if (Dict(catalog.Elements["/Names"]) is { } names) ReadNames(Dict(names.Elements["/Dests"]),0);
            return result;
        }

        bool CopyLink(PdfDictionary annotation,PdfDictionary dest,int copy, Dictionary<int,int> indexes,
            Dictionary<string,PdfItem> names,Dictionary<(int,int),Placement> placements)
        {
            var action = Dict(annotation.Elements["/A"]);
            string type = TextOf(action?.Elements["/S"]);
            if (type == "/URI")
            {
                string url = TextOf(action.Elements["/URI"]);
                if (!Uri.TryCreate(url,UriKind.Absolute,out var uri) || uri.Scheme is not ("http" or "https" or "mailto"))
                    return false;
                var target = new PdfDictionary(output);
                target.Elements.SetName("/S","/URI");
                target.Elements["/URI"] = Import(action.Elements["/URI"]);
                dest.Elements["/A"] = target;
            }
            else
            {
                var target = annotation.Elements["/Dest"] ?? (type == "/GoTo" ? action.Elements["/D"] : null);
                if (TextOf(target) is string name) names.TryGetValue(name.TrimStart('/'),out target);
                if (Dict(target) is { } d) target = d.Elements["/D"];
                var array = ArrayOf(target);
                if (array == null || array.Elements.Count == 0) return false;
                var page = array.Elements[0];
                int index = page is PdfReference r ? indexes.GetValueOrDefault(r.ObjectNumber,-1) :
                    page is PdfInteger number ? number.Value : -1;
                if (!placements.TryGetValue((copy,index),out var to)) return false;
                var b = to.Clip;
                dest.Elements["/Dest"] = new PdfArray(output,new PdfItem[] { to.Target.Reference,new PdfName("/FitR"),
                    new PdfReal(b.X),new PdfReal(b.Y),new PdfReal(b.X+b.W),new PdfReal(b.Y+b.H) });
            }
            dest.Elements["/Border"] = Numbers(0,0,0);
            return true;
        }

        void CopyKeys(PdfDictionary source,PdfDictionary target,params string[] keys)
        {
            foreach (string key in keys)
                if (source.Elements[key] is { } item) target.Elements[key] = Import(item);
        }

        // Widget appearances are separate Form XObjects. Apply the same quadrant rotation
        // as their page without mutating a shared appearance stream.
        PdfItem Appearance(PdfItem item,int rotation)
        {
            if (rotation == 0 || Dict(item) is not { } original) return Import(item);
            var copy = new PdfDictionary(output);
            if (original.Stream == null)
            {
                foreach (string key in original.Elements.Keys) copy.Elements[key] = AppearanceStream(original.Elements[key],rotation);
                return copy;
            }
            return AppearanceStream(item,rotation);
        }

        PdfItem AppearanceStream(PdfItem item,int rotation)
        {
            if (Dict(item) is not { Stream: not null } stream) return Import(item);
            var copy = new PdfDictionary(output);
            CopyKeys(stream,copy,"/Type","/Subtype","/BBox","/Resources","/FormType","/Group","/Filter","/DecodeParms");
            var m = ArrayOf(stream.Elements["/Matrix"]) ?? Numbers(1,0,0,1,0,0);
            var values = Enumerable.Range(0,6).Select(i => m.Elements.GetReal(i)).ToArray();
            for (int i=0;i<6;i+=2)
            {
                double x = values[i], y = values[i+1];
                (values[i],values[i+1]) = rotation switch { 90 => (y,-x), 180 => (-x,-y), _ => (-y,x) };
            }
            copy.Elements["/Matrix"] = Numbers(values);
            copy.CreateStream(stream.Stream.Value);
            return Indirect(copy);
        }

        void CopyAnnotations(PdfDocument source, Dictionary<(int Copy,int Page),Placement> placements,int ordinal)
        {
            var names = Destinations(source);
            var indexes = new Dictionary<int,int>();
            for (int i=0;i<source.PageCount;i++) indexes[source.Pages[i].Reference.ObjectNumber] = i;
            var acro = Dict(source.Internals.Catalog.Elements["/AcroForm"]);
            var sourceFonts = Dict(Dict(acro?.Elements["/DR"])?.Elements["/Font"]);
            var groups = new Dictionary<(int Copy,PdfDictionary Field),PdfDictionary>();
            var aliases = new Dictionary<string,string>();
            var usedNames = new HashSet<string>(StringComparer.Ordinal);
            string RenameFont(Match match)
            {
                string key = match.Value;
                if (aliases.TryGetValue(key,out var known)) return known;
                if (sourceFonts?.Elements[key] is not { } font) return key;
                string alias = "/F" + ordinal + "_" + aliases.Count;
                fonts.Elements[alias] = Import(font);
                return aliases[key] = alias;
            }

            foreach (var (key,placement) in placements)
            {
                var page = source.Pages[key.Page];
                if (ArrayOf(page.Elements["/Annots"]) is not { } annotations) continue;
                foreach (var entry in annotations.Elements.Items)
                {
                    var src = Dict(entry);
                    if (src == null) continue;
                    string kind = TextOf(src.Elements["/Subtype"]);
                    if (kind is not ("/Widget" or "/Link"))
                    {
                        Warn("批注及其他非表单标记未复制");
                        continue;
                    }
                    var rect = src.Elements.GetRectangle("/Rect");
                    var box = placement.Map(new Box(rect.X1,rect.Y1,rect.Width,rect.Height));
                    if (!(box.W>0 && box.H>0)) continue;
                    var widget = new PdfDictionary(output);
                    widget.Elements.SetName("/Type","/Annot");
                    widget.Elements.SetName("/Subtype",kind);
                    widget.Elements["/Rect"] = Numbers(box.X,box.Y,box.X+box.W,box.Y+box.H);
                    widget.Elements["/P"] = placement.Target.Reference;
                    CopyKeys(src,widget,"/F","/Contents");
                    if (kind == "/Link")
                    {
                        if (!CopyLink(src,widget,key.Copy,indexes,names,placements))
                        { Warn("已跳过目标页未导出或不受支持的链接"); continue; }
                    }
                    else
                    {
                        string type = TextOf(Inherited(src,"/FT"));
                        if (type is not ("/Tx" or "/Btn" or "/Ch"))
                        { Warn("已跳过签名框或不受支持的控件"); continue; }
                        var parent = src.Elements["/T"] == null ? Dict(src.Elements["/Parent"]) ?? src : src;
                        if (!groups.TryGetValue((key.Copy,parent),out var field))
                        {
                            field = new PdfDictionary(output);
                            field.Elements.SetName("/FT",type);
                            var name = (TextOf(Inherited(src,"/T")) ?? "field").Replace('.','_');
                            string unique = name;
                            for (int n=2;!usedNames.Add(unique);n++) unique = name+"_"+n;
                            field.Elements["/T"] = new PdfString($"D{ordinal}_C{key.Copy}_{unique}",PdfStringEncoding.Unicode);
                            foreach (string attr in new[] {"/V","/DV","/Ff","/Q","/MaxLen","/Opt","/I","/TI","/TU"})
                                if (Inherited(src,attr) is { } value) field.Elements[attr] = Import(value);
                            var da = TextOf(Inherited(src,"/DA") ?? acro?.Elements["/DA"]);
                            if (!string.IsNullOrEmpty(da))
                                field.Elements.SetString("/DA",Regex.Replace(da,@"/[^\s/]+(?=\s+[\d.]+\s+Tf)",RenameFont));
                            field.Elements["/Kids"] = new PdfArray(output);
                            fields.Elements.Add(Indirect(field));
                            groups[(key.Copy,parent)] = field;
                        }
                        CopyKeys(src,widget,"/AS","/BS","/Border","/C","/H");
                        if (Dict(src.Elements["/AP"]) is { } ap)
                        {
                            var appearances = new PdfDictionary(output);
                            foreach (string state in new[] {"/N","/R","/D"})
                                if (ap.Elements[state] is { } appearance) appearances.Elements[state] = Appearance(appearance,placement.Rotation);
                            widget.Elements["/AP"] = appearances;
                        }
                        if (Dict(src.Elements["/MK"]) is { } mk)
                        {
                            var style = new PdfDictionary(output);
                            CopyKeys(mk,style,"/BC","/BG","/CA","/RC","/AC");
                            style.Elements.SetInteger("/R",(mk.Elements.GetInteger("/R")+360-placement.Rotation)%360);
                            widget.Elements["/MK"] = style;
                        }
                        widget.Elements["/Parent"] = field.Reference;
                        ArrayOf(field.Elements["/Kids"]).Elements.Add(Indirect(widget));
                    }
                    var target = placement.Target;
                    var list = ArrayOf(target.Elements["/Annots"]);
                    if (list == null) target.Elements["/Annots"] = list = new PdfArray(output);
                    list.Elements.Add(Indirect(widget));
                }
            }
        }
    }
}
