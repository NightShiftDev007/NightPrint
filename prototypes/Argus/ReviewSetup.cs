using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    void ReviewSetup(string folder,Action<string,int,int> capture,Action<Task> wait)
    {
        static void Verify(bool ok,string key)
        {
            if(!ok)throw new InvalidDataException("Setup test: "+key);
        }
        var original=current;
        SwitchMode(true);
        Verify(docs.Count==0 && current==null && !preferences.SetupDone && !preferences.AllowAi,"empty default queue");
        ShowSetup();
        Verify(!wizard.Print && !wizard.Ai && !wizard.Admin && !wizard.Startup,"permissions are opt-in");
        capture("setup-welcome",1100,750);
        void ClickNext()=>((Button)DialogFooter.Children[^1]).RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
        ClickNext();
        Verify(wizard.Step==1,"storage page");
        capture("setup-folders",1000,650);
        ClickNext();
        Verify(wizard.Step==2,"AI page");
        capture("setup-access",1100,760);
        ClickNext();
        Verify(wizard==null && !preferences.AllowAi,"review must not grant Windows access");
        AiDetails();
        capture("ai-details",1100,720);
        CloseDialog();
        using var config=JsonDocument.Parse(McpConfig);
        Verify(config.RootElement.GetProperty("mcpServers").GetProperty("nightprint").GetProperty("command").GetString()==DesktopPath,"MCP launch configuration");
        async Task TestChannel()
        {
            string name="NightPrint.Test.Mcp."+Guid.NewGuid().ToString("N");
            using var stop=new CancellationTokenSource();
            var listener=ListenAi(name,stop.Token);
            try
            {
                preferences.SetupDone=true;
                Task<string> Read(string tool)=>Task.Run(()=>RequestStats(tool,"test.client",name));
                Verify(await Read("nightprint_status")==null,"disabled");
                preferences.AllowAi=true;
                foreach(var tool in AiTools)
                {
                    var reply=await Read(tool.Name);
                    Verify(!string.IsNullOrEmpty(reply) && !reply.Contains("FileName") && !reply.Contains("Path") && !reply.Contains("Printer"),tool.Name);
                }
                Verify(lastClient=="test.client" && lastAccess.HasValue,"client audit");
                Verify(await Read("print")==null,"reject write");
                preferences.AllowAi=false;
                Verify(await Read("nightprint_status")==null,"revoke");
            }
            finally
            {
                stop.Cancel();await listener;
                preferences.SetupDone=preferences.AllowAi=false;
                lastClient=null;lastAccess=null;
            }
        }
        wait(TestChannel());
        string old=Path.Combine(folder,"storage-source"),dest=Path.Combine(folder,"storage-saved");
        Writable(old);Writable(dest);
        File.WriteAllText(Path.Combine(old,"a.json"),"original");
        File.WriteAllText(Path.Combine(old,"b.json"),"new");
        File.WriteAllText(Path.Combine(dest,"a.json"),"keep");
        CopyMissing(old,dest,"a.json","b.json");
        Verify(File.ReadAllText(Path.Combine(dest,"a.json"))=="keep" && File.ReadAllText(Path.Combine(dest,"b.json"))=="new" &&
               File.ReadAllText(Path.Combine(old,"a.json"))=="original","storage collision and original");
        var root=AppPaths.Root;
        try
        {
            PrepareRoot(dest);
            var obsolete = Path.Combine(old, "last-queue.json");
            File.WriteAllText(obsolete, "legacy queue");
            File.WriteAllText(Path.Combine(old,"recent-tasks.json"), "[]");
            CopyAppData(old,Path.Combine(dest,"data"));
            Verify(!File.Exists(Path.Combine(dest,"data","last-queue.json")) &&
                File.ReadAllText(obsolete) == "legacy queue" && File.Exists(Path.Combine(dest,"data","recent-tasks.json")),
                "preserve manual task list without moving old queue snapshots");
            AppPaths.UseRoot(dest);
            Verify(AppPaths.DataDir==Path.Combine(dest,"data") && AppPaths.HistoryDir==Path.Combine(dest,"history") &&
                AppPaths.PrintoutDir==Path.Combine(dest,"printout") && AppPaths.LogsDir==Path.Combine(dest,"logs") &&
                AppPaths.TmpDir==Path.Combine(dest,"tmp") && AppPaths.ConfigDir==Path.Combine(dest,"config"),"unified directory");
            preferences.RetentionDays=7;
            usage.Add(new Usage(DateTime.Today.AddDays(-15),"test",false,2,1,1,"ok"));
            usage.Add(new Usage(DateTime.Today,"test",false,1,1,0,"ok"));
            history.Add(new Entry(DateTime.Today.AddDays(-3),"a","test",1,1,1,"","ok",false,new string('a',1050000)));
            PruneRecords();
            Verify(usage.Count==1 && history.Count==1,"time limit");
            preferences.RetentionMb=1;
            PruneRecords();
            Verify(usage.Count==1 && history.Count==0,"space limit");
        }
        finally
        {
            AppPaths.UseRoot(root);
            preferences.RetentionDays=preferences.RetentionMb=0;
            history.Clear();usage.Clear();
        }
        var file=Document.Prepare(Path.Combine(folder,"invoice.pdf"));
        var sample=Document.Prepare(Path.Combine(folder,"ocr-input.png"));
        try
        {
            docs.Add(file);docs.Add(sample);current=file;RefreshAll();
            capture("nightprint-queue",1360,856);
            var close = new System.ComponentModel.CancelEventArgs();
            HandleClose(this,close);
            Verify(close.Cancel && DialogFooter.Children.Count == 3 &&
                Shade.Visibility == System.Windows.Visibility.Visible, "default close must ask");
            capture("close-choice",1100,720);
            ((Button)DialogFooter.Children[0]).RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
            Verify(Shade.Visibility == System.Windows.Visibility.Collapsed && docs.Count == 2, "cancel close keeps queue");
            TaskMenu();
            Verify(ContentStack.Children.OfType<Button>().Count() == 2, "manual save and open only");
            CloseDialog();
            Navigate(Section.Tools);
            capture("nightprint-tools",1360,856);
            Navigate(Section.Print);
            docs.Clear();
        }
        finally {file.ReleasePreview();sample.ReleasePreview();}
        SwitchMode(false);current=original;RefreshAll();
    }
}
