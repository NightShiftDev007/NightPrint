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
        var file=Document.Prepare(Path.Combine(folder,"invoice.pdf"));
        var sample=Document.Prepare(Path.Combine(folder,"ocr-input.png"));
        try
        {
            docs.Add(file);docs.Add(sample);current=file;RefreshAll();
            capture("nightprint-queue",1360,856);
            Navigate(Section.Tools);
            capture("nightprint-tools",1360,856);
            Navigate(Section.Print);
            docs.Clear();
        }
        finally {file.ReleasePreview();sample.ReleasePreview();}
        SwitchMode(false);current=original;RefreshAll();
    }
}
