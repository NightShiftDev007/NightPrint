using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace NightPrint;

public partial class Desk
{
    Action onDismiss;
    void OpenDialog(string title, int width = 430)
    {
        onDismiss?.Invoke();
        onDismiss = null;
        ClosePicker();
        clock.Stop();
        LayoutRoot.IsEnabled = false;
        Shade.Visibility = Visibility.Visible;
        Dialog.Width = width;
        DialogHeader.Children.Clear();
        ContentStack.Children.Clear();
        DialogScroll.ScrollToTop();
        DialogFooter.Children.Clear();
        var dismiss = Tool("\uE8BB", "关闭", CloseDialog, "Sub", 13);
        DockPanel.SetDock(dismiss, Dock.Right);
        DialogHeader.Children.Add(dismiss);
        DialogHeader.Children.Add(T(title, 18, "Ink", true));
        Dialog.BeginAnimation(OpacityProperty, !preferences.Animations ? null : new DoubleAnimation(.45, 1, TimeSpan.FromMilliseconds(135)));
        dismiss.Focus();
    }

    void CloseDialog()
    {
        if (busy) return;
        onDismiss?.Invoke();
        onDismiss = null;
        clock.Stop();
        if (onTick != null) TaskbarItemInfo = null;
        onTick = null;
        Shade.Visibility = Visibility.Collapsed;
        LayoutRoot.IsEnabled = true;
        if (section == Section.Print && Pan.IsVisible) Pan.Focus();
        else Keyboard.ClearFocus();
        ContentStack.Children.Clear();
    }

    void Note(string text)
    {
        var label = T(text, 14, "Sub");
        label.TextWrapping = TextWrapping.Wrap;
        label.LineHeight = 23;
        label.Margin = new Thickness(1, 4, 3, 9);
        ContentStack.Children.Add(label);
    }

    void Choice(string text, Action action, bool chosen = false)
    {
        var button = Btn(Line(I(chosen ? "\uE73E" : "\uE76C", 13, chosen ? "Blue" : "Sub"),
            new Border { Child = T(text, 14, chosen ? "Blue" : "Ink"), Margin = new Thickness(12, 0, 0, 0) }), action);
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        button.Height = 42;
        button.Margin = new Thickness(0, 2, 0, 2);
        button.Background = B(chosen ? "Active" : "Control");
        ContentStack.Children.Add(button);
    }

    void Finish(string title, Action action) => DialogFooter.Children.Add(ActionButton(title, action, null, true));

    void QueueActions()
    {
        var actions = new List<(string Label, Action Run)>
        {
            ("添加文件夹", AddFolder),
            ("按文件名称排序", () => SortJobs(0)),
            ("反转打印顺序", () => SortJobs(4))
        };
        if (live)
        {
            if (current?.IsPagePreview == true) actions.Add(("版面体检", () => InspectLayout(current)));
            actions.Add(("刷新打印机列表", PickDevice));
            if (deviceName != null) actions.Add(("打印机属性", PrinterProperties));
            if (docs.Any(d => d.State == "未发送")) actions.Add(("继续未发送任务", () => Retry(docs.Where(d => d.State == "未发送"))));
            if (docs.Any(d => d.State == "失败")) actions.Add(("重试失败任务", () => Retry(docs.Where(d => d.State == "失败"))));
        }
        var visible = VisibleDocs();
        var checkedFiles = visible.Where(d => d.Included).ToArray();
        if (checkedFiles.Length > 0)
        {
            string label = visible.Count == docs.Count ? "移除已勾选文件" : "移除结果中已勾选的文件";
            actions.Add((label, () => RemoveBatch(checkedFiles)));
        }
        if (!live) actions.Add(("重新载入示例队列", () => Confirm("载入示例文件", "将替换当前队列，不影响磁盘上的文件。", Restore)));
        if (docs.Count > 0) actions.Add(("清空文件队列", () => Confirm("清空队列",
            $"移除队列中的全部 {docs.Count} 个文件，包括搜索未显示的文件。磁盘上的文件会保留。",
            () => RemoveBatch(docs, clearSearch: true))));
        ShowPicker((Button)Actions.Children[^1], actions.Select(a => a.Label).ToArray(), -1, i => actions[i].Run(), 218, true);
    }

    void Confirm(string title, string message, Action yes)
    {
        OpenDialog(title);
        Note(message);
        DialogFooter.Children.Add(ActionButton("取消", CloseDialog));
        Finish("确认", () => { CloseDialog(); yes(); });
    }

    bool pageDraftChanged;
    Action applyPageDraft;

    bool ReviewPageDraft(Action resume)
    {
        if (!pageDraftChanged) return false;
        OpenDialog("选页尚未应用");
        Note(applyPageDraft == null ? "请先选择有效页码，再检查打印任务。" : "应用当前选页后，再检查打印任务。");
        DialogFooter.Children.Add(ActionButton("返回选页", CloseDialog));
        var apply = applyPageDraft;
        if (apply != null)
            Finish("应用并检查", () =>
            {
                if (apply != applyPageDraft) { CloseDialog(); return; }
                CloseDialog();
                apply();
                resume();
            });
        return true;
    }

    void HidePages()
    {
        foreach (var layer in sourceEdgeLayers) layer.Visibility = Visibility.Collapsed;
        sourceEdgeLayers.Clear();
        pageDraftChanged = false;
        applyPageDraft = null;
        Thumbnails.Child = null;
        Thumbnails.Visibility = Visibility.Collapsed;
    }

    void ChoosePages()
    {
        var d = current;
        if (d == null) return;
        if (d.SheetDemo) { ToggleSheets(d); return; }
        ClosePicker();
        HidePages();
        var excluded = new HashSet<int>(d.Skipped);
        int page = d.Page, start = page / 12 * 12;
        var panel = new DockPanel();
        var title = new DockPanel { Margin = new Thickness(3, 0, 0, 8) };
        var close = Tool("\uE8BB", "收起选页 (Esc)", HidePages, "Sub", 13);
        DockPanel.SetDock(close, Dock.Right);
        title.Children.Add(close);
        title.Children.Add(T(d.Name, 15, "Ink", true));
        DockPanel.SetDock(title, Dock.Top);
        panel.Children.Add(title);
        var toolbar = Line();
        toolbar.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(toolbar, Dock.Top);
        panel.Children.Add(toolbar);
        var footer = new DockPanel { Margin = new Thickness(0, 9, 0, 0) };
        var info = T("", 13, "Sub");
        void ApplySelection()
        {
            if (excluded.Count >= d.Count || current != d) return;
            Remember("选择页面");
            d.Skipped = excluded;
            d.InvalidRange = null;
            d.Enabled = true;
            d.Page = !excluded.Contains(page) ? page :
                Enumerable.Range(0, d.Count).First(i => !excluded.Contains(i));
            RefreshAll();
        }
        var apply = ActionButton("应用", ApplySelection, null, true);
        DockPanel.SetDock(apply, Dock.Right);
        footer.Children.Add(apply);
        var previous = Tool("\uE76B", "上一组", () => start -= 12, "Ink", 12);
        var next = Tool("\uE76C", "下一组", () => start += 12, "Ink", 12);
        footer.Children.Add(Line(previous, next, info));
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);
        var range = PageEntry(d.InvalidRange ?? RangeString(d), Local("留空全部，例如 1-3,5"));
        var input = new DockPanel { Margin = new Thickness(5, 0, 6, 9) };
        input.Children.Add(T("页码范围   ", 13, "Sub"));
        input.Children.Add(range);
        DockPanel.SetDock(input, Dock.Top);
        panel.Children.Add(input);
        bool syncing = false;
        int gridStart = -1;
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 7, 0) };
        var view = new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        void ReadInput()
        {
            if (syncing) return;
            var verdict = BatchPrintCN.RangeVerdict.Build(range.Text, d.Count);
            var selected = verdict.Pages.Select(p => p - 1).ToHashSet();
            excluded = verdict.Mark == BatchPrintCN.RangeMark.Empty ? new() :
                Enumerable.Range(0, d.Count).Where(k => !selected.Contains(k)).ToHashSet();
            if (selected.Count > 0) { page = selected.Min(); start = page / 12 * 12; }
            if (gridStart != start) ShowSet();
            Update(verdict);
        }
        previous.Click += (_, _) => ShowSet();
        next.Click += (_, _) => ShowSet();
        panel.Children.Add(view);
        Thumbnails.Child = panel;
        Thumbnails.Visibility = Visibility.Visible;

        range.TextChanged += (_, _) => ReadInput();
        range.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            if (apply.IsEnabled) ApplySelection();
            e.Handled = true;
        };
        void Update(BatchPrintCN.RangeVerdict verdict = null)
        {
            if (verdict == null)
            {
                syncing = true;
                range.Text = excluded.Count == 0 ? "" : excluded.Count == d.Count ? "—" :
                    BatchPrintCN.RangeVerdict.PageList(Enumerable.Range(1, d.Count).Where(i => !excluded.Contains(i - 1)).ToList(), ",", int.MaxValue);
                syncing = false;
            }
            verdict ??= BatchPrintCN.RangeVerdict.Build(range.Text, d.Count);
            bool invalid = excluded.Count == d.Count;
            bool partial = verdict.Ignored > 0 && !invalid;
            apply.IsEnabled = !invalid;
            applyPageDraft = invalid ? null : ApplySelection;
            pageDraftChanged = invalid || partial || d.InvalidRange != null || !excluded.SetEquals(d.Skipped);
            range.ToolTip = RangeHint(verdict);
            range.BorderBrush = B(invalid || partial ? "Orange" : "Line");
            info.Foreground = B(invalid || partial ? "Orange" : "Sub");
            info.Text = "  " + (invalid ? Local("请至少选择一页") : partial ? RangeHint(verdict) :
                preferences.English ? $"{d.Count - excluded.Count} / {d.Count} selected" : $"已选 {d.Count - excluded.Count} / {d.Count} 页");
            info.ToolTip = info.Text;
            MarkTiles();
        }
        void MarkTiles()
        {
            for (int i = 0; i < grid.Children.Count; i++)
            {
                var tile = (Button)grid.Children[i];
                bool active = !excluded.Contains(start + i);
                tile.Background = B(active ? "Active" : "Control");
                tile.BorderBrush = B(active ? "Blue" : "Line");
                ((TextBlock)tile.Tag).Opacity = active ? 1 : 0;
            }
        }
        void ShowSet()
        {
            gridStart = start;
            grid.Children.Clear();
            previous.IsEnabled = start > 0;
            next.IsEnabled = start + 12 < d.Count;
            previous.Visibility = next.Visibility = d.Count > 12 ? Visibility.Visible : Visibility.Collapsed;
            for (int i = start; i < Math.Min(d.Count, start + 12); i++)
            {
                int k = i;
                var block = new StackPanel();
                var check = I("\uE73E", 12, "Blue");
                check.Margin = new Thickness(0, 0, 4, 0);
                var button = Btn(block, () =>
                {
                    if (!excluded.Add(k)) { excluded.Remove(k); page = k; }
                    Update();
                }, d.Label(k));
                button.Tag = check;
                button.Margin = new Thickness(4);
                button.Padding = new Thickness(3, 9, 3, 7);
                block.Children.Add(new Viewbox { Height = 112, MaxWidth = 100, Margin = new Thickness(0, 0, 0, 8), Child = PageVisual(d, k, true) });
                var caption = Line(check, T(d.Label(k), 12));
                var issue = d.Scan?.Pages.FirstOrDefault(p => p.Index == k && p.Kind == BatchPrintCN.PageOverflowKind.BeyondPage);
                if (issue != null)
                {
                    caption.Children.Add(I("\uE7BA", 12, "Orange"));
                    button.ToolTip = $"{d.Label(k)}  ·  {issue.WorstEdgeText}  ·  版面体检";
                }
                caption.HorizontalAlignment = Center;
                block.Children.Add(caption);
                grid.Children.Add(button);
            }
            MarkTiles();
            view.ScrollToTop();
        }
        void SelectSet(Func<int, bool> include)
        {
            excluded = Enumerable.Range(0, d.Count).Where(i => !include(i)).ToHashSet();
            Update();
        }
        toolbar.Children.Add(Btn(T("全选", 13, "Blue"), () => SelectSet(_ => true)));
        toolbar.Children.Add(Btn(T("取消全选", 13), () => SelectSet(_ => false)));
        toolbar.Children.Add(Btn(T("奇数页", 13), () => SelectSet(i => i % 2 == 0)));
        toolbar.Children.Add(Btn(T("偶数页", 13), () => SelectSet(i => i % 2 == 1)));
        if (d.InvalidRange != null) ReadInput();
        else { ShowSet(); Update(); }
    }

    void NoteHiddenSelections(List<Document> selected)
    {
        if (string.IsNullOrWhiteSpace(Query.Text)) return;
        int outside = selected.Except(VisibleDocs()).Count();
        if (outside > 0) Note(preferences.English
            ? $"Includes {outside} selected files outside the search results."
            : $"本次还将打印搜索结果之外已勾选的 {outside} 个文件。");
    }

    void PrintDialog()
    {
        if (ReviewPageDraft(PrintDialog)) return;
        if (live)
        {
            var pending = docs.Where(d => d.Included && d.State == "未发送").ToList();
            ConfirmLocal(pending.Count > 0 ? pending : null);
            return;
        }
        if (!CheckRanges(docs)) return;
        var selected = docs.Where(x => x.Included).ToList();
        if (selected.Count == 0) return;
        PrepareDemo(selected);
    }

    void PrepareDemo(List<Document> selected)
    {
        var blank = selected.FirstOrDefault(d => PrintedPages(d) == 0);
        if (blank != null)
        {
            Message("需要调整打印设置", blank.Name + (preferences.English
                ? " · No selected pages match the odd/even setting." : " 的页码范围与奇偶页设置没有交集。"));
            DialogFooter.Children.Insert(0, ActionButton("高级打印", () => ModifyPlan(selected)));
            return;
        }
        if (selected.Any(d => d.File != null || d.Copies >= 20) || selected.Sum(PaperCount) >= 200)
        { ReviewChecks(selected,true); return; }
        ConfirmDemo(selected);
    }

    void ConfirmDemo(List<Document> selected)
    {
        OpenDialog("确认模拟打印", 495);
        Note(printers[printer]);
        NoteHiddenSelections(selected);
        ShowPlan(selected);
        DialogFooter.Children.Add(ActionButton("修改参数", () => ModifyPlan(selected)));
        Note("本次仅演示打印流程，不会发送任务或消耗纸张。");
        if (selected.Any(d => d.Placeholder)) Note("Office 和文本按示意页数估算，Excel 每张工作表计一页。");
        DialogFooter.Children.Add(ActionButton("取消", CloseDialog));
        Finish("开始模拟", () =>
        {
            OpenDialog("正在模拟打印", 495);
            var caption = T("", 14);
            var track = new Border { Background = B("Line"), Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 18, 0, 12) };
            var fill = new Border { Background = B("Blue"), HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(3) };
            track.Child = fill;
            ContentStack.Children.Add(caption);
            ContentStack.Children.Add(track);
            Finish("停止模拟", CloseDialog);
            TaskbarItemInfo = new System.Windows.Shell.TaskbarItemInfo { ProgressState = System.Windows.Shell.TaskbarItemProgressState.Normal };
            int progress = 0;
            void Advance(object sender, EventArgs args)
            {
                progress += 2;
                TaskbarItemInfo.ProgressValue = progress / 100d;
                caption.Text = progress + "%    " + selected[Math.Min(selected.Count - 1, progress * selected.Count / 100)].Name;
                fill.Width = track.ActualWidth * progress / 100;
                if (progress < 100) return;
                clock.Stop();
                TaskbarItemInfo = null;
                RecordBatch(printers[printer], selected, true, "模拟完成");
                OpenDialog("模拟打印已完成");
                Note($"{selected.Count} 个文件   ·   {selected.Sum(PrintedPages)} 页   ·   {selected.Sum(PaperCount)} 张纸");
                Finish("完成", CloseDialog);
            }
            onTick = Advance;
            clock.Start();
        });
    }

    EventHandler onTick;
}
