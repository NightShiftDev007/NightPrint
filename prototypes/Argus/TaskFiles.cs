using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using BatchPrintCN;
using Microsoft.Win32;

namespace NightPrint;

public partial class Desk
{
    sealed record TaskFile(int Version, bool Local, Preset Options, JobRow[] Items);
    readonly DispatcherTimer saveDelay = new() { Interval = TimeSpan.FromMilliseconds(600) };
    bool offeredRecovery, dirtyQueue;
    string RecoveryPath => StorePath("last-queue");
    string RecentPath => StorePath("recent-tasks");
    TaskFile CurrentTask() => new(1, live, CurrentPreset(), docs.Select(SaveRow).ToArray());

    static void WriteJson<T>(string path, T data)
    {
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write))
                JsonSerializer.Serialize(file, data, TaskJson);
            File.Move(tmp, path, true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    void ScheduleSave()
    {
        if (!live || reviewing || !preferences.RememberQueue) return;
        dirtyQueue = true;
        saveDelay.Stop();
        saveDelay.Start();
    }

    void FlushSave()
    {
        saveDelay.Stop();
        if (!dirtyQueue || reviewing || !live) return;
        if (busy || importing || applyingFit) { saveDelay.Start(); return; }
        try
        {
            WriteJson(RecoveryPath, CurrentTask());
            dirtyQueue = false;
        }
        catch (Exception ex)
        {
            settingWarning = "队列自动保存失败  " + ex.Message;
            if (Shade.Visibility != Visibility.Visible) Message("队列自动保存失败", ex.Message);
        }
    }

    List<string> Recent()
    {
        try { return reviewing || !File.Exists(RecentPath) ? new() :
            JsonSerializer.Deserialize<List<string>>(File.ReadAllText(RecentPath)) ?? new(); }
        catch { return new(); }
    }

    void TrackRecent(string path)
    {
        if (reviewing || path == RecoveryPath) return;
        try { WriteJson(RecentPath, Recent().Prepend(path).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToArray()); }
        catch (Exception ex) { settingWarning = ex.Message; }
    }

    void SaveTask()
    {
        if (busy || ReviewPageDraft(SaveTask)) return;
        if (docs.Count == 0) { Message("保存任务", "请先添加文件。"); return; }
        var picker = new SaveFileDialog { FileName = $"打印任务-{DateTime.Now:yyyyMMdd-HHmm}.printpile",
            Filter = "NightPrint|*.printpile", DefaultExt = ".printpile", AddExtension = true };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            if (!picker.FileName.EndsWith(".printpile", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请使用 .printpile 扩展名");
            WriteJson(picker.FileName, CurrentTask());
            TrackRecent(picker.FileName);
        }
        catch (Exception ex) { Message("任务保存失败", ex.Message); }
    }

    void TaskMenu()
    {
        OpenDialog("打印任务", 555);
        Note("保存队列顺序、选页、分组和打印参数。任务文件包含源文件路径，不含文档内容和密码。");
        Choice("另存为 .printpile", () => { CloseDialog(); SaveTask(); });
        Choice("打开任务文件", () =>
        {
            var open = new OpenFileDialog { Filter = "NightPrint|*.printpile" };
            if (open.ShowDialog(this) == true) AskLoad(open.FileName);
        });
        if (live && File.Exists(RecoveryPath)) Choice("恢复上次本机队列", () => AskLoad(RecoveryPath));
        var recent = Recent();
        if (recent.Count > 0) Note("最近打开");
        foreach (var path in recent.Where(s => !string.IsNullOrWhiteSpace(s)))
            Choice(Path.GetFileName(path) + "   ·   " + Path.GetDirectoryName(path), () => AskLoad(path));
        Finish("关闭", CloseDialog);
    }

    void OfferRecovery()
    {
        if (!preferences.RememberQueue || !started || reviewing || offeredRecovery || !live || section != Section.Print || busy || !IsLoaded) return;
        offeredRecovery = true;
        if (docs.Count == 0 && File.Exists(RecoveryPath)) AskLoad(RecoveryPath, true);
    }

    static TaskFile ReadTask(string path)
    {
        if (new FileInfo(path).Length > 64 * 1024 * 1024) throw new InvalidDataException("任务文件过大。");
        using var file = File.OpenRead(path);
        return JsonSerializer.Deserialize<TaskFile>(file, TaskJson) ?? throw new InvalidDataException("任务为空。");
    }

    void ValidateTask(TaskFile task)
    {
        if (task is not { Version: 1, Items: not null, Options: not null } || task.Items.Length > 20000)
            throw new InvalidDataException("任务格式无效或版本不支持。");
        var p = task.Options;
        if (p.Size < 0 || p.Size >= kinds.Length || p.Fit is < 0 or > 3 || p.Percent is < 1 or > 400 ||
            p.PerSheet is not (1 or 2 or 4 or 6 or 9 or 16) || !Enum.IsDefined(p.Scale) || !Enum.IsDefined(p.Parity))
            throw new InvalidDataException("打印参数无效。");
        foreach (var r in task.Items)
        {
            if (r == null || string.IsNullOrWhiteSpace(r.Name) || r.Count is < 1 or > 1000000 ||
                r.Copies is < 1 or > 99 || r.Rotation is not (0 or 90 or 180 or 270) || r.Fit is < 0 or > 3 ||
                r.Skipped == null || r.Skipped.Any(i => i < 0 || i >= r.Count) || r.Skipped.Distinct().Count() >= r.Count ||
                r.Parameters?.PagesPerSheet is not (null or 1 or 2 or 4 or 6 or 9 or 16) ||
                r.Parameters?.ScalePercent is < 1 or > 400 || r.Parameters?.Copies != null || r.Parameters?.PageRange != null ||
                (r.Path == null && (task.Local || !Document.Samples().Any(s => s.Name == r.Name && s.Count == r.Count))) ||
                (r.Path != null && !Path.IsPathFullyQualified(r.Path)))
                throw new InvalidDataException("任务中包含无效的文件或参数。");
            var o = EffectiveOptions.Resolve(PresetOptions(p), r.Parameters);
            if (!Enum.IsDefined(o.Duplex) || !Enum.IsDefined(o.Orientation) || !Enum.IsDefined(o.Color) ||
                !Enum.IsDefined(o.PageParity) || !Enum.IsDefined(o.EffectiveScale) || !kinds.Contains(o.Paper))
                throw new InvalidDataException("文件参数无效。");
        }
    }

    void AskLoad(string path, bool recovery = false)
    {
        try
        {
            var task = ReadTask(path);
            ValidateTask(task);
            if (task.Items.Length == 0) { if (!recovery) Message("打印任务", "该任务中没有文件。"); return; }
            if (task.Local != live)
            {
                Message("任务不兼容","该文件是旧版演示任务，无法作为实际打印任务加载。");
                return;
            }
            OpenDialog(recovery ? "恢复上次本机队列" : "打开打印任务", 540);
            Note($"{task.Items.Length} 个文件  ·  {Describe(task.Options)}");
            Note("将读取以下路径并替换当前队列。仅打开可信任务，恢复后请核对参数，不会自动提交。");
            foreach (var r in task.Items)
            {
                var text = T(r.Path ?? r.Name,12,"Sub");
                text.ToolTip = text.Text;
                ContentStack.Children.Add(text);
            }
            DialogFooter.Children.Add(ActionButton("取消", CloseDialog));
            Finish("加载到队列", () => { CloseDialog(); TrackRecent(path); LoadJobs(task, false); });
        }
        catch (Exception ex) { Message("无法打开任务", ex.Message); }
    }

    static Document RestoreJob(JobRow row, bool local)
    {
        Document d = null;
        try
        {
            if (row.Path == null) d = Document.Samples().Single(x => x.Name == row.Name);
            else
            {
                var info = new FileInfo(row.Path);
                if (!info.Exists) throw new IOException("找不到文件");
                if (!FileClassifier.IsSupported(row.Path)) throw new IOException("不支持的格式或文件不可读");
                if (row.Ticks != 0 && (info.LastWriteTimeUtc.Ticks != row.Ticks || info.Length != row.Length))
                    throw new IOException("源文件已更改，请重新添加");
                if (local)
                {
                    d = Document.Prepare(row.Path, row.Quick ? "minipdf" : "auto", worksheetFit: row.Fit);
                    if (row.Sheets != null && d.Excel) d.ConvertOffice(row.Sheets, row.Fit, row.Quick ? "minipdf" : "com");
                }
                else lock (Document.PdfGate) d = Document.Open(row.Path);
            }
            if (row.Ticks != 0 && (d.SourceTicks != row.Ticks || d.SourceLength != row.Length)) throw new IOException("文件在读取过程中发生变化");
            if (d.Count != row.Count) throw new IOException("页数已变化，请重新添加");
            SetRow(d, row);
            d.State = row.Status is "已提交" or "未发送" or "失败" ? row.Status : null;
            if (d.State == "已提交") d.Enabled = false;
            return d;
        }
        catch { d?.ReleasePreview(); throw; }
    }

    async void LoadJobs(TaskFile task, bool append, bool reviewPlan = false,StoredLayout restore=null)
    {
        if (busy || live != task.Local) return;
        var prepared = new List<Document>();
        var errors = new List<string>();
        BeginWork("正在恢复文件和打印参数…");
        try
        {
            ValidateTask(task);
            foreach (var r in task.Items)
            {
                try { prepared.Add(await Task.Run(() => RestoreJob(r, live))); }
                catch (Exception ex) { errors.Add(r.Name + "  ·  " + ex.Message); }
            }
        }
        catch (Exception ex) { errors.Add(ex.Message); }
        finally { EndWork(); }
        void Install()
        {
            Remember(append ? "历史任务" : "打开任务");
            if (!append) { docs.Clear(); SetOptions(PresetOptions(task.Options)); }
            else foreach (var d in prepared)
                d.Overrides = WatchRules.TemplateToOverride(EffectiveOptions.Resolve(PresetOptions(task.Options), d.Overrides));
            marked.Clear();
            docs.AddRange(prepared);
            current = prepared.First();
            Navigate(Section.Print);
            Query.Clear();
            RefreshAll();
            Reveal(current);
            if (restore!=null)
            {
                try
                {
                    studio=ThawStudio(restore,prepared.ToArray());
                    Navigate(Section.Studio);
                    if(studio.Tool==Kit.Manual)ManualDialog(studio);else RangeDialog(studio);
                }
                catch(Exception ex){Message("无法恢复排版",ex.Message);}
            }
            else if (reviewPlan) ReviewChecks(prepared, true);
        }
        if (errors.Count == 0 && prepared.Count > 0) { Install(); return; }
        OpenDialog("部分文件无法恢复", 540);
        Note(string.Join("\n", errors));
        DialogFooter.Children.Add(ActionButton("取消", CloseDialog));
        if (prepared.Count == 0 || restore!=null)
        {
            prepared.ForEach(d=>d.ReleasePreview());
            return;
        }
        onDismiss = () => prepared.ForEach(d => d.ReleasePreview());
        Finish($"仅加载可用的 {prepared.Count} 个文件", () => { onDismiss = null; CloseDialog(); Install(); });
    }
}
