using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;
using System.Windows.Threading;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    bool importing, pickedDuringImport;

    void UpdateDropZone()
    {
        bool large = DropZone.ActualHeight >= 148;
        DropZone.Background = System.Windows.Media.Brushes.Transparent;
        DropZone.IsEnabled = !printing && !importing;
        DropOutline.Stroke = B("Edge");
        DropLabel.Orientation = large ? Orientation.Vertical : Orientation.Horizontal;
        DropIcon.FontSize = large ? 32 : 17;
        DropIcon.Foreground = B(large ? "Blue" : "Sub");
        DropHint.Margin = large ? new Thickness(0, 10, 0, 0) : new Thickness(8, 0, 0, 0);
        DropHint.FontSize = large ? 15 : 13;
        DropHint.Foreground = B(large ? "Ink" : "Sub");
        DropHint.Text = Local(importing ? "正在添加文件…" : "拖入文件或文件夹，或点击添加");
        DropTypes.Text = preferences.English ? "PDF, Office, images and text  ·  Ctrl+V to paste files" : "支持 PDF、Office 文档、图片和文本  ·  Ctrl+V 粘贴文件";
        DropTypes.Visibility = large ? Visibility.Visible : Visibility.Collapsed;
    }

    void ImportStatus(string title, int done, int total, Action stop)
    {
        ImportStrip.Visibility = Visibility.Visible;
        UpdateDropZone();
        ImportTitle.Text = title;
        ImportTitle.ToolTip = title;
        ImportCount.Text = total > 0 ? $"{done} / {total}" : "";
        ImportProgress.IsIndeterminate = total == 0;
        ImportProgress.Visibility = Visibility.Visible;
        ImportProgress.Maximum = Math.Max(1, total);
        ImportProgress.Value = done;
        if (ImportActions.Children.Count == 0)
            ImportActions.Children.Add(Btn(T("停止添加", 13, "Blue"), stop));
        if (TaskbarItemInfo != null)
        {
            TaskbarItemInfo.ProgressState = ImportProgress.IsIndeterminate ? TaskbarItemProgressState.Indeterminate : TaskbarItemProgressState.Normal;
            TaskbarItemInfo.ProgressValue = total > 0 ? (double)done / total : 0;
            TaskbarItemInfo.Description = title;
        }
    }

    void HideImport()
    {
        ImportStrip.Visibility = Visibility.Collapsed;
        ImportProgress.IsIndeterminate = false;
        ImportActions.Children.Clear();
        UpdateDropZone();
    }

    void ReportImport(int added, int skipped, List<string> errors, bool canceled)
    {
        HideImport();
        ImportActions.IsEnabled = true;
        if (errors.Count == 0 && skipped == 0 && !canceled) return;
        ImportStrip.Visibility = Visibility.Visible;
        UpdateDropZone();
        ImportProgress.Visibility = Visibility.Collapsed;
        ImportCount.Text = "";
        ImportTitle.Text = (canceled ? "已停止  ·  " : "") + $"已添加 {added} 个" +
            (skipped == 0 ? "" : $"  ·  已跳过 {skipped} 个重复或临时文件") +
            (errors.Count == 0 ? "" : $"  ·  {errors.Count} 个未能添加");
        ImportTitle.ToolTip = string.Join("\n", errors.Take(12));
        if (errors.Count > 0)
            ImportActions.Children.Add(Btn(T("查看原因", 13, "Blue"), () => Message("未能添加的文件", string.Join("\n", errors))));
        ImportActions.Children.Add(Tool("\uE8BB", "关闭", HideImport, "Sub", 12));
    }

    enum ImportKind { File, Workbook, Office }

    static ImportKind KindForImport(Document entry, bool local) =>
        !local || entry.Picture || entry.Ext == ".pdf" ? ImportKind.File :
        entry.Ext == ".xlsx" ? ImportKind.Workbook : ImportKind.Office;

    static async Task<Document> PrepareImport(string path, ImportKind kind, bool local, int worksheetFit, CancellationToken stop)
    {
        var slots = kind == ImportKind.Workbook ? Document.FastSlots :
            kind == ImportKind.Office ? Document.OfficeSlot : null;
        if (slots != null) await slots.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                if (local) return Document.Prepare(path, "quick", worksheetFit: worksheetFit);
                if (Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                    lock (Document.PdfGate) return Document.Open(path);
                var doc = Document.Open(path);
                if (doc.Excel) doc.Fit = worksheetFit;
                return doc;
            }, stop).ConfigureAwait(false);
        }
        finally { slots?.Release(); }
    }

    async void Import(string[] paths) => await ImportFiles(paths);

    async Task ImportFiles(string[] paths, IReadOnlyDictionary<string, WatchPick> watched = null)
    {
        if (busy || paths.Length == 0) return;
        if (paths.Length == 1 && paths[0].EndsWith(".printpile",StringComparison.OrdinalIgnoreCase)) { AskLoad(paths[0]); return; }
        var prior = CaptureQueue("添加文件");
        marked.Clear();
        if (focus) ToggleFocus();
        ClosePicker();
        HidePages();
        ForgetRemoval();
        Query.Clear();
        using var stop = new CancellationTokenSource();
        using var unlock = new SemaphoreSlim(1);
        void Cancel()
        {
            stop.Cancel();
            ImportActions.IsEnabled = false;
            ImportTitle.Text = Local("已停止添加，正在收尾…");
        }
        var errors = new List<string>();
        int skipped = 0, start = docs.Count, added = 0, done = 0;
        bool local = live;
        int worksheetFit = advanced.WorksheetFit;
        var batch = new List<Document>();
        var known = docs.Select(d => d.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var paint = System.Diagnostics.Stopwatch.StartNew();
        string title = "";
        busy = importing = true;
        pickedDuringImport = false;
        ImportActions.IsEnabled = true;
        ViewButtons.IsEnabled = PageTools.IsEnabled = Pager.IsEnabled = Tabs.IsEnabled = Columns.IsEnabled = Options.IsEnabled = Commit.IsEnabled = PageConfig.IsEnabled = Query.IsEnabled = false;
        TaskbarItemInfo = new TaskbarItemInfo();
        HideImport();
        ImportStatus(Local("正在读取文件…"), 0, 0, Cancel);
        Header();
        RefreshAll();
        try
        {
            // Resolve the whole selection off the UI thread. Reserve one fixed row per file
            // before starting any conversions, regardless of their completion order.
            await Task.Run(() =>
            {
                foreach (var path in paths)
                {
                    if (stop.IsCancellationRequested) break;
                    try
                    {
                        foreach (var file in watched == null ? ExpandFiles(path, stop.Token) : new[] { path })
                        {
                            if (stop.IsCancellationRequested) break;
                            string name = Path.GetFileName(file);
                            if (name.StartsWith("~$", StringComparison.Ordinal) || !known.Add(file)) { skipped++; continue; }
                            batch.Add(new Document(name, 0) { File = file, State = "等待", Enabled = watched?[file].Included ?? true });
                        }
                    }
                    catch (Exception ex) { errors.Add(ex.Message); }
                }
            });
            if (batch.Count == 0 || stop.IsCancellationRequested) return;
            docs.AddRange(batch);
            DrawRows();
            Totals();
            ListScroll.ScrollToVerticalOffset(start * 52);
            title = preferences.English ? $"Preparing files ({batch.Count})" : $"正在准备 {batch.Count} 个文件";
            ImportStatus(title, 0, batch.Count, Cancel);
            await Dispatcher.Yield(DispatcherPriority.Background);

            // Each lane owns a bounded number of active tasks. A long run of Office
            // documents cannot hold up images, PDFs or fast workbook conversions.
            var work = new List<Task>();
            foreach (var group in Enumerable.Range(0, batch.Count).GroupBy(i => KindForImport(batch[i], local)))
            {
                var queue = new Queue<int>(group);
                int workers = Math.Min(queue.Count, group.Key == ImportKind.Office ? 1 : 2);
                for (int i = 0; i < workers; i++) work.Add(ProcessLane(queue, group.Key));
            }
            await Task.WhenAll(work);
            if (!stop.IsCancellationRequested && watched == null)
            {
                try { await ApplyMatches(docs.Skip(start).Where(d => d.Count > 0), false); }
                catch (Exception ex) { errors.Add("自动规则未应用  " + ex.Message); }
            }
        }
        finally
        {
            // All workers have stopped. Only fully prepared entries can enter a print job.
            if (added < batch.Count && docs.Count > start)
            {
                var unfinished = batch.ToHashSet();
                docs.RemoveAll(unfinished.Contains);
            }
            if (added > 0) Push(prior);
            if (!pickedDuringImport && added > 0) { current = docs[start]; zoom = 0; }
            TaskbarItemInfo = null;
            busy = importing = false;
            ViewButtons.IsEnabled = PageTools.IsEnabled = Pager.IsEnabled = Tabs.IsEnabled = Columns.IsEnabled = Options.IsEnabled = Commit.IsEnabled = PageConfig.IsEnabled = Query.IsEnabled = true;
            Header();
            RefreshAll();
            ReportImport(added, skipped, errors, stop.IsCancellationRequested);
        }

        async Task ProcessLane(Queue<int> queue, ImportKind kind)
        {
            // Queue access and row updates stay on the WPF dispatcher.
            while (!stop.IsCancellationRequested && queue.TryDequeue(out int index))
            {
                int row = start + index;
                var entry = batch[index];
                entry.State = Local(kind == ImportKind.File ? "读取中" : "转换中");
                SetRowState(entry);
                Document ready = null;
                try
                {
                    var pick = watched?[entry.File];
                    int fit = pick?.File.Options?.WorksheetFit ?? worksheetFit;
                    if (pick != null)
                    {
                        var source = new FileInfo(entry.File);
                        if (!source.Exists || pick.File.Stamp != (source.Length, source.LastWriteTimeUtc.Ticks))
                            throw new IOException(Local("等待期间文件已改变，已停止打印。"));
                    }
                    // Transfer the counted layout to the queue, including its selected
                    // worksheets. Opening before the count finishes uses normal import.
                    if (pick?.Pages > 0 && pick.File.Prepared != null)
                    {
                        ready = pick.File.Prepared;
                        pick.File.Prepared = null;
                        ready.RequireUnchanged();
                    }
                    else try { ready = await PrepareImport(entry.File, kind, local, fit, stop.Token); }
                    catch (PdfPasswordRequiredException) when (local && !stop.IsCancellationRequested)
                    {
                        await unlock.WaitAsync(stop.Token);
                        try
                        {
                            var prompt = new PdfPasswordWindow(entry.Name, "请输入打开密码，仅在当前队列使用") { Owner = this };
                            if (prompt.ShowDialog() != true) throw new IOException("已取消解锁");
                            string password = prompt.Password;
                            ready = await Task.Run(() => Document.Prepare(entry.File, password: password), stop.Token);
                        }
                        finally { unlock.Release(); }
                    }
                    if (pick != null)
                    {
                        if (pick.File.Stamp != (ready.SourceLength, ready.SourceTicks))
                            throw new IOException(Local("等待期间文件已改变，已停止打印。"));
                        if (pick.Sheets.Length > 0 && ready.SelectedSheets?.SequenceEqual(pick.Sheets) != true)
                            ready.ApplyLayout(await ready.RequestLayout(pick.Sheets, fit, ready.ActiveLayout.Quick));
                        ready.Enabled = pick.Included;
                        if (pick.File.Options != null && (pick.File.Rule.CustomOptions != null || !string.IsNullOrWhiteSpace(pick.File.Rule.TemplateName)))
                            ready.Overrides = WatchRules.TemplateToOverride(pick.File.Options);
                    }
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { ready?.ReleasePreview(); return; }
                catch (Exception ex)
                {
                    ready?.ReleasePreview();
                    ready = null;
                    entry.State = "失败";
                    entry.Error = ex.Message;
                    statusLabels.Remove(entry);
                    QueueRow(entry, (Border)Rows.Children[row]);
                    errors.Add(entry.Name + "  " + ex.Message);
                }
                if (stop.IsCancellationRequested) { ready?.ReleasePreview(); return; }
                done++;
                if (ready != null)
                {
                    added++;
                    docs[row] = ready;
                    statusLabels.Remove(entry);
                    bool preview = index == 0 && !pickedDuringImport;
                    if (preview) { current = ready; zoom = 0; }
                    QueueRow(ready, (Border)Rows.Children[row]);
                    if (preview) DrawPreview();
                }
                ImportStatus(title, done, batch.Count, Cancel);
                if (paint.ElapsedMilliseconds >= 150)
                {
                    paint.Restart();
                    Totals();
                    await Dispatcher.Yield(DispatcherPriority.Background);
                }
            }
        }
    }
}
