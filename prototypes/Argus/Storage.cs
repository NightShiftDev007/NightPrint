using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using BatchPrintCN;
using Microsoft.Win32;

namespace NightPrint;

public partial class Desk
{
    static string RootSetting(string root) => SameCommand(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)),AppPaths.DefaultRoot)?null:root;

    static void PrepareRoot(string root)
    {
        Writable(root);
        foreach(var child in new[]{"data","history","printout","tmp","logs","config"}) Writable(Path.Combine(root,child));
    }

    static void CopyAppData(string source,string destination) =>
        CopyMissing(source,destination,"history.db","match-rules.json","watch-rules.json","desktop-templates.json",
            "last-queue.json","last-print-plan.json","recent-tasks.json");

    static void UpgradeFolders()
    {
        string data=AppPaths.DataDir,old=data;
        if(File.Exists(PreferencePath))
        {
            using var json=JsonDocument.Parse(File.ReadAllBytes(PreferencePath));
            if(json.RootElement.TryGetProperty("DataFolder",out var path) && path.GetString() is string prior && Path.IsPathFullyQualified(prior))
                CopyAppData(prior,data);
            if(json.RootElement.TryGetProperty("HistoryFolder",out var hist) && hist.GetString() is string historyDir && Path.IsPathFullyQualified(historyDir))
                old=historyDir;
        }
        CopyMissing(old,AppPaths.HistoryDir,"desktop-history.json","usage.json");
    }

    void StageRoot(string root)
    {
        PrepareRoot(root);
        FlushSave();
        if(dirtyQueue)throw new IOException("当前队列尚未保存，请先检查数据目录。");
        if(SameCommand(root,AppPaths.Root))return;
        CopyAppData(AppPaths.DataDir,Path.Combine(root,"data"));
        CopyMissing(AppPaths.HistoryDir,Path.Combine(root,"history"),"desktop-history.json","usage.json");
        CopyMissing(AppPaths.ConfigDir,Path.Combine(root,"config"),"settings.json");
    }

    void ActivateRoot(string root)
    {
        FileLogger.Shutdown();
        AppPaths.UseRoot(root);
        if(!started){StartDesktop();return;}
        storageWarning=null;
        history.Clear();usage.Clear();matches.Clear();
        LoadAutoRules();LoadRecords();
        ResetHistory();SyncWatch();UpdateAiListener();
        DrawSection();
    }

    void ConfirmRoot(string path)
    {
        if(reviewing || SameCommand(path,AppPaths.Root))return;
        Confirm("更改保存位置","新位置\n"+path+"\n\n将复制缺失的应用数据和历史，原文件保留。同名文件沿用目标内容。以前的 PDF、日志和临时文件不会移动。请使用可信的个人目录。",()=>
        {
            try
            {
                StageRoot(path);
                string previous=preferences.StorageRoot;
                preferences.StorageRoot=RootSetting(path);
                SavePreferences();
                if(settingWarning!=null){preferences.StorageRoot=previous;throw new IOException(settingWarning);}
                ActivateRoot(path);
            }
            catch(Exception ex){Message("无法更改保存位置",ex.Message);}
        });
    }

    UIElement StorageRow(string path,Action<string> set)
    {
        var tools=Line(ActionButton("打开",()=>OpenLocal(path),"\uE8B7"),ActionButton("更改…",()=>
        {
            var picker=new OpenFolderDialog{Title=Local("保存位置")};
            if(Directory.Exists(path))picker.InitialDirectory=path;
            if(picker.ShowDialog(this)==true)set(Path.TrimEndingDirectorySeparator(picker.FolderName));
        }));
        bool normal=RootSetting(path)==null;
        if(!normal)tools.Children.Add(ActionButton("恢复默认",()=>set(AppPaths.DefaultRoot)));
        return SettingRow("保存位置",path+(normal?"   （默认）":""),tools);
    }

    static long Bytes(string name)
    {
        try {var file=new FileInfo(name);return file.Exists?file.Length:0;}
        catch(IOException){return 0;}
        catch(UnauthorizedAccessException){return 0;}
    }

    static string Amount(long bytes) => bytes>=1048576 ? $"{bytes/1048576d:0.##} MB":
        bytes>=1024?$"{bytes/1024d:0.#} KB":$"{bytes} B";

    UIElement StoredRecords()
    {
        long records=Bytes(StorePath("desktop-history")),stats=Bytes(StorePath("usage"));
        var oldest=history.Where(e=>!e.Imported&&!e.Simulated).Select(e=>(DateTime?)e.When).Concat(usage.Where(u=>!u.Demo).Select(u=>(DateTime?)u.Time)).Min();
        var info=new StackPanel();
        info.Children.Add(T("已保存的历史",14,"Ink",true));
        info.Children.Add(T("占用 "+Amount(records+stats)+(oldest==null?"":$"   ·   最早记录于 {oldest:yyyy-MM-dd HH:mm}"),12,"Sub"));
        var graph=new Grid{Height=5,Margin=new Thickness(0,8,24,7),Background=B("Line")};
        if(records+stats>0)
        {
            graph.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(records,GridUnitType.Star)});
            graph.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(stats,GridUnitType.Star)});
            graph.Children.Add(new Border{Background=B("Blue")});
            var second=new Border{Background=B("Purple")};
            Grid.SetColumn(second,1);graph.Children.Add(second);
        }
        info.Children.Add(graph);
        info.Children.Add(Line(T("● ",12,"Blue"),T("打印历史 "+Amount(records),12,"Sub"),T("    ● ",12,"Purple"),T("用量统计 "+Amount(stats),12,"Sub")));
        var clear=ActionButton("清除…",()=>Confirm("清除当前历史","清除 NightPrint 保存的打印历史和用量统计，不影响源文件、PDF、模板、队列和旧版归档。此操作无法撤销。",()=>
        {
            if(reviewing)return;
            history.RemoveAll(e=>!e.Imported);usage.Clear();ResetHistory();
            PersistRecords();
            DrawSection();
        }),"\uE74D");
        clear.IsEnabled=oldest!=null && storageWarning==null;
        var row=new DockPanel();
        DockPanel.SetDock(clear,Dock.Right);row.Children.Add(clear);row.Children.Add(info);return row;
    }

    UIElement Limits()
    {
        var days=new[]{0,7,30,90,180,365};
        var space=new[]{0,10,50,100,500,1024};
        Button Limit(int[] values,int active,bool time)
        {
            var labels=values.Select(n=>n==0?"不限":n+(time?" 天":" MB")).ToArray();
            int old=Math.Max(0,Array.IndexOf(values,active));
            var control=Selector(labels[old],labels,old,i=>
            {
                if(i==old||reviewing)return;
                void Apply()
                {
                    if(time)preferences.RetentionDays=values[i];else preferences.RetentionMb=values[i];
                    SavePreferences();
                    if(settingWarning==null)PersistRecords();
                    DrawSection();
                }
                if(values[i]==0)Apply();
                else Confirm("更改历史保留上限","将从最早的记录开始清理超出限制的打印历史和用量统计，立即生效。不会删除源文件或输出文件。",Apply);
            });
            ((TextBlock)((StackPanel)control.Content).Children[0]).Width=74;
            return control;
        }
        return SettingRow("保留上限","先达到的限制生效，按时间从早到晚清理。默认不自动清理。",
            Line(T("时间  ",13,"Sub"),Limit(days,preferences.RetentionDays,true),T("    空间  ",13,"Sub"),Limit(space,preferences.RetentionMb,false)));
    }

    // Apply one budget across the two stores. Never prune imported SQLite history.
    void PersistRecords()
    {
        if(reviewing||storageWarning!=null)return;
        PruneRecords();
        SaveRecords("desktop-history",history.Where(h=>!h.Imported&&!h.Simulated));
        SaveRecords("usage",usage.Where(u=>!u.Demo));
        if(storageWarning!=null)settingWarning=storageWarning;
    }

    void PruneRecords()
    {
        int days=preferences.RetentionDays;
        long limit=(long)preferences.RetentionMb*1024*1024;
        var cutoff=days is >0 and <=3650?DateTime.Today.AddDays(1-days):DateTime.MinValue;
        history.RemoveAll(h=>!h.Imported&&!h.Simulated&&h.When<cutoff);
        usage.RemoveAll(u=>!u.Demo&&u.Time<cutoff);
        if(limit>0)
        {
            var rows=history.Where(h=>!h.Imported&&!h.Simulated).Select(h=>(h.When,Row:(object)h))
                .Concat(usage.Where(u=>!u.Demo).Select(u=>(u.Time,Row:(object)u))).OrderByDescending(x=>x.Item1);
            var keep=new HashSet<object>(ReferenceEqualityComparer.Instance);
            long used=4;
            foreach(var row in rows)
            {
                used+=JsonSerializer.SerializeToUtf8Bytes(row.Row,TaskJson).Length+1;
                if(used>limit)break;
                keep.Add(row.Row);
            }
            history.RemoveAll(h=>!h.Imported&&!h.Simulated&&!keep.Contains(h));
            usage.RemoveAll(u=>!u.Demo&&!keep.Contains(u));
        }
    }
}
