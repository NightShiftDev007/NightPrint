using System;
using System.Collections.Generic;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;
using BatchPrintCN;
using Microsoft.Win32;

namespace NightPrint;

public partial class Desk
{
    readonly List<Document> demoQueue = new();
    readonly List<Document> localQueue = new();
    List<Document> docs => live ? localQueue : demoQueue;
    bool live, busy;
    string deviceName;
    string DeviceLabel => live ? deviceName ?? "选择本机打印机" : printers[printer];

    void SwitchMode(bool actual)
    {
        if (!reviewing || busy || live == actual) return;
        FlushSave();
        ForgetRemoval();
        marked.Clear();

        resumeReview = null;
        HideImport();
        live = actual;
        if (live && !reviewing && string.IsNullOrWhiteSpace(deviceName))
        {
            try
            {
                var settings = new PrinterSettings();
                if (settings.IsValid) deviceName = settings.PrinterName;
            }
            catch (Exception e) { FileLogger.Write(e.Message); }
        }
        ResetHistory();
        SyncWatch();
        if (section != Section.Settings) Title = live ? "夜印 NightPrint · 本机打印" : "夜印 NightPrint · 演示队列";
        current = docs.FirstOrDefault();
        if (focus) ToggleFocus();
        zoom = 0;
        Query.Clear();
        ListScroll.ScrollToTop();
        Header();
        RefreshAll();
        DrawSection();
        OfferRecovery();
    }

    void BeginWork(string title)
    {
        OpenDialog(title, 510);
        busy = true;
        DialogHeader.Children[0].Visibility = Visibility.Collapsed;
        TaskbarItemInfo = new TaskbarItemInfo { ProgressState = TaskbarItemProgressState.Indeterminate, Description = title };
        var minimize = Tool("\uE921", "最小化", () => WindowState = WindowState.Minimized, "Sub", 12);
        DockPanel.SetDock(minimize, Dock.Right);
        DialogHeader.Children.Insert(0, minimize);
    }

    void EndWork()
    {
        busy = false;
        TaskbarItemInfo = null;
        CloseDialog();
    }

    void Message(string title, string message)
    {
        OpenDialog(title, 510);
        Note(message);
        Finish("知道了", CloseDialog);
    }

    static string ValidateDevice(string name, PrintOptions options)
    {
        var settings = new PrinterSettings { PrinterName = name };
        if (!settings.IsValid) throw new InvalidOperationException("打印机不存在或无法访问，请重新选择。");
        var notes = new List<string>();
        if (options.Duplex != DuplexMode.Simplex && !settings.CanDuplex)
            notes.Add("设备不支持双面，请切换到单面。");
        if (options.Color == ColorMode.Color && !settings.SupportsColor)
            notes.Add("设备不支持彩色，请切换到黑白。");
        if (settings.PaperSizes.Count > 0 && !settings.PaperSizes.Cast<PaperSize>().Any(s => s.Kind == options.Paper))
            notes.Add($"设备不支持 {options.PaperDisplayName}，请选择其他纸张。");
        return string.Join("\n", notes);
    }

    void Retry(IEnumerable<Document> files)
    {
        if (ReviewPageDraft(() => Retry(files))) return;
        var pending = files.Where(d => d.Selected > 0).ToList();
        if (pending.Count == 0) return;
        if (pending.Any(d => !d.Enabled)) Remember("重新勾选");
        foreach (var d in pending) d.Enabled = true;
        RefreshAll();
        ConfirmLocal(pending);
    }

    async void ConfirmLocal(List<Document> subset = null, bool checkedPlan = false)
    {
        if (busy || applyingFit || !live) return;
        if (!checkedPlan) { ReviewChecks(subset,true); return; }
        if (!CheckRanges(subset ?? docs)) return;
        var selected = (subset ?? docs).Where(d => d.Included).ToList();
        if (selected.Count == 0) return;
        if (deviceName == null) { PickDevice(); return; }

        var options = CurrentOptions();
        var name = deviceName;
        BeginWork("检查打印参数");
        try
        {
            var plan = selected.Select(d => (Doc: d, Options: Effective(d))).ToArray();
            string issue = await Task.Run(() =>
            {
                var blank = plan.FirstOrDefault(p => PageTotal(p.Doc, p.Options) == 0);
                if (blank.Doc != null) return blank.Doc.Name + " 的页码范围与奇偶页设置没有交集。";
                foreach (var p in plan.DistinctBy(p => (p.Options.Duplex, p.Options.Paper, p.Options.Color)))
                {
                    string reason = ValidateDevice(name, p.Options);
                    if (reason.Length != 0) return p.Doc.Name + "\n" + reason;
                }
                foreach (var item in plan) item.Doc.Inspect();
                return "";
            });
            EndWork();
            RefreshAll();
            if (issue.Length > 0)
            {
                Message("需要调整打印设置", issue);
                DialogFooter.Children.Insert(0, ActionButton("高级打印", () => ModifyPlan(selected)));
                return;
            }
        }
        catch (Exception ex) { EndWork(); Message("打印检查未通过", ex.Message); return; }
        bool ask = preferences.AskFolder;
        if (name.Contains("Microsoft Print to PDF", StringComparison.OrdinalIgnoreCase))
        {
            string output = OutputFolder;
            if (preferences.AskFolder || !Directory.Exists(output))
            {
                var folder = new OpenFolderDialog { Title = "选择 PDF 输出文件夹" };
                if (Directory.Exists(output)) folder.InitialDirectory = output;
                if (folder.ShowDialog(this) != true) return;
                output = folder.FolderName;
                preferences.Folder = output;
                SavePreferences();
            }
            options.PrintoutDirectory = output;
        }
        OpenDialog("确认提交到本机打印队列", 605);
        Note(name);
        if (options.PrintoutDirectory != null)
        {
            Note("PDF 保存位置  " + options.PrintoutDirectory);
            if (ask)
            {
                var reuse = new CheckBox { Content = "以后使用此目录，不再询问", Margin = new Thickness(0, 0, 0, 8) };
                reuse.Click += (_, _) => ask = reuse.IsChecked != true;
                ContentStack.Children.Add(reuse);
            }
        }
        NoteHiddenSelections(selected);
        ShowPlan(selected);
        DialogFooter.Children.Add(ActionButton("修改参数", () => ModifyPlan(selected)));
        Note("确认后将向以上设备发送真实任务。已提交的任务需在 Windows 打印队列中取消。");
        DialogFooter.Children.Add(ActionButton("返回检查", CloseDialog));
        Finish("确认打印", () =>
        {
            if (ask != preferences.AskFolder) { preferences.AskFolder = ask; SavePreferences(); }
            SubmitLocal(name, selected, options);
        });
    }

    Task<PrintRunResult> RunOnSta(BatchPrinter worker, List<Document> selected, PrintOptions options, string device)
    {
        var profile=Profile(device);
        var pending = new TaskCompletionSource<PrintRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                // Validate the whole selection before the first job goes to the spooler.
                lock (Document.PdfGate)
                {
                    var jobs = selected.Select(d => d.ToJob(options)).ToList();
                    var lookup=jobs.Select((j,i)=>(j,doc:selected[i])).ToDictionary(pair=>pair.j,pair=>pair.doc);
                    worker.RenderJob=(print,job)=>PrintQueueDocument(print,lookup[job],job,options,profile);
                    pending.SetResult(worker.Run(jobs));
                }
            }
            catch (Exception ex) { pending.SetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return pending.Task;
    }

    async void SubmitLocal(string name, List<Document> selected, PrintOptions options)
    {
        if (busy || !live || deviceName != name || selected.Count == 0) return;
        var timer = new System.Diagnostics.Stopwatch();
        var samples = new List<double>();
        var caption = T("正在核对文件…");
        var bar = new ProgressBar { Height = 6, Margin = new Thickness(0, 14, 0, 10), Maximum = selected.Count, Foreground = B("Blue") };

        var reasons = new List<string>();
        var worker = new BatchPrinter(name, options, FileLogger.Write, null,
            path => selected.FirstOrDefault(d => string.Equals(d.PrintablePath, path, StringComparison.OrdinalIgnoreCase))?.PdfPassword);
        int completed = 0;
        foreach (var doc in selected) { doc.State = "等待"; doc.Error = null; }
        var queueLabel = T("", 13, "Sub");
        using var pauseGate=new ManualResetEventSlim(true);
        worker.BeforeJob=pauseGate.Wait;
        BeginSubmission(caption, bar, queueLabel, () => {worker.CancelRequested = true;pauseGate.Set();});
        Button pause=null;
        pause=ActionButton("暂停后续提交",()=>
        {
            if(pauseGate.IsSet){pauseGate.Reset();pause.Content=T("继续提交");}
            else{pauseGate.Set();pause.Content=T("暂停后续提交");}
        });
        DockPanel.SetDock(pause,Dock.Right);
        JobStrip.Children.Insert(1,pause);
        DrawRows();
        var poll = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        bool polling = false;
        poll.Tick += async (_, _) =>
        {
            if (polling || completed >= selected.Count) return;
            polling = true;
            int index = completed;
            var status = await Task.Run(() => QueueMonitor.PollJobStatus(name, selected[index].Name));
            polling = false;
            if (!poll.IsEnabled || index != completed) return;
            queueLabel.Text = status?.Reason switch
            {
                QueueReason.PaperOut => "打印机缺纸",
                QueueReason.Offline => "打印机离线",
                QueueReason.Deleting => "正在取消",
                QueueReason.Blocked => "任务受阻",
                _ => status?.State switch
                {
                    QueueState.Queued => "正在排队", QueueState.Printing => "正在打印",
                    QueueState.Completed => "任务已完成", QueueState.Failed => "任务异常", _ => ""
                }
            };
        };
        poll.Start();
        worker.Progress = p => Dispatcher.Invoke(() =>
        {
            if (completed >= selected.Count) return;
            var doc = selected[completed];
            caption.Text = $"{completed + 1} / {selected.Count}    {doc.Name}";
            TaskbarItemInfo.Description = $"正在提交 {completed + 1} / {selected.Count}，剩余 {selected.Count - completed} 个文件";
            if (p.Stage == PrintStage.Started)
            {
                timer.Restart();
                doc.State = "提交中";
                SetRowState(doc);
                queueLabel.Text = "";
                caption.Text += Eta(samples, selected.Count - completed) + (reasons.Count == 0 ? "" : $"   ·   失败 {reasons.Count}");
                return;
            }
            if (timer.IsRunning) { timer.Stop(); samples.Add(timer.Elapsed.TotalSeconds); }
            doc.Error = p.Reason;
            doc.State = p.Stage == PrintStage.Completed ? "已提交" : "失败";
            if (p.Stage == PrintStage.Failed) reasons.Add(doc.Name + "    " + p.Reason);
            SetRowState(doc);
            bar.Value = ++completed;
            TaskbarItemInfo.ProgressState = TaskbarItemProgressState.Normal;
            TaskbarItemInfo.ProgressValue = (double)completed / selected.Count;
        });
        string result;
        try
        {
            var run = await RunOnSta(worker, selected, options,name);
            result = $"已提交 {run.Ok} 个，失败 {run.Fail} 个，未发送 {selected.Count - run.Ok - run.Fail} 个";
        }
        catch (Exception ex) { result = "任务中断，请检查系统打印队列"; reasons.Add(ex.Message); }
        finally
        {
            poll.Stop();
            foreach (var doc in selected.Where(d => d.State is "等待" or "提交中")) doc.State = "未发送";
            EndWork();
            LockQueue(false);
        }
        if (selected.LastOrDefault(d=>d.State=="已提交") is Document last) TrackLastJob(name,last.Name);
        RecordBatch(name, selected, false, result);
        ScheduleSave();
        RefreshAll();
        Message("打印队列", string.Join("\n", new[] { result, options.PrintoutDirectory }.Concat(reasons).Where(s => s != null)));
    }
}
