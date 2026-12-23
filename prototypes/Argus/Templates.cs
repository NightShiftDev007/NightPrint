using System;
using BatchPrintCN;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NightPrint;

public partial class Desk
{
    sealed record Preset(string Name, int Size, bool Duplex, bool Color, bool Wide, bool Custom = false, bool ShortEdge = false, bool Auto = false, int PerSheet = 1,
        bool Booklet = false, PageParityMode Parity = PageParityMode.All, ScaleMode Scale = ScaleMode.FitPage, int Percent = 100, string Source = null, int Fit = 0);
    readonly List<Preset> presets = new()
    {
        new("日常办公", 0, true, true, false),
        new("节省墨粉", 0, true, false, false),
        new("合同签署", 0, false, false, false),
        new("演示文稿", 1, false, true, true)
    };
    Preset chosenPreset;
    bool creating;
    Preset newTemplateDraft;
    readonly Dictionary<Preset, Preset> templateEdits = new();

    Preset FromOptions(string name, bool custom, PrintOptions o) => new(name, Math.Max(0, Array.IndexOf(kinds, o.Paper)),
        o.Duplex != DuplexMode.Simplex, o.Color == ColorMode.Color, o.Orientation == OrientationMode.Landscape, custom,
        o.Duplex == DuplexMode.ShortEdge, o.Orientation == OrientationMode.Auto, o.PagesPerSheet, o.Booklet, o.PageParity, o.EffectiveScale, o.ScalePercent, o.PaperSourceName, o.WorksheetFit is >= 0 and <= 3 ? o.WorksheetFit : 0);

    PrintOptions PresetOptions(Preset p) => new()
    {
        Paper = kinds[p.Size], PaperDisplayName = sizes[p.Size],
        Duplex = !p.Duplex ? DuplexMode.Simplex : p.ShortEdge ? DuplexMode.ShortEdge : DuplexMode.LongEdge,
        Color = p.Color ? ColorMode.Color : ColorMode.BlackWhite,
        Orientation = p.Auto ? OrientationMode.Auto : p.Wide ? OrientationMode.Landscape : OrientationMode.Portrait,
        PagesPerSheet = p.PerSheet, PageParity = p.Parity, Scale = p.Scale, ScalePercent = p.Percent,
        FitToPage = p.Scale == ScaleMode.FitPage, Booklet = p.Booklet, PaperSourceName = p.Source, WorksheetFit = p.Fit
    };

    Preset CurrentPreset() => FromOptions("", true, CurrentOptions());
    bool Matches(Preset p) => FromOptions(p.Name, p.Custom, CurrentOptions()) == p;
    string Describe(Preset p) => (p.Fit == 0 ? "" : Local(fitNames[p.Fit]) + " / ") + PresetOptions(p).Summary();

    void LoadTemplates()
    {
        if (reviewing) return;
        var saved = SqliteStore.LoadTemplates();
        var users = SqliteStore.UserTemplateNames().ToHashSet();
        presets.Clear();
        presets.AddRange(saved.Select(p => FromOptions(p.Name, users.Contains(p.Name), p.Options)));
    }

    void PresetFields(StackPanel detail, Preset draft, string printer, Action<Preset> changed)
    {
        void Setting(string title, string[] values, int index, Action<int> edit)
        {
            var row = new DockPanel { Height = 41 };
            row.Children.Add(T(title, 14, "Sub"));
            if (draft.Custom)
            {
                var choice = new ComboBox { ItemsSource = values.Select(Local).ToArray(), SelectedIndex = index, Width = 165, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = Middle };
                choice.SelectionChanged += (_, _) =>
                {
                    if (choice.SelectedIndex < 0) return;
                    edit(choice.SelectedIndex);
                    changed(draft);
                };
                row.Children.Add(choice);
            }
            else
            {
                var text = T(values[index], 14);
                text.HorizontalAlignment = HorizontalAlignment.Right;
                row.Children.Add(text);
            }
            detail.Children.Add(row);
        }
        Setting("纸张大小", sizes, draft.Size, i => draft = draft with { Size = i });
        Setting("表格排版", fitNames, draft.Fit, i => draft = draft with { Fit = i });
        Setting("打印方式", new[] { "单面", "双面 · 长边翻转", "双面 · 短边翻转" }, !draft.Duplex ? 0 : draft.ShortEdge ? 2 : 1, i => draft = draft with { Duplex = i != 0, ShortEdge = i == 2 });
        Setting("颜色模式", new[] { "彩色", "黑白" }, draft.Color ? 0 : 1, i => draft = draft with { Color = i == 0 });
        Setting("纸张方向", new[] { "纵向", "横向", "自动" }, draft.Auto ? 2 : draft.Wide ? 1 : 0, i => draft = draft with { Wide = i == 1, Auto = i == 2 });
        int[] nup = { 1, 2, 4, 6, 9, 16 };
        Setting("每页版数", nup.Select(i => $"{i} 版").ToArray(), Math.Max(0, Array.IndexOf(nup, draft.PerSheet)), i => draft = draft with { PerSheet = nup[i] });
        Setting("奇偶页", new[] { "全部", "奇数页", "偶数页" }, (int)draft.Parity, i => draft = draft with { Parity = (PageParityMode)i });
        Setting("小册子", new[] { "关闭", "开启 · 优先排版" }, draft.Booklet ? 1 : 0, i => draft = draft with { Booklet = i == 1 });
        FrameworkElement percentRow = null;
        Setting("缩放", new[] { "适合页面", "原始比例", "只缩小", "拉伸填满", "自定义" }, (int)draft.Scale, i =>
        {
            draft = draft with { Scale = (ScaleMode)i };
            if (percentRow != null) percentRow.Visibility = draft.Scale == ScaleMode.Custom ? Visibility.Visible : Visibility.Collapsed;
        });
        if (draft.Custom)
        {
            var percent = new Wpf.Ui.Controls.NumberBox { Minimum = 1, Maximum = 400, Value = draft.Percent, Width = 165, MaxDecimalPlaces = 0 };
            percent.ValueChanged += (_, _) => { draft = draft with { Percent = (int)(percent.Value ?? 100) }; changed(draft); };
            percentRow = SettingRow("自定义比例 (%)", null, percent);
            percentRow.Visibility = draft.Scale == ScaleMode.Custom ? Visibility.Visible : Visibility.Collapsed;
            detail.Children.Add(percentRow);
            var sources = new List<string> { "自动" };
            if (!reviewing && !string.IsNullOrEmpty(printer)) sources.AddRange(PrintSettingsPanel.PaperSourceNames(printer));
            if (!string.IsNullOrEmpty(draft.Source) && !sources.Contains(draft.Source)) sources.Add(draft.Source);
            Setting("纸盒", sources.ToArray(), Math.Max(0, sources.IndexOf(draft.Source)), i => draft = draft with { Source = i > 0 ? sources[i] : null });
        }
        else
        {
            if (draft.Scale == ScaleMode.Custom) detail.Children.Add(SettingRow("自定义比例 (%)", null, T(draft.Percent + "%")));
            detail.Children.Add(SettingRow("纸盒", null, T(string.IsNullOrEmpty(draft.Source) ? "自动" : draft.Source)));
        }
    }

    void RenderTemplates()
    {
        var add = ActionButton(newTemplateDraft == null || creating ? "新建模板" : "继续新建",
            () => { creating = true; DrawSection(); }, "\uE710", true);
        add.IsEnabled = !creating;
        var page = PageLayout("打印模板", storageWarning ?? "保留份数和工作表选择，表格重新排版后会重置页码范围", Line(
            ActionButton("恢复默认模板", () => { if (!reviewing) { BuiltinTemplates.Seed(); LoadTemplates(); } DrawSection(); }), add));
        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        layout.ColumnDefinitions.Add(new ColumnDefinition());
        page.Children.Add(layout);
        var list = new StackPanel { Margin = new Thickness(10) };
        layout.Children.Add(Box(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }));
        var results = presets.Where(p => (p.Name + Describe(p)).Contains(Query.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        if (!results.Contains(chosenPreset)) chosenPreset = results.FirstOrDefault(Matches) ?? results.FirstOrDefault();
        foreach (bool custom in new[] { false, true })
        {
            var header = T(custom ? "我的模板" : "内置模板", 13, "Sub", true);
            header.Margin = new Thickness(10, 11, 0, 9);
            list.Children.Add(header);
            foreach (var p in results.Where(p => p.Custom == custom))
            {
                bool selected = !creating && p == chosenPreset;
                var row = new DockPanel();
                var icon = I(p.Wide ? "\uE7F4" : p.Color ? "\uE790" : p.Duplex ? "\uE8EB" : "\uE8A5", 20,
                    p.Wide ? "Purple" : p.Color ? "Blue" : p.Duplex ? "Green" : "Orange");
                icon.HorizontalAlignment = Center;
                row.Children.Add(new Border { Width = 42, Height = 42, Child = icon, Background = B(selected ? "Surface" : "Control"), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 14, 0) });
                var flag = templateEdits.ContainsKey(p) ? T("未保存", 12, "Orange") :
                    Matches(p) ? T("当前设置", 12, "Blue") : I("\uE76C", 12, "Sub");
                DockPanel.SetDock(flag, Dock.Right);
                row.Children.Add(flag);
                var texts = new StackPanel { VerticalAlignment = Middle };
                texts.Children.Add(T(p.Name, 15, "Ink", true));
                var description = T(Describe(p), 13, "Sub");
                description.ToolTip = description.Text;
                description.Margin = new Thickness(0, 5, 0, 0);
                texts.Children.Add(description);
                row.Children.Add(texts);
                var button = Btn(row, () => { creating = false; chosenPreset = p; DrawSection(); });
                button.Padding = new Thickness(12);
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Margin = new Thickness(0, 2, 0, 2);
                if (selected) button.Background = B("Active");
                list.Children.Add(button);
            }
            if (!results.Any(p => p.Custom == custom))
            {
                var hint = T(custom && Query.Text.Length == 0 ? "还没有自定义模板" : "无匹配结果", 13, "Sub");
                hint.Margin = new Thickness(10, 7, 0, 12);
                list.Children.Add(hint);
            }
        }
        var detail = new StackPanel();
        var container = new DockPanel();
        var actions = Line();
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        actions.Margin = new Thickness(0, 12, 0, 0);
        DockPanel.SetDock(actions, Dock.Bottom);
        container.Children.Add(actions);
        container.Children.Add(new ScrollViewer { Content = detail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var right = Box(container, new Thickness(20));
        Grid.SetColumn(right, 2);
        layout.Children.Add(right);
        if (chosenPreset == null && !creating)
        {
            detail.Children.Add(EmptyPage("\uE721", "未找到模板", "尝试其他名称或纸张规格", "清除搜索", Query.Clear));
            return;
        }
        if (creating && newTemplateDraft == null)
        {
            int index = presets.Count(p => p.Custom) + 1;
            string prefix = preferences.English ? "New preset " : "新模板 ";
            while (presets.Any(p => p.Name == prefix + index)) index++;
            newTemplateDraft = CurrentPreset() with { Name = prefix + index,
                Fit = current?.Excel == true ? current.Fit : advanced.WorksheetFit };
        }
        var original = chosenPreset;
        bool isNew = creating;
        var draft = isNew ? newTemplateDraft : templateEdits.GetValueOrDefault(original, original);
        detail.Children.Add(T(creating ? "新建模板" : draft.Name, 18, "Ink", true));
        var input = new TextBox { MaxLength = 32, Height = 36, Margin = new Thickness(0, 12, 0, 0), ToolTip = "模板名称" };
        if (creating)
        {
            input.Text = draft.Name;
            input.TextChanged += (_, _) => newTemplateDraft = draft = draft with { Name = input.Text };
            input.SelectAll();
            detail.Children.Add(input);
        }
        var diagram = new Border { Height = creating ? 84 : 143, Background = B("Stage"), CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 17, 0, 16) };
        detail.Children.Add(diagram);
        void UpdateDiagram()
        {
            var papers = Line();
            papers.HorizontalAlignment = Center;
            double shortSide = creating ? 49 : 79;
            for (int i = 0; i < (draft.Duplex ? 2 : 1); i++)
            {
                var lines = new StackPanel { VerticalAlignment = Middle };
                var ink = draft.Color ? "Blue" : "Sub";
                foreach (int width in new[] { 30, 38, 38, 23 })
                    lines.Children.Add(new Border { Height = width == 30 ? 7 : 3, Width = width, Background = B(width == 30 ? ink : "Edge"),
                        Margin = new Thickness(0, 3, 0, 3), HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(1) });
                lines.HorizontalAlignment = Center;
                var sheet = Box(lines, default, "Surface", 4);
                sheet.Width = draft.Wide ? shortSide * 1.414 : shortSide;
                sheet.Height = draft.Wide ? shortSide : shortSide * 1.414;
                sheet.Margin = Pad;
                papers.Children.Add(sheet);
            }
            diagram.Child = papers;
        }
        UpdateDiagram();
        var notice = Line(T("未保存", 12, "Orange"), Btn(T("放弃修改", 12, "Blue"),
            () => { templateEdits.Remove(original); DrawSection(); }));
        notice.Visibility = !isNew && draft != original ? Visibility.Visible : Visibility.Collapsed;
        if (!isNew && draft.Custom) detail.Children.Insert(1, notice);
        PresetFields(detail, draft, live ? deviceName : null, value =>
        {
            draft = value with { Name = draft.Name };
            if (isNew) newTemplateDraft = draft;
            else
            {
                if (draft == original) templateEdits.Remove(original);
                else templateEdits[original] = draft;
                notice.Visibility = draft == original ? Visibility.Collapsed : Visibility.Visible;
            }
            UpdateDiagram();
        });
        var warning = T("", 12, "Orange");
        warning.Margin = new Thickness(0, 8, 0, 0);
        DockPanel.SetDock(warning, Dock.Bottom);
        container.Children.Insert(1, warning);
        void Persist()
        {
            if (!reviewing) SqliteStore.SaveTemplate(chosenPreset.Name, PresetOptions(chosenPreset));
        }
        if (creating)
        {
            actions.Children.Add(ActionButton("取消", () => { newTemplateDraft = null; creating = false; DrawSection(); }));
            actions.Children.Add(ActionButton("保存模板", () =>
            {
                string name = input.Text.Trim();
                if (name.Length == 0 || presets.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                { warning.Text = "请填写不重复的模板名称"; return; }
                chosenPreset = draft with { Name = name };
                presets.Add(chosenPreset);
                Persist();
                newTemplateDraft = null;
                creating = false;
                Query.Clear();
                DrawSection();
            }, null, true));
            return;
        }
        if (draft.Custom)
        {
            actions.Children.Add(Tool("\uE74D", "删除模板", () => Confirm("删除模板", $"确定删除“{draft.Name}”吗？", () =>
            {
                if (!reviewing) SqliteStore.DeleteTemplate(chosenPreset.Name);
                templateEdits.Remove(original);
                presets.Remove(chosenPreset);
                DrawSection();
            })));
            actions.Children.Add(ActionButton("保存修改", () =>
            {
                templateEdits.Remove(original);
                presets[presets.IndexOf(chosenPreset)] = draft;
                chosenPreset = draft;
                Persist();
                DrawSection();
            }));
        }
        actions.Children.Add(ActionButton("应用到队列", async () =>
        {
            if (busy) return;
            busy = true;
            LayoutRoot.IsEnabled = false;
            warning.Text = Local("正在应用模板…");
            try { await ApplyPreset(PresetOptions(draft)); }
            catch (Exception ex) { warning.Text = ex.Message; warning.ToolTip = ex.Message; return; }
            finally { LayoutRoot.IsEnabled = true; busy = false; }
            Navigate(Section.Print);
            RefreshAll();
        }, null, true));
    }

    async System.Threading.Tasks.Task ApplyPreset(PrintOptions options)
    {
        var books = docs.Where(d => d.Excel && d.Fit != options.WorksheetFit && d.ActiveLayout != null).ToArray();
        // Stage all replacement PDFs first. A conversion failure leaves the current queue intact.
        var layouts = await System.Threading.Tasks.Task.WhenAll(books.Select(d =>
            d.RequestLayout(d.SelectedSheets, options.WorksheetFit, d.ActiveLayout.Quick)));
        foreach (var d in books) d.RequireUnchanged();
        Remember("应用模板");
        for (int i = 0; i < books.Length; i++) books[i].ApplyLayout(layouts[i]);
        foreach (var d in docs.Where(d => d.SheetDemo)) d.Fit = options.WorksheetFit;
        SetOptions(options);
    }
}
