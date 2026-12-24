using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    void ReviewWatchNotice(string source, string reports, string allSheetsPdf, int originalSheetPages)
    {
        static void Check(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException("Watch prompt: " + reason);
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Capture(WatchNotice notice, string name)
        {
            var body = (FrameworkElement)notice.Content;
            body.Measure(new Size(notice.Width, double.PositiveInfinity));
            int height = (int)Math.Ceiling(body.DesiredSize.Height);
            body.Arrange(new Rect(0, 0, notice.Width, height));
            body.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)notice.Width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(body);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(reports, name + ".png"));
            encoder.Save(file);
        }
        static void WaitPages(WatchNotice notice)
        {
            bool Pending() => notice.rows.Any(r => !r.Pages.HasValue);
            if (Pending())
            {
                var frame = new DispatcherFrame();
                var deadline = Environment.TickCount64 + 25000;
                var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
                poll.Tick += (_, _) => { if (!Pending() || Environment.TickCount64 > deadline) frame.Continue = false; };
                poll.Start();
                Dispatcher.PushFrame(frame);
                poll.Stop();
            }
            Check(notice.rows.All(r => r.Pages > 0), "invalid page count " +
                string.Join(", ", notice.rows.Select(r => r.PageLabel.ToolTip)));
        }
        var rule = WatchRule.New("待打印");
        var fit = new PrintOptions { WorksheetFit = 3 };
        var real = new WatchNotice(this, new WatchedFile(rule, Path.Combine(reports, "invoice.pdf"), "办公室打印机"),
            new WatchedFile(rule, Path.Combine(reports,"签到表.docx"), "办公室打印机"),
            new WatchedFile(rule, Path.Combine(reports, "ocr-input.png"), "办公室打印机"));
        WaitPages(real);
        Check(real.rows[0].Pages == 2 && real.rows[1].Pages > 1 && real.rows[2].Pages == 1, "PDF, DOCX and image pages");
        var counts = real.rows.Select(r => r.Pages.Value).ToArray();
        real.Close();
        foreach (var row in real.rows) row.File.Prepared?.ReleasePreview();
        WatchedFile Item(string path, Document workbook = null) => new(rule, path, "办公室打印机")
        {
            Prepared = workbook ?? new Document(path, Path.GetExtension(path) switch { ".pdf" => counts[0], ".docx" => counts[1], _ => 1 }),
            Options = fit
        };
        WatchNotice Prompt(Document book = null) => new(this, Item(book?.File ?? "读者活动日程.pdf", book));
        static void Toggle(CheckBox box, bool value)
        {
            box.IsChecked = value;
            box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        }
        var ordinary = Prompt();
        Capture(ordinary, "watch-countdown");
        ordinary.Tick(); ordinary.Tick();
        Check(!ordinary.Decision.IsCompleted, "early print");
        ordinary.Tick();
        Check(ordinary.Decision.IsCompletedSuccessfully && ordinary.Decision.Result is [{ Sheets.Length: 0 }], "deadline");
        var plain = new WatchNotice(this, Item("会议纪要.pdf"), Item("签到表.docx"), Item("附件.png"));
        Capture(plain, "watch-batch-countdown");
        plain.Tick(); plain.Tick();
        Check(!plain.Decision.IsCompleted, "early batch print");
        plain.Tick();
        Check(plain.Decision.IsCompletedSuccessfully && plain.Decision.Result.Length == 3 &&
            plain.Decision.Result.All(p => p.Printer == "办公室打印机"), "untouched batch deadline and common printer");
        var conflict = new WatchNotice(this, Item("资料.pdf"), new WatchedFile(WatchRule.New("材料"), "附录.pdf", "其他打印机")
            { Prepared = new Document("附录.pdf", 1) });
        for (int i = 0; i < 4; i++) conflict.Tick();
        Check(!conflict.Decision.IsCompleted && !conflict.print.IsEnabled && conflict.PrinterName == null, "conflict requires one printer");
        Click(conflict.printerButton);
        Check(conflict.printerList.Children.Count == printers.Length && !conflict.print.IsEnabled, "show printer list");
        Click(conflict.cancel);
        Check(conflict.printerList == null && !conflict.Decision.IsCompleted, "return without printing");
        Click(conflict.printerButton);
        Click((Button)conflict.printerList.Children[1]);
        conflict.Hold();
        conflict.Append(new[] { Item("补充说明.pdf") });
        Click(conflict.all);
        for (int i = 0; i < 4; i++) conflict.Tick();
        Check(!conflict.Decision.IsCompleted && conflict.print.IsEnabled, "printer selection stops timer");
        Click(conflict.print);
        Check(conflict.Decision.Result.Length == 3 && conflict.Decision.Result.All(p => p.Printer == printers[1]),
            "one printer for all rules and arrivals");
        var missing = new WatchNotice(this, new WatchedFile(rule, "资料.pdf", null) { Prepared = new Document("资料.pdf", 1) });
        Check(!missing.print.IsEnabled && missing.open.IsEnabled, "missing printer");
        missing.ChoosePrinter("共用打印机");
        Check(missing.print.IsEnabled, "select printer without a default");
        missing.Close();
        var edit = new WatchNotice(this, Item("会议纪要.pdf"), Item("签到表.docx"));
        edit.Tick();
        Toggle(edit.rows[1].Include, false);
        edit.Hold();
        edit.Append(new[] { Item("补充文件.pdf") });
        for (int i=0; i<5; i++) edit.Tick();
        Check(!edit.Decision.IsCompleted && edit.rows.Single(r=>r.Selected).File.Path == "会议纪要.pdf", "permanent manual selection");
        Click(edit.all);
        Click(edit.all);
        Check(!edit.print.IsEnabled && edit.open.IsEnabled, "open with no checked files");
        Click(edit.open);
        Check(edit.OpenInQueue && edit.Decision.Result.Length == 3 && edit.Decision.Result.All(p=>!p.Included), "bring entire batch");
        var scroll = new WatchNotice(this, Item("会议纪要.pdf"), Item("附件.png"));
        scroll.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, -120)
            { RoutedEvent = PreviewMouseWheelEvent });
        for (int i=0; i<4; i++) scroll.Tick();
        Check(!scroll.Decision.IsCompleted, "scroll stops countdown");
        scroll.Close();
        var cancel = Prompt();
        cancel.Tick(); cancel.Tick(); Click(cancel.cancel); cancel.Tick();
        Check(cancel.Decision.IsCompletedSuccessfully && cancel.Decision.Result == null, "cancel beats deadline");
        var immediate = Prompt();
        Click(immediate.print);
        Check(immediate.Decision.IsCompletedSuccessfully && immediate.Decision.Result is [{ Sheets.Length: 0 }], "immediate");
        foreach (bool hidden in new[] { false, true })
        {
            // Only the workbook manifest should be needed to decide whether to run the countdown.
            string path = Path.Combine(reports, hidden ? "hidden-sheet.xlsx" : "single-sheet.xlsx");
            using (var zip = new ZipArchive(File.Create(path), ZipArchiveMode.Create))
            using (var xml = new StreamWriter(zip.CreateEntry("xl/workbook.xml").Open()))
            {
                xml.Write("<workbook><sheets><sheet name='汇总'/>");
                if (hidden) xml.Write("<sheet name='内部' state='hidden'/>");
                xml.Write("</sheets></workbook>");
            }
            var manifest = ReadWatchedWorkbook(path, 0);
            Check(Item(path,manifest).NeedsSheets == hidden && manifest.Sheets.SequenceEqual(new[] { "汇总" }),
                "hidden vs single worksheet");
            manifest.ReleasePreview();
            File.Delete(path);
        }
        var book = ReadWatchedWorkbook(source, 3);
        try
        {
            Check(book.WorkbookSheetCount == 2 && book.Converted == null, "read before conversion");
            var longSheet = ReadWatchedWorkbook(source, 0);
            try
            {
                var original = new WatchedFile(rule, source, "办公室打印机")
                    { Prepared = longSheet, Options = new PrintOptions { WorksheetFit = 0 } };
                var spread = new WatchNotice(this, original);
                Toggle(spread.rows[0].Sheets[1], true);
                WaitPages(spread);
                Check(originalSheetPages > 1 && spread.rows[0].Pages == originalSheetPages, "one sheet across multiple pages");
                Capture(spread, "watch-multipage-sheet");
                spread.Close();
            }
            finally { longSheet.ReleasePreview(); }
            var confirm = Prompt(book);
            WaitPages(confirm);
            Check(confirm.rows[0].Pages == 2, "whole workbook before selection");
            for (int i=0; i<6; i++) confirm.Tick();
            Check(!confirm.Decision.IsCompleted && !confirm.print.IsEnabled, "no automatic workbook submission");
            Toggle(confirm.rows[0].Sheets[1], true);
            WaitPages(confirm);
            Check(confirm.rows[0].Pages == 1, "count only selected sheet");
            confirm.Tick();
            Check(confirm.print.IsEnabled && !confirm.Decision.IsCompleted, "selection still needs confirmation");
            Capture(confirm, "watch-sheets");
            Click(confirm.print);
            Check(confirm.Decision.IsCompletedSuccessfully, "confirmation did not close");
            var selected = confirm.Decision.Result.Single().Sheets;
            Check(selected.SequenceEqual(new[] { "明细" }), "selected sheet only");
            try { PrepareWatched(source,book,Array.Empty<string>(),3,"minipdf"); throw new IOException("Missing confirmation"); }
            catch (InvalidOperationException) { }
            var ready = PrepareWatched(source, book, selected, 3, "minipdf");
            Check(ready.SelectedSheets.SequenceEqual(selected) && ready.Fit == 3 && ready.ToJob().PageIndexes.Length == 1, "filtered print job");
            // Compare the actual printed page. Text extraction splits narrow spreadsheet cells.
            var selectedPage = PdfRaster.Rasterize(ready.PrintablePath, 0, 96).Pixels;
            Check(selectedPage.SequenceEqual(PdfRaster.Rasterize(allSheetsPdf, 1, 96).Pixels) &&
                !selectedPage.SequenceEqual(PdfRaster.Rasterize(allSheetsPdf, 0, 96).Pixels), "only the second worksheet was rendered");
            var other = Path.Combine(reports, "差旅预算.xlsx");
            File.Copy(source, other, true);
            var second = ReadWatchedWorkbook(other, 3);
            try
            {
                var mixed = new WatchNotice(this, Item("会议纪要.pdf"), Item("签到表.docx"), Item(source,book), Item(other,second));
                WaitPages(mixed);
                WatchPick[] automatic = null;
                mixed.OrdinaryReady += picks => automatic = picks;
                Capture(mixed, "watch-mixed-countdown");
                for (int i = 0; i < 6; i++) mixed.Tick();
                Check(automatic is [{ File.Path: "会议纪要.pdf" }, { File.Path: "签到表.docx" }] &&
                    !mixed.Decision.IsCompleted && mixed.rows.Count == 2 && mixed.rows.All(r => r.File.NeedsSheets && !r.Selected),
                    "mixed batch only auto-prints ordinary files");
                Toggle(mixed.rows[0].Sheets[0], true);
                WaitPages(mixed);
                Click(mixed.print);
                Check(mixed.Decision.Result is [{ Sheets: ["汇总"] }], "no duplicate ordinary files on later confirmation");
                var batch = new WatchNotice(this, Item("会议纪要.pdf"), Item("签到表.docx"), Item(source,book), Item(other,second));
                batch.Tick();
                Toggle(batch.rows[1].Include, false);
                for (int i=0; i<5; i++) batch.Tick();
                Check(!batch.Decision.IsCompleted && batch.rows.Count == 4, "mixed manual mode");
                Toggle(batch.rows[2].Sheets[1], true);
                Toggle(batch.rows[3].Include, true);
                Check(batch.rows[3].Sheets.All(b => b.IsChecked == true), "file selects all its sheets");
                Toggle(batch.rows[3].Sheets[1], false);
                WaitPages(batch);
                Check(batch.rows[2].Pages == 1 && batch.rows[3].Pages == 1, "latest selection after rapid changes");
                Check(batch.rows[2].Include.IsChecked == null && batch.rows[3].Include.IsChecked == null, "partial parent state");
                Capture(batch, "watch-batch");
                Click(batch.print);
                Check(batch.Decision.IsCompletedSuccessfully && batch.Decision.Result is
                    [{ File.Path: "会议纪要.pdf" }, { Sheets: ["明细"] }, { Sheets: ["汇总"] }], "workbook choices stay independent");
                var pick = batch.Decision.Result[2];
                var firstOnly = PrepareWatched(pick.File.Path, pick.File.Workbook, pick.Sheets, 3, "minipdf");
                Check(firstOnly.Count == 1 && PdfRaster.Rasterize(firstOnly.PrintablePath,0,96).Pixels
                    .SequenceEqual(PdfRaster.Rasterize(allSheetsPdf,0,96).Pixels), "second workbook renders summary only");
                var late = Prompt();
                late.Tick(); late.Tick(); late.Hold(); late.Tick();
                Check(!late.Decision.IsCompleted && !late.print.IsEnabled, "new arrival stops countdown");
                late.Append(new[] { Item("追加文档.pdf") });
                late.Tick(); late.Tick();
                Check(!late.Decision.IsCompleted, "reset deadline when another file arrives");
                late.Tick();
                Check(late.Decision.IsCompletedSuccessfully && late.Decision.Result.Length == 2, "late file in untouched batch");
            }
            finally { second.ReleasePreview(); File.Delete(other); }
            var dismiss = Prompt(book);
            dismiss.Close();
            Check(dismiss.Decision.IsCompletedSuccessfully && dismiss.Decision.Result == null, "close cancels");
        }
        finally { book.ReleasePreview(); }
    }

    void ReviewWatcher(string samplePdf)
    {
        var scratch = Directory.CreateTempSubdirectory("PrintPileWatcher-");
        string file = Path.Combine(scratch.FullName, "sample.txt");
        string temp = Path.Combine(scratch.FullName, "~$example.txt");
        var rule = WatchRule.New(scratch.FullName);
        rule.IncludeSubfolders = true;
        string done = Path.Combine(scratch.FullName, WatchRules.DoneFolderName);
        string archive = Path.Combine(done, "archive.txt");
        string skipped = Path.Combine(scratch.FullName, "other.csv");
        string refused = Path.Combine(scratch.FullName, "refused.txt");
        string[] burst = Enumerable.Range(1, 4).Select(i => Path.Combine(scratch.FullName, $"batch-{i}.pdf")).ToArray();
        int fired = 0;
        bool paused = true;
        var oldStore = WatchRuleStore.PathOverride;
        string store = Path.Combine(scratch.FullName, "rules.json");
        // Created can fire before the writer flushes. Use a completed file for
        // tests which assert an outcome after exactly one clock advance.
        void PublishSample(string path, string content)
        {
            var staging = Path.Combine(scratch.FullName, "~$sample.tmp");
            try { File.WriteAllText(staging, content); File.Move(staging, path); }
            finally { File.Delete(staging); }
        }
        try
        {
            WatchRuleStore.PathOverride = () => store;
            var custom = CurrentPreset() with { Fit = 3, Size = 1, Color = false, Duplex = true, ShortEdge = true,
                Scale = ScaleMode.Custom, Percent = 87, PerSheet = 2, Booklet = false, Parity = PageParityMode.Odd, Source = "Tray B" };
            rule.CustomOptions = PresetOptions(custom);
            if (!WatchRuleStore.Save(new() { rule })) throw new InvalidOperationException("Rule persistence");
            rule = WatchRuleStore.Load()[0];
            if (FromOptions("", true, RuleOptions(rule)) != custom) throw new InvalidOperationException("Custom rule round trip");
            var linked = WatchRule.New(scratch.FullName);
            var sample = custom with { Name = "Offline review" };
            linked.TemplateName = sample.Name;
            presets.Add(sample);
            try
            {
                if (RuleOptions(linked).WorksheetFit != 3) throw new InvalidOperationException("Preset link");
                presets[^1] = sample with { Fit = 1 };
                if (RuleOptions(linked).WorksheetFit != 1 || RuleOptions(rule).WorksheetFit != 3)
                    throw new InvalidOperationException("Independent rule changed");
            }
            finally { presets.RemoveAt(presets.Count - 1); }
            try { RuleOptions(linked); throw new IOException("Missing preset did not stop"); }
            catch (InvalidOperationException) { }
            File.Delete(store);
            Directory.CreateDirectory(done);
            rule.Types = "*.pdf，TXT；docx、png";
            if (WatchRules.TypeList(rule.Types).Count != 4 || WatchRules.IsValidTime("08:00:00"))
                throw new InvalidOperationException("Rule parsing");
            WatchEngine.HostCompletesMoves = true;
            WatchEngine.Busy = () => paused;
            WatchEngine.Fire = (_, path) => { if (path == refused) return false; fired++; return true; };
            WatchEngine.Apply(new[] { rule });
            File.WriteAllText(temp, "not a document");
            File.WriteAllText(archive, "already archived");
            PublishSample(skipped, "test,1");
            PublishSample(file, "offline sample");
            File.SetAttributes(file, FileAttributes.ReadOnly);
            if (!WatchEngine.IsTracking(rule.Id) || !SpinWait.SpinUntil(() => WatchEngine.PendingCount(rule.Id) >= 2, 3000))
                throw new InvalidOperationException("Watcher events");
            WatchEngine.Clock = () => DateTime.Now.AddSeconds(4);
            WatchEngine.Pump();
            if (fired != 0) throw new InvalidOperationException("Busy watcher");
            WatchEngine.Apply(new[] { rule }, keepActive: true);
            if (WatchEngine.PendingCount(rule.Id) == 0) throw new InvalidOperationException("Watch update dropped files");
            paused = false;
            WatchEngine.Pump();
            if (fired != 1 || !WatchEngine.HandledNow(file)) throw new InvalidOperationException("Watcher delivery");
            File.SetAttributes(file, FileAttributes.Normal);
            WatchEngine.Pump();
            var stats = WatchEngine.StatsOf(rule.Id);
            if (stats.Fired != 1 || stats.SkippedType != 1 || WatchEngine.PendingCount(rule.Id) != 0)
                throw new InvalidOperationException("Watcher filters");
            File.Delete(archive);
            File.Delete(skipped);
            PublishSample(refused, "rejection");
            if (!SpinWait.SpinUntil(() => WatchEngine.PendingCount(rule.Id) > 0, 3000))
                throw new InvalidOperationException("Watcher rejection event");
            WatchEngine.Clock = () => DateTime.Now.AddSeconds(7);
            WatchEngine.Pump();
            if (stats.Rejected != 1 || stats.Fired != 1 || WatchEngine.HandledNow(refused))
                throw new InvalidOperationException("Watcher rejected job");
            File.Delete(refused);
            string nested = Path.Combine(scratch.FullName, "nested");
            Directory.CreateDirectory(nested);
            string away = Path.Combine(nested, "sample.txt");
            File.Move(file, away);
            if (ExpandFiles(scratch.FullName).Length != 1) throw new InvalidOperationException("Recursive add");
            File.Move(away, file);
            if (!SpinWait.SpinUntil(() => WatchEngine.PendingCount(rule.Id) > 0, 3000))
                throw new InvalidOperationException("Watcher duplicate event");
            WatchEngine.Clock = () => DateTime.Now.AddSeconds(9);
            WatchEngine.Pump();
            if (fired != 1) throw new InvalidOperationException("Watcher duplicate");
            ReviewWatchBurst(rule, burst, samplePdf);
            WatchEngine.Apply(Array.Empty<WatchRule>());
            if (WatchEngine.TrackedRuleCount != 0) throw new InvalidOperationException("Watcher pause");
        }
        finally
        {
            WatchEngine.Stop();
            WatchRuleStore.PathOverride = oldStore;
            File.Delete(store);
            WatchEngine.Busy = null;
            WatchEngine.Fire = null;
            WatchEngine.Clock = null;
            WatchEngine.HostCompletesMoves = false;
            if (File.Exists(file)) File.SetAttributes(file, FileAttributes.Normal);
            File.Delete(file);
            File.Delete(temp);
            File.Delete(archive);
            File.Delete(skipped);
            File.Delete(refused);
            foreach (var path in burst) File.Delete(path);
            if (Directory.Exists(done)) Directory.Delete(done);
            string nested = Path.Combine(scratch.FullName, "nested");
            if (Directory.Exists(nested))
            {
                File.Delete(Path.Combine(nested, "sample.txt"));
                Directory.Delete(nested);
            }
            scratch.Delete();
        }
    }

    void ReviewWatchBurst(WatchRule rule, string[] burst, string samplePdf)
    {
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));
        void PumpUntil(Func<bool> ready)
        {
            var frame = new DispatcherFrame();
            var deadline = Environment.TickCount64 + 5000;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            timer.Tick += (_, _) => { if (ready() || Environment.TickCount64 > deadline) frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
            timer.Stop();
            if (!ready()) throw new InvalidOperationException("Watch burst timeout");
        }
        try
        {
            int before = history.Count;
            rule.Printer = "Offline review";
            WatchEngine.Fire = (r, path) => { QueueWatched(r, path); return true; };
            // Rename complete files into place so all three are stable on the very first pump.
            foreach (var path in burst.Take(3))
            {
                var staging = Path.Combine(rule.Folder, "~$" + Path.GetFileName(path));
                try { File.Copy(samplePdf, staging); File.Move(staging, path); }
                finally { File.Delete(staging); }
            }
            if (!SpinWait.SpinUntil(() => WatchEngine.PendingCount(rule.Id) >= 3, 3000))
                throw new InvalidOperationException("Watch burst events");
            WatchEngine.Clock = () => DateTime.Now.AddSeconds(14);
            WatchEngine.Pump();
            if (watchBatch?.Items.Count != 3) throw new InvalidOperationException($"Watch burst: {watchBatch?.Items.Count} ready, {WatchEngine.PendingCount(rule.Id)} pending");
            PumpUntil(() => watchBatch?.Notice != null);
            var notice = watchBatch.Notice;
            notice.rows[1].Include.IsChecked = false;
            notice.rows[1].Include.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            File.Copy(samplePdf, burst[3]);
            PumpUntil(() => watchBatch?.Notice?.rows.Count == 4 && notice.rows.All(r => r.Pages.HasValue));
            if (notice.rows.Any(r => r.Pages != 1))
                throw new InvalidOperationException("Two-page PDF with odd-page filter must show one page");
            if (watchBatch.Notice != notice || notice.rows[1].Selected || notice.rows[3].Selected)
                throw new InvalidOperationException("One prompt preserves choices across ticks");
            notice.Close();
            PumpUntil(() => watchBatch == null);
            if (history.Count != before || burst.Any(p => !File.Exists(p))) throw new InvalidOperationException("Cancel all");
        }
        finally
        {
            CancelWatchNotice();
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }
}
