using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Diagnostics;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    void ReviewWorkbook(Action<string, int, int> capture, string reports)
    {
        var folder = Directory.CreateTempSubdirectory("PrintPileWorkbook-");
        var source = Path.Combine(folder.FullName, "交通费报销.xlsx");
        Document doc = null;
        try
        {
            using (var zip = ZipFile.Open(source, ZipArchiveMode.Create))
            {
                void Add(string entry, string xml)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
                    writer.Write(xml);
                }
                Add("[Content_Types].xml", """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/worksheets/sheet2.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>""");
                Add("_rels/.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
                Add("xl/workbook.xml", """<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="汇总" sheetId="1" r:id="rId1"/><sheet name="明细" sheetId="2" r:id="rId2"/></sheets></workbook>""");
                Add("xl/_rels/workbook.xml.rels", """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet2.xml"/></Relationships>""");
                for (int sheet = 1; sheet <= 2; sheet++)
                {
                    var rows = string.Concat(Enumerable.Range(1, 71).Select(i =>
                        $"<row r='{i}'>" + string.Concat(Enumerable.Range(0, 26).Select(c =>
                            $"<c r='{(char)('A' + c)}{i}'><v>{sheet * 1000 + 71 * c + i}</v></c>")) + "</row>"));
                    Add($"xl/worksheets/sheet{sheet}.xml", "<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData>" + rows + "</sheetData></worksheet>");
                }
            }
            var before = File.ReadAllBytes(source);
            var timer = Stopwatch.StartNew();
            doc = Document.Prepare(source, "quick");
            string timings = $"import {timer.ElapsedMilliseconds} ms\n";
            if (doc.ActiveLayout?.Quick != true) throw new InvalidOperationException("Quick workbook import");
            if (!doc.Sheets.SequenceEqual(new[] { "汇总", "明细" })) throw new InvalidOperationException("Sheet names");
            int allPages = doc.Count;
            int[] counts = new int[4];
            foreach (var fit in new[] { 0, 1, 2, 3 })
            {
                timer.Restart();
                var get = doc.RequestLayout(new[] { "明细" }, fit, true);
                var again = doc.RequestLayout(new[] { "明细" }, fit, true);
                doc.ApplyLayout(get.GetAwaiter().GetResult());
                if (again.GetAwaiter().GetResult() != doc.ActiveLayout) throw new InvalidOperationException("Repeated work");
                timings += $"fit {fit} {timer.ElapsedMilliseconds} ms, {doc.Count} pages\n";
                counts[fit] = doc.Count;
            }
            if (allPages != counts[0] * 2 || counts[3] != 1 || counts[1] >= counts[0] || counts[2] >= counts[0] ||
                !before.SequenceEqual(File.ReadAllBytes(source)) || doc.ToJob(CurrentOptions()).PageIndexes.Length != 1)
                throw new InvalidOperationException("Worksheet selection and fit: " + allPages + " / " + string.Join(",", counts));
            var rule = WatchRule.New(folder.FullName);
            rule.CustomOptions = PresetOptions(CurrentPreset() with { Fit = 3 });
            var options = RuleOptions(rule);
            var watched = Document.Prepare(source, "quick", worksheetFit: options.WorksheetFit);
            try
            {
                if (watched.Fit != 3 || watched.Count != 2 || watched.ToJob(options).PageIndexes.Length != 2)
                    throw new InvalidOperationException("Automatic workbook layout");
                var context = System.Threading.SynchronizationContext.Current;
                System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));
                try { ReviewWatchNotice(source, reports, watched.PrintablePath, counts[0]); }
                finally { System.Threading.SynchronizationContext.SetSynchronizationContext(context); }
                timings += $"custom rule: {watched.Count} pages for two worksheets\n";
            }
            finally { watched.ReleasePreview(); }
            docs.Add(doc);
            Select(doc);
            Totals();
            capture("workbook", 1180, 760);
            if (FitCards.Children.Count != 4) throw new InvalidOperationException("Missing fit choices");
            var paths = Enumerable.Range(0, 4).Select(i => doc.Cached(doc.SelectedSheets, i, true).Path).ToArray();
            timer.Restart();
            ((Button)FitCards.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            timings += $"cached switch including preview render {timer.ElapsedMilliseconds} ms\n";
            if (doc.PrintablePath != paths[0] || doc.Count != counts[0] || doc.ToJob().FilePath != paths[0])
                throw new InvalidOperationException("Cached selection/print mismatch");
            doc.Skipped.Add(1);
            ToggleSheets(doc);
            if (doc.Skipped.Count != 1 || doc.Fit != 0 || PageConfig.Children.Count != 0 ||
                ((StackPanel)((DockPanel)picker.Child).Children.OfType<Border>().Last().Child).Children.Count != 1)
                throw new InvalidOperationException("Opening sheet range must preserve original");
            capture("workbookMenu", 1180, 760);
            ((Button)FitCards.Children[3]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (picker != null || doc.Count != 1 || doc.Fit != 3 || doc.Skipped.Count != 0)
                throw new InvalidOperationException("Apply via right preview with menu open");
            ToggleSheets(doc);
            ((Button)FitCards.Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (doc.Count != counts[2] || doc.Skipped.Count > 0 || doc.PrintablePath != paths[2])
                throw new InvalidOperationException("Apply fit");
            capture("workbookCompact", 1000, 650);
            var originalWidth = Paper.Width;
            ZoomWheel(-120, new Point(120, 120));
            if (Paper.Width >= originalWidth) throw new InvalidOperationException("Small preview must zoom out");
            SetZoom(0);
            Remove(doc);
            if (paths.Any(File.Exists)) throw new InvalidOperationException("Cache retained after removal");
            File.WriteAllText(Path.Combine(reports, "timings.txt"), timings);

            void PumpUntil(Func<bool> ready, bool expectBusy = false)
            {
                var frame = new DispatcherFrame();
                var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
                timer.Restart();
                tick.Tick += (_, _) => { if (ready() || timer.Elapsed.TotalSeconds > 25) frame.Continue = false; };
                tick.Start();
                Dispatcher.PushFrame(frame);
                tick.Stop();
                if (!ready() || busy != expectBusy || importing != expectBusy || Commit.IsEnabled == expectBusy)
                    throw new InvalidOperationException("Unexpected import state");
            }
            // Offscreen review has no Application.Run loop to install the WPF context.
            var previous = System.Threading.SynchronizationContext.Current;
            System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));
            var photo = Path.Combine(reports, "light.png");
            int start = docs.Count;
            var previousDocs = docs.ToArray();
            int priorHistory = history.Count;
            var watchRule = WatchRule.New(folder.FullName);
            watchRule.Printer = "Offline";
            watchRule.CustomOptions = options;
            Navigate(Section.Watch);
            QueueWatched(watchRule, source);
            QueueWatched(watchRule, photo);
            PumpUntil(() => watchBatch?.Notice != null);
            var notice = watchBatch.Notice;
            var oldDevice = deviceName;
            notice.ChoosePrinter("办公室打印机");
            var selectedSheet = notice.rows[0].Sheets[1];
            selectedSheet.IsChecked = true;
            selectedSheet.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            PumpUntil(() => notice.rows[0].Pages.HasValue);
            if (notice.rows[0].Pages != 1 || notice.rows[1].Pages != 1) throw new InvalidOperationException("Watched sheet and image counts");
            var counted = notice.rows[0].File.Prepared;
            notice.rows[1].Include.IsChecked = false;
            notice.rows[1].Include.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            notice.open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(() => watchBatch == null);
            if (deviceName != "办公室打印机" || watchRule.Printer != "Offline" || section != Section.Print ||
                docs.Count != start + 2 || !docs.Take(start).SequenceEqual(previousDocs) ||
                docs[start] != counted || docs[start].SelectedSheets?.Single() != "明细" || docs[start].Fit != 3 || docs[start].Count != 1 ||
                !docs[start].Included || docs[start + 1].File != photo || docs[start + 1].Included || history.Count != priorHistory)
                throw new InvalidOperationException("Watch batch transfer must preserve selections without submitting");
            capture("watch-open-queue", 1360, 856);
            deviceName = oldDevice;
            Travel(false);
            if (!docs.SequenceEqual(previousDocs)) throw new InvalidOperationException("Undo watch transfer");
            // Hold the XLSX workers. All rows must be visible and the later image
            // must finish even if the first four files are all blocked workbooks.
            var copies = Enumerable.Range(1, 3).Select(i => Path.Combine(folder.FullName, $"明细-{i}.xlsx")).ToArray();
            foreach (string copy in copies) File.Copy(source, copy);
            Document.FastSlots.Wait();
            Document.FastSlots.Wait();
            try
            {
                Import(new[] { source }.Concat(copies).Append(photo).Append(photo).ToArray());
                if (!importing || ImportStrip.Visibility != Visibility.Visible || Shade.Visibility == Visibility.Visible)
                    throw new InvalidOperationException("Expected inline progress");
                PumpUntil(() => docs.Count == start + 5 && docs[^1].Count > 0, expectBusy: true);
                if (Rows.Children.Count != docs.Count || FileCount.Text != docs.Count.ToString() ||
                    docs[start].File != source || docs[start].Count != 0 || docs[start].Included || !CheckedInQueue(docs[start]) ||
                    docs[^1].File != photo || ImportCount.Text != "1 / 5" || ImportTitle.Text.Contains("xlsx"))
                    throw new InvalidOperationException("Batch staging or parallel preparation");
                Select(docs[^1]);
                capture("batch", 1180, 760);
                ((Button)ImportActions.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PumpUntil(() => !importing);
                if (docs.Count != start + 1 || current != docs[^1] || current.File != photo)
                    throw new InvalidOperationException("Keep completed files on cancellation");
                Remove(docs[^1]);
                HideImport();
            }
            finally
            {
                Document.FastSlots.Release(2);
                foreach (string copy in copies) File.Delete(copy);
            }
            Import(new[] { source, photo });
            PumpUntil(() => !importing);
            if (docs.Count != start + 2 || docs[start].File != source || docs[start + 1].File != photo ||
                ImportStrip.Visibility == Visibility.Visible) throw new InvalidOperationException("Import order or progress");
            var book = docs[start];
            PumpUntil(() => book.Cached(null, 3, true) != null);
            if (book.Fit != 0) throw new InvalidOperationException("Import defaults to original size");
            ToggleSheets(book);
            ((Button)FitCards.Children[3]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((Button)FitCards.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((Button)FitCards.Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (book.Fit != 2 || draft != null || picker != null) throw new InvalidOperationException("Last selection must win");
            Travel(false);
            if (book.Fit != 1) throw new InvalidOperationException("Undo layout");
            Travel(true);
            if (book.Fit != 2) throw new InvalidOperationException("Redo layout");
            ToggleSheets(book);
            var sheetList = (StackPanel)((ScrollViewer)((DockPanel)picker.Child).Children.OfType<ScrollViewer>().Single()).Content;
            var first = (CheckBox)sheetList.Children[0];
            first.IsChecked = false;
            first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((Button)FitCards.Children[3]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(() => !applyingFit);
            if (book.Fit != 3 || book.Count != 1 || book.SelectedSheets?.Single() != "明细" || picker != null)
                throw new InvalidOperationException("Apply selected sheet and layout in one click");
            var oldOptions = CurrentOptions();
            var linked = CurrentPreset() with { Name = "Test", Fit = 1 };
            var configured = PresetOptions(linked);
            book.Copies = 3;
            var changing = ApplyPreset(configured);
            PumpUntil(() => changing.IsCompleted);
            changing.GetAwaiter().GetResult();
            if (book.Fit != 1 || book.Count != counts[1] || book.SelectedSheets?.Single() != "明细" || book.Copies != 3
                || book.ToJob(configured).PageIndexes.Length != counts[1] || CurrentOptions().WorksheetFit != 1)
                throw new InvalidOperationException("Queue template application");
            // Exercise the same persisted queue and asynchronous restore as the recovery prompt.
            var savedQueue = Path.Combine(reports, "queue-test.printpile");
            WriteJson(savedQueue,CurrentTask());
            var restoredTask = ReadTask(savedQueue);
            LoadJobs(restoredTask,false);
            PumpUntil(() => !busy);
            if (docs[start] == book || docs[start].SelectedSheets?.Single() != "明细" || docs[start].Copies != 3 ||
                docs[start].Fit != 1 || docs[start].Count != counts[1] || !docs[start+1].Picture)
                throw new InvalidOperationException("Recover workbook layout, sheets and copies");
            var export = WritePdf(Path.Combine(reports,"mixed.pdf"),
                OutputPlan(new[] { docs[start], docs[start+1] },false),false,true,true,null,PdfMode.Native);
            PumpUntil(() => export.IsCompleted);
            export.GetAwaiter().GetResult();
            Travel(false);
            if (docs[start] != book) throw new InvalidOperationException("Undo task restore");
            ImportStatus("正在添加   加班打车报销.xlsx", 2, 3, () => { });
            capture("import", 1180, 760);
            HideImport();
            Remove(docs[start + 1]);
            Remove(docs[start]);
            Import(new[] { source });
            ((Button)ImportActions.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            PumpUntil(() => !importing);
            if (docs.Count != start || !ImportActions.IsEnabled) throw new InvalidOperationException("Cancel import");
            HideImport();
            Import(new[] { folder.FullName, source, Path.Combine(folder.FullName, "missing.pdf") });
            PumpUntil(() => !importing);
            if (docs.Count != start + 1 || docs[^1].File != source || docs[^1].Count <= 0 ||
                ImportStrip.Visibility != Visibility.Visible || ImportActions.Children.Count != 2)
                throw new InvalidOperationException("Folder duplicate and partial failure");
            if (docs[^1].Fit != 1 || docs[^1].Count != 2 * counts[1])
                throw new InvalidOperationException("Queued workbook did not inherit the template");
            SetOptions(oldOptions);
            Remove(docs[^1]);
            HideImport();
            System.Threading.SynchronizationContext.SetSynchronizationContext(previous);
        }
        finally
        {
            doc?.ReleasePreview();
            File.Delete(source);
            folder.Delete();
        }
    }
}
