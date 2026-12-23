using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    enum Kit { Sets, Grid, Layout, Proof, Resume, Manual, Invoice, Card, Photo, Stamp, Book, Edit, Devices, Dispatch, Usage, Explorer, Pdf, Ocr, Calibration }
    sealed class Composition
    {
        public int Sets=1, Sort, Columns=1, Rows=1, Repeat=1, Align=4, Enhance, Threshold=155, CopiesMode;
        public int StampWhere, StampAngle=-32, StampAlpha=18, Bright, Contrast, Direction, Sides, Size;
        public double Left, Right, Top, Bottom, Gap, W, H, X, Y;
        public bool NewFront=true, Separator, Number, Lines, Fill, Turn, Tile, Cross, Grid, Keep=true;
        public bool Cover, Contents, Dividers, Chapters, IndexGroups, Private, SimpleCover=true, Trim, MarkEach;
        public string StampRange="", Watermark="", Header="", Footer="", Title="打印资料", CoverTray="";
        public string LogoPath;
        [System.Text.Json.Serialization.JsonIgnore]
        public BitmapSource Logo;
        public DateTime Created = DateTime.Now;
    }

    sealed record Leaf(Document Doc,int Page,int Rotation=0,Rect? Crop=null,Point[] Corners=null,double X=0,double Y=0)
    {
        public string Label => Page<0 ? "空白页" : $"{Doc.Name}  ·  {Page+1}";
    }
    sealed record Placed(Leaf Source,Rect Bounds,PrintOptions Options,int Position);
    sealed class Face
    {
        public double Width, Height;
        public PrintOptions Options;
        public string Device, Title, Subtitle;
        public string[] Entries;
        public int Set=1, Copy=1, Index, Total, Sheet;
        public bool Back, Break, Pad;
        public readonly List<Placed> Cells=new();
        public IEnumerable<Document> Sources => Cells.Where(c=>c.Source.Page>=0).Select(c=>c.Source.Doc).Distinct();
        public string Label => Title ?? (Pad ? "补白" : Cells.Count==0 ? "空白页" : Cells[0].Source.Label);
    }
    sealed class Studio
    {
        public Kit Tool;
        public Composition Settings = new();
        public List<Leaf> Items = new();
        public readonly Dictionary<Document,string> Routes = new();
        public readonly Dictionary<Document,RunPlan> Runs = new();
        public List<Face> Faces = new();
        public int Position, Selected, Tab=-1;
        public string DefaultDevice;
        public bool Local, AutoRoute, Invalid;
        public readonly List<Bill> Bills=new();
        public readonly HashSet<int> Sent=new();
        public readonly HashSet<int> Fronts=new(),Backs=new();
        public string CheckpointWarning;
        public DateTime LastSave;
        public readonly Stack<List<Leaf>> Steps=new();
        public string A3,ColorDevice,MonoDevice;
        public bool ManualReverse, ManualRotate, ManualShort;
        public Action Refresh;
        public Face Current => Faces.Count == 0 ? null : Faces[Math.Clamp(Position,0,Faces.Count-1)];
    }
    Studio studio;

    static Rect CellBox(double w,double h,int cols,int rows,int k,Composition s,bool regular)
    {
        double pad = regular && cols*rows>1 ? 1.524 : 0;
        double cw = (w-s.Left-s.Right-(cols-1)*s.Gap)/cols;
        double ch = (h-s.Top-s.Bottom-(rows-1)*s.Gap)/rows;
        if (cw<=pad*2 || ch<=pad*2) throw new InvalidOperationException("页边距或间距过大，请缩小数值。");
        return new Rect(s.Left+(k%cols)*(cw+s.Gap)+pad,s.Top+(k/cols)*(ch+s.Gap)+pad,cw-2*pad,ch-2*pad);
    }

    static Face StandardFace(Side side)
    {
        var (w,h)=Dimensions(side);
        var run=side.Run;
        var f=new Face { Width=w, Height=h,Options=run.Options,Copy=side.Copy,Pad=side.Pad };
        BatchPrinter.ComputeGrid(run.Order.PerSide,out int cols,out int rows,out _);
        for (int k=0;!side.Pad && k<run.Order.PerSide;k++)
        {
            int offset=side.Index*run.Order.PerSide+k;
            if (offset>=run.Order.Pages.Length) break;
            var leaf=new Leaf(run.Doc,run.Order.Pages[offset]);
            f.Cells.Add(new Placed(leaf,CellBox(w,h,cols,rows,k,plain,true),run.Options,offset+1));
        }
        return f;
    }
    static readonly Composition plain=new();

    Studio MakeStudio(Kit tool,IEnumerable<Document> selected)
    {
        var m=new Studio { Tool=tool,Local=live,DefaultDevice=DeviceLabel };
        var s=m.Settings;
        s.Size=paper;
        s.Direction=wide?1:0;
        s.Sides=duplex ? shortEdge?2:1:0;
        if (tool is Kit.Grid or Kit.Invoice or Kit.Photo or Kit.Card or Kit.Edit)
        {
            s.Grid=true;
            s.Cross=true;
            s.Sides=0;
            s.Left=s.Right=s.Top=s.Bottom=8;
            s.Gap=4;
        }
        if (tool is Kit.Grid or Kit.Photo) s.Rows=s.Columns=2;
        if (tool is Kit.Invoice or Kit.Card) { s.Rows=2; s.Lines=true; s.Trim=true; s.Direction=0; s.Size=0; }
        if (tool==Kit.Invoice) s.Turn=true;
        if (tool==Kit.Card) { s.W=85.6; s.H=53.98; s.Keep=false; s.Private=true; s.MarkEach=true; s.Watermark="仅供本次申请使用"; }
        if (tool==Kit.Photo) { s.W=25; s.H=35; s.Keep=false; s.Fill=true; s.Lines=true; }
        if (tool==Kit.Layout) s.Left=s.Right=s.Top=s.Bottom=10;
        if (tool==Kit.Sets) { s.Sets=2; s.Sort=1; s.Number=true; }
        if (tool==Kit.Stamp) { s.Watermark="内部资料";s.Footer="{文件名}     {全局页码} / {全局总页数}";s.Bottom=12; }
        if (tool==Kit.Book) {s.Cover=s.Contents=s.Chapters=true;s.Footer="{全局页码}";s.Bottom=12;}
        if (tool==Kit.Manual) {s.Grid=true;s.Sides=1;s.Cross=false;}
        m.AutoRoute=tool==Kit.Dispatch;
        foreach (var run in OutputPlan(selected,true))
        {
            m.Runs[run.Doc]=run;
            foreach (int page in run.Order.Pages) m.Items.Add(new Leaf(run.Doc,page));
        }
        if (tool==Kit.Photo) FitPhotos(m);
        if (tool is Kit.Invoice or Kit.Edit or Kit.Card or Kit.Photo) s.CopiesMode=1;
        return m;
    }

    void FitPhotos(Studio m)
    {
        var s=m.Settings;
        if (s.W<=0 || s.H<=0 || m.Items.Count==0) return;
        var (w,h)=SheetSize(sizes[s.Size],s.Direction==1);
        s.Columns=Math.Clamp((int)((w-s.Left-s.Right+s.Gap)/(s.W+s.Gap)),1,30);
        s.Rows=Math.Clamp((int)((h-s.Top-s.Bottom+s.Gap)/(s.H+s.Gap)),1,30);
        s.Repeat=Math.Max(1,s.Rows*s.Columns/m.Items.Count);
    }

    static (double W,double H) SheetSize(string paperName,bool landscape)
    {
        (double w,double h)=paperName switch
        {
            "A3" => (297,420), "A5" => (148,210), "B5" => (182,257),
            "Letter" => (215.9,279.4), "Legal" => (215.9,355.6), _ => (210,297)
        };
        return landscape ? (h,w):(w,h);
    }

    PrintOptions GridOptions(Composition s,PrintOptions basis)
    {
        var o=basis.Clone();
        o.Paper=kinds[s.Size];o.PaperDisplayName=sizes[s.Size];
        o.Orientation=s.Direction==1?OrientationMode.Landscape:OrientationMode.Portrait;
        o.Duplex=s.Sides==0?DuplexMode.Simplex:s.Sides==1?DuplexMode.LongEdge:DuplexMode.ShortEdge;
        o.PagesPerSheet=1; o.Booklet=false; o.PageParity=PageParityMode.All;
        o.Scale=ScaleMode.FitPage; o.FitToPage=true;
        return o;
    }

    IEnumerable<(List<Leaf> Items,int Set,int Copy)> Blocks(Studio m)
    {
        var s=m.Settings;
        var blocks=new List<List<Leaf>>();
        foreach (var leaf in m.Items)
        {
            if (blocks.Count==0 || blocks[^1][0].Doc!=leaf.Doc) blocks.Add(new());
            blocks[^1].Add(leaf);
        }
        IEnumerable<(List<Leaf>,int,int)> Repeat(List<Leaf> block,int set)
        {
            int copies=s.CopiesMode==1 ? 1:m.Runs[block[0].Doc].Copies;
            for (int n=1;n<=copies;n++) yield return (block,set,n);
        }
        if (s.Sort==0)
        {
            foreach (var block in blocks)
                for (int set=1;set<=s.Sets;set++)
                    foreach (var b in Repeat(block,set)) yield return b;
            yield break;
        }
        foreach (var group in blocks.GroupBy(b=>s.Sort==2 ? b[0].Doc.Group : null))
            for (int set=1;set<=s.Sets;set++)
                foreach (var block in group)
                    foreach (var b in Repeat(block,set)) yield return b;
    }

    List<Face> Compose(Studio m)
    {
        var s=m.Settings;
        var faces=new List<Face>();
        if (m.Items.Count==0) return faces;
        Face open=null;
        int serial=0,lastSet=0;
        string lastGroup=null;
        var headings=new List<(string Title,Face Page)>();
        var toc=new List<Face>();
        var coverOpt=GridOptions(s,CurrentOptions());
        if (s.SimpleCover) coverOpt.Duplex=DuplexMode.Simplex;
        if (s.CoverTray.Length>0) coverOpt.PaperSourceName=s.CoverTray;
        Face Insert(string title,string sub,int set,PrintOptions options,string device)
        {
            open=null;
            var size=SheetSize(options.PaperDisplayName,options.Orientation==OrientationMode.Landscape);
            var f=new Face{Title=title,Subtitle=sub,Set=set,Width=size.W,Height=size.H,Options=options,Device=device,Break=true};
            faces.Add(f);
            return f;
        }
        foreach (var (items,set,copy) in Blocks(m))
        {
            var doc=items[0].Doc;
            var run=m.Runs[doc];
            var opt=s.Grid?GridOptions(s,run.Options):run.Options;
            string device=Route(m,doc,opt);
            bool newGroup=lastGroup!=doc.Group;
            bool newSet=lastSet!=set || s.Sort==2 && newGroup;
            if (newSet && s.NewFront) open=null;
            if (newSet && lastSet>0 && s.Separator) Insert($"第 {set} 套",doc.Group ?? s.Title,set,coverOpt,device);
            if (newSet && s.Cover) Insert(s.Title, s.Number ? $"第 {set} 套" : doc.Group ?? "",set,coverOpt,device);
            if (newSet && s.Contents)
            {
                var members=m.Items.Select(l=>l.Doc).Distinct().Where(d=>s.Sort!=2 || d.Group==doc.Group);
                var names=members.Select(d=>s.IndexGroups?d.Group??"未分组":d.Name).Distinct().ToList();
                foreach (var part in names.Chunk(14))
                {
                    var index=Insert("目录","",set,coverOpt,device);
                    index.Entries=part;
                    toc.Add(index);
                }
            }
            if (s.Dividers && copy==1) Insert(doc.Name,$"{items.Count} 页   ·   {doc.Group}",set,coverOpt,device);
            lastSet=set;lastGroup=doc.Group;
            if (!s.Cross || !s.Grid || s.Chapters && copy==1) open=null;
            int columns=s.Columns,rows=s.Rows;
            if (!s.Grid) BatchPrinter.ComputeGrid(run.Order.PerSide,out columns,out rows,out _);
            bool first=true;
            foreach (var item in items)
            for (int repeat=0;repeat<s.Repeat;repeat++)
            {
                if (faces.Count>100000 || serial>=500000) throw new InvalidOperationException("排版数量过大，请分批处理。");
                if (open==null || open.Cells.Count>=columns*rows || open.Device!=device || open.Options.PaperSourceName!=opt.PaperSourceName ||
                    open.Options.Color!=opt.Color || open.Options.Duplex!=opt.Duplex)
                {
                    var size=s.Grid?SheetSize(opt.PaperDisplayName,s.Direction==1):
                        opt.Orientation!=OrientationMode.Auto || run.Order.PerSide>1 || doc.Picture
                            ? Dimensions(new Side(run,copy,0))
                            : Dimensions(new Side(run with { Order=new SheetOrder(new[]{item.Page},1) },copy,0));
                    open=new Face{Set=set,Copy=copy,Width=size.Item1,Height=size.Item2,Options=opt,Device=device,
                        Break=first && (!s.Cross || newSet && s.NewFront || s.Chapters || s.Dividers)};
                    faces.Add(open);
                }
                if (first) headings.Add((s.IndexGroups?doc.Group??"未分组":doc.Name,open));
                var slot=CellBox(open.Width,open.Height,columns,rows,open.Cells.Count,s,!s.Grid);
                if (s.W>slot.Width+.01 || s.H>slot.Height+.01)
                    throw new InvalidOperationException($"指定尺寸超出单格 {slot.Width:0.#} × {slot.Height:0.#} mm。请调整行列数或边距。");
                open.Cells.Add(new Placed(item,slot,opt,++serial));
                first=false;
            }
        }
        int sheet=0;
        Face prior=null;
        for (int i=0;i<faces.Count;i++)
        {
            var f=faces[i];
            f.Index=i+1; f.Total=faces.Count;
            f.Back=prior!=null && !prior.Back && !f.Break && prior.Device==f.Device && prior.Width==f.Width &&
                prior.Height==f.Height && prior.Options.Duplex!=DuplexMode.Simplex && prior.Options.Duplex==f.Options.Duplex &&
                prior.Options.PaperSourceName==f.Options.PaperSourceName && prior.Options.Color==f.Options.Color;
            if (!f.Back) sheet++;
            f.Sheet=sheet;
            prior=f;
        }
        foreach (var f in toc)
            f.Entries=f.Entries.Select(name=>
            {
                var target=headings.FirstOrDefault(h=>h.Title==name && h.Page.Index>f.Index && h.Page.Set==f.Set);
                return $"{name}\t{target.Page?.Index.ToString() ?? "—"}";
            }).ToArray();
        return faces;
    }
}
