using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BatchPrintCN;
using Microsoft.Win32;

namespace NightPrint;

public partial class Desk
{
    void RenderStudio()
    {
        var m=studio;
        var s=m.Settings;
        var page=PageLayout(KitTitle(m.Tool),$"{m.Runs.Count} 个文件   ·   {m.Items.Count} 个待排页面   ·   "+(live?"本机队列":"模拟打印"),
            Line(ActionButton("工具箱",()=>Navigate(Section.Tools),"\uE8B7"),ActionButton("返回队列",()=>Navigate(Section.Print),"\uE72B")));
        var footer=new DockPanel{Margin=new Thickness(0,12,0,0)};
        DockPanel.SetDock(footer,Dock.Bottom);
        page.Children.Add(footer);
        var commands=Line();
        DockPanel.SetDock(commands,Dock.Right);
        footer.Children.Add(commands);
        var summary=T("",14,"Blue",true);
        summary.Name="OutputUsage";
        footer.Children.Add(summary);
        var body=new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(405)});
        body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(12)});
        body.ColumnDefinitions.Add(new ColumnDefinition());
        page.Children.Add(body);
        var left=new DockPanel();
        body.Children.Add(Box(left,new Thickness(12)));
        var tabs=Line();
        DockPanel.SetDock(tabs,Dock.Top);
        tabs.Margin=new Thickness(0,0,0,9);
        left.Children.Add(tabs);
        var form=new StackPanel{Margin=new Thickness(1,1,10,4)};
        var scroll=new ScrollViewer{Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        left.Children.Add(scroll);
        var viewer=new DockPanel();
        var right=Box(viewer,new Thickness(12),"Stage");
        Grid.SetColumn(right,2);body.Children.Add(right);
        var caption=T("",13,"Sub");
        DockPanel.SetDock(caption,Dock.Top);caption.Margin=new Thickness(6,0,6,9);viewer.Children.Add(caption);
        var nav=Line();nav.HorizontalAlignment=Center;nav.Margin=new Thickness(0,10,0,0);
        DockPanel.SetDock(nav,Dock.Bottom);
        viewer.Children.Add(nav);
        var canvas=new Grid{ClipToBounds=true};
        var image=new Image{Stretch=Stretch.Uniform,Cursor=Cursors.Hand};
        canvas.Children.Add(image);
        var warning=T("",14,"Orange",true);warning.HorizontalAlignment=Center;warning.TextWrapping=TextWrapping.Wrap;
        canvas.Children.Add(warning);viewer.Children.Add(canvas);
        var jump=PageEntry("1","输入输出面序号，回车跳转");
        jump.Width=55;jump.TextAlignment=TextAlignment.Center;
        var total=T("",13,"Sub");
        void Go(int index)
        {
            m.Position=index;
            if (m.Current?.Cells.FirstOrDefault() is {} cell) m.Selected=Math.Max(0,m.Items.IndexOf(cell.Source));
            m.Refresh();
        }
        var prev=Tool("\uE76B","上一面",()=>Go(m.Position-1));
        var next=Tool("\uE76C","下一面",()=>Go(m.Position+1));
        nav.Children.Add(prev);nav.Children.Add(jump);nav.Children.Add(total);nav.Children.Add(next);
        jump.KeyDown+=(_,e)=>{if(e.Key==Key.Enter && int.TryParse(jump.Text,out int n))Go(n-1);};
        int firstTab=m.Tool switch { Kit.Edit=>1,Kit.Stamp=>2,Kit.Book=>3,Kit.Dispatch=>4,_=>0 };
        if (m.Tab<0) m.Tab=firstTab;
        void Tab(int index){m.Tab=index;RenderStudio();}
        int tn=0;
        foreach (var name in new[]{"排版","页面","水印","目录","设备"})
        {
            int index=tn++;
            var b=Pill(name,index==m.Tab,()=>Tab(index));b.Padding=new Thickness(15,6,15,6);
            tabs.Children.Add(b);
        }
        void Guard(Action run)
        {
            if (m.Invalid || busy || m.Faces.Count==0) return;
            try {run();}catch(Exception ex){Message("排版错误",ex.Message);}
        }
        commands.Children.Add(ActionButton("加入队列",()=>Guard(()=>SaveComposition(m,true))));
        commands.Children.Add(ActionButton("导出 PDF",()=>Guard(()=>SaveComposition(m,false))));
        commands.Children.Add(ActionButton("试打 / 补打",()=>Guard(()=>RangeDialog(m))));
        commands.Children.Add(ActionButton(m.Tool==Kit.Manual?"手动双面":live?"检查并打印":"检查并模拟",()=>Guard(()=>
        {
            if (m.Tool==Kit.Manual) ManualDialog(m);
            else CheckSheets(m,m.Faces,"完整任务");
        }),"\uE749",true));
        m.Refresh=()=>
        {
            if (studio!=m || section!=Section.Studio) return;
            try
            {
                m.Invalid=true;
                m.Faces=Compose(m);
                if (m.Faces.Count==0) throw new InvalidOperationException("没有页面，请撤销删除或插入页面。");
                m.Position=Math.Clamp(m.Position,0,m.Faces.Count-1);
                var f=m.Current;
                image.Source=RenderFace(f,s,85);
                caption.Text=$"{f.Width:0.#} × {f.Height:0.#} mm   ·   第 {f.Sheet} 张{(f.Back?"背":"正")}面   ·   第 {f.Set} 套   ·   {f.Label}   ·   {f.Device}";
                caption.ToolTip=caption.Text;
                summary.Text=$"{m.Faces.Count} 面   ·   {m.Faces[^1].Sheet} 张纸";
                jump.Text=(m.Position+1).ToString(); total.Text=$"  /  {m.Faces.Count} 面 ";
                prev.IsEnabled=m.Position>0;next.IsEnabled=m.Position+1<m.Faces.Count;
                m.Invalid=false;warning.Text="";
            }
            catch(Exception ex)
            {
                image.Source=null;summary.Text="请调整排版参数";caption.Text="";warning.Text=ex.Message;
                m.Invalid=true;
            }
            commands.IsEnabled=!m.Invalid;
        };
        Point? start=null;
        Placed moving=null;
        Point PaperPoint(Point pt)
        {
            double scale=Math.Min(image.ActualWidth/m.Current.Width,image.ActualHeight/m.Current.Height);
            return new Point((pt.X-image.ActualWidth/2)/scale+m.Current.Width/2,(pt.Y-image.ActualHeight/2)/scale+m.Current.Height/2);
        }
        image.MouseLeftButtonDown+=(_,e)=>
        {
            if (m.Invalid || m.Current==null) return;
            start=PaperPoint(e.GetPosition(image));
            moving=m.Current.Cells.FirstOrDefault(c=>c.Bounds.Contains(start.Value));
            if (moving!=null) image.CaptureMouse();
        };
        image.MouseLeftButtonUp+=(_,e)=>
        {
            image.ReleaseMouseCapture();
            if (moving==null || !start.HasValue || m.Invalid) return;
            var end=PaperPoint(e.GetPosition(image));
            var delta=end-start.Value;
            int index=m.Items.IndexOf(moving.Source);
            if (index>=0)
            {
                m.Selected=index;
                if (delta.Length>1)
                {
                    var other=m.Current.Cells.FirstOrDefault(c=>c.Bounds.Contains(end));
                    m.Steps.Push(m.Items.ToList());
                    if (other!=null && other!=moving && m.Items.IndexOf(other.Source) is int j && j>=0)
                        (m.Items[index],m.Items[j])=(m.Items[j],m.Items[index]);
                    else m.Items[index]=moving.Source with {X=moving.Source.X+delta.X,Y=moving.Source.Y+delta.Y};
                    InvalidateProgress(m);
                }
                if (m.Tab==1) RenderStudio(); else m.Refresh();
            }
            moving=null;start=null;
        };
        var panel=new PanelBuilder(this,form,()=>{InvalidateProgress(m);m.Refresh();});
        if (m.Tab==0) BasicPanel(panel,m);
        if (m.Tab==1) PagesPanel(panel,m);
        if (m.Tab==2) StampPanel(panel,m);
        if (m.Tab==3) BookPanel(panel,m);
        if (m.Tab==4) RoutePanel(panel,m);
        m.Refresh();
    }

    static void InvalidateProgress(Studio m)
    {
        m.Sent.Clear();m.Fronts.Clear();m.Backs.Clear();
    }

    sealed class PanelBuilder
    {
        readonly Desk desk;
        readonly Action refresh;
        internal readonly StackPanel Root;
        public PanelBuilder(Desk desk,StackPanel root,Action refresh) {this.desk=desk;Root=root;this.refresh=refresh;}
        public void Heading(string title)
        {
            var label=desk.T(title,14,"Ink",true);
            label.Margin=new Thickness(3,12,0,6);
            Root.Children.Add(label);
        }
        public void Help(string info)
        {
            var label=desk.T(info,12,"Sub"); label.TextWrapping=TextWrapping.Wrap;label.LineHeight=19;
            label.Margin=new Thickness(3,6,0,5);Root.Children.Add(label);
        }
        public void Field(string title, FrameworkElement element)
        {
            var row=new DockPanel{Margin=new Thickness(3,3,0,3)};
            row.Children.Add(desk.T(title,13,"Sub"));element.HorizontalAlignment=HorizontalAlignment.Right;row.Children.Add(element);
            Root.Children.Add(row);
        }
        public ComboBox Pick(string title,string[] values,int index,Action<int> set,double width=198)
        {
            var input=new ComboBox{ItemsSource=values,SelectedIndex=index,Width=width};
            input.SelectionChanged+=(_,_)=>{if(input.SelectedIndex>=0){set(input.SelectedIndex);refresh();}};
            Field(title,input);return input;
        }
        public void Flag(string title,bool value,Action<bool> set)
        {
            var input=new CheckBox{Content=desk.Local(title),IsChecked=value,Margin=new Thickness(2,5,0,5)};
            input.Click+=(_,_)=>{set(input.IsChecked==true);refresh();};
            Root.Children.Add(input);
        }
        public TextBox Text(string title,string value,Action<string> set,int limit=140)
        {
            var input=new TextBox{Text=value??"",Width=205,MaxLength=limit};
            void Apply(){if(input.Text==value)return;value=input.Text;set(value);refresh();}
            input.LostKeyboardFocus+=(_,_)=>Apply();
            input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter) Apply();};
            Field(title,input);
            return input;
        }
        TextBox Numeric(double value,Action<double> set,double min,double max,bool whole,int width)
        {
            var input=desk.PageEntry(value.ToString("0.###"),$"{min} – {max}");input.Width=width;input.Height=32;
            input.GotKeyboardFocus+=(_,_)=>input.SelectAll();
            void Apply()
            {
                if (double.TryParse(input.Text,out var n) && double.IsFinite(n) && n>=min && n<=max)
                {
                    if(whole)n=Math.Round(n);
                    if(value!=n){value=n;set(n);refresh();}
                }
                input.Text=value.ToString("0.###");
            }
            input.LostKeyboardFocus+=(_,_)=>Apply();
            input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter)Apply();};
            return input;
        }
        public void Num(string name,double value,Action<double> set,double min=0,double max=420)=>Field(name,Numeric(value,set,min,max,false,120));
        public void Count(string name,int value,Action<int> set,int min=1,int max=99)=>Field(name,Numeric(value,n=>set((int)n),min,max,true,120));
        public void Pair(string name,double a,double b,Action<double> left,Action<double> right,double min=0,double max=420)
            =>Field(name,Line(Numeric(a,left,min,max,false,86),desk.T("  /  ",13,"Sub"),Numeric(b,right,min,max,false,86)));
        public void Buttons(params (string Title,Action Click)[] actions)
        {
            var row=new WrapPanel{Margin=new Thickness(-5,4,0,2)};
            foreach(var item in actions)
            {
                var b=desk.ActionButton(item.Title,item.Click);
                b.Padding=new Thickness(9,0,9,0); b.Margin=new Thickness(7,2,0,2);
                row.Children.Add(b);
            }
            Root.Children.Add(row);
        }
    }

    void BasicPanel(PanelBuilder p,Studio m)
    {
        var s=m.Settings;
        if(m.Tool==Kit.Invoice)
        {
            p.Buttons(("识别并核对发票",()=>ReadBills(m)),("查看汇总",()=>BillDialog(m)));
            p.Help("优先读取文字层，扫描件使用离线 OCR。疑似重复项需要人工核对。");
        }
        if(m.Tool==Kit.Proof || m.Tool==Kit.Resume)
            p.Buttons(("选择试打或续打范围",()=>RangeDialog(m)),("补打当前纸张",()=>ReprintSheet(m)));
        if(m.Tool==Kit.Manual)
        {
            p.Help("按纸张生成两个单面任务，正面完成后再确认背面。请先用测试纸确定放纸方式。");
            p.Buttons(("打印机校准",()=>Calibration(m.DefaultDevice)),("翻纸设置",()=>ManualDialog(m)));
        }
        if(m.Tool==Kit.Card)
        {
            p.Flag("隐私模式 · 不记录此次排版打印历史",s.Private,v=>s.Private=v);
            p.Help("原队列的源文件路径仍受任务自动保存设置管理。先核对自动检测的四角，必要时在「页面」中修正。");
        }
        if(m.Tool==Kit.Sets)
        {
            p.Heading("套数与顺序");
            p.Pick("出纸顺序",new[]{"按文件","整套循环","按分组循环"},s.Sort,i=>s.Sort=i);
            p.Count("套数",s.Sets,i=>s.Sets=i);
            p.Flag("每套从新纸张正面开始",s.NewFront,v=>s.NewFront=v);
            p.Flag("每套之间插入分隔页",s.Separator,v=>s.Separator=v);
            p.Flag("标注套号",s.Number,v=>s.Number=v);
        }
        if(m.Tool is Kit.Card or Kit.Photo)
        {
            string[] names={"自定义","身份证 / 银行卡","一寸","二寸","小二寸","5 寸","6 寸","7 寸","A4 营业执照"};
            (double w,double h)[] presets={(0,0),(85.6,53.98),(25,35),(35,49),(33,48),(89,127),(102,152),(127,178),(210,297)};
            p.Pick("成品尺寸",names,Math.Max(0,Array.FindIndex(presets,t=>t.w==s.W && t.h==s.H)),i=>
            {
                (s.W,s.H)=presets[i];
                if(i==8){s.Left=s.Right=s.Top=s.Bottom=0;s.Columns=s.Rows=1;}
                if(m.Tool==Kit.Photo) FitPhotos(m);
                else s.Rows=i==1?2:1;
                RenderStudio();
            });
            if(m.Tool==Kit.Photo)p.Buttons(("按尺寸铺满",()=>{FitPhotos(m);InvalidateProgress(m);RenderStudio();}));
        }
        p.Heading("版面与纸张");
        p.Pick("原文件份数",new[]{"按队列份数","各取一份"},s.CopiesMode,i=>s.CopiesMode=i);
        if (m.Tool!=Kit.Manual)
            p.Flag("统一版面与纸张",s.Grid,v=>{s.Grid=v;RenderStudio();});
        if (s.Grid)
        {
            p.Pick("纸张",sizes,s.Size,i=>s.Size=i);
            p.Pick("方向",new[]{"纵向","横向"},s.Direction,i=>s.Direction=i);
            if(m.Tool!=Kit.Manual)p.Pick("双面",new[]{"单面","长边翻转","短边翻转"},s.Sides,i=>s.Sides=i);
            p.Flag("连续填充不同文件",s.Cross,v=>s.Cross=v);
            p.Pick("快速拼版",new[]{"自定义","1 版","2 版","4 版","6 版","8 版","9 版","16 版"},0,i=>
            {
                if(i==0)return;
                (s.Columns,s.Rows)=new[]{(1,1),(1,1),(1,2),(2,2),(2,3),(2,4),(3,3),(4,4)}[i];
                RenderStudio();
            });
            p.Count("列数",s.Columns,n=>s.Columns=n,1,30);
            p.Count("行数",s.Rows,n=>s.Rows=n,1,30);
            p.Count("每页内容重复次数",s.Repeat,n=>s.Repeat=n,1,900);
            p.Num("格间距 (mm)",s.Gap,v=>s.Gap=v);
            p.Flag("自动旋转以适应单格",s.Turn,v=>s.Turn=v);
            p.Flag("裁剪辅助线",s.Lines,v=>s.Lines=v);
        }
        p.Heading("尺寸与位置 · 毫米");
        p.Pair("成品宽 / 高",s.W,s.H,v=>s.W=v,v=>s.H=v);
        p.Flag("锁定比例",s.Keep,v=>s.Keep=v);
        p.Flag("裁剪居中填满",s.Fill,v=>s.Fill=v);
        p.Pair("左 / 右边距",s.Left,s.Right,v=>s.Left=v,v=>s.Right=v);
        p.Pair("上 / 下边距",s.Top,s.Bottom,v=>s.Top=v,v=>s.Bottom=v);
        p.Pair("水平 / 垂直偏移",s.X,s.Y,v=>s.X=v,v=>s.Y=v,-300,300);
        p.Pick("对齐",new[]{"左上","中上","右上","左中","居中","右中","左下","中下","右下"},s.Align,i=>s.Align=i);
        p.Buttons(("读取设备可打印边距",()=>UsePrinterMargins(m)),("重置偏移",()=>{s.X=s.Y=0; InvalidateProgress(m);RenderStudio();}));
        p.Help("宽高设为 0 时自动计算。拖动预览内容可微调位置，拖到其他格可交换页面。超出单格的部分会裁切。");
        p.Heading("图片与扫描件");
        p.Buttons(("自动去白边",()=>DetectAll(m,false)),("检测证件四角",()=>DetectAll(m,true)),("清除裁剪",()=>EditLeaves(m,()=>m.Items=m.Items.Select(x=>x with {Corners=null,Crop=null}).ToList())));
        p.Pick("图像增强",new[]{"原色","灰度","黑白二值化","扫描增强"},s.Enhance,i=>s.Enhance=i);
        p.Count("亮度",s.Bright,i=>s.Bright=i,-100,100);
        p.Count("对比度",s.Contrast,i=>s.Contrast=i,-100,100);
        p.Count("二值化阈值",s.Threshold,i=>s.Threshold=i,1,254);
    }

    void StampPanel(PanelBuilder p,Studio m)
    {
        var s=m.Settings;
        p.Heading("水印");
        p.Text("文字",s.Watermark,v=>s.Watermark=v);
        p.Buttons(("选择图片水印",()=>
        {
            var pick=new OpenFileDialog{Filter="图片|*.jpg;*.jpeg;*.png;*.bmp"};
            if(pick.ShowDialog(this)!=true)return;
            try
            {
                s.Logo=BitmapFrame.Create(new Uri(pick.FileName),BitmapCreateOptions.IgnoreImageCache,BitmapCacheOption.OnLoad);
                s.LogoPath=pick.FileName;s.Logo.Freeze(); InvalidateProgress(m);m.Refresh();
            }catch(Exception ex){Message("图片不可用",ex.Message);}
        }),("移除图片",()=>{s.Logo=null;s.LogoPath=null;InvalidateProgress(m);m.Refresh();}));
        p.Flag("在每个成品上分别添加",s.MarkEach,v=>s.MarkEach=v);
        p.Flag("平铺水印",s.Tile,v=>s.Tile=v);
        p.Count("倾斜角度",s.StampAngle,v=>s.StampAngle=v,-180,180);
        p.Count("不透明度 (%)",s.StampAlpha,v=>s.StampAlpha=v,0,100);
        p.Pick("生效范围",new[]{"全部","首页","奇数面","偶数面","指定面"},s.StampWhere,v=>s.StampWhere=v);
        p.Text("指定面",s.StampRange,v=>s.StampRange=v);
        p.Heading("页眉与页脚");
        p.Text("页眉",s.Header,v=>s.Header=v);
        p.Text("页脚",s.Footer,v=>s.Footer=v);
        p.Help("可用变量  {文件名}  {页码}  {总页数}  {全局页码}  {全局总页数}  {日期}  {套数}  {序号}。多版时文件信息取首个页位，连续页码按输出面计算。");
        p.Buttons(("连续编页",()=>{s.Footer="{全局页码} / {全局总页数}"; s.Bottom=Math.Max(12,s.Bottom);InvalidateProgress(m);RenderStudio();}));
    }

    void BookPanel(PanelBuilder p,Studio m)
    {
        var s=m.Settings;
        p.Heading("资料装订");
        p.Text("封面标题",s.Title,v=>s.Title=v);
        p.Flag("生成封面",s.Cover,v=>s.Cover=v);
        p.Flag("封面及目录单面",s.SimpleCover,v=>s.SimpleCover=v);
        p.Flag("按实际输出面生成目录",s.Contents,v=>s.Contents=v);
        p.Flag("按分组编目",s.IndexGroups,v=>s.IndexGroups=v);
        p.Flag("文件之间插入分隔页",s.Dividers,v=>s.Dividers=v);
        p.Flag("每个章节从正面开始",s.Chapters,v=>s.Chapters=v);
        p.Text("封面纸盒名称",s.CoverTray,v=>s.CoverTray=v);
        p.Help("目录页码包含封面和目录本身。纸张背面留白不计页码。正文使用源文件或全局纸盒。");
    }
}
