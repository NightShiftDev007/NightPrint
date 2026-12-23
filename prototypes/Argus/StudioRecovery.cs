using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Controls;

namespace NightPrint;

public partial class Desk
{
    sealed record StoredLeaf(int Doc,int Page,int Angle,double[] Crop,double[] Corners,double X,double Y);
    sealed record StoredLayout(DateTime At,TaskFile Task,Kit Tool,Composition Settings,StoredLeaf[] Items,
        string Device,string[] Devices,int[] Sent,int[] Fronts,int Count,string Logo,long LogoTime,int[] Backs);

    string LayoutPath=>StorePath("last-print-plan");
    StoredLayout FreezeStudio(Studio m)
    {
        var files=m.Runs.Keys.ToArray();
        var settings=m.Settings;
        var assignments=new Dictionary<Document,string>();
        foreach(var face in m.Faces)foreach(var source in face.Sources)assignments.TryAdd(source,face.Device);
        return new StoredLayout(DateTime.Now,new TaskFile(1,m.Local,CurrentPreset(),files.Select(d=>SaveRow(d) with{Enabled=true,Status=null}).ToArray()),
            m.Tool,settings,m.Items.Select(l=>new StoredLeaf(Array.IndexOf(files,l.Doc),l.Page,l.Rotation,
                l.Crop is Rect r?new[]{r.X,r.Y,r.Width,r.Height}:null,l.Corners?.SelectMany(p=>new[]{p.X,p.Y}).ToArray(),l.X,l.Y)).ToArray(),
            m.DefaultDevice,files.Select(d=>m.Routes.GetValueOrDefault(d)??assignments.GetValueOrDefault(d)??m.DefaultDevice).ToArray(),
            m.Sent.ToArray(),m.Fronts.ToArray(),m.Faces.Count,settings.LogoPath,
            settings.LogoPath==null?0:File.GetLastWriteTimeUtc(settings.LogoPath).Ticks,m.Backs.ToArray());
    }

    void PersistPlan(Studio m)
    {
        if (!m.Local || reviewing || m.Settings.Private || m.Tool==Kit.Calibration)return;
        try
        {
            WriteJson(LayoutPath,FreezeStudio(m));
            m.LastSave=DateTime.UtcNow;
        }
        catch(Exception ex){m.CheckpointWarning="计划未能保存，退出后无法续打。"+ex.Message;}
    }

    Studio ThawStudio(StoredLayout plan,Document[] files)
    {
        if(files.Length!=plan.Task.Items.Length || files.Length!=plan.Devices.Length)
            throw new InvalidDataException("恢复需要全部源文件。");
        var s=plan.Settings;
        if(s.Size<0 || s.Size>=sizes.Length || s.Rows is <1 or >30 || s.Columns is <1 or >30 ||
            s.Repeat is <1 or >900 || s.Sets is <1 or >99 || s.Private || plan.Items.Length==0)
            throw new InvalidDataException("打印设置已失效。");
        var m=MakeStudio(Kit.Resume,files);
        m.Tool=plan.Tool;
        m.Settings=s;
        m.DefaultDevice=plan.Device;
        for(int i=0;i<files.Length;i++)m.Routes[files[i]]=plan.Devices[i];
        m.Items=plan.Items.Select(i=>
        {
            if(i.Doc<0 || i.Doc>=files.Length || i.Page< -1 || i.Page>=files[i.Doc].Count)
                throw new InvalidDataException("原文件页数已变化。");
            return new Leaf(files[i.Doc],i.Page,i.Angle,
                i.Crop is {Length:4} a?new Rect(a[0],a[1],a[2],a[3]):null,
                i.Corners is {Length:8} b?Enumerable.Range(0,4).Select(n=>new Point(b[n*2],b[n*2+1])).ToArray():null,i.X,i.Y);
        }).ToList();
        if(plan.Logo!=null)
        {
            if(!File.Exists(plan.Logo)||File.GetLastWriteTimeUtc(plan.Logo).Ticks!=plan.LogoTime)
                throw new IOException("图片水印已变化，请重新设置。");
            s.Logo=BitmapFrame.Create(new Uri(plan.Logo),BitmapCreateOptions.IgnoreImageCache,BitmapCacheOption.OnLoad);
            s.Logo.Freeze();
        }
        m.Faces=Compose(m);
        if(m.Faces.Count!=plan.Count)throw new InvalidDataException("重新排版后面数不同，请重新核对。");
        m.Sent.UnionWith(plan.Sent);
        m.Fronts.UnionWith(plan.Fronts);
        m.Backs.UnionWith(plan.Backs);
        m.Position=Math.Max(0,m.Faces.FindIndex(f=>!m.Sent.Contains(f.Index)));
        return m;
    }

    void ResumeSaved()
    {
        try
        {
            var prior=JsonSerializer.Deserialize<StoredLayout>(File.ReadAllText(LayoutPath),TaskJson);
            ValidateTask(prior.Task);
            OpenDialog("恢复上次工具箱打印计划",590);
            Note($"{prior.At:yyyy-MM-dd HH:mm}  ·  {KitTitle(prior.Tool)}  ·  {prior.Count} 面  ·  {prior.Sent.Length} 面已提交");
            Note("恢复将替换当前队列，可撤销。文件变更、缺失或页数变化时不会沿用旧位置。请先核对实际出纸，恢复不会自动提交。");
            foreach(var item in prior.Task.Items)ContentStack.Children.Add(T(item.Path,12,"Sub"));
            DialogFooter.Children.Add(ActionButton("取消",CloseDialog));
            DialogFooter.Children.Add(ActionButton("改用当前队列",()=>{CloseDialog();OpenStudio(Kit.Resume,true);}));
            Finish("恢复并核对",()=>
            {
                CloseDialog();
                LoadJobs(prior.Task,false,restore:prior);
            });
        }
        catch(Exception ex){Message("无法恢复打印计划",ex.Message);}
    }
}
