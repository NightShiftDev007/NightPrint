using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using BatchPrintCN;
using Microsoft.Data.Sqlite;

namespace NightPrint;

public partial class Desk
{
    string startPage;
    string DefaultData => Path.Combine(AppPaths.Root,"data");
    string HistoryFolder => preferences.HistoryFolder ?? DefaultData;
    TextBlock aiStatusText;
    bool started;
    sealed class SetupDraft
    {
        public string Data,History,Output;
        public bool Startup,Admin,Ai,Print;
        public Verb[] Choices;
        public HashSet<string> Selected=new(StringComparer.OrdinalIgnoreCase);
        public int Step;
    }
    SetupDraft wizard;

    void StartDesktop()
    {
        if (started || reviewing) return;
        try { AppPaths.UseDataFolder(preferences.DataFolder??DefaultData); }
        catch(Exception ex)
        {
            settingWarning="无法访问应用数据目录，请重新选择。"+ex.Message;
            ShowSetup(1);
            return;
        }
        started=true;
        LoadAutoRules();
        LoadRecords();
        if(string.IsNullOrWhiteSpace(deviceName))
        {
            try
            {
                var device=new System.Drawing.Printing.PrinterSettings();
                if(device.IsValid)deviceName=device.PrinterName;
            }
            catch(Exception ex){FileLogger.Write(ex.Message);}
        }
        RefreshAll();
        if(startPage=="--settings")Settings();
        StartServices();
        UpdateAiListener();
        if(section==Section.Print) {Pan.Focus();OfferRecovery();}
    }

    static bool IsAdmin()
    {
        using var identity=WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    void AdminPrompt()
    {
        if(IsAdmin() || reviewing)return;
        Confirm("以管理员身份重新启动","仅在设备或目录明确要求时使用。Windows 将请求授权，拒绝后仍可普通使用。请先保存正在编辑的任务。",RestartElevated);
    }

    void RestartElevated()
    {
        if(reviewing || busy || IsAdmin())return;
        if(pendingPaths.Count>0) {Message("暂时无法重启","请先处理从资源管理器加入的文件，再在设置中请求授权。");return;}
        FlushSave();
        if(dirtyQueue){Message("暂时无法重启","请先保存当前任务。");return;}
        try
        {
            var info=new ProcessStartInfo(DesktopPath){UseShellExecute=true,Verb="runas",WorkingDirectory=AppContext.BaseDirectory};
            info.ArgumentList.Add("--admin-restart");
            info.ArgumentList.Add(Environment.ProcessId.ToString());
            if(live) info.ArgumentList.Add("--local");
            using var child=Process.Start(info);
            if(child==null)throw new IOException("没有启动新进程。");
            exitRequested=true;
            Close();
        }
        catch(System.ComponentModel.Win32Exception ex) when(ex.NativeErrorCode==1223)
        { Message("已取消授权","夜印将继续以普通权限运行。"); }
        catch(Exception ex){Message("无法重新启动",ex.Message);}
    }

    UIElement PathSetting(string title,string path) => SettingRow(title,path,Line(
        ActionButton("打开",()=>OpenLocal(path)),ActionButton("更改",()=>ShowSetup(1))));

    void ShowSetup(int step=0)
    {
        try
        {
            var verbs=reviewing?new[]{new Verb("NightPrint.Review",new[]{"pdf"},"","",false)}:DetectVerbs().ToArray();
            bool print=verbs.Any(v=>v.Owned);
            wizard=new SetupDraft
            {
                Data=preferences.DataFolder??DefaultData,History=HistoryFolder,Output=OutputFolder,
                Startup=StartsWithWindows(),Ai=preferences.AllowAi,Step=step,Choices=verbs,Print=print,
                Selected=verbs.Where(v=>!print || v.Owned).Select(v=>v.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
            };
            SetupScreen();
        }
        catch(Exception ex){wizard=null;Message("初始化设置失败",ex.Message);}
    }

    void SetupScreen()
    {
        var w=wizard;
        OpenDialog(preferences.SetupDone?"夜印设置向导":"欢迎使用夜印 NightPrint",700);
        DialogHeader.Children[0].Visibility=Visibility.Collapsed;
        var steps=new System.Windows.Controls.Primitives.UniformGrid {Rows=1,Margin=new Thickness(0,0,0,14)};
        var names=new[]{"系统集成","保存位置","AI 访问"};
        for(int i=0;i<3;i++)
        {
            int n=i;
            var b=Pill($"{i+1}   {Local(names[i])}",w.Step==i,()=>{w.Step=n;SetupScreen();});
            b.Margin=new Thickness(2,0,2,0);
            steps.Children.Add(b);
        }
        ContentStack.Children.Add(steps);
        void Row(string name,string hint,FrameworkElement action)
        {
            var row=Box(SettingRow(name,hint,action),new Thickness(14,11,12,11),"Stripe");
            row.Margin=new Thickness(0,0,0,7);
            ContentStack.Children.Add(row);
        }
        FrameworkElement Toggle(bool on,Action<bool> change)
            =>Line(T(on?"开":"关",13,on?"Blue":"Sub"),Switch(on,v=>{change(v);SetupScreen();}));
        if(w.Step==0)
        {
            Note("这些选项均可稍后在设置中修改。普通打印无需管理员权限。");
            var take=Toggle(w.Print,v=>w.Print=v);
            take.IsEnabled=w.Choices.Length!=0;
            Row("接管系统右键「打印」",w.Choices.Length==0?"当前未检测到可接管的标准命令。":"将资源管理器的打印命令送入本机队列，仍需手动确认。不会改变双击打开方式。",take);
            if(w.Print)
            {
                var choices=new WrapPanel{Margin=new Thickness(10,0,10,6)};
                foreach(var verb in w.Choices)
                {
                    var option=new CheckBox{Content=string.Join(" / ",verb.Types).ToUpperInvariant(),ToolTip=verb.Id,
                        Margin=new Thickness(6,2,14,2),IsChecked=w.Selected.Contains(verb.Id)};
                    option.Click+=(_,_)=>{if(option.IsChecked==true)w.Selected.Add(verb.Id);else w.Selected.Remove(verb.Id);};
                    choices.Children.Add(option);
                }
                ContentStack.Children.Add(choices);
                Note("共享同一关联的类型会一起生效。其他调用系统打印命令的程序也可能受影响，关闭时恢复。");
            }
            Row("开机自启动","登录 Windows 后以普通权限启动夜印。",Toggle(w.Startup,v=>w.Startup=v));
            bool admin=IsAdmin();
            var elevate=Toggle(admin||w.Admin,v=>w.Admin=v);
            elevate.IsEnabled=!admin;
            Row("本次请求管理员权限",admin?"当前已是管理员。":"仅在设备或目录需要时开启。完成后请求 Windows 授权并重启，不会设置永久提权。",elevate);
        }
        if(w.Step==1)
        {
            Note("选择本机保存位置。更改后仅复制缺失的数据和历史文件，原目录保留。目标有同名文件时使用目标内容。");
            void DirectoryRow(string name,string hint,string path,Action<string> set)
            {
                Row(name,hint+"\n"+path,ActionButton("浏览",()=>
                {
                    var picker=new OpenFolderDialog{Title=name};
                    if(Directory.Exists(path))picker.InitialDirectory=path;
                    if(picker.ShowDialog(this)==true){set(picker.FolderName);SetupScreen();}
                }));
            }
            DirectoryRow("应用数据","模板、自动规则、队列恢复与任务路径",w.Data,v=>w.Data=v);
            DirectoryRow("打印历史","新生成的打印记录和用量统计",w.History,v=>w.History=v);
            DirectoryRow("PDF 默认保存位置","虚拟打印机输出目录，已有 PDF 不会移动",w.Output,v=>w.Output=v);
            ContentStack.Children.Add(ActionButton("恢复默认目录",()=>
            {w.Data=w.History=DefaultData;w.Output=AppPaths.PrintoutDir;SetupScreen();}));
            Note("配置、日志与转换缓存仍保存在 "+AppPaths.Root);
        }
        if(w.Step==2)
        {
            Note("允许后，本机当前 Windows 用户下的 MCP 客户端可在夜印运行时读取统计。客户端如何转发信息取决于它自身的设置。");
            Row("允许 AI 客户端访问","仅提供队列数量和最近 30 天的历史、用量汇总。不提供文件名、正文或路径，不能操作打印机或修改设置。",Toggle(w.Ai,v=>w.Ai=v));
            Row("客户端配置","使用本地 stdio 连接。开启后可在设置里查看访问状态、复制配置或随时撤销。",ActionButton("复制配置",()=>CopyAi(McpConfig)));
            Note($"确认设置    右键接管 {(w.Print?w.Selected.Count+" 组":"关")}    自启动 {(w.Startup?"开":"关")}    权限 {(IsAdmin()?"管理员":w.Admin?"请求授权":"普通")}    AI {(w.Ai?"开":"关")}");
        }
        var error=T("",13,"Orange");
        error.TextWrapping=TextWrapping.Wrap;
        ContentStack.Children.Add(error);
        DialogFooter.Children.Add(ActionButton(started?"取消":"使用默认设置",()=>
        {
            if(started){wizard=null;CloseDialog();return;}
            if(!reviewing)
            {
                preferences.SetupDone=true;
                SavePreferences();
                if(settingWarning!=null){preferences.SetupDone=false;error.Text=settingWarning;return;}
            }
            wizard=null;CloseDialog();StartDesktop();
        }));
        if(w.Step>0)DialogFooter.Children.Add(ActionButton("上一步",()=>{w.Step--;SetupScreen();}));
        if(w.Step<2)Finish("下一步",()=>{w.Step++;SetupScreen();});
        else Finish("完成设置",()=>
        {
            try {FinishSetup(w);}
            catch(Exception ex){error.Text=ex.Message;error.ToolTip=ex.Message;DialogScroll.ScrollToEnd();}
        });
    }

    static void Writable(string path)
    {
        if (!Path.IsPathFullyQualified(path))throw new IOException("请选择完整路径。");
        Directory.CreateDirectory(path);
        using var probe=new FileStream(Path.Combine(path,".nightprint-"+Guid.NewGuid().ToString("N")),
            FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);
    }

    static void CopyMissing(string from,string to,params string[] names)
    {
        if(string.Equals(Path.GetFullPath(from),Path.GetFullPath(to),StringComparison.OrdinalIgnoreCase))return;
        foreach(string name in names)
        {
            string source=Path.Combine(from,name);
            string target=Path.Combine(to,name);
            if(!File.Exists(source)||File.Exists(target))continue;
            string temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                if(name=="history.db")
                {
                    using var input=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=source,Mode=SqliteOpenMode.ReadOnly,Pooling=false}.ToString());
                    using var destination=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=temp,Pooling=false}.ToString());
                    input.Open();destination.Open();input.BackupDatabase(destination);
                }
                else File.Copy(source,temp);
                File.Move(temp,target);
            }
            finally {if(File.Exists(temp))File.Delete(temp);}
        }
    }

    void FinishSetup(SetupDraft w)
    {
        if(reviewing){wizard=null;CloseDialog();return;}
        if(w.Print && w.Selected.Count==0)throw new IOException("请返回系统集成，选择要接管的类型或关闭接管。");
        Writable(w.Data);Writable(w.History);Writable(w.Output);
        FlushSave();
        if(dirtyQueue)throw new IOException("当前任务尚未保存，请先检查数据目录。");
        CopyMissing(preferences.DataFolder??DefaultData,w.Data,"history.db","match-rules.json","watch-rules.json",
            "desktop-templates.json","last-queue.json","last-print-plan.json","recent-tasks.json");
        CopyMissing(HistoryFolder,w.History,"desktop-history.json","usage.json");
        if(w.Startup!=StartsWithWindows())WriteStartup(w.Startup);
        var problems=ApplyPrintVerbs(w.Choices.Where(v=>w.Print && w.Selected.Contains(v.Id)).ToArray());
        var saved=JsonSerializer.Serialize(preferences);
        preferences.SetupDone=true;
        preferences.DataFolder=w.Data;
        preferences.HistoryFolder=w.History;
        preferences.Folder=w.Output;
        preferences.AllowAi=w.Ai;
        SavePreferences();
        if(settingWarning!=null)
        {
            preferences=JsonSerializer.Deserialize<Preferences>(saved);
            throw new IOException(settingWarning);
        }
        wizard=null;
        CloseDialog();
        if(!started)StartDesktop();
        else
        {
            AppPaths.UseDataFolder(w.Data);
            storageWarning=null;
            matches.Clear();
            history.RemoveAll(e=>!e.Simulated);
            var demoUsage=usage.Where(e=>e.Demo).ToArray();
            usage.Clear();
            LoadRecords();usage.AddRange(demoUsage);
            LoadAutoRules();SyncWatch();
            ResetHistory();UpdateAiListener();
            DrawSection();
        }
        if(problems.Length!=0)Message("部分类型未接管",string.Join("\n",problems));
        else if(w.Admin)RestartElevated();
    }
}
