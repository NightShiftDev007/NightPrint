using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    sealed record Entry(DateTime When, string Name, string Device, int Pages, int Copies, int Sheets,
        string Options, string State, bool Simulated, string Detail, string Folder = "", string Engine = "", bool Imported = false,
        string PageRange = null, string BatchId = null, JobRow Job = null, Preset Global = null);
    int dateFilter, historyPage;
    HistoryLimit displayLimit = SettingsService.HistoryLimit;
    string selectedPrinter;
    const int PageSize = 100;

    void ReadArchive()
    {
        if (reviewing) return;
        history.RemoveAll(e => e.Imported);
        history.AddRange(SqliteStore.QueryHistory(null, "all", 0).Select(r =>
            new Entry(r.Time, r.Name ?? "", r.Printer ?? "", r.Pages, r.Copies, 0, "历史记录",
                r.Success ? "已提交" : "失败", false, "", r.Folder, r.Engine, true)));
    }

    void ResetHistory()
    {
        historyPage = dateFilter = 0;
        selectedPrinter = null;
        details = null;
        historyFilter = "全部";
    }
    readonly List<Entry> history = new();
    string historyFilter = "全部";
    bool latestFirst = true;
    Entry details;
    string storageWarning;
    string StorePath(string name) => Path.Combine(name is "desktop-history" or "usage" ? AppPaths.HistoryDir : AppPaths.DataDir, name + ".json");

    void LoadRecords()
    {
        try
        {
            if (File.Exists(StorePath("usage")))
            {
                try { usage=JsonSerializer.Deserialize<List<Usage>>(File.ReadAllText(StorePath("usage")))??new(); }
                catch(Exception ex){storageWarning="用量读取失败，已暂停记录写入。"+ex.Message;FileLogger.Write(storageWarning);}
            }
            if (File.Exists(StorePath("desktop-history")))
                history.AddRange(JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(StorePath("desktop-history")), TaskJson)
                    ?.Where(x => x != null && !x.Simulated && x.Name != null && x.Device != null) ?? Array.Empty<Entry>());
            if(preferences.RetentionDays>0||preferences.RetentionMb>0)PersistRecords();
            SqliteStore.EnsureDb();
            ReadArchive();
            BuiltinTemplates.EnsureSeeded();
            LoadTemplates();
            if (File.Exists(StorePath("desktop-templates")) && SqliteStore.GetMeta("desktop-presets-v1") != "done")
            {
                var old = JsonSerializer.Deserialize<Preset[]>(File.ReadAllText(StorePath("desktop-templates"))) ?? Array.Empty<Preset>();
                foreach (var item in old.Where(p => p is { Custom: true, Size: >= 0 and <= 3 } && !string.IsNullOrWhiteSpace(p.Name)))
                    if (!presets.Any(p => p.Name == item.Name)) SqliteStore.SaveTemplate(item.Name, PresetOptions(item));
                SqliteStore.SetMeta("desktop-presets-v1", "done");
                LoadTemplates();
            }
        }
        catch (Exception ex) { storageWarning = "本地记录读取失败，本次更改仅在当前会话有效。 " + ex.Message; }
    }

    void SaveRecords<T>(string file, IEnumerable<T> items)
    {
        if (storageWarning != null) return;
        try
        {
            string target = StorePath(file);
            string tmp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(items, TaskJson));
            File.Move(tmp, target, true);
        }
        catch (Exception ex) { storageWarning = "本地保存失败，本次更改仅在当前会话有效。 " + ex.Message; }
    }

    static string HistoryRange(Document doc, PrintOptions options)
    {
        if (doc.Selected == 0 || doc.InvalidRange != null) return null;
        if (doc.Picture || options.Booklet || options.PageParity == PageParityMode.All)
            return doc.Skipped.Count != 0 ? RangeString(doc) : doc.Count == 1 ? "1" : $"1-{doc.Count}";
        var selected = Enumerable.Range(0, doc.Count).Where(i => !doc.Skipped.Contains(i)).ToArray();
        var pages = PrintPlan.PageSequence(doc.Count, null, selected, options);
        return RangeVerdict.PageList(pages.Select(i => i + 1).ToList(), ",", int.MaxValue);
    }

    void RecordBatch(string printerName, List<Document> files, bool simulated, string result)
    {
        var stamp = DateTime.Now;
        foreach(var group in files.GroupBy(d=>simulated?"模拟完成":d.State??"未发送"))
        {
            var ok=group.Key is "模拟完成" or "已提交";
            int black=ok?group.Where(d=>Effective(d).Color==ColorMode.BlackWhite).Sum(OutputSides):0;
            SaveUsage(new Usage(stamp,printerName,simulated,ok?group.Sum(PaperCount):0,black,ok?group.Sum(OutputSides)-black:0,group.Key));
        }
        string batchId = Guid.NewGuid().ToString("N");
        var global = CurrentPreset();
        history.InsertRange(0, files.Select(d =>
        {
            var options = Effective(d);
            return new Entry(stamp, d.Name, printerName, PageTotal(d, options), d.Copies,
                PaperCount(d), options.Summary(), simulated ? "模拟完成" : d.State ?? "未发送", simulated, d.Error ?? result,
                d.File == null ? "" : Path.GetDirectoryName(d.File), d.Engine, PageRange: HistoryRange(d, options),
                BatchId: batchId, Job: SaveRow(d), Global: global);
        }));
        if (!simulated) PersistRecords();
    }

    IEnumerable<Entry> Examples()
    {
        var examples = Document.Samples();
        for (int i = 0; i < examples.Count; i++)
        {
            var d = examples[i];
            yield return new Entry(DateTime.Today.AddHours(-5 - i * 2), d.Name, printers[i % 3], d.Count,
                d.Copies, d.Paper(i % 2 == 0), i % 2 == 0 ? "双面 / 纵向 / 彩色 / A4" : "单面 / 纵向 / 黑白 / A4",
                i == 4 ? "失败" : "模拟完成", true, i == 4 ? "示例记录 · 设备离线" : "示例记录 · 未向设备发送任务");
        }
    }

    void RenderHistory()
    {
        var entries = history.Where(x => x.Simulated != live).ToList();
        bool sample = !live && entries.Count == 0;
        if (sample) entries.AddRange(Examples());
        var filters = new[] { "全部", live ? "已提交" : "模拟完成", "失败", "未发送" };
        if (!filters.Contains(historyFilter)) historyFilter = "全部";
        var devices = new[] { "全部打印机" }.Concat(entries.Select(x => x.Device).Distinct().OrderBy(s => s)).ToArray();
        int deviceIndex = Math.Max(0, Array.IndexOf(devices, selectedPrinter));
        var dates = new[] { "全部时间", "今天", "最近 7 天", "最近 30 天" };
        var limits = new[] { "最近 200 条", "最近 100 条", "最近 10 天", "隐藏记录", "不限条数" };
        var earliest = dateFilter == 0 ? DateTime.MinValue : DateTime.Today.AddDays(dateFilter == 1 ? 0 : dateFilter == 2 ? -6 : -29);
        if (displayLimit == HistoryLimit.TenDays && earliest < DateTime.Today.AddDays(-9)) earliest = DateTime.Today.AddDays(-9);
        int limit = displayLimit switch { HistoryLimit.Hidden => 0, HistoryLimit.R100 => 100, HistoryLimit.R200 => 200, _ => int.MaxValue };
        var filtered = entries.Where(x => x.When >= earliest && (deviceIndex == 0 || x.Device == selectedPrinter) &&
            (historyFilter == "全部" || x.State == historyFilter) &&
            (x.Name + " " + x.Device + " " + x.Folder + " " + x.Engine).Contains(Query.Text.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.When).Take(limit);
        var rows = (latestFirst ? filtered : filtered.Reverse()).ToList();
        int pages = Math.Max(1, (rows.Count + PageSize - 1) / PageSize);
        historyPage = Math.Min(historyPage, pages - 1);
        void Refilter() { historyPage = 0; details = null; DrawSection(); }
        var tabs = Line();
        foreach (var text in filters)
            tabs.Children.Add(Pill(text, historyFilter == text, () => { historyFilter = text; Refilter(); }));
        var save = ActionButton("导出 CSV", () => ExportHistory(rows), "\uE896");
        save.IsEnabled = rows.Count > 0;
        var page = PageLayout("打印历史", storageWarning ?? (sample ? "示例记录 · 模拟打印后将显示本次会话记录" :
            live ? "本机记录 · 已提交表示任务已交给系统打印队列" : "演示记录 · 本次会话"),
            Line(Box(tabs, new Thickness(2), "Surface", 8), save));

        var table = new DockPanel();
        page.Children.Add(Box(table));
        var bottom = new DockPanel { Margin = new Thickness(18, 12, 18, 12) };
        var totals = T($"{rows.Count} 条记录", 13, "Sub");
        if (pages > 1)
        {
            var prev = Tool("\uE76B", "上一页", () => { historyPage--; details = null; DrawSection(); });
            var next = Tool("\uE76C", "下一页", () => { historyPage++; details = null; DrawSection(); });
            prev.IsEnabled = historyPage > 0;
            next.IsEnabled = historyPage + 1 < pages;
            var nav = Line(prev, T($"  {historyPage + 1} / {pages}  "), next);
            DockPanel.SetDock(nav, Dock.Right);
            bottom.Children.Add(nav);
        }
        bottom.Children.Add(totals);
        DockPanel.SetDock(bottom, Dock.Bottom);
        table.Children.Add(bottom);
        var choices = Line(Selector(dates[dateFilter], dates, dateFilter, i => { dateFilter = i; Refilter(); }),
            Selector(devices[deviceIndex], devices, deviceIndex, i => { selectedPrinter = i == 0 ? null : devices[i]; Refilter(); }),
            Selector(limits[(int)displayLimit], limits, (int)displayLimit, i =>
            {
                displayLimit = (HistoryLimit)i;
                if (!reviewing) SettingsService.SetHistoryLimit(displayLimit);
                Refilter();
            }),
            Tool("\uE72C", "刷新", () => { if (live) ReadArchive(); Refilter(); }));
        foreach (FrameworkElement choice in choices.Children) choice.Margin = new Thickness(0, 0, 8, 0);
        choices.Margin = new Thickness(16, 12, 16, 8);
        DockPanel.SetDock(choices, Dock.Top);
        table.Children.Add(choices);
        var heading = HistoryLine(null);
        DockPanel.SetDock(heading, Dock.Top);
        table.Children.Add(heading);
        if (rows.Count == 0)
        {
            if (displayLimit == HistoryLimit.Hidden)
            {
                table.Children.Add(EmptyPage("\uE7B3", "已隐藏打印历史", "记录仍保存在本机", "显示最近 200 条", () =>
                {
                    displayLimit = HistoryLimit.R200;
                    if (!reviewing) SettingsService.SetHistoryLimit(displayLimit);
                    Refilter();
                }));
                return;
            }
            bool empty = entries.Count == 0;
            table.Children.Add(EmptyPage("\uE81C", empty ? "还没有本机打印记录" : "没有匹配的记录",
                empty ? "提交任务后，可以在这里查看每份文件的结果" : "换个关键词或清除筛选条件",
                empty ? "返回批量打印" : "清除筛选", () =>
                {
                    if (empty) Navigate(Section.Print);
                    else { ResetHistory(); Query.Clear(); DrawSection(); }
                }));
            return;
        }
        var lineItems = new StackPanel();
        var scroll = new ScrollViewer { Content = lineItems, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        table.Children.Add(scroll);
        foreach (var entry in rows.Skip(historyPage * PageSize).Take(PageSize))
        {
            var item = HistoryLine(entry);
            var button = Btn(item, () =>
            {
                double pos = scroll.VerticalOffset;
                details = entry == details ? null : entry;
                historyOffset = pos;
                RenderAgain();
            });
            if (!string.IsNullOrEmpty(entry.Folder))
            {
                button.ToolTip = "双击复制目录  ·  " + entry.Folder;
                button.PreviewMouseDoubleClick += (_, e) =>
                {
                    try { Clipboard.SetText(entry.Folder); totals.Text = "目录已复制"; }
                    catch (Exception ex) { Message("无法复制", ex.Message); }
                    e.Handled = true;
                };
            }
            button.Padding = new Thickness(0);
            button.BorderThickness = new Thickness(0);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Background = B(details == entry ? "Active" : "Surface");
            lineItems.Children.Add(button);
            if (entry == details)
            {
                var body = new StackPanel { Margin = new Thickness(57, 10, 20, 13) };
                var description = T($"{entry.Options}   ·   {entry.Pages} 页 × {entry.Copies} 份" +
                    (entry.Imported ? "" : $"   ·   预计 {entry.Sheets} 张纸") + (string.IsNullOrEmpty(entry.Engine) ? "" : "   ·   " + entry.Engine), 13);
                description.TextWrapping = TextWrapping.Wrap;
                body.Children.Add(description);
                if (!string.IsNullOrEmpty(entry.PageRange))
                {
                    var pagesLabel = T(Local("页码范围") + "   " + entry.PageRange, 13, "Blue");
                    pagesLabel.TextWrapping = TextWrapping.Wrap;
                    pagesLabel.Margin = new Thickness(0, 6, 0, 0);
                    body.Children.Add(pagesLabel);
                }
                var note = T(entry.Device + "    " + entry.Detail, 13, "Sub");
                note.TextWrapping = TextWrapping.Wrap;
                note.Margin = new Thickness(0, 6, 0, 0);
                body.Children.Add(note);
                void Copy(string value)
                {
                    try { Clipboard.SetText(value); }
                    catch (Exception ex) { Message("无法复制", ex.Message); }
                }
                var tools = new WrapPanel();
                tools.Children.Add(ActionButton("复制文件名", () => Copy(entry.Name)));
                if (entry.Job != null)
                {
                    var batch = history.Where(x => x.BatchId == entry.BatchId && x.Job != null).ToArray();
                    void RestoreRows(IEnumerable<Entry> entriesToLoad, bool append, bool check)
                    {
                        var jobs = entriesToLoad.Select(x => x.Job with { Enabled = true, Status = null }).ToArray();
                        var task = new TaskFile(1, live, entry.Global, jobs);
                        Confirm("重新加载", $"按原参数加载 {jobs.Length} 个文件。" + (append ? "追加到当前队列。" : "将替换当前队列，可撤销。") +
                            "打印前仍需确认当前设备。", () => LoadJobs(task, append, check));
                    }
                    tools.Children.Add(ActionButton("加入队列", () => RestoreRows(new[] { entry }, true, false)));
                    tools.Children.Add(ActionButton("按原参数重打", () => RestoreRows(new[] { entry }, true, true)));
                    tools.Children.Add(ActionButton("加载整批", () => RestoreRows(batch, false, false)));
                    if (batch.Any(x => x.State == "失败"))
                        tools.Children.Add(ActionButton("仅重打失败项", () => RestoreRows(batch.Where(x => x.State == "失败"), true, true)));
                }
                if (!string.IsNullOrEmpty(entry.Folder))
                {
                    var path = T(entry.Folder, 13, "Sub");
                    path.TextWrapping = TextWrapping.Wrap;
                    body.Children.Add(path);
                    tools.Children.Add(ActionButton("复制目录", () => Copy(entry.Folder)));
                    string source = Path.Combine(entry.Folder, entry.Name);
                    if (Directory.Exists(entry.Folder)) tools.Children.Add(ActionButton("打开目录", () => OpenLocal(entry.Folder)));
                    if (FileClassifier.IsSupported(source) && File.Exists(source))
                        tools.Children.Add(ActionButton("打开原文件", () => OpenLocal(source)));
                }
                tools.Margin = new Thickness(0, 8, 0, 0);
                body.Children.Add(tools);
                lineItems.Children.Add(new Border { Background = B("Stripe"), Child = body });
            }
        }
        scroll.ScrollToVerticalOffset(historyOffset);
        historyOffset = 0;
        void RenderAgain() => DrawSection();
    }

    double historyOffset;
    Grid HistoryLine(Entry item)
    {
        bool head = item == null;
        var grid = new Grid { Height = head ? 44 : 56 };
        foreach (var width in new[] { 0, 177, -1, 74, 74, 114, 42 })
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = width > 0 ? new GridLength(width) : new GridLength(width == 0 ? 1.4 : 1, GridUnitType.Star)
            });
        if (head)
        {
            var name = T("文件名称", 13, "Sub");
            name.Margin = new Thickness(18, 0, 0, 0);
            Cell(grid, name, 0, true);
            Cell(grid, Btn(T(latestFirst ? "打印时间  ↓" : "打印时间  ↑", 13, "Sub"),
                () => { latestFirst = !latestFirst; DrawSection(); }), 1, true);
            Cell(grid, T("打印机", 13, "Sub"), 2, true);
            Cell(grid, T("页数", 13, "Sub"), 3);
            Cell(grid, T("份数", 13, "Sub"), 4);
            Cell(grid, T("状态", 13, "Sub"), 5);
        }
        else
        {
            var title = new DockPanel { Margin = new Thickness(14, 0, 10, 0), ToolTip = item.Name };
            title.Children.Add(TypeIcon(new Document(item.Name, item.Pages)));
            title.Children.Add(T(item.Name));
            Grid.SetColumn(title, 0);
            grid.Children.Add(title);
            var date = T(item.When.ToString("yyyy-MM-dd  HH:mm:ss", CultureInfo.InvariantCulture), 13, "Sub");
            date.Margin = Pad;
            Cell(grid, date, 1, true);
            var device = T(item.Device, 13);
            device.ToolTip = item.Device;
            device.Margin = new Thickness(0, 0, 12, 0);
            Cell(grid, device, 2, true);
            Cell(grid, T($"{item.Pages}"), 3);
            Cell(grid, T($"{item.Copies}"), 4);
            var tint = item.State switch { "失败" => "Orange", "未发送" => "Sub", _ => "Green" };
            Cell(grid, Line(I("\uE915", 8, tint), T("  " + item.State, 13, tint)), 5);
            Cell(grid, I(item == details ? "\uE70E" : "\uE70D", 11, "Sub"), 6);
        }
        var rule = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, Background = B("Line") };
        Grid.SetColumnSpan(rule, 7);
        grid.Children.Add(rule);
        return grid;
    }

    void ExportHistory(List<Entry> rows)
    {
        var dialog = new SaveFileDialog { FileName = (live ? "本机打印" : "演示打印") + $"-{DateTime.Now:yyyyMMdd}.csv", Filter = "CSV 表格|*.csv" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            using var file = new StreamWriter(dialog.FileName, false, new UTF8Encoding(true));
            WriteHistoryCsv(file, rows);
        }
        catch (Exception ex) { Message("导出失败", ex.Message); }
    }

    static void WriteHistoryCsv(TextWriter file, IEnumerable<Entry> rows)
    {
        static string Csv(string s)
        {
            s ??= "";
            if ("=+-@".Contains(s.TrimStart().FirstOrDefault())) s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
        file.WriteLine("文件名称,打印时间,打印机,页数,份数,预计张数,设置,状态,备注,文件夹,引擎,页码范围");
        foreach (var r in rows) file.WriteLine($"{Csv(r.Name)},{r.When:yyyy-MM-dd HH:mm:ss},{Csv(r.Device)},{r.Pages},{r.Copies},{(r.Imported ? "" : r.Sheets.ToString())},{Csv(r.Options)},{Csv(r.State)},{Csv(r.Detail)},{Csv(r.Folder)},{Csv(r.Engine)},{Csv(r.PageRange)}");
    }
}
