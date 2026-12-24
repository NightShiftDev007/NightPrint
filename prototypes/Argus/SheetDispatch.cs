using System;
using System.Collections.Generic;
using System.Drawing.Printing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BatchPrintCN;
using Gdi=System.Drawing;
using GdiFormat=System.Drawing.Imaging.PixelFormat;

namespace NightPrint;

public partial class Desk
{
    sealed record Piece(Face[] Pages,int Pass)
    {
        public Face First=>Pages[0];
        public string Device=>First.Device;
        public bool Duplex=>Pass==0 && Pages.Length==2;
    }
    static List<Piece> Pieces(List<Face> plan,int pass)
    {
        var pieces=new List<Piece>();
        for(int i=0;i<plan.Count;i++)
        {
            var f=plan[i];
            bool pair=pass==0 && !f.Back && i+1<plan.Count && plan[i+1].Back && plan[i+1].Sheet==f.Sheet;
            pieces.Add(new Piece(pair ? new[]{f,plan[++i]}:new[]{f},pass));
        }
        return pieces;
    }

    static void DrawOnPaper(PrintPageEventArgs args,BitmapSource raster,double width,double height,double dx,double dy,bool flip)
    {
        PaintPaper(args.Graphics,raster,width,height,dx-args.PageSettings.HardMarginX*.254,
            dy-args.PageSettings.HardMarginY*.254,flip);
    }

    static void PaintPaper(Gdi.Graphics g,BitmapSource raster,double width,double height,double x,double y,bool flip)
    {
        int w=raster.PixelWidth,h=raster.PixelHeight;
        using var image=new Gdi.Bitmap(w,h,GdiFormat.Format32bppPArgb);
        var pixels=image.LockBits(new Gdi.Rectangle(0,0,w,h),Gdi.Imaging.ImageLockMode.WriteOnly,GdiFormat.Format32bppPArgb);
        try{raster.CopyPixels(Int32Rect.Empty,pixels.Scan0,pixels.Stride*h,pixels.Stride);}
        finally{image.UnlockBits(pixels);}
        if(flip)image.RotateFlip(Gdi.RotateFlipType.Rotate180FlipNone);
        g.PageUnit=Gdi.GraphicsUnit.Millimeter;
        g.DrawImage(image,(float)x,(float)y,(float)width,(float)height);
    }

    int PrintQueueDocument(PrintDocument print,Document doc,PrintJob job,PrintOptions options,DeviceProfile calibration)
    {
        var opt=EffectiveOptions.Resolve(options,job.Override);
        var order=doc.Picture ? new SheetOrder(new[]{0},1) :
            new SheetOrder(PrintPlan.PageSequence(doc.Count,null,job.PageIndexes,opt),opt.Booklet?2:opt.PagesPerSheet);
        if(order.Sides==0)throw new InvalidOperationException("没有可打印页面");
        var run=new RunPlan(doc,opt,order,1);
        int index=0;
        Face face=null;
        print.DefaultPageSettings.Color=opt.Color==ColorMode.Color;
        print.PrinterSettings.Collate=true;
        print.QueryPageSettings+=(_,e)=>
        {
            face=StandardFace(new Side(run,1,index));
            e.PageSettings.Landscape=face.Width>face.Height;
        };
        print.PrintPage+=(_,e)=>
        {
            face??=StandardFace(new Side(run,1,index));
            if (FitsPrintableArea(opt))
            {
                Rect? area = null;
                try { area = PrintableBounds(e.PageSettings.PrintableArea, face.Width, face.Height); }
                catch (System.ComponentModel.Win32Exception) { /* use the live graphics clip below */ }
                if (area == null)
                {
                    var clip = e.Graphics.VisibleClipBounds;
                    clip.Offset(e.PageSettings.HardMarginX, e.PageSettings.HardMarginY);
                    area = PrintableBounds(clip, face.Width, face.Height);
                }
                if (area.HasValue) FitQueueFace(face, area.Value, calibration.X, calibration.Y);
            }
            var bitmap=RenderFace(face,plain,300);
            DrawOnPaper(e,bitmap,face.Width,face.Height,calibration.X,calibration.Y,false);
            face=null;
            e.HasMorePages=++index<order.Sides;
        };
        print.Print();
        return doc.Count;
    }

    static Task RunSheetSta(Action print)
    {
        var task=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var t=new Thread(()=>
        {
            try {print();task.TrySetResult();}
            catch(Exception ex){task.TrySetException(ex);}
        }){IsBackground=true};
        t.SetApartmentState(ApartmentState.STA);t.Start();
        return task.Task;
    }

    static void SendPiece(Piece piece,BitmapSource[] images,DeviceProfile profile,bool flip,string name,string pdfPath)
    {
        var opt=piece.First.Options;
        using var print=new PrintDocument{DocumentName=name,PrintController=new StandardPrintController()};
        var device=print.PrinterSettings;
        device.PrinterName=piece.Device;
        if(!device.IsValid)throw new InvalidOperationException("打印机不可用");
        device.Copies=1;
        device.Duplex=piece.Duplex?(opt.Duplex==DuplexMode.ShortEdge?Duplex.Horizontal:Duplex.Vertical):Duplex.Simplex;
        if(pdfPath!=null)
        {
            device.PrintToFile=true;
            device.PrintFileName=pdfPath;
        }
        var page=print.DefaultPageSettings;
        page.Margins=new Margins(0,0,0,0);
        page.PaperSize=device.PaperSizes.Cast<PaperSize>().First(size=>size.Kind==opt.Paper);
        page.Color=opt.Color==ColorMode.Color;
        page.Landscape=piece.First.Width>piece.First.Height;
        if(!string.IsNullOrWhiteSpace(opt.PaperSourceName))
            page.PaperSource=device.PaperSources.Cast<PaperSource>().First(p=>p.SourceName==opt.PaperSourceName);
        int i=0;
        print.PrintPage+=(_,args)=>
        {
            var f=piece.Pages[i];
            DrawOnPaper(args,images[i],f.Width,f.Height,profile.X,profile.Y,flip);
            args.HasMorePages=++i<images.Length;
        };
        print.Print();
    }

    static bool VirtualPdf(string name)=>name?.Contains("Microsoft Print to PDF",StringComparison.OrdinalIgnoreCase)==true;
    static List<string> InspectPieces(List<Piece> pieces)
    {
        var errors=new List<string>();
        foreach(var device in pieces.GroupBy(p=>p.Device))
        {
            var info=ProbeDevice(device.Key);
            if(info.Blocked){errors.Add($"{info.Name} · {info.State}");continue;}
            foreach(var item in device.DistinctBy(p=>(p.First.Options.Color,p.First.Options.Paper,p.Duplex,p.First.Options.PaperSourceName)))
            {
                var opt=item.First.Options.Clone();
                if(!item.Duplex)opt.Duplex=DuplexMode.Simplex;
                string problem=ValidateDevice(item.Device,opt);
                if(problem.Length>0)errors.Add($"{item.Device} · {problem}");
                if(!string.IsNullOrEmpty(opt.PaperSourceName)&&!info.Trays.Contains(opt.PaperSourceName))
                    errors.Add($"设备 {item.Device} 不含纸盒 {opt.PaperSourceName}");
            }
        }
        return errors;
    }

    async void CheckSheets(Studio m,List<Face> plan,string label,bool trial=false,int manual=0)
    {
        if(m.Local!=live||busy||m.Invalid)return;
        if(plan.Count==0){Message("打印检查","没有待发送的纸张。");return;}
        var pieces=Pieces(plan,manual);
        var errors=new List<string>();
        BeginWork("核对纸张与打印机");
        try
        {
            CheckSources(plan,m.Local);
            if(m.Local)
            {
                if(reviewing) throw new InvalidOperationException("离线检查禁止提交");
                errors=await Task.Run(()=>InspectPieces(pieces));
            }
        }
        catch(Exception ex){errors.Add(ex.Message);}
        finally{EndWork();}
        OpenDialog(m.Local?"确认提交到本机打印队列":"确认模拟打印",660);
        var heading=T($"{label}   ·   {pieces.Count} 张   ·   {plan.Count} 面",15,"Blue",true);
        ContentStack.Children.Add(heading);
        foreach(var g in pieces.GroupBy(p=>p.Device))
        {
            Note($"{Friendly(g.Key)}   ·   {g.Count()} 张   ·   {string.Join("、",g.Select(p=>p.First.Options.PaperDisplayName).Distinct())}");
            if(m.Local && VirtualPdf(g.Key))Note("虚拟打印机按纸张分别保存至 "+OutputFolder+"。需要单个 PDF 时请使用「导出 PDF」。");
        }
        Note("输出面  "+RangeVerdict.PageList(plan.Where(f=>!f.Pad).Select(f=>f.Index).OrderBy(i=>i).ToList(),",",24));
        if(pieces.Any(p=>!p.Duplex&&p.First.Options.Duplex!=DuplexMode.Simplex) && manual==0)
            Note("单独选中的纸面会按单面输出。需要保留正反面配对时请选择整张纸。");
        if(m.Sent.Overlaps(plan.Select(f=>f.Index)))Note("包含已经提交的输出面，请确认需要重复打印。");
        if(m.Local && plan.Count>=200)Note("本次任务较大，建议先试打一张并核对实际效果。");
        if(m.Settings.Private)Note("隐私模式不记录本次工具箱历史。");
        if(errors.Count>0)
        {
            Note(string.Join("\n",errors.Distinct()));
            if (m==studio)DialogFooter.Children.Add(ActionButton("更换设备",()=>{CloseDialog();m.Tab=4;RenderStudio();}));
            Finish("返回",CloseDialog);return;
        }
        Note(m.Local?"按纸张分批提交。点击确认会实际打印，暂停或停止只影响尚未提交的任务。":"仅模拟提交，不访问实际打印机。");
        DialogFooter.Children.Add(ActionButton("取消",CloseDialog));
        Finish(m.Local?"确认打印":"开始模拟",()=>DispatchSheets(m,pieces,label,trial,manual));
    }


    async void DispatchSheets(Studio m,List<Piece> pieces,string label,bool trial,int manual)
    {
        if(busy||reviewing && m.Local||m.Local!=live)return;
        bool paused=false,stop=false;
        var completed=new List<Piece>();
        var failures=new List<string>();
        BeginWork(m.Local?"正在提交纸张":"正在模拟打印");
        var info=T("");ContentStack.Children.Add(info);
        var bar=new ProgressBar{Height=6,Maximum=pieces.Count,Margin=new Thickness(0,12,0,10),Foreground=B("Blue")};
        ContentStack.Children.Add(bar);
        var note=T("已提交不代表实际出纸，请查看设备状态。",12,"Sub");ContentStack.Children.Add(note);
        void Update()
        {
            bar.Value=completed.Count;
            info.Text=$"{(paused?"已暂停后续提交":stop?"正在停止":"进度")}    {completed.Count} / {pieces.Count} 张";
            TaskbarItemInfo.ProgressState=System.Windows.Shell.TaskbarItemProgressState.Normal;
            TaskbarItemInfo.ProgressValue=(double)completed.Count/pieces.Count;
        }
        Button pause=null;
        pause=ActionButton("暂停",()=>{paused=!paused;pause.Content=T(paused?"继续":"暂停");Update();});
        DialogFooter.Children.Add(pause);
        Finish("停止后续任务",()=>{stop=true;paused=false;pause.IsEnabled=false;Update();});
        Update();
        PersistPlan(m);
        async Task Lane(IGrouping<string,Piece> lane)
        {
            var profile=Profile(lane.Key);
            string lastJob=null;
            foreach(var piece in lane)
            {
                while(paused&&!stop)await Task.Delay(100);
                if(stop)break;
                try
                {
                    CheckSources(piece.Pages,m.Local);
                    string jobName=$"NightPrint-{piece.First.Sheet:D4}-{Guid.NewGuid():N}";
                    note.Text=$"{Friendly(lane.Key)}    第 {piece.First.Sheet} 张    {piece.First.Label}";
                    if(m.Local)
                    {
                        string file=null;
                        if(VirtualPdf(lane.Key))
                        {
                            System.IO.Directory.CreateDirectory(OutputFolder);
                            file=System.IO.Path.Combine(OutputFolder,jobName+".pdf");
                        }
                        var images=piece.Pages.Select(f=>RenderFace(f,m.Settings,240)).ToArray();
                        await RunSheetSta(()=>SendPiece(piece,images,profile,manual==2 && (m.ManualRotate^m.ManualShort),jobName,file));
                        lastJob=jobName;
                    }
                    else await Task.Delay(95);
                    completed.Add(piece);
                    if(manual==1)m.Fronts.Add(piece.First.Sheet);
                    if(manual==2)m.Backs.Add(piece.First.Sheet);
                    if(!trial && manual==0)foreach(var f in piece.Pages)if(m.Faces.Contains(f))m.Sent.Add(f.Index);
                    if((DateTime.UtcNow-m.LastSave).TotalSeconds>2)PersistPlan(m);
                    Update();
                }
                catch(Exception ex)
                {
                    failures.Add($"{lane.Key} · 第 {piece.First.Sheet} 张 · {ex.Message}");
                    stop=true;break;
                }
            }
            if(lastJob!=null)TrackLastJob(lane.Key,lastJob);
        }
        try{await Task.WhenAll(pieces.GroupBy(p=>p.Device).Select(Lane));}
        catch(Exception ex){failures.Add(ex.Message);}
        finally{EndWork();}
        if(!m.Settings.Private)
        {
            foreach(var group in completed.GroupBy(p=>p.Device))
            {
                int black=group.Sum(p=>p.Pages.Count(f=>!f.Pad&&f.Options.Color==ColorMode.BlackWhite));
                int colored=group.Sum(p=>p.Pages.Count(f=>!f.Pad&&f.Options.Color==ColorMode.Color));
                SaveUsage(new Usage(DateTime.Now,group.Key,!m.Local,manual==2?0:group.Count(),black,colored,m.Local?"已提交":"模拟完成"));
                history.Insert(0,new Entry(DateTime.Now,label,group.Key,black+colored,1,group.Count(),KitTitle(m.Tool),
                    m.Local?"已提交":"模拟完成",!m.Local,"按纸张提交，实际出纸请核对设备"));
            }
            if(failures.Count>0)SaveUsage(new Usage(DateTime.Now,m.DefaultDevice,!m.Local,0,0,0,"失败"));
            if(m.Local)PersistRecords();
        }
        PersistPlan(m);
        if(manual==1 && completed.Count==pieces.Count){ManualDialog(m);return;}
        if(manual==2 && completed.Count==pieces.Count){m.Fronts.Clear();m.Backs.Clear();}
        OpenDialog(failures.Count>0?"任务中断":stop?"已停止后续提交":m.Local?"已提交到系统队列":"模拟打印完成",590);
        Note($"{label}  ·  {completed.Count} / {pieces.Count} 张已{(m.Local?"提交":"模拟")}。实际出纸位置请人工核对。");
        if(failures.Count>0)Note(string.Join("\n",failures));
        if(m.CheckpointWarning!=null)Note(m.CheckpointWarning);
        if(trial && completed.Count>0)
        {
            Note("试打符合预期可计入本批。仅扣除完整输出面，单独试打的局部拼版仍保留在原计划内。");
            DialogFooter.Children.Add(ActionButton("计入并核对剩余",()=>
            {
                foreach(var f in completed.SelectMany(p=>p.Pages))if(m.Faces.Contains(f))m.Sent.Add(f.Index);
                PersistPlan(m);
                CheckSheets(m,Trial(m,4),"试打后剩余");
            }));
        }
        if(completed.Count<pieces.Count)
        {
            var pending=pieces.Except(completed).SelectMany(p=>p.Pages).ToList();
            DialogFooter.Children.Add(ActionButton("核对未提交部分",()=>CheckSheets(m,pending,label,trial,manual)));
            if(m==studio)DialogFooter.Children.Add(ActionButton("调整续打位置",()=>RangeDialog(m)));
        }
        Finish("完成",CloseDialog);
    }
}
