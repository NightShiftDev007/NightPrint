using System;
using System.Collections.Generic;
using System.Drawing.Printing;
using System.Linq;
using System.Printing;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BatchPrintCN;
using DuplexMode=BatchPrintCN.DuplexMode;

namespace NightPrint;

public partial class Desk
{
    sealed class DeviceProfile
    {
        public string Alias {get;set;}="";
        public bool Favorite {get;set;}
        public string PresetName {get;set;}
        public double X {get;set;}
        public double Y {get;set;}
        public bool Reverse {get;set;}
        public bool Turn {get;set;}
        public bool Short {get;set;}
        public bool PrintedUp {get;set;}
    }
    sealed record DeviceInfo(string Name,string State,string Specs,string[] Trays,bool Blocked);
    sealed record Usage(DateTime Time,string Printer,bool Demo,int Sheets,int Black,int Color,string Status);
    List<Usage> usage=new();
    DeviceProfile Profile(string name)
    {
        var profiles=preferences.Profiles??=new();
        if (!profiles.TryGetValue(name??"",out var profile)) profiles[name??""]=profile=new();
        return profile;
    }
    string Friendly(string name)
    {
        var profile=Profile(name);
        return (profile.Favorite?"★ ":"")+(string.IsNullOrWhiteSpace(profile.Alias)?name:profile.Alias+" · "+name);
    }
    string[] Devices()
    {
        if (!live || reviewing) return printers;
        try {return PrinterSettings.InstalledPrinters.Cast<string>().OrderByDescending(n=>Profile(n).Favorite).ThenBy(n=>n).ToArray();}
        catch {return Array.Empty<string>();}
    }
    void SelectPrinter(string name)
    {
        if(live)deviceName=name;
        else printer=Math.Max(0,Array.IndexOf(printers,name));
        var preset=presets.FirstOrDefault(p=>p.Name==Profile(name).PresetName);
        if(preset!=null){Remember("设备默认参数");SetOptions(PresetOptions(preset));}
        SavePreferences();RefreshAll();
    }
    static DeviceInfo ProbeDevice(string name)
    {
        try
        {
            var p=new PrinterSettings{PrinterName=name};
            if (!p.IsValid) return new(name,"不可用","未找到驱动",Array.Empty<string>(),true);
            var trays=p.PaperSources.Cast<PaperSource>().Select(t=>t.SourceName).ToArray();
            string formats=string.Join("、",p.PaperSizes.Cast<PaperSize>().Select(t=>t.PaperName).Distinct());
            string info=(p.CanDuplex?"双面":"单面")+" · "+(p.SupportsColor?"彩色":"黑白")+"  ·  "+formats;
            string state="状态未知";
            bool blocked=false;
            try
            {
                using var server=new LocalPrintServer();
                using var queue=server.GetPrintQueue(name);
                queue.Refresh();
                var status=queue.QueueStatus;
                blocked=queue.IsOffline||queue.IsInError||queue.IsPaperJammed||queue.IsOutOfPaper||queue.IsPaused;
                state=(queue.IsOffline?"离线":queue.IsPaperJammed?"卡纸":queue.IsOutOfPaper?"缺纸":queue.IsPaused?"暂停":
                    queue.IsInError?"错误":queue.IsPrinting?"打印中":status==PrintQueueStatus.None?"就绪":status.ToString())+
                    $" · 队列中 {queue.NumberOfJobs} 项";
            }
            catch(Exception){ }
            return new(name,state,info,trays,blocked);
        }
        catch(Exception ex){return new(name,"不可访问",ex.Message,Array.Empty<string>(),true);}
    }

    int noticeVersion;
    async void StatusNotice(string text)
    {
        if(reviewing)return;
        int version=++noticeVersion;
        StatusDetail.Text=text;
        StatusToast.Visibility=Visibility.Visible;
        await Task.Delay(6500);
        if(noticeVersion==version)StatusToast.Visibility=Visibility.Collapsed;
    }

    async void TrackLastJob(string device,string document)
    {
        if(reviewing||VirtualPdf(device))return;
        for(int n=0;n<60 && IsLoaded;n++)
        {
            var status=await Task.Run(()=>QueueMonitor.PollJobStatus(device,document));
            if(status?.State==QueueState.Completed)
            {
                StatusNotice($"{device} · 系统队列已报告最后一项完成");
                return;
            }
            if(status?.State==QueueState.Failed)
            {
                StatusNotice(device+" · "+(status.Reason switch{QueueReason.PaperOut=>"缺纸",QueueReason.Offline=>"离线",_=>"打印受阻，请查看系统队列"}));
                return;
            }
            if(status==null && n>=2)return;
            await Task.Delay(2000);
        }
    }

    async void DeviceCenter()
    {
        OpenDialog("打印机管理",770);
        var note=T(live?"正在读取设备…":"演示设备 · 切换到本机模式查看实际打印机",13,"Sub");
        ContentStack.Children.Add(note);
        DialogFooter.Children.Add(ActionButton("刷新",DeviceCenter));
        Finish("关闭",CloseDialog);
        var names=Devices();
        var devices=live&&!reviewing?await Task.Run(()=>names.Select(ProbeDevice).ToArray()):
            names.Select(n=>new DeviceInfo(n,"模拟就绪","彩色 · 双面 · A4 / A3",new[]{"纸盒 1"},false)).ToArray();
        if(!ContentStack.Children.Contains(note))return;
        if(live)note.Text=devices.Length==0?"没有可用的 Windows 打印机":$"{devices.Length} 台设备 · 点击刷新更新状态，无法读取的状态显示未知";
        foreach(var dev in devices)
        {
            var card=new StackPanel();
            card.Children.Add(T(Friendly(dev.Name),15,"Ink",true));
            card.Children.Add(T(dev.State,13,dev.Blocked?"Orange":"Green"));
            var detail=T(dev.Specs,12,"Sub");detail.ToolTip=dev.Specs;card.Children.Add(detail);
            if(dev.Trays.Length>0)card.Children.Add(T("纸盒  "+string.Join(" / ",dev.Trays),12,"Sub"));
            var actions=Line(ActionButton("设为当前",()=>{CloseDialog();SelectPrinter(dev.Name);}),
                ActionButton("偏好",()=>DeviceOptions(dev.Name)),
                ActionButton("测试与校准",()=>Calibration(dev.Name)));
            if(live)
            {
                actions.Children.Add(ActionButton("系统队列",()=>OpenLocal("rundll32.exe","printui.dll,PrintUIEntry","/o","/n",dev.Name)));
                actions.Children.Add(ActionButton("驱动设置",()=>OpenLocal("rundll32.exe","printui.dll,PrintUIEntry","/e","/n",dev.Name)));
            }
            actions.Margin=new Thickness(-7,10,0,0);
            card.Children.Add(actions);
            var box=Box(card,new Thickness(14),"Stripe");
            box.Margin=new Thickness(0,10,0,0);ContentStack.Children.Add(box);
        }
    }

    void DeviceOptions(string name)
    {
        var profile=Profile(name);
        OpenDialog("设备偏好",515);Note(name);
        var alias=new TextBox{Width=245,Text=profile.Alias,MaxLength=50};
        ControlRow("显示别名",alias);
        var fav=new CheckBox{Content="收藏并优先显示",IsChecked=profile.Favorite};
        ContentStack.Children.Add(fav);
        var options=presets.Select(p=>p.Name).Prepend("保持当前设置").ToArray();
        var preset=Dropdown("默认模板",options,Math.Max(0,Array.IndexOf(options,profile.PresetName)));
        Note("选中此设备时应用模板的打印参数。已转换的工作表仍保留原排版。");
        DialogFooter.Children.Add(ActionButton("返回",DeviceCenter));
        Finish("保存",()=>
        {
            profile.Alias=alias.Text.Trim();profile.Favorite=fav.IsChecked==true;
            profile.PresetName=preset.SelectedIndex==0?null:options[preset.SelectedIndex];
            SavePreferences();DeviceCenter();
        });
    }

    void UsePrinterMargins(Studio m)
    {
        try
        {
            if(!live){Message("可打印区域","请切换到本机模式并选择实际设备。");return;}
            var f=m.Current;
            if(f==null)return;
            var p=new PrinterSettings{PrinterName=f.Device};
            var ps=p.DefaultPageSettings;
            ps.PaperSize=p.PaperSizes.Cast<PaperSize>().First(t=>t.Kind==f.Options.Paper);
            ps.Landscape=f.Width>f.Height;
            var area=ps.PrintableArea;
            var s=m.Settings;
            s.Left=Math.Max(0,Math.Ceiling(area.X*.254));s.Right=Math.Max(0,Math.Ceiling(f.Width-area.Right*.254));
            s.Top=Math.Max(0,Math.Ceiling(area.Y*.254));s.Bottom=Math.Max(0,Math.Ceiling(f.Height-area.Bottom*.254));
            InvalidateProgress(m);RenderStudio();
        }
        catch(Exception ex){Message("无法读取可打印区域",ex.Message);}
    }

    string Route(Studio m,Document d,PrintOptions opt)
    {
        if (m.Routes.TryGetValue(d,out var target)) return target;
        if (m.AutoRoute)
        {
            string rule=Match(d)?.Device;
            if(!string.IsNullOrWhiteSpace(rule))return rule;
            string to=opt.Paper==PaperKind.A3 && !string.IsNullOrWhiteSpace(m.A3)?m.A3:opt.Color==ColorMode.Color?m.ColorDevice:m.MonoDevice;
            if(!string.IsNullOrWhiteSpace(to))return to;
        }
        return m.DefaultDevice;
    }
    void RoutePanel(PanelBuilder p,Studio m)
    {
        var choices=Devices();
        if(choices.Length==0){p.Help("未找到可用设备。请安装 Windows 打印机后重新进入。");return;}
        p.Heading("打印分配");
        p.Pick("默认打印机",choices.Select(Friendly).ToArray(),Array.IndexOf(choices,m.DefaultDevice),i=>m.DefaultDevice=choices[i]);
        p.Flag("启用自动分配",m.AutoRoute,v=>m.AutoRoute=v);
        p.Help("优先使用手动指定的设备，其次是自动规则、A3、颜色和默认设备。同一台打印机按顺序提交，多台打印机并行。");
        void Target(string label,string value,Action<string> change)
            =>p.Pick(label,choices.Select(Friendly).Prepend("自动 / 跟随默认").ToArray(),Array.IndexOf(choices,value)+1,i=>change(i>0?choices[i-1]:null));
        Target("A3",m.A3,v=>m.A3=v);
        Target("黑白",m.MonoDevice,v=>m.MonoDevice=v);
        Target("彩色",m.ColorDevice,v=>m.ColorDevice=v);
        foreach (var group in m.Runs.Keys.GroupBy(d=>d.Group))
        {
            if (group.Key!=null)Target("组 · "+group.Key,null,v=>
            {
                foreach(var doc in group){if(v==null)m.Routes.Remove(doc);else m.Routes[doc]=v;}
                RenderStudio();
            });
            foreach(var doc in group)
            {
                Target(doc.Name,m.Routes.GetValueOrDefault(doc),v=>{if(v==null)m.Routes.Remove(doc);else m.Routes[doc]=v;});
            }
        }
    }

    int OutputSides(Document d)=>!d.Included||d.InvalidRange!=null?0:(d.Picture?1:PrintPlan.OutputPageCount(PageTotal(d,Effective(d)),Effective(d)))*d.Copies;

    void SaveUsage(Usage item)
    {
        usage.Insert(0,item);
        if(!reviewing && !item.Demo)SaveRecords("usage",usage.Where(c=>!c.Demo));
    }

    void ShowUsage()
    {
        OpenDialog("打印用量",650);
        var p=new PanelBuilder(this,ContentStack,()=>{});
        p.Heading($"当前队列预计 {docs.Sum(PaperCount)} 张   ·   {docs.Sum(OutputSides)} 面   ·   双面节省 {Math.Max(0,docs.Sum(OutputSides)-docs.Sum(PaperCount))} 张");
        p.Help("按任务记录统计，已提交不代表已出纸。模拟记录仅在当前会话有效。");
        var by=Dropdown("统计维度",new[]{"按日","按月","按打印机"});
        var results=new StackPanel();ContentStack.Children.Add(results);
        void Update()
        {
            results.Children.Clear();
            var groups=usage.GroupBy(c=>new{Period=by.SelectedIndex switch{0=>c.Time.ToString("yyyy-MM-dd"),1=>c.Time.ToString("yyyy-MM"),_=>c.Printer},c.Status});
            foreach(var g in groups)
            {
                var row=T($"{g.Key.Period}  ·  {g.Key.Status}    {g.Sum(c=>c.Sheets)} 张  黑白 {g.Sum(c=>c.Black)} 面  彩色 {g.Sum(c=>c.Color)} 面",13);
                row.Margin=new Thickness(0,6,0,0);row.ToolTip=row.Text;results.Children.Add(row);
            }
            if(results.Children.Count==0)results.Children.Add(T("暂无用量记录",13,"Sub"));
        }
        by.SelectionChanged+=(_,_)=>Update();Update();
        Finish("返回",CloseDialog);
    }
}
