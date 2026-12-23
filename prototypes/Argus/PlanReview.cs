using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    List<Document> resumeReview;
    void ModifyPlan(List<Document> selected)
    {
        CloseDialog();
        resumeReview = selected;
        Navigate(Section.Advanced);
    }

    void ShowPlan(List<Document> selected)
    {
        string Custom(Document d) => d.Overrides == null ? "" :
            string.Join("、", d.Overrides.CustomFields(k => Application.Current.TryFindResource(k) as string ?? k));
        var groups = selected.Select((doc, i) => (doc, index: i + 1))
            .GroupBy(item => new
            {
                Summary = Effective(item.doc).Summary(),
                item.doc.Copies, Range = RangeString(item.doc), Fields = Custom(item.doc),
                Angle = item.doc.Angle(Effective(item.doc))
            }).ToList();
        var h = T($"{selected.Count} 个文件    {groups.Count} 组参数    {selected.Sum(PrintedPages)} 页    约 {selected.Sum(PaperCount)} 张纸", 16, "Blue", true);
        h.Margin = new Thickness(0, 1, 0, 9);
        ContentStack.Children.Add(h);
        Note("按队列序号提交，分组仅用于核对。");
        foreach (var group in groups)
        {
            var key = group.Key;
            var box = new StackPanel();
            void Add(string text, string tone, bool bold = false)
            {
                var label = T(text, 13, tone, bold);
                label.Margin = new Thickness(0, 3, 0, 3);
                label.TextWrapping = TextWrapping.Wrap;
                box.Children.Add(label);
            }
            Add($"{key.Copies} 份  ·  {key.Summary}" + (key.Angle == 0 ? "" : $"  ·  旋转 {key.Angle}°"), "Ink", true);
            if (key.Range != "") Add("页码  " + key.Range, "Sub");
            if (key.Fields != "") Add("文件参数  " + key.Fields, "Blue");
            foreach (var item in group)
            {
                var d = item.doc;
                Add($"{item.index:D2}    {d.Name}    ·    {PageTotal(d, Effective(d))} 页", "Sub");
                if (d.WordWithoutMarkup) Add(Local("最终正文 · 不打印批注和修订标记"), "Blue");
                if (d.Engine.StartsWith("MiniPdf", StringComparison.OrdinalIgnoreCase)) Add("MiniPdf 转换，请核对预览中的字体与分页", "Orange");
                if (d.SheetDemo && d.Sheets != null)
                    Add("工作表   " + string.Join("、", d.Sheets.Where((_, i) => !d.Skipped.Contains(i))), "Sub");
                else if (d.SelectedSheets != null) Add("工作表   " + string.Join("、", d.SelectedSheets), "Sub");
                if (d.Fit > 0) Add(fitNames[d.Fit], "Sub");
                if (d.Scan?.HasOverflow == true) Add(LayoutSummary(d), "Orange");
            }
            var card = Box(box, new Thickness(12, 8, 12, 8), "Stripe");
            card.Margin = new Thickness(0, 0, 0, 8);
            ContentStack.Children.Add(card);
        }
    }

    static string Eta(IEnumerable<double> seconds, int remaining)
    {
        var window = seconds.TakeLast(5).ToArray();
        if (remaining <= 0 || window.Length < 2) return "";
        double avg = window.Average();
        if (avg <= .2 || avg * remaining > 21600 ||
            Math.Sqrt(window.Average(v => Math.Pow(v - avg, 2))) > .8 * avg) return "";
        var eta = TimeSpan.FromSeconds(Math.Max(1, Math.Round(avg * remaining)));
        return "   ·   预计剩余 " + eta.ToString(eta.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
    }

    bool printing;
    void LockQueue(bool locked)
    {
        printing = locked;
        Actions.IsEnabled = Rows.IsEnabled = Columns.IsEnabled = DropZone.IsEnabled = !locked;
        Tabs.IsEnabled = Query.IsEnabled = ViewButtons.IsEnabled = Pager.IsEnabled = !locked;
        FitStrip.IsEnabled = PageConfig.IsEnabled = PageTools.IsEnabled = !locked;
        Options.Visibility = Commit.Visibility = locked ? Visibility.Collapsed : Visibility.Visible;
        JobStrip.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        if (!locked) JobStrip.Children.Clear();
        Header();
    }

    void BeginSubmission(TextBlock caption, ProgressBar progress, TextBlock state, Action cancel)
    {
        CloseDialog();
        HidePages();
        ClearJournal();
        marked.Clear();
        if (focus) ToggleFocus();
        busy = true;
        TaskbarItemInfo = new System.Windows.Shell.TaskbarItemInfo { ProgressState = System.Windows.Shell.TaskbarItemProgressState.Indeterminate };
        LockQueue(true);
        var stop = ActionButton("停止后续任务", () =>
        {
            cancel();
            JobStrip.IsEnabled = false;
            caption.Text = "等待当前任务结束…";
        });
        JobStrip.IsEnabled = true;
        DockPanel.SetDock(stop, Dock.Right);
        JobStrip.Children.Add(stop);
        var block = new StackPanel { VerticalAlignment = Middle, Margin = new Thickness(4, 0, 24, 0) };
        var line = new DockPanel();
        DockPanel.SetDock(state, Dock.Right);
        line.Children.Add(state);
        line.Children.Add(caption);
        block.Children.Add(line);
        block.Children.Add(progress);
        JobStrip.Children.Add(block);
    }
}
