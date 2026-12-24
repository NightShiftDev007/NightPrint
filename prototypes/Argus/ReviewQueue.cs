using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    void ReviewQueue(string folder, Action<string,int,int> capture)
    {
        void Assert(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("Queue review: " + name);
        }
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));
        void Wait(Task task)
        {
            var frame = new DispatcherFrame();
            task.GetAwaiter().OnCompleted(() => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            task.GetAwaiter().GetResult();
        }

        void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        try
        {
            ReviewStudio(folder,capture,Wait);
            ReviewNativePdf(folder,capture,Wait);
            ReviewSetup(folder,capture,Wait);
            ReviewPrintArea(folder,capture);
            ClearJournal();
            var sequence = docs.ToArray();
            var first = docs[0];
            var second = docs[1];
            var third = docs[2];
            var original = CurrentPreset();
            MarkRange(first,third);
            Assert(marked.Count == 3 && docs.All(d => d.Included),"Independent selection");
            capture("multiple",1000,650);
            EditBatch(marked.ToArray());
            capture("editBatch",1000,650);
            var controls = ContentStack.Children.OfType<DockPanel>().SelectMany(r => r.Children.OfType<Control>()).ToList();
            controls.OfType<TextBox>().First().Text = "4";
            controls.OfType<ComboBox>().First().SelectedIndex = 2;
            Click((Button)DialogFooter.Children[^1]);
            Assert(first.Copies == 4 && second.Copies == 4 && third.Copies == 4 && first.Overrides.Color == ColorMode.BlackWhite &&
                docs[3].Copies == 1 && docs.All(d => d.Included), "Batch parameters and template");
            Travel(false);
            Assert(first.Copies == 1 && second.Copies == 2 && first.Overrides == null, "Undo batch");
            Travel(true);
            Assert(first.Copies == 4 && first.Overrides != null, "Redo batch");
            Travel(false);
            AssignGroup(new[] {first,third},"合同与年报");
            AssignGroup(new[] {second},"表格");
            MoveGroup("表格",first);
            Assert(docs[0] == second && docs[1] == first && docs[2] == third,"Move group");
            capture("grouped",1360,856);
            Travel(false); Travel(false); Travel(false);
            Assert(docs.SequenceEqual(sequence) && docs.All(d => d.Group == null),"Undo group");
            Assert(Natural.Compare("报告2.pdf","报告10.pdf") < 0,"Numeric order");
            SortJobs(3);
            Assert(docs.First().Count == 1,"Sort ascending");
            Travel(false);
            matches.Add(new MatchRule("报告",0,"报告",presets[1].Name,3,true));
            matches.Add(new MatchRule("PDF",1,"pdf",presets[0].Name,2,true));
            RuleList();
            capture("autoRules",1000,650);
            CloseDialog();
            Wait(ApplyMatches(docs,true));
            Assert(first.Copies == 3 && first.MatchedRule == "报告" && docs[4].Copies == 2 && second.MatchedRule == null,"Rule priority");
            matches.Clear();
            Travel(false);
            SkipPages(first,new[]{0,2,4});
            Assert(first.Selected == 9, "Exclude pages");
            Travel(false);
            Assert(first.Selected == 12, "Restore pages");
            BatchView();
            capture("batchView",1360,856);
            Assert(DialogFooter.Children.Count == 4,"Batch pagination");
            Click((Button)DialogFooter.Children[1]);
            capture("batchViewSmall",1000,650);
            CloseDialog();
            ExportDialog(false);
            capture("export",1000,650);
            CloseDialog();
            TaskMenu();
            capture("tasks",1000,650);
            CloseDialog();
            first.Skipped = Enumerable.Range(1,11).ToHashSet();
            second.Skipped = new() { 0,1,2 };
            second.Copies = 2;
            second.Overrides = new() { Orientation = OrientationMode.Landscape, Color = ColorMode.BlackWhite };
            var jobs = OutputPlan(new[] {first,second},true);
            Assert(Sides(jobs,true).Count() == 5 && Sides(jobs,true).Count(s => s.Pad) == 2,"Front side padding");
            string pdf = Path.Combine(folder,"print-copy.pdf");
            Wait(WritePdf(pdf,jobs,true,true,true,null));
            lock (Document.PdfGate)
            {
                using var read = PdfiumFile.Open(pdf);
                Assert(read.PageCount == 5 && read.GetPageSizePt(0).Width < read.GetPageSizePt(0).Height &&
                    read.GetPageSizePt(2).Width > read.GetPageSizePt(2).Height,"Mixed portrait and landscape");
            }
            var file = Document.Prepare(pdf);
            var dup = Document.Prepare(pdf);
            try
            {
                file.Copies = 21;
                var selected = new List<Document>{file,dup};
                var issues = ScanJobs(selected.Select(d => (d,Effective(d))).ToArray(),null,true,1,220,CancellationToken.None);
                Assert(issues.Any(i => i.Blank?.SequenceEqual(new[] {1,3}) == true) &&
                    issues.Any(i => i.Text.Contains("重复")) && issues.Any(i => i.Text.Contains("份数较多")) &&
                    issues.Any(i => i.Text.Contains("横向")) && !issues.Any(i => i.Error),"Blank, duplicate, quantity and orientation warnings");
                ShowChecks(selected,issues);
                capture("preflight",1000,650);
                CloseDialog();
                ReviewBlanks(file,new[] {1,3},0);
                capture("blank",1000,650);
                CloseDialog();
                file.Copies = 2;
                file.Group = "核对组";
                file.MatchedRule = "报销";
                file.Skipped = new() {1,3};
                file.Overrides = new() { Color = ColorMode.BlackWhite, PagesPerSheet = 2 };
                file.Rotation = 90;
                file.PdfPassword = "do-not-serialize";
                var path = Path.Combine(folder,"roundtrip.printpile");
                WriteJson(path,new TaskFile(1,true,original,new[] {SaveRow(file)}));
                Assert(!File.ReadAllText(path).Contains("do-not-serialize"),"Password persisted");
                file.PdfPassword = null;
                var task = ReadTask(path);
                ValidateTask(task);
                var restored = RestoreJob(task.Items.Single(),true);
                Assert(restored.Copies == 2 && restored.Group == file.Group && restored.MatchedRule == "报销" &&
                    restored.Skipped.SetEquals(file.Skipped) && restored.Overrides.Color == ColorMode.BlackWhite && restored.Rotation == 90,
                    "Task round trip");
                var output = OutputPlan(new[] {restored},false);
                Assert(output.Single().Order.Sides == 2 && output[0].Order.Pages.SequenceEqual(new[] {0,2,4}),"N-up selected order");
                Wait(WritePdf(Path.Combine(folder,"two-up.pdf"),output,false,false,true,null));
                restored.ReleasePreview();
                try { RestoreJob(task.Items[0] with { Length = 1 }, true); throw new InvalidOperationException("Changed file accepted"); }
                catch (IOException) { }
                var missing = task.Items[0] with { Path = Path.Combine(folder,"missing.pdf") };
                ValidateTask(task with { Items = new[] { task.Items[0], missing } });
                try { RestoreJob(missing, true); throw new InvalidOperationException("Missing file accepted"); }
                catch (IOException) { }
            }
            finally { file.ReleasePreview(); dup.ReleasePreview(); }
            first.Skipped.Clear();
            second.Skipped.Clear();
            second.Overrides = null;
            first.Page = second.Page = 0;
            SetOptions(PresetOptions(original));
            ClearJournal();
            RefreshAll();
            capture("queueReady",1360,856);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }
}
