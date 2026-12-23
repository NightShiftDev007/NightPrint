using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    static byte[] Pixels(BitmapSource source)
    {
        var data=new byte[checked(source.PixelWidth*source.PixelHeight*4)];
        new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0).CopyPixels(data,source.PixelWidth*4,0);
        return data;
    }

    // Four source corners in TL,TR,BR,BL order. Locate extremes relative to the border color.
    static Point[] DetectEdges(BitmapSource image,bool card)
    {
        var bytes=Pixels(image);
        int w=image.PixelWidth,h=image.PixelHeight;
        int Grey(int i)=>(bytes[i]+2*bytes[i+1]+bytes[i+2])/4;
        int bg=(Grey(0)+Grey((w-1)*4)+Grey((h-1)*w*4)+Grey(bytes.Length-4))/4;
        int x0=w,y0=h,x1=0,y1=0,seen=0;
        var corners=new Point[4];
        double a=3,b=-3,c=-3,d=3;
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        {
            int i=(y*w+x)*4;
            if (bytes[i+3]<40 || (card ? Math.Abs(Grey(i)-bg)<34 : Grey(i)>236)) continue;
            x0=Math.Min(x,x0);x1=Math.Max(x,x1);
            y0=Math.Min(y,y0);y1=Math.Max(y,y1);seen++;
            Point p=new((double)x/w,(double)y/h);
            double sum=p.X+p.Y,diff=p.X-p.Y;
            if (sum<a) {a=sum;corners[0]=p;}
            if (diff>b) {b=diff;corners[1]=p;}
            if (sum>c) {c=sum;corners[2]=p;}
            if (diff<d) {d=diff;corners[3]=p;}
        }
        if (x1-x0<w*.08 || y1-y0<h*.03 || seen<12) return null;
        if (card && seen>w*h*.18 && corners.Distinct().Count()==4) return corners;
        double left=Math.Max(0,(double)x0/w-.018), right=Math.Min(1,(double)x1/w+.018);
        double top=Math.Max(0,(double)y0/h-.018), bottom=Math.Min(1,(double)y1/h+.018);
        return new[] {new Point(left,top),new Point(right,top),new Point(right,bottom),new Point(left,bottom)};
    }

    // Project the unit square onto a source quadrilateral and sample the image.
    static BitmapSource Rectify(BitmapSource source,Point[] p)
    {
        int sw=source.PixelWidth,sh=source.PixelHeight;
        Point At(int i)=>new(p[i].X*sw,p[i].Y*sh);
        Point a=At(0),b=At(1),c=At(2),d=At(3);
        int w=Math.Max(1,(int)Math.Max((b-a).Length,(c-d).Length));
        int h=Math.Max(1,(int)Math.Max((d-a).Length,(c-b).Length));
        var v=b-c; var u=d-c; var s=(a-b)+(c-d);
        double det=Vector.CrossProduct(v,u);
        if (Math.Abs(det)<1 || (long)w*h>24000000) throw new InvalidOperationException("请重新选择四个边角。");
        double g=Vector.CrossProduct(s,u)/det,k=Vector.CrossProduct(v,s)/det;
        var data=Pixels(source);
        var dst=new byte[4*w*h];
        for (int y=0;y<h;y++)
        for (int x=0;x<w;x++)
        {
            double i=(x+.5)/w,j=(y+.5)/h,z=1+g*i+k*j;
            int sx=Math.Clamp((int)((a.X+(b.X*(1+g)-a.X)*i+(d.X*(1+k)-a.X)*j)/z),0,sw-1);
            int sy=Math.Clamp((int)((a.Y+(b.Y*(1+g)-a.Y)*i+(d.Y*(1+k)-a.Y)*j)/z),0,sh-1);
            Buffer.BlockCopy(data,4*(sy*sw+sx),dst,4*(y*w+x),4);
        }
        return BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,dst,w*4);
    }

    static BitmapSource AdjustImage(BitmapSource input,Composition s)
    {
        if (s.Enhance==0 && s.Bright==0 && s.Contrast==0) return input;
        var p=Pixels(input);
        for (int i=0;i<p.Length;i+=4)
        {
            double gray=(p[i]+2*p[i+1]+p[i+2])*.25;
            for (int j=0;j<3;j++)
            {
                double n=(s.Enhance==0?p[i+j]:gray);
                n=(n-128)*(1+s.Contrast*.01)+128+s.Bright;
                if (s.Enhance==2) n=n>=s.Threshold?255:0;
                if (s.Enhance==3) n=(n-175)*1.55+188;
                p[i+j]=(byte)Math.Clamp(n,0,255);
            }
        }
        return BitmapSource.Create(input.PixelWidth,input.PixelHeight,96,96,PixelFormats.Bgra32,null,p,input.PixelWidth*4);
    }

    static Rect TargetRect(Composition s,Rect cell,double w,double h,PrintOptions opt,double dx,double dy)
    {
        var natural=ScaledSize(cell.Width,cell.Height,w,h,opt);
        if (s.W>0 || s.H>0)
        {
            double mw=s.W>0?s.W:cell.Width,mh=s.H>0?s.H:cell.Height;
            double scale=Math.Min(mw/w,mh/h);
            natural=s.Keep?(w*scale,h*scale):(mw,mh);
        }
        return new Rect(cell.X+(cell.Width-natural.W)*(s.Align%3)*.5+s.X+dx,
            cell.Y+(cell.Height-natural.H)*(s.Align/3)*.5+s.Y+dy,natural.W,natural.H);
    }

    static string Substitution(string value,Face face)
    {
        var page=face.Cells.FirstOrDefault()?.Source;
        return value.Replace("{文件名}",page?.Doc.Name??face.Title??"")
            .Replace("{页码}",page==null?"":(page.Page+1).ToString())
            .Replace("{总页数}",page?.Doc.Count.ToString()??"")
            .Replace("{全局页码}",face.Index.ToString()).Replace("{全局总页数}",face.Total.ToString())
            .Replace("{套数}",face.Set.ToString()).Replace("{序号}",(face.Cells.FirstOrDefault()?.Position??face.Index).ToString("D3"));
    }

    static (BitmapSource,double,double) TransformLeaf(BitmapSource image,double nw,double nh,Composition s,Leaf leaf,PrintOptions options)
    {
        if (leaf.Corners!=null)
        {
            image=Rectify(image,leaf.Corners);
            nw=nh*image.PixelWidth/image.PixelHeight;
        }
        if (leaf.Crop is Rect crop)
        {
            int sw=image.PixelWidth,sh=image.PixelHeight;
            int x0=(int)(sw*crop.Left),y0=(int)(sh*crop.Top);
            image=new CroppedBitmap(image,new Int32Rect(x0,y0,Math.Clamp((int)(sw*crop.Width),1,sw-x0),Math.Clamp((int)(sh*crop.Height),1,sh-y0)));
            nw*=crop.Width;nh*=crop.Height;
        }
        image=AdjustImage(image,s);
        if (options.Color==ColorMode.BlackWhite) image=new FormatConvertedBitmap(image,PixelFormats.Gray8,null,0);
        return (image,nw,nh);
    }

    BitmapSource RenderFace(Face face,Composition s,int dpi)
    {
        double w=face.Width,h=face.Height,scale=dpi/25.4;
        int width=(int)Math.Round(w*scale),height=(int)Math.Round(h*scale);
        var visual=new DrawingVisual();
        using (var dc=visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(width/w,height/h));
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,w,h));
            if (!face.Pad)
            {
                var targets=new System.Collections.Generic.List<Rect>();
                var cache=new System.Collections.Generic.Dictionary<(Document,int,Rect?,Point[],ColorMode), (BitmapSource,double,double)>();
                foreach (var slot in face.Cells)
                {
                    var leaf=slot.Source;
                    if (leaf.Page<0) continue;
                    var key=(leaf.Doc,leaf.Page,leaf.Crop,leaf.Corners,slot.Options.Color);
                    if (!cache.TryGetValue(key,out var cached))
                    {
                        int sourceDpi=face.Cells.Count>4?Math.Max(45,(int)(dpi*Math.Min(1.0,2.0/Math.Sqrt(face.Cells.Count)))):dpi;
                        var raw=ReadLeaf(leaf.Doc,leaf.Page,sourceDpi);
                        cached=TransformLeaf(raw.Bitmap,raw.W,raw.H,s,leaf,slot.Options);
                        cache[key]=cached;
                    }
                    var (image,nw,nh)=cached;
                    var cell=slot.Bounds;
                    int angle=(leaf.Doc.Angle(slot.Options)+leaf.Rotation)%360;
                    bool turn=angle is 90 or 270;
                    if (s.Turn && ((turn?nh:nw)>(turn?nw:nh))!=((s.W>0?s.W:cell.Width)>(s.H>0?s.H:cell.Height)))
                    {angle=(angle+90)%360;turn=!turn;}
                    if (turn) (nw,nh)=(nh,nw);
                    var rect=TargetRect(s,cell,nw,nh,slot.Options,leaf.X,leaf.Y);
                    targets.Add(rect);
                    double x=rect.X+rect.Width*.5,y=rect.Y+rect.Height*.5;
                    dc.PushClip(new RectangleGeometry(cell));
                    dc.PushTransform(new RotateTransform(angle,x,y));
                    if (s.Fill)
                    {
                        double ratio=turn?rect.Height/rect.Width:rect.Width/rect.Height;
                        int sw=image.PixelWidth,sh=image.PixelHeight;
                        int cw=Math.Clamp((int)(sh*ratio),1,sw),ch=Math.Clamp((int)(sw/ratio),1,sh);
                        image=new CroppedBitmap(image,new Int32Rect((sw-cw)/2,(sh-ch)/2,cw,ch));
                    }
                    dc.DrawImage(image,turn?new Rect(x-rect.Height*.5,y-rect.Width*.5,rect.Height,rect.Width):rect);
                    dc.Pop();
                    if (s.Lines) dc.DrawRectangle(null,new Pen(Brushes.Gray,.18){DashStyle=DashStyles.Dash},rect);
                    dc.Pop();
                }
                if (face.Title=="↑  正面  1")
                {
                    var pen=new Pen(Brushes.Black,.25);
                    dc.DrawLine(pen,new Point(55,170),new Point(155,170));
                    for(int v=0;v<=100;v++) dc.DrawLine(pen,new Point(55+v,170),new Point(55+v,v%10==0?165:168));
                }
                string Format(string t)=>Substitution(t,face).Replace("{日期}",s.Created.ToString("yyyy-MM-dd"));
                void Label(string value,double px,double py,double size,double max,TextAlignment align=TextAlignment.Left,Brush ink=null)
                {
                    if (string.IsNullOrWhiteSpace(value)) return;
                    var text=new FormattedText(value,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                        new Typeface("Segoe UI, Microsoft YaHei UI"),size,ink??Brushes.Black,1)
                    { MaxTextWidth=max,MaxLineCount=1,Trimming=TextTrimming.CharacterEllipsis,TextAlignment=align };
                    dc.DrawText(text,new Point(px,py));
                }
                if (face.Entries!=null)
                {
                    Label(face.Title,16,15,8,w-32);
                    for (int i=0;i<face.Entries.Length;i++)
                    {
                        var pieces=face.Entries[i].Split('\t');
                        double y=34+i*(h-52)/14;
                        Label(pieces[0],16,y,4,w-48);
                        Label(pieces[^1],w-34,y,4,18,TextAlignment.Right);
                        dc.DrawLine(new Pen(Brushes.LightGray,.2),new Point(16,y+7),new Point(w-16,y+7));
                    }
                }
                else if (face.Title!=null)
                {
                    Label(face.Title,12,h*.38,9,w-24,TextAlignment.Center);
                    Label(face.Subtitle,12,h*.49,5,w-24,TextAlignment.Center,Brushes.DimGray);
                }
                if (s.StampWhere switch {1=>face.Index==1,2=>face.Index%2==1,3=>face.Index%2==0,4=>BatchPrinter.ParseRange(s.StampRange,face.Total)?.Contains(face.Index-1)??true,_=>true})
                {
                    if(!s.MarkEach)targets=new(){new Rect(0,0,w,h)};
                    foreach(var area in targets)
                    {
                    double mw=s.Tile?Math.Min(65,area.Width/3):area.Width*.78,mh=s.Tile?28:Math.Min(area.Height,55);
                    dc.PushClip(new RectangleGeometry(area));
                    for (double x=area.X+(s.Tile?mw/2:area.Width/2);x<area.Right;x+=s.Tile?mw:area.Width)
                    for (double y=area.Y+(s.Tile?mh/2:area.Height/2);y<area.Bottom;y+=s.Tile?mh:area.Height)
                    {
                        dc.PushTransform(new RotateTransform(s.StampAngle,x,y));
                        dc.PushOpacity(s.StampAlpha/100d);
                        if (s.Logo!=null)
                        {
                            double factor=Math.Min(mw/s.Logo.PixelWidth,mh/s.Logo.PixelHeight);
                            var lw=s.Logo.PixelWidth*factor;var lh=s.Logo.PixelHeight*factor;
                            dc.DrawImage(s.Logo,new Rect(x-lw*.5,y-lh*.5,lw,lh));
                        }
                        string watermark=Format(s.Watermark);
                        double typeSize=Math.Min(s.Tile?6:15,mw/Math.Max(1,watermark.Length));
                        Label(watermark,x-mw*.5,y-typeSize*.65,typeSize,mw,TextAlignment.Center);
                        dc.Pop();dc.Pop();
                    }
                    dc.Pop();
                    }
                }
                Label(Format(s.Header),8,4,3.4,w-16,TextAlignment.Center);
                Label(Format(s.Footer),8,h-9,3.4,w-16,TextAlignment.Center);
                if (s.Number) Label($"#{face.Set:D2}",w-31,4,3.4,23,TextAlignment.Right);
            }
            dc.Pop();
        }
        var result=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return result;
    }
}
