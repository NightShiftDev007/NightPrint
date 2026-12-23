using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    ComboBox Dropdown(string title, IEnumerable<string> entries, int index = 0)
    {
        var control = new ComboBox { ItemsSource = entries.ToArray(), SelectedIndex = index, Width = 245 };
        ControlRow(title, control);
        return control;
    }

    void ControlRow(string title, Control input)
    {
        var row = new DockPanel { Margin = new Thickness(2, 4, 2, 4) };
        input.HorizontalAlignment = HorizontalAlignment.Right;
        row.Children.Add(T(title, 13, "Sub"));
        row.Children.Add(input);
        ContentStack.Children.Add(row);
    }

    void EditBatch(Document[] selection)
    {
        if (busy || selection.Length == 0) return;
        OpenDialog(preferences.English ? $"Edit {selection.Length} files" : $"批量设置  ·  {selection.Length} 个文件", 510);
        Note("先套用模板，再应用下方修改。未指定的参数保持原值，打印勾选不变。");
        var preset = Dropdown("打印模板", presets.Select(p => p.Name).Prepend(Local("不套用模板")));
        var copies = new TextBox { MaxLength = 2, Width = 245, ToolTip = "1–99，留空不变" };
        ControlRow("份数（留空不变）", copies);
        ComboBox Field(string title, params string[] values) => Dropdown(title, values.Select(Local).Prepend(Local("不变")));
        var size = Field("纸张大小", sizes);
        var sides = Field("打印方式", "单面", "双面 · 长边翻转", "双面 · 短边翻转");
        var ink = Field("颜色模式", "彩色", "黑白");
        var orientation = Field("纸张方向", "自动", "纵向", "横向");
        var scale = Field("缩放", "适合页面", "原始比例", "只缩小", "拉伸填满", "自定义");
        var percent = new TextBox { Width = 245, MaxLength = 3, Text = "100" };
        ControlRow("自定义比例 (%)", percent);
        percent.IsEnabled = false;
        scale.SelectionChanged += (_,_) => percent.IsEnabled = scale.SelectedIndex == 5;
        var fit = selection.Any(d => d.Excel) ? Field("表格排版", fitNames) : null;
        if (fit != null) Note("更换表格排版时保留已选工作表，页码将重置。");
        var warning = T("", 13, "Orange");
        ContentStack.Children.Add(warning);
        DialogFooter.Children.Add(ActionButton("恢复全局参数", () => ChangeBatch(selection, d =>
            new Change(null, d.Excel ? advanced.WorksheetFit : d.Fit, d.Copies, null))));
        DialogFooter.Children.Add(ActionButton("取消", CloseDialog));
        Finish("应用", () =>
        {
            int n = 0, ratio = 100;
            if ((!string.IsNullOrWhiteSpace(copies.Text) && (!int.TryParse(copies.Text, out n) || n is < 1 or > 99)) ||
                (percent.IsEnabled && (!int.TryParse(percent.Text, out ratio) || ratio is < 1 or > 400)))
            { warning.Text = "份数应为 1–99，缩放应为 1–400。"; return; }
            var p = preset.SelectedIndex > 0 ? presets[preset.SelectedIndex - 1] : null;
            ChangeBatch(selection, d =>
            {
                var o = p == null ? CopyOverride(d.Overrides) ?? new() : WatchRules.TemplateToOverride(PresetOptions(p));
                if (size.SelectedIndex > 0) { o.Paper = kinds[size.SelectedIndex-1]; o.PaperDisplayName = sizes[size.SelectedIndex-1]; }
                if (sides.SelectedIndex > 0) o.Duplex = sides.SelectedIndex == 1 ? DuplexMode.Simplex :
                    sides.SelectedIndex == 2 ? DuplexMode.LongEdge : DuplexMode.ShortEdge;
                if (ink.SelectedIndex > 0) o.Color = ink.SelectedIndex == 1 ? ColorMode.Color : ColorMode.BlackWhite;
                if (orientation.SelectedIndex > 0) o.Orientation = (OrientationMode)(orientation.SelectedIndex - 1);
                if (scale.SelectedIndex > 0) { o.Scale = (ScaleMode)(scale.SelectedIndex - 1); o.ScalePercent = ratio; }
                int layout = !d.Excel ? d.Fit : fit?.SelectedIndex > 0 ? fit.SelectedIndex - 1 : p?.Fit ?? d.Fit;
                return new Change(o.HasAny ? o : null, layout, n == 0 ? d.Copies : n, null);
            });
        });
    }

    sealed record Change(PerFileOverride Parameters, int Fit, int Copies, string Rule);

    static async Task SetChanges(Dictionary<Document, Change> edits, Action checkpoint)
    {
        var replacements = new Dictionary<Document, Document.Layout>();
        foreach (var (d, c) in edits)
            if (d.ActiveLayout != null && d.Excel && d.Fit != c.Fit)
                replacements[d] = await d.RequestLayout(d.SelectedSheets, c.Fit, d.ActiveLayout.Quick);
        foreach (var d in replacements.Keys) d.RequireUnchanged();
        checkpoint?.Invoke();
        foreach (var (d, c) in edits)
        {
            if (replacements.TryGetValue(d, out var layout)) d.ApplyLayout(layout);
            d.Overrides = c.Parameters;
            d.Fit = c.Fit;
            d.Copies = c.Copies;
            d.MatchedRule = c.Rule;
        }
    }

    async void ChangeBatch(Document[] selection, Func<Document,Change> change)
    {
        CloseDialog();
        BeginWork("正在应用参数…");
        try
        {
            var edits = selection.ToDictionary(d => d, change);
            await SetChanges(edits, () => Remember("批量设置"));
            EndWork();
            marked.Clear();
            RefreshAll();
        }
        catch (Exception ex) { EndWork(); Message("无法应用参数", ex.Message); }
    }

    sealed record MatchRule(string Name, int Kind, string Value, string Template, int Copies, bool Enabled, string Extensions = null,string Device=null);
    List<MatchRule> matches = new();
    string MatchPath => StorePath("match-rules");

    void LoadAutoRules()
    {
        if (reviewing || !File.Exists(MatchPath)) return;
        try
        {
            matches = System.Text.Json.JsonSerializer.Deserialize<List<MatchRule>>(File.ReadAllText(MatchPath))?
                .Where(r => r != null && r.Kind is >= 0 and <= 3 && r.Copies is >= 0 and <= 99 && !string.IsNullOrWhiteSpace(r.Value)).ToList() ?? new();
        }
        catch (Exception ex) { settingWarning = ex.Message; }
    }

    readonly string[] conditions = { "文件名包含", "扩展名", "页数超过", "文件夹包含" };
    static bool MatchesType(Document d, string extensions) => extensions.Split(new[] { ',', '，', ' ' }, StringSplitOptions.RemoveEmptyEntries)
        .Any(ext => d.Ext.Equals("." + ext.TrimStart('.'), StringComparison.OrdinalIgnoreCase));

    MatchRule Match(Document d) => matches.FirstOrDefault(r => r.Enabled &&
        (string.IsNullOrWhiteSpace(r.Extensions) || MatchesType(d,r.Extensions)) && (r.Kind switch
    {
        0 => d.Name.Contains(r.Value, StringComparison.OrdinalIgnoreCase),
        1 => MatchesType(d,r.Value),
        2 => int.TryParse(r.Value, out int n) && d.Count > n,
        _ => d.File != null && (Path.GetDirectoryName(d.File) ?? "").Contains(r.Value, StringComparison.OrdinalIgnoreCase)
    }));

    async Task<int> ApplyMatches(IEnumerable<Document> candidates, bool record)
    {
        var edits = new Dictionary<Document, Change>();
        foreach (var d in candidates)
        {
            var rule = Match(d);
            if (rule == null) continue;
            var p = presets.FirstOrDefault(x => x.Name == rule.Template) ??
                throw new InvalidDataException($"规则「{rule.Name}」的模板已移除，请重新选择。");
            edits[d] = new Change(WatchRules.TemplateToOverride(PresetOptions(p)), d.Excel ? p.Fit : d.Fit,
                rule.Copies == 0 ? d.Copies : rule.Copies, rule.Name);
        }
        if (edits.Count > 0) await SetChanges(edits, record ? () => Remember("自动规则") : null);
        return edits.Count;
    }

    void UpdateRules(Action action)
    {
        var backup = matches.ToList();
        try
        {
            action();
            if (!reviewing) WriteJson(MatchPath, matches);
            RuleList();
        }
        catch (Exception ex) { matches = backup; Message("无法保存规则", ex.Message); }
    }

    void RuleList()
    {
        OpenDialog("自动规则", 590);
        Note("手动添加文件时按顺序匹配第一条启用的规则。可以逐行覆盖，文件夹监视仍按自己的规则执行。");
        foreach (var r in matches)
        {
            var head = new DockPanel();
            var buttons = Line(Tool("\uE74A", "上移", () => UpdateRules(() =>
            {
                int i = matches.IndexOf(r);
                if (i > 0) { matches.RemoveAt(i); matches.Insert(i - 1, r); }
            })), Tool("\uE70F", "编辑", () => RuleEditor(r)),
            Tool("\uE74D", "删除规则", () => Confirm("删除规则", r.Name, () => UpdateRules(() => matches.Remove(r)))));
            DockPanel.SetDock(buttons, Dock.Right);
            head.Children.Add(buttons);
            var check = new CheckBox { IsChecked = r.Enabled, Content = T(r.Name, 14, "Ink", true), VerticalAlignment = Middle };
            check.Click += (_, _) => UpdateRules(() => matches[matches.IndexOf(r)] = r with { Enabled = !r.Enabled });
            head.Children.Add(check);
            var description = T((string.IsNullOrEmpty(r.Extensions) ? "" : r.Extensions + "  ·  ") + $"{conditions[r.Kind]}  {r.Value}    →    {r.Template}" + (r.Copies == 0 ? "" : $"  ·  {r.Copies} 份"), 13,
                presets.Any(p => p.Name == r.Template) ? "Sub" : "Orange");
            description.ToolTip = description.Text;
            var card = Box(new StackPanel { Children = { head, description } }, new Thickness(12,5,8,10), "Stripe");
            card.Margin = new Thickness(0, 0, 0, 8);
            ContentStack.Children.Add(card);
        }
        if (matches.Count == 0) Note("例如，文件名包含「合同」时套用合同模板，并设置为 2 份。");
        if (matches.Count > 0 && docs.Count > 0) DialogFooter.Children.Add(ActionButton("重新匹配队列", () =>
            Confirm("重新匹配队列", "会覆盖匹配文件的手动参数，排版变化时重置页码。", async () =>
            {
                BeginWork("自动规则");
                try
                {
                    int count = await ApplyMatches(docs, true);
                    EndWork();
                    RefreshAll();
                    Message("自动规则", $"已应用到 {count} 个文件。");
                }
                catch (Exception ex) { EndWork(); Message("规则应用失败", ex.Message); }
            })));
        Finish("新建规则", () => RuleEditor(null));
    }

    void RuleEditor(MatchRule original)
    {
        OpenDialog("自动规则", 510);
        TextBox Field(string label, string value)
        {
            var input = new TextBox { Width = 245, MaxLength = 64, Text = value ?? "" };
            ControlRow(label, input);
            return input;
        }
        var name = Field("规则名称", original?.Name);
        var kind = Dropdown("匹配条件", conditions.Select(Local), original?.Kind ?? 0);
        var match = Field("匹配值", original?.Value);
        var types = Field("限定扩展名（可选）",original?.Extensions);
        Note("扩展名用逗号分隔，例如 pdf,docx。页数按添加时的原始排版计算。");
        var template = Dropdown("打印模板", presets.Select(p => p.Name), original == null ? 0 : presets.FindIndex(p => p.Name == original.Template));
        var targets=Devices().Concat(new[]{original?.Device}).Where(d=>!string.IsNullOrWhiteSpace(d)).Distinct().ToArray();
        var route=Dropdown("分配打印机",targets.Prepend("跟随当前设备").ToArray(),Array.IndexOf(targets,original?.Device)+1);
        Note("指定设备在「打印工具箱 → 分配打印机」中启用自动分配时生效。");
        var copies = Field("份数（留空不变）", original?.Copies > 0 ? original.Copies.ToString() : "");
        var error = T("", 13, "Orange");
        ContentStack.Children.Add(error);
        DialogFooter.Children.Add(ActionButton("返回", RuleList));
        Finish("保存规则", () =>
        {
            int n = 0;
            if (name.Text.Trim() == "" || match.Text.Trim() == "" || template.SelectedIndex < 0 ||
                matches.Any(r => r != original && r.Name == name.Text.Trim()) ||
                (kind.SelectedIndex == 2 && (!int.TryParse(match.Text, out int threshold) || threshold < 0)) ||
                (copies.Text.Trim() != "" && (!int.TryParse(copies.Text, out n) || n is < 1 or > 99)))
            { error.Text = "请核对规则名、匹配值、模板和份数。"; return; }
            var next = new MatchRule(name.Text.Trim(), kind.SelectedIndex, match.Text.Trim(), presets[template.SelectedIndex].Name, n, original?.Enabled ?? true, types.Text.Trim(),route.SelectedIndex>0?targets[route.SelectedIndex-1]:null);
            UpdateRules(() => { if (original == null) matches.Add(next); else matches[matches.IndexOf(original)] = next; });
        });
    }
}
