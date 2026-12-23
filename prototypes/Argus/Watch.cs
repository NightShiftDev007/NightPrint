using System;
using System.Collections.Generic;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using BatchPrintCN;
using Microsoft.Win32;

namespace NightPrint;

public partial class Desk
{
    WatchRule editingRule;
    Action readRuleDraft;
    string watchNote;
    List<WatchRule> Rules() => reviewing ? new() : WatchRuleStore.Load();

    void SyncWatch(bool keepActive = false)
    {
        if (reviewing || !preferences.SetupDone) return;
        WatchEngine.HostCompletesMoves = true;
        WatchEngine.Busy = () => !live || busy || section == Section.Studio || pageDraftChanged || applyingFit || Shade.Visibility == Visibility.Visible || (section == Section.Watch && editingRule != null) || picker != null ||
            localQueue.Any(d => d.State == "未发送" && d.Included);
        WatchEngine.Fire = (r, path) =>
        {
            if (!live || busy || section == Section.Studio || applyingFit || !r.Enabled || WatchRules.IsIgnoredPath(r, path) || !FileClassifier.IsSupported(path)) return false;
            SubmitWatched(r, path);
            return true;
        };
        WatchEngine.Apply(live ? Rules() : Array.Empty<WatchRule>(), keepActive);
    }

    void SaveRules(List<WatchRule> rules)
    {
        if (reviewing || !WatchRuleStore.Save(rules))
        {
            Message("无法保存监视规则", "请检查本机数据目录的写入权限。");
            return;
        }
        editingRule = null;
        watchNote = null;
        SyncWatch(keepActive: true);
        Query.Clear();
        DrawSection();
    }

    void RenderWatch()
    {
        if (editingRule != null) { RenderRule(editingRule); return; }
        var rules = Rules();
        void NewRule()
        {
            editingRule = WatchRule.New("");
            editingRule.Enabled = false;
            DrawSection();
        }
        var action = ActionButton("新建规则", NewRule, "\uE710", true);
        var page = PageLayout("文件夹监视", watchNote ?? (!live ? "演示模式已暂停监视。切换到本机后，已启用的规则将自动打印新文件。"
            : $"正在监视 {WatchEngine.TrackedRuleCount} 个文件夹  ·  新文件将按规则自动提交到本机队列"), action);
        var matches = rules.Where(r => (r.Display + " " + r.Folder + " " + r.Printer + " " + r.TemplateName + " " + r.Types)
            .Contains(Query.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length == 0)
        {
            page.Children.Add(Box(EmptyPage("\uE8B7", rules.Count == 0 ? "还没有监视规则" : "没有匹配的规则",
                rules.Count == 0 ? "选择一个文件夹，设置文件类型、生效时段、打印机和模板。" : "换个关键词或清除筛选条件",
                rules.Count == 0 ? "新建规则" : "清除搜索", rules.Count == 0 ? NewRule : Query.Clear)));
            return;
        }
        var list = new StackPanel();
        page.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        page.Loaded += (_, _) => timer.Start();
        page.Unloaded += (_, _) => timer.Stop();
        foreach (var rule in matches)
        {
            var issue = WatchRules.CheckFolder(rule.Folder, rules, rule.Id);
            bool missing = rule.CustomOptions == null && !string.IsNullOrWhiteSpace(rule.TemplateName)
                && !presets.Any(p => p.Name == rule.TemplateName);
            var row = new DockPanel();
            var buttons = Line(Switch(rule.Enabled, value =>
            {
                if (value && (missing || issue != WatchRules.FolderProblem.None)) { Edit(rule); return; }
                rule.Enabled = value;
                SaveRules(rules);
            }), ActionButton("编辑", () => Edit(rule)), Tool("\uE74D", "删除规则", () =>
                Confirm("删除监视规则", $"移除「{rule.Display}」的规则？文件夹和文件将保留。", () =>
                {
                    rules.Remove(rule);
                    SaveRules(rules);
                }), "Sub"));
            DockPanel.SetDock(buttons, Dock.Right);
            row.Children.Add(buttons);
            var text = new StackPanel();
            var status = T("", 12);
            var heading = Line(I("\uE8B7", 18, "Blue"), new Border { Margin = Pad, Child = T(rule.Display, 16, "Ink", true) },
                status);
            text.Children.Add(heading);
            var folder = T(rule.Folder, 13, "Sub");
            folder.Margin = new Thickness(0, 7, 0, 5);
            folder.ToolTip = rule.Folder;
            text.Children.Add(folder);
            var description = T(WatchPage.ParamsText(rule, rule.CustomOptions != null ? Local("自定义") : null), 13);
            description.ToolTip = description.Text;
            text.Children.Add(description);
            if (!missing)
            {
                var options = RuleOptions(rule);
                var summary = T(Local("表格排版") + " · " + Local(fitNames[options.WorksheetFit]) +
                    (rule.CustomOptions != null ? "    " + options.Summary() : ""), 12, "Sub");
                summary.ToolTip = summary.Text;
                summary.Margin = new Thickness(0, 6, 0, 0);
                text.Children.Add(summary);
            }
            var info = T("", 12, "Sub");
            info.Margin = new Thickness(0, 6, 0, 0);
            text.Children.Add(info);
            void RefreshStatus()
            {
                var state = issue != WatchRules.FolderProblem.None ? "路径异常" : missing ? "模板已移除" : !rule.Enabled ? "已停用"
                    : !live ? "已暂停" : !WatchEngine.IsTracking(rule.Id) ? "监视未启动"
                    : !WatchRules.InWindow(WatchEngine.Now(), rule.AllDay, rule.StartTime, rule.EndTime) ? "时段外" : "监视中";
                status.Text = Local(state);
                status.Foreground = B(state == "监视中" ? "Green" : state is "路径异常" or "监视未启动" or "模板已移除" ? "Orange" : "Sub");
                var recent = WatchEngine.StatsOf(rule.Id);
                var parts = new List<string>();
                void Count(string label, int n) { if (n > 0) parts.Add($"{Local(label)} {n}"); }
                Count("等待中", WatchEngine.PendingCount(rule.Id));
                Count("已触发", recent.Fired);
                Count("类型不匹配", recent.SkippedType);
                Count("时段外跳过", recent.SkippedWindow);
                Count("等待超时", recent.TimedOut);
                Count("未入队", recent.Rejected);
                if (recent.Fired > 0) parts.Add($"{Local("最近触发")}  {recent.LastFile}");
                info.Text = string.Join("   ·   ", parts);
                info.ToolTip = info.Text;
                info.Visibility = parts.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            }
            RefreshStatus();
            timer.Tick += (_, _) => RefreshStatus();
            row.Children.Add(text);
            var card = Box(row, new Thickness(20, 16, 16, 16));
            card.Margin = new Thickness(0, 0, 0, 9);
            list.Children.Add(card);
        }

        void Edit(WatchRule rule)
        {
            editingRule = rule;
            DrawSection();
        }
    }

    void RenderRule(WatchRule rule)
    {
        var rules = Rules();
        int index = rules.FindIndex(x => x.Id == rule.Id);
        void Cancel() { editingRule = null; DrawSection(); }
        var page = PageLayout(index < 0 ? "新建规则" : "编辑规则", "启用后会自动打印新到的文件，无需逐次确认。", ActionButton("返回", Cancel, "\uE72B"));
        var container = new DockPanel();
        page.Children.Add(container);
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.22, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        void Column(int index, string title, FrameworkElement content)
        {
            var panel = new DockPanel();
            var heading = T(title, 17, "Ink", true);
            heading.Margin = new Thickness(0, 0, 0, 12);
            DockPanel.SetDock(heading, Dock.Top);
            panel.Children.Add(heading);
            panel.Children.Add(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(0, 0, 12, 0) });
            var card = Box(panel, new Thickness(18, 16, 10, 12));
            Grid.SetColumn(card, index);
            columns.Children.Add(card);
        }
        var form = new StackPanel();
        void Field(string title, FrameworkElement control)
        {
            var row = new DockPanel();
            row.Children.Add(new Border { Width = 122, Child = T(title, 14, "Sub") });
            row.Children.Add(control);
            row.Margin = new Thickness(0, 4, 0, 4);
            form.Children.Add(row);
        }
        TextBox Input(string value, double width = double.NaN) => new() { Text = value ?? "", Width = width, VerticalContentAlignment = Middle };
        var name = Input(rule.Name);
        var folder = Input(rule.Folder);
        var types = Input(rule.Types);
        var sub = new CheckBox { Content = Local("包含子文件夹"), IsChecked = rule.IncludeSubfolders };
        var all = new CheckBox { Content = Local("全天"), IsChecked = rule.AllDay, VerticalAlignment = Middle };
        var from = Input(rule.StartTime, 90);
        var to = Input(rule.EndTime, 90);
        void UpdateTime() => from.IsEnabled = to.IsEnabled = all.IsChecked != true;
        UpdateTime();
        all.Click += (_, _) => UpdateTime();
        ComboBox List(string first, IEnumerable<string> items, string saved)
        {
            first = Local(first);
            var values = items.Prepend(first).ToList();
            if (!string.IsNullOrEmpty(saved) && !values.Contains(saved)) values.Add(saved);
            return new ComboBox { ItemsSource = values, SelectedItem = string.IsNullOrEmpty(saved) ? first : saved };
        }
        var devices = List("跟随本机队列", Array.Empty<string>(), rule.Printer);
        if (!reviewing) LoadPrinters();
        async void LoadPrinters()
        {
            try
            {
                var names = await Task.Run(() => PrinterSettings.InstalledPrinters.Cast<string>().ToArray());
                string chosen = devices.SelectedItem as string;
                devices.ItemsSource = ((IEnumerable<string>)devices.ItemsSource).Concat(names).Distinct().ToArray();
                devices.SelectedItem = chosen;
            }
            catch { devices.ToolTip = "无法读取系统打印机"; }
        }
        var print = new StackPanel();
        var move = new CheckBox { Content = Local("成功提交后移入「已完成」子文件夹"), IsChecked = rule.MoveAfterPrint };
        var enabled = new CheckBox { Content = Local("启用自动打印"), IsChecked = rule.Enabled };
        Field("规则名称（可选）", name);
        var location = new DockPanel();
        var browse = ActionButton("浏览", () =>
        {
            var pick = new OpenFolderDialog();
            if (pick.ShowDialog(this) == true) folder.Text = pick.FolderName;
        }, "\uE8B7");
        DockPanel.SetDock(browse, Dock.Right);
        location.Children.Add(browse);
        location.Children.Add(folder);
        Field("监视文件夹", location);
        Field("子目录", sub);
        var formats = new StackPanel();
        var shortcuts = new WrapPanel();
        shortcuts.Margin = new Thickness(0, 0, 0, 5);
        formats.Children.Add(shortcuts);
        formats.Children.Add(types);
        var note = T("可多选，也可填写扩展名，留空为全部", 12, "Sub");
        note.Margin = new Thickness(0, 4, 0, 0);
        formats.Children.Add(note);
        void ShowFormats()
        {
            var selected = WatchRules.TypeList(types.Text);
            shortcuts.Children.Clear();
            shortcuts.Children.Add(Pill("全部", selected.Count == 0, types.Clear));
            void Group(string label, params string[] extensions)
            {
                bool active = extensions.All(selected.Contains);
                var button = Pill(label, active, () =>
                {
                    if (active) selected.RemoveAll(extensions.Contains);
                    else selected.AddRange(extensions.Except(selected));
                    types.Text = string.Join(", ", selected.Select(x => x.TrimStart('.')));
                });
                button.ToolTip = string.Join(", ", extensions);
                shortcuts.Children.Add(button);
            }
            Group("PDF", ".pdf");
            Group("Word", ".doc", ".docx", ".rtf", ".odt");
            Group("Excel", ".xls", ".xlsx", ".csv", ".ods");
            Group("PPT", ".ppt", ".pptx", ".odp");
            Group("图片", ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".jpe", ".jfif", ".emf", ".wmf");
            Group("TXT", ".txt");
        }
        ShowFormats();
        types.TextChanged += (_, _) => ShowFormats();
        Field("文件类型", formats);
        Field("生效时段", Line(all, from, T("    —    "), to));
        Field("打印机", devices);
        Field("打印后", move);
        Column(0, "监视条件", form);
        Column(2, "打印模板", print);
        var templates = new ComboBox { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var follow = new ComboBoxItem { Content = Local("跟随当前参数") };
        var custom = new ComboBoxItem { Content = Local("自定义") };
        templates.Items.Add(follow);
        templates.Items.Add(custom);
        foreach (var preset in presets)
            templates.Items.Add(new ComboBoxItem { Content = preset.Name, Tag = preset });
        var selectedTemplate = templates.Items.OfType<ComboBoxItem>().FirstOrDefault(i =>
            i.Tag is Preset p && p.Name == rule.TemplateName);
        ComboBoxItem missing = null;
        if (rule.CustomOptions == null && selectedTemplate == null && !string.IsNullOrWhiteSpace(rule.TemplateName))
        {
            missing = new ComboBoxItem { Content = rule.TemplateName + " · " + Local("模板已移除") };
            templates.Items.Add(missing);
        }
        templates.SelectedItem = rule.CustomOptions != null ? custom : selectedTemplate ?? missing ?? follow;
        print.Children.Add(templates);
        var hint = T("", 12, "Sub");
        hint.Margin = new Thickness(0, 7, 0, 8);
        hint.TextWrapping = TextWrapping.Wrap;
        print.Children.Add(hint);
        var details = new StackPanel();
        print.Children.Add(details);
        Preset independent = rule.CustomOptions == null ? null : FromOptions("", true, rule.CustomOptions);
        Preset basis = CurrentPreset();
        void ShowSettings()
        {
            details.Children.Clear();
            var item = (ComboBoxItem)templates.SelectedItem;
            if (item == null || item == missing) { hint.Text = Local("模板已移除，请重新选择"); return; }
            bool editing = item == custom;
            if (editing) independent ??= basis with { Name = "", Custom = true };
            else basis = item.Tag as Preset ?? CurrentPreset();
            hint.Text = Local(editing ? "仅用于此规则，不会修改打印模板" : item == follow
                ? "打印时使用本机队列的当前设置" : "跟随模板更新，切换到自定义可独立修改");
            PresetFields(details, editing ? independent : basis with { Custom = false },
                devices.SelectedIndex > 0 ? devices.SelectedItem as string : deviceName, value => independent = value);
        }
        templates.SelectionChanged += (_, _) => ShowSettings();
        devices.SelectionChanged += (_, _) => { if (devices.SelectedIndex >= 0) ShowSettings(); };
        ShowSettings();
        var error = T("", 13, "Orange");
        error.TextWrapping = TextWrapping.Wrap;
        var buttons = Line(ActionButton("取消", Cancel), ActionButton("保存规则", Save, null, true));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        enabled.Margin = new Thickness(5, 0, 18, 0);
        enabled.VerticalAlignment = Middle;
        footer.Children.Add(enabled);
        footer.Children.Add(error);
        DockPanel.SetDock(footer, Dock.Bottom);
        container.Children.Add(footer);
        container.Children.Add(columns);
        readRuleDraft = ReadDraft;

        void Save()
        {
            string path = folder.Text.Trim();
            var issue = WatchRules.CheckFolder(path, rules, rule.Id);
            if (issue != WatchRules.FolderProblem.None || !Path.IsPathFullyQualified(path))
            {
                error.Text = issue == WatchRules.FolderProblem.None ? "请使用完整路径" : WatchRules.L(WatchRules.ProblemKey(issue));
                return;
            }
            if (all.IsChecked != true && (!WatchRules.IsValidTime(from.Text) || !WatchRules.IsValidTime(to.Text)))
            { error.Text = "时间请按 08:00 格式填写"; return; }
            if (templates.SelectedItem == null || templates.SelectedItem == missing) { error.Text = Local("模板已移除，请重新选择"); return; }
            ReadDraft();
            if (index < 0) rules.Add(rule); else rules[index] = rule;
            SaveRules(rules);
        }

        // Copy only into the editor's private rule. Watchers keep using saved parameters.
        void ReadDraft()
        {
            rule.Folder = folder.Text.Trim();
            rule.Name = name.Text.Trim();
            rule.Types = types.Text.Trim();
            rule.IncludeSubfolders = sub.IsChecked == true;
            rule.AllDay = all.IsChecked == true;
            rule.StartTime = from.Text;
            rule.EndTime = to.Text;
            rule.MoveAfterPrint = move.IsChecked == true;
            rule.Enabled = enabled.IsChecked == true;
            rule.Printer = devices.SelectedIndex > 0 ? (string)devices.SelectedItem : "";
            if (templates.SelectedItem == missing) return;
            rule.TemplateName = ((templates.SelectedItem as ComboBoxItem)?.Tag as Preset)?.Name ?? "";
            rule.CustomOptions = templates.SelectedItem == custom ? PresetOptions(independent) : null;
        }
    }

    PrintOptions RuleOptions(WatchRule rule)
    {
        if (rule.CustomOptions != null) return PresetOptions(FromOptions("", true, rule.CustomOptions));
        if (string.IsNullOrWhiteSpace(rule.TemplateName)) return CurrentOptions();
        var linked = presets.FirstOrDefault(p => p.Name == rule.TemplateName);
        if (linked == null) throw new InvalidOperationException(Local("模板已移除，请重新选择"));
        return PresetOptions(linked);
    }

    async void SubmitWatched(WatchRule rule, string path)
    {
        if (!live || reviewing || busy) return;
        TaskbarItemInfo = new System.Windows.Shell.TaskbarItemInfo
        {
            ProgressState = System.Windows.Shell.TaskbarItemProgressState.Indeterminate, Description = Path.GetFileName(path)
        };
        busy = true;
        LayoutRoot.IsEnabled = false;
        string printerName = string.IsNullOrWhiteSpace(rule.Printer) ? deviceName : rule.Printer;
        Document doc = null;
        string note = "未提交";
        try
        {
            var options = RuleOptions(rule);
            doc = await Task.Run(() => Document.Prepare(path, worksheetFit: options.WorksheetFit));
            if (rule.CustomOptions != null || !string.IsNullOrWhiteSpace(rule.TemplateName))
                doc.Overrides = WatchRules.TemplateToOverride(options);
            await Task.Run(doc.Inspect);
            ClearJournal();
            var previous = localQueue.FindIndex(d => string.Equals(d.File, path, StringComparison.OrdinalIgnoreCase));
            if (previous < 0) localQueue.Add(doc);
            else
            {
                var old = localQueue[previous];
                if (current == old) current = doc;
                old.ReleasePreview();
                localQueue[previous] = doc;
            }
            current ??= doc;
            if (string.IsNullOrWhiteSpace(printerName)) throw new InvalidOperationException("请先为规则选择本机打印机");
            if (printerName.Contains("Microsoft Print to PDF", StringComparison.OrdinalIgnoreCase))
            {
                if (Rules().Where(r => r.Enabled).Any(r =>
                {
                    string relative = Path.GetRelativePath(r.Folder, OutputFolder);
                    return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar);
                }))
                    throw new InvalidOperationException("PDF 输出目录不能位于监视目录内");
                options.PrintoutDirectory = OutputFolder;
            }
            string issue = await Task.Run(() => ValidateDevice(printerName, options));
            if (issue.Length != 0 || PageTotal(doc, options) == 0) throw new InvalidOperationException(issue.Length > 0 ? issue : "没有可打印页面");
            var worker = new BatchPrinter(printerName, options, line => FileLogger.Write(line), null);
            var result = await RunOnSta(worker, new() { doc }, options,printerName);
            if (result.Ok != 1) throw new InvalidOperationException("打印失败，请检查本机日志");
            doc.State = "已提交";
            note = "已提交";
            if (rule.MoveAfterPrint)
            {
                doc.RequireUnchanged();
                string moved = WatchEngine.TryMove(rule, path);
                if (!string.IsNullOrWhiteSpace(moved) && !string.Equals(moved, path, StringComparison.OrdinalIgnoreCase)) doc.File = moved;
                else note += "，移动失败，保留原文件";
            }
        }
        catch (Exception ex)
        {
            note = ex.Message;
            if (doc != null && doc.State != "已提交") { doc.State = "失败"; doc.Error = ex.Message; }
        }
        finally
        {
            TaskbarItemInfo = null;
            busy = false;
            LayoutRoot.IsEnabled = true;
            watchNote = $"{rule.Display}  ·  {Path.GetFileName(path)}  ·  {note}";
            if (doc == null)
            {
                history.Insert(0, new Entry(DateTime.Now, Path.GetFileName(path), printerName ?? "未选择打印机", 0, 1, 0,
                    rule.Display, "失败", false, note, Path.GetDirectoryName(path)));
                SaveRecords("desktop-history", history.Where(x => !x.Simulated && !x.Imported));
            }
            else
            {
                RecordBatch(printerName ?? "未选择打印机", new() { doc }, false, watchNote);
                doc.Enabled = false;
                ScheduleSave();
            }
            FileLogger.Write(watchNote);
            RefreshAll();
            if (section is Section.Watch or Section.History) DrawSection();
        }
    }
}
