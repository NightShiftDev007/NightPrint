using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    void EditLeaves(Studio m,Action change)
    {
        var before=m.Items.ToList();
        try
        {
            change();
            m.Steps.Push(before);
            InvalidateProgress(m);
            m.Selected=Math.Clamp(m.Selected,0,Math.Max(0,m.Items.Count-1));
            RenderStudio();
            ShowLeaf(m);
        }
        catch(Exception ex){m.Items=before;Message("页面处理失败",ex.Message);}
    }
    static void ShowLeaf(Studio m)
    {
        if(m.Selected>=m.Items.Count)return;
        m.Position=Math.Max(0,m.Faces.FindIndex(f=>f.Cells.Any(c=>ReferenceEquals(c.Source,m.Items[m.Selected]))));
        m.Refresh();
    }
    async void DetectAll(Studio m,bool card)
    {
        if(busy)return;
        bool cancelled=false;
        BeginWork(card?"正在识别四角":"正在检测白边");
        var state=T("");ContentStack.Children.Add(state);
        Finish("取消",()=>cancelled=true);
        try
        {
            var result=new List<Leaf>();
            foreach(var leaf in m.Items)
            {
                if(cancelled)break;
                state.Text=$"{result.Count+1} / {m.Items.Count}   {leaf.Label}";
                Point[] corners=null;
                if(leaf.Page>=0 && leaf.Doc.File!=null)
                {
                    var sample=ReadLeaf(leaf.Doc,leaf.Page,55).Bitmap;
                    sample.Freeze();
                    corners=await System.Threading.Tasks.Task.Run(()=>DetectEdges(sample,card));
                }
                result.Add(leaf with {Corners=corners,Crop=null});
            }
            EndWork();
            if(!cancelled) EditLeaves(m,()=>m.Items=result);
        }
        catch(Exception ex){EndWork();Message("检测失败",ex.Message);}
    }

    static List<Leaf> Interleave(List<Leaf> pages,bool reverse)
    {
        var groups=pages.GroupBy(l=>l.Doc).Select(g=>g.ToList()).ToArray();
        if(groups.Length<2)throw new InvalidOperationException("交错合并至少需要两份文件。");
        if(reverse)for(int i=1;i<groups.Length;i+=2)groups[i].Reverse();
        return Enumerable.Range(0,groups.Max(g=>g.Count)).SelectMany(i=>groups.Where(g=>g.Count>i).Select(g=>g[i])).ToList();
    }

    void PagesPanel(PanelBuilder p,Studio m)
    {
        p.Help("选择原始页或拖动行排序。页面编辑只影响当前排版。跨文件交错时，建议将原文件份数设为各取一份。");
        var list=new ListBox{Height=192,Background=B("Control"),Foreground=B("Ink"),BorderThickness=new Thickness(0)};
        for(int i=0;i<m.Items.Count;i++)
        {
            var leaf=m.Items[i];
            var row=new ListBoxItem{Content=T($"{i+1:D2}   {leaf.Label}",13),Padding=new Thickness(8,5,3,5),ToolTip=leaf.Label,AllowDrop=true,Tag=i};
            Point? point=null;
            row.PreviewMouseLeftButtonDown+=(_,e)=>point=e.GetPosition(row);
            row.MouseMove+=(_,e)=>
            {
                if(point==null || e.LeftButton!=MouseButtonState.Pressed || (e.GetPosition(row)-point.Value).Length<5)return;
                point=null;DragDrop.DoDragDrop(row,new DataObject("PrintPile.Leaf",(int)row.Tag),DragDropEffects.Move);
            };
            row.Drop+=(_,e)=>
            {
                if(e.Data.GetData("PrintPile.Leaf") is not int from || from>=m.Items.Count || from<0)return;
                e.Handled=true;
                EditLeaves(m,()=>{var source=m.Items[from];m.Items.RemoveAt(from);m.Selected=(int)row.Tag;m.Items.Insert(m.Selected,source);});
            };
            list.Items.Add(row);
        }
        if(m.Items.Count>0){list.SelectedIndex=m.Selected;list.ScrollIntoView(list.SelectedItem);}
        list.SelectionChanged+=(_,_)=>{ if(list.SelectedIndex>=0){m.Selected=list.SelectedIndex;ShowLeaf(m);} };
        p.Root.Children.Add(list);
        p.Buttons(("撤销页面编辑",()=>
        {
            if(!m.Steps.TryPop(out var undo))return;
            m.Items=undo;m.Selected=0;InvalidateProgress(m);RenderStudio();
        }),("恢复原顺序",()=>EditLeaves(m,()=>m.Items=m.Runs.Values.SelectMany(r=>r.Order.Pages.Select(v=>new Leaf(r.Doc,v))).ToList())));
        if(m.Items.Count==0)return;
        void Change(Action<Leaf,int> run)
        {
            if(m.Selected<0||m.Selected>=m.Items.Count)return;
            EditLeaves(m,()=>run(m.Items[m.Selected],m.Selected));
        }
        p.Buttons(("旋转 90°",()=>Change((l,i)=>m.Items[i]=l with {Rotation=(l.Rotation+90)%360})),
            ("复制",()=>Change((l,i)=>m.Items.Insert(i+1,l with {}))),
            ("空白页",()=>Change((l,i)=>m.Items.Insert(i+1,new Leaf(l.Doc,-1)))),
            ("删除",()=>Change((_,i)=>m.Items.RemoveAt(i))));
        p.Buttons(("倒序",()=>EditLeaves(m,m.Items.Reverse)),
            ("交错合并",()=>EditLeaves(m,()=>m.Items=Interleave(m.Items,false))),
            ("背面逆序交错",()=>EditLeaves(m,()=>m.Items=Interleave(m.Items,true))));
        p.Buttons(("左右拆页",()=>Change((l,i)=>
        {
            var c=l.Crop??new Rect(0,0,1,1);
            m.Items[i]=l with {Crop=new Rect(c.X,c.Y,c.Width/2,c.Height)};
            m.Items.Insert(i+1,l with {Crop=new Rect(c.X+c.Width/2,c.Y,c.Width/2,c.Height)});
        })),("裁剪 / 四角",()=>CornerDialog(m)),("重置此页",()=>Change((l,i)=>m.Items[i]=new Leaf(l.Doc,l.Page))));
        string range="";
        p.Text("提取位置 1-3,5",range,v=>range=v,2000);
        p.Buttons(("仅保留指定页",()=>EditLeaves(m,()=>
        {
            var r=RangeVerdict.Build(range,m.Items.Count);
            if (r.Mark!=RangeMark.Ok) throw new InvalidOperationException("请输入列表内有效序号。");
            m.Items=r.Pages.Select(i=>m.Items[i-1]).ToList();
        })),("逐页导出",()=>SplitFiles(m)));
        var sources=docs.Where(d=>d.Count>0 && (!live || !d.Placeholder)).ToArray();
        if (sources.Length==0)return;
        var select=p.Pick("插入队列文件",sources.Select(x=>x.Name).ToArray(),0,_=>{});
        p.Buttons(("插入到当前页之后",()=>Change((_,i)=>
        {
            var doc=sources[select.SelectedIndex];
            if (!m.Runs.TryGetValue(doc,out var run))
            {
                var enabled=doc.Enabled;
                try{doc.Enabled=true;run=OutputPlan(new[]{doc},true).Single();m.Runs[doc]=run;}
                finally{doc.Enabled=enabled;}
            }
            m.Items.InsertRange(i+1,run.Order.Pages.Select(pg=>new Leaf(doc,pg)));
        })));
    }

    void CornerDialog(Studio m)
    {
        var leaf=m.Items[m.Selected];
        if(leaf.Page<0)return;
        var image=ReadLeaf(leaf.Doc,leaf.Page,95).Bitmap;
        double factor=Math.Min(600d/image.PixelWidth,365d/image.PixelHeight);
        double w=image.PixelWidth*factor,h=image.PixelHeight*factor;
        var corners=leaf.Corners?.ToArray()??new[]{new Point(0,0),new Point(1,0),new Point(1,1),new Point(0,1)};
        OpenDialog("四角校正与裁剪",690);
        Note("拖动四个蓝色圆点对齐目标边缘。确认后将四边形矫正为矩形，替换此页已有裁剪。");
        var layer=new Canvas{Width=w,Height=h,Margin=new Thickness(10),Background=new ImageBrush(image)};
        ContentStack.Children.Add(layer);
        var frame=new System.Windows.Shapes.Polygon { Stroke=B("Blue"),StrokeThickness=2,Fill=Paint("#20259AFF") };
        layer.Children.Add(frame);
        var dots=new Border[4];
        void Draw()
        {
            frame.Points=new PointCollection(corners.Select(pt=>new Point(pt.X*w,pt.Y*h)));
            for(int i=0;i<4;i++){Canvas.SetLeft(dots[i],corners[i].X*w-8);Canvas.SetTop(dots[i],corners[i].Y*h-8);}
        }
        for(int k=0;k<4;k++)
        {
            int i=k;
            var dot=dots[k]=new Border{Width=16,Height=16,CornerRadius=new CornerRadius(9),Background=B("Blue"),Cursor=Cursors.SizeAll};
            dot.MouseLeftButtonDown+=(_,_)=>dot.CaptureMouse();
            dot.MouseLeftButtonUp+=(_,_)=>dot.ReleaseMouseCapture();
            dot.MouseMove+=(_,e)=>
            {
                if(!dot.IsMouseCaptured)return;
                Point pt=e.GetPosition(layer);
                corners[i]=new Point(Math.Clamp(pt.X/w,0,1),Math.Clamp(pt.Y/h,0,1));Draw();
            };
            layer.Children.Add(dot);
        }
        Draw();
        var warning=T("",12,"Orange");ContentStack.Children.Add(warning);
        DialogFooter.Children.Add(ActionButton("检测边缘",()=>{corners=DetectEdges(image,true)??corners;Draw();}));
        DialogFooter.Children.Add(ActionButton("取消",CloseDialog));
        Finish("应用",()=>
        {
            for(int i=0;i<4;i++) if(Vector.CrossProduct(corners[(i+1)%4]-corners[i],corners[(i+2)%4]-corners[(i+1)%4])<.001)
            {warning.Text="边角不能交叉或重合。";return;}
            CloseDialog();
            EditLeaves(m,()=>m.Items[m.Selected]=leaf with{Crop=null,Corners=corners});
        });
    }
}
