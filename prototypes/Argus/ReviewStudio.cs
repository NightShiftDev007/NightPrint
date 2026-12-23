using System;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    void ReviewStudio(string folder,Action<string,int,int> capture,Action<Task> wait)
    {
        static void Verify(bool ok,string label)
        {
            if(!ok)throw new InvalidOperationException("Studio: "+label);
        }
        var first=docs[0];
        var second=docs[1];
        var last=docs[4];
        Navigate(Section.Tools);
        capture("tools",1360,856);
        capture("tools-small",1000,650);
        Query.Text="打印校准";
        capture("tool-search",1000,650);
        Query.Clear();
        DeviceCenter();capture("devices",1100,710);CloseDialog();
        ShowUsage();capture("usage",1000,650);CloseDialog();
        MenuSettings();capture("explorer",1000,650);CloseDialog();
        Calibration(DeviceLabel);capture("calibration",1000,650);CloseDialog();
        foreach(var tool in new[]{Kit.Sets,Kit.Grid,Kit.Layout,Kit.Proof,Kit.Resume,Kit.Manual,Kit.Invoice,Kit.Card,Kit.Photo,Kit.Edit,Kit.Stamp,Kit.Book,Kit.Dispatch})
        {
            OpenStudio(tool);
            var m=studio;
            Verify(section==Section.Studio&&m.Tool==tool&&m.Faces.Count>0&&!m.Invalid,tool.ToString());
            capture("kit-"+tool,1360,856);
            capture("small-"+tool,1000,650);
            if(tool==Kit.Proof){RangeDialog(m);capture("trial",1000,650);CloseDialog();}
            if(tool==Kit.Manual){ManualDialog(m);capture("flip",1000,650);CloseDialog();}
            if(tool==Kit.Edit){CornerDialog(m);capture("corners",1000,650);CloseDialog();}
            if(tool==Kit.Book)
            {
                Verify(m.Faces[0].Title!=null && m.Faces[1].Entries.Any(s=>s.EndsWith("\t3")),"contents offsets");
                m.Position=1;m.Refresh();capture("contents",1180,760);
            }
            Navigate(Section.Tools);
        }
        Navigate(Section.Print);
        var set=MakeStudio(Kit.Sets,new[]{first,second,last});
        var ordered=Blocks(set).ToArray();
        Verify(ordered.Select(b=>b.Items[0].Doc).SequenceEqual(new[]{first,second,second,last,first,second,second,last}),"Sets");
        set.Settings.Sort=0;
        Verify(Blocks(set).Take(2).All(b=>b.Items[0].Doc==first),"Per file");
        first.Group=second.Group="A";last.Group="B";set.Settings.Sort=2;
        Verify(Blocks(set).Take(6).All(b=>b.Items[0].Doc!=last),"Groups");
        first.Group=second.Group=last.Group=null;
        set.Settings.Sort=1;
        set.Faces=Compose(set);
        Verify(Trial(set,3).Count*2==set.Faces.Count,"Trial set");
        set.Sent.UnionWith(Trial(set,3).Select(f=>f.Index));
        Verify(Trial(set,4).All(f=>f.Set==2),"Remaining after trial");
        var snapshot=System.Text.Json.JsonSerializer.Serialize(FreezeStudio(set),TaskJson);
        var restored=ThawStudio(System.Text.Json.JsonSerializer.Deserialize<StoredLayout>(snapshot,TaskJson),set.Runs.Keys.ToArray());
        Verify(restored.Faces.Count==set.Faces.Count && restored.Sent.SetEquals(set.Sent) && Trial(restored,4).All(f=>f.Set==2),"Printed face checkpoint");
        Verify(Trial(set,1).Count==2&&Trial(set,2).Count==12,"Whole sheet and whole file");
        var mixed=MakeStudio(Kit.Grid,new[]{first,last});
        mixed.Items=mixed.Items.Where(x=>x.Page<2).ToList();
        mixed.Faces=Compose(mixed);
        Verify(mixed.Faces.Count==1 && mixed.Current.Cells.Count==4 && mixed.Current.Sources.Count()==2,"Cross-file grid");
        mixed.Routes[last]="second";
        Verify(Compose(mixed).Count==2,"Do not cross devices");
        mixed.Routes.Clear();
        Verify(Interleave(mixed.Items,true).Select(l=>l.Page).SequenceEqual(new[]{0,1,1,0}),"Reverse interleave");
        var odd=MakeStudio(Kit.Manual,new[]{last});
        odd.Faces=Compose(odd);
        Verify(ManualPass(odd,true).Last().Pad&&ManualPass(odd,false).Count==2,"Blank manual back");
        odd.ManualReverse=true;
        Verify(ManualPass(odd,true)[0].Pad,"Manual reverse");
        Verify(Pieces(odd.Faces,0).Count==2&&Pieces(odd.Faces,0)[0].Duplex,"Duplex composition");
        var id=MakeStudio(Kit.Card,new[]{last});
        var rect=TargetRect(id.Settings,new Rect(0,0,100,100),100,80,CurrentOptions(),0,0);
        Verify(rect.Width==85.6&&rect.Height==53.98,"Exact card size");
        var bill=ParseBill(mixed.Items[0],"发票号码：12345678901234567890 开票日期 2026年11月12日 （小写）￥1,234.50");
        Verify(bill.Number=="12345678901234567890"&&bill.Value==1234.50m&&bill.Date=="2026年11月12日","Invoice extraction");
        mixed.Bills.Add(bill);mixed.Bills.Add(ParseBill(mixed.Items[1],"发票号码：12345678901234567890 小写￥88.00"));
        BillDialog(mixed);capture("invoices",1100,720);CloseDialog();
        using var csv=new StringWriter();WriteBills(csv,mixed);
        Verify(csv.ToString().Contains("1322.50"),"Invoice total");
        Verify(MenuKeys().Count()>20&&MenuCommand.Contains("--enqueue \"%1\""),"Shell verb");
        string target=Path.Combine(folder,"studio-mixed.pdf");
        wait(WriteComposition(mixed,WithBacks(mixed.Faces),target,true,CancellationToken.None));
        Verify(PdfRaster.PageCount(target)==1,"Grid page count");
        var raster=RenderFace(mixed.Current,mixed.Settings,72);
        var printed=PdfRaster.Rasterize(target,0,72);
        Verify(printed!=null && Math.Abs(printed.Width-raster.PixelWidth)<=1,"Physical dimensions");
        using(var bmp=new System.Drawing.Bitmap(600,850))
        {
            bmp.SetResolution(72,72);
            using var graphics=System.Drawing.Graphics.FromImage(bmp);
            PaintPaper(graphics,raster,210,297,0,0,false);
            Verify(bmp.GetPixel(4,4).A>0 && bmp.GetPixel(599,849).A==0,"GDI physical millimetres");
        }
        void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var demo=MakeStudio(Kit.Sets,new[]{last});
        demo.Faces=Compose(demo);
        async Task PauseTest()
        {
            DispatchSheets(demo,Pieces(demo.Faces,0),"验证暂停",false,0);
            var pause=(Button)DialogFooter.Children[0];
            Click(pause);
            await Task.Delay(260);
            Verify(busy && demo.Sent.Count==2,"Pause at sheet boundary");
            capture("paused",1000,650);
            Click(pause);
            for(int i=0;demo.Sent.Count<3 && i<60;i++)await Task.Delay(20);
            Click((Button)DialogFooter.Children[^1]);
            for(int i=0;busy && i<60;i++)await Task.Delay(20);
            Verify(!busy && demo.Sent.Count>=3 && demo.Sent.Count<demo.Faces.Count,"Resume then stop");
            Verify(Trial(demo,4).Count==demo.Faces.Count-demo.Sent.Count,"Unsent range");
            CloseDialog();
            history.Clear();usage.Clear();
        }
        wait(PauseTest());
        async Task ExplorerTest()
        {
            string pipe="NightPrint.Review."+Guid.NewGuid().ToString("N");
            var listener=ListenForFiles(pipe);
            var ok=await Task.Run(()=>ForwardFiles(new[]{target,folder,Path.Combine(folder,"not-supported.exe")},pipe));
            for(int i=0;i<150 && pendingPaths.Count!=2;i++)await Task.Delay(20);
            Verify(ok && pendingPaths.SequenceEqual(new[]{target,folder}),"Explorer transfer to current user instance");
            pipeStop.Cancel();
            await listener;
            pendingPaths.Clear();receiveDelay.Stop();
        }
        wait(ExplorerTest());
        studio=null;
        RefreshAll();
    }
}
