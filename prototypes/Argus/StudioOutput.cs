using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using BatchPrintCN;
using Microsoft.Win32;

namespace NightPrint;

public partial class Desk
{
    static Face BlankBack(Face front)=>new()
    {
        Options=front.Options,Device=front.Device,Width=front.Width,Height=front.Height,Sheet=front.Sheet,
        Set=front.Set,Copy=front.Copy,Back=true,Pad=true
    };

    static IEnumerable<Face> WithBacks(List<Face> plan,bool forceDuplex=false)
    {
        for(int i=0;i<plan.Count;i++)
        {
            var f=plan[i];
            yield return f;
            if (!f.Back && (forceDuplex||f.Options.Duplex!=DuplexMode.Simplex) && i+1<plan.Count && !plan[i+1].Back)
                yield return BlankBack(f);
        }
    }

    static void CheckSources(IEnumerable<Face> plan,bool actual)
    {
        foreach(var d in plan.SelectMany(f=>f.Sources).Distinct())
        {
            if (d.File==null)
            {
                if (actual)throw new InvalidDataException("示例文件不能发送至打印机。");
                continue;
            }
            d.RequireUnchanged();
            if(d.Placeholder)throw new InvalidDataException(d.Name+" 只有示意内容，请在本机队列转换后再输出。");
        }
    }

    async Task WriteComposition(Studio m,IEnumerable<Face> plan,string target,bool overwrite,CancellationToken stop,Action<int> progress=null)
    {
        if (!target.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)||docs.Any(d=>d.File!=null &&
            string.Equals(Path.GetFullPath(d.File),Path.GetFullPath(target),StringComparison.OrdinalIgnoreCase)))
            throw new IOException("请选择其他 PDF 文件名，不能覆盖原件。");
        string pending=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            int count=0;
            using (var pdf=new PrintPdf(pending))
            {
                string previous="";
                foreach(var f in plan)
                {
                    stop.ThrowIfCancellationRequested();
                    count++;
                    progress?.Invoke(count);
                    foreach(var d in f.Sources) if(d.File!=null)d.RequireUnchanged();
                    string name=f.Title??f.Sources.FirstOrDefault()?.Name;
                    var bitmap=RenderFace(f,m.Settings,240);
                    await Task.Run(()=>pdf.Add(bitmap,f.Width,f.Height,previous==name?null:name),stop);
                    previous=name;
                }
                pdf.Complete();
            }
            lock(Document.PdfGate)
                if(count==0||PdfRaster.PageCount(pending)!=count)throw new IOException("导出页数不一致");
            stop.ThrowIfCancellationRequested();
            File.Move(pending,target,overwrite);
        }
        finally{if(File.Exists(pending))File.Delete(pending);}
    }

    void SplitFiles(Studio m)
    {
        if(m.Invalid || m.Items.Count==0)return;
        SaveComposition(m,false,true);
    }

    void SaveComposition(Studio m,bool enqueue,bool split=false)
    {
        OpenDialog(split?"逐页导出":enqueue?"保存排版并加入队列":"导出排版 PDF",540);
        Note(split?"按页面列表顺序分别保存，不重复套数。":"按当前输出顺序生成一份 PDF，双面文件之间按需补白。");
        Note("工具箱生成 240 dpi 固定版面图像，包含裁剪、水印和其他可见标记，不保留文字层、表单、签名或密码。原文件保持不变。");
        if(enqueue)Note("保存到你选择的位置后添加到队列。会取消来源文件的打印勾选。设备分配和分纸盒请使用工具箱直接打印。");
        if(m.Settings.Private)Note("证件模式不会记录本次直接打印。导出和加入队列会在本地保存文件，普通队列仍可记录路径。");
        DialogFooter.Children.Add(ActionButton("取消",CloseDialog));
        Finish("选择保存位置",async ()=>
        {
            if(busy)return;
            string path;
            if(split)
            {
                var picker=new OpenFolderDialog{Title="选择输出目录"};
                if(picker.ShowDialog(this)!=true)return;
                path=picker.FolderName;
            }
            else
            {
                var picker=new SaveFileDialog{Filter="PDF|*.pdf",DefaultExt=".pdf",FileName=$"{KitTitle(m.Tool)}-{DateTime.Now:yyyyMMdd-HHmm}.pdf"};
                if(picker.ShowDialog(this)!=true)return;
                path=picker.FileName;
            }
            BeginWork("正在输出排版");
            var label=T("");ContentStack.Children.Add(label);
            using var cancel=new CancellationTokenSource();
            Finish("停止",cancel.Cancel);
            int saved=0;
            try
            {
                CheckSources(m.Faces,live);
                bool uniformDuplex=m.Faces.Any(f=>f.Back);
                if(split)
                {
                    for(int i=0;i<m.Items.Count;i++)
                    {
                        var leaf=m.Items[i];
                        var basis=m.Runs[leaf.Doc];
                        var face=StandardFace(new Side(basis with {Order=new SheetOrder(new[]{leaf.Page},1)},1,0));
                        face.Cells[0]=face.Cells[0] with {Source=leaf,Position=i+1};
                        face.Index=i+1;face.Total=m.Items.Count;
                        label.Text=leaf.Label;
                        string file=Path.Combine(path,$"{i+1:D4}-{Path.GetFileNameWithoutExtension(leaf.Doc.Name)}.pdf");
                        if(File.Exists(file)) file=Path.Combine(path,$"{i+1:D4}-{Guid.NewGuid():N}.pdf");
                        await WriteComposition(m,new[]{face},file,false,cancel.Token);
                        saved++;
                    }
                }
                else
                {
                    await WriteComposition(m,WithBacks(m.Faces,uniformDuplex),path,true,cancel.Token,i=>label.Text=$"正在生成第 {i} 面");
                    saved++;
                }
                EndWork();
                if(!enqueue){Message("导出完成",$"已保存 {saved} 个文件\n{path}");return;}
                var doc=Document.Prepare(path);
                var first=m.Faces[0].Options;
                doc.Overrides=new PerFileOverride{Orientation=OrientationMode.Auto,PagesPerSheet=1,PageParity=PageParityMode.All,
                    Booklet=false,Scale=ScaleMode.FitPage,Color=ColorMode.Color,Duplex=uniformDuplex?DuplexMode.LongEdge:DuplexMode.Simplex,
                    Paper=first.Paper,PaperDisplayName=first.PaperDisplayName};
                Remember("排版加入队列");
                foreach(var d in m.Runs.Keys)d.Enabled=false;
                docs.Add(doc);current=doc;
                Navigate(Section.Print);Query.Clear();RefreshAll();Reveal(doc);
            }
            catch(Exception ex)
            {
                if(busy)EndWork();
                Message(ex is OperationCanceledException?"导出已取消":"导出失败",$"已保存 {saved} 个文件\n{ex.Message}");
            }
        });
    }
}
