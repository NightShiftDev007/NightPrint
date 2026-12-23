using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    readonly HashSet<Document> marked = new();
    Document anchorDoc;
    readonly Dictionary<Document, Border> rowViews = new();

    void MarkFiles(IEnumerable<Document> items)
    {
        var next = items.ToArray();
        marked.Clear();
        marked.UnionWith(next);
        foreach (var (d, row) in rowViews) row.Background = RowBrush(d);
        DrawQueueTools();
    }

    Brush RowBrush(Document d) => marked.Contains(d) || d == current && marked.Count == 0 ? B("Active") : Brushes.Transparent;

    void MarkRange(Document from, Document to)
    {
        var rows = VisibleDocs();
        int a = rows.IndexOf(from), b = rows.IndexOf(to);
        if (a < 0 || b < 0) return;
        MarkFiles(rows.Skip(Math.Min(a,b)).Take(Math.Abs(a-b)+1));
    }

    void AttachSelection(DockPanel file, Document d)
    {
        file.Background = Brushes.Transparent;
        file.ToolTip = (d.File ?? d.Name) + "\n" + Local("Ctrl 多选，Shift 连选，拖动文件名框选，拖动左侧手柄排序") +
            (d.MatchedRule == null ? "" : "\n" + Local("匹配规则") + "  " + d.MatchedRule);
        Point? origin = null;
        bool dragging = false;
        file.MouseLeftButtonDown += (_, e) =>
        {
            if (importing || e.ClickCount > 1) return;
            e.Handled = true;
            Pan.Focus();
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                MarkRange(anchorDoc != null && rowViews.ContainsKey(anchorDoc) ? anchorDoc : current ?? d, d);
                return;
            }
            anchorDoc = d;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                if (!marked.Add(d)) marked.Remove(d);
                MarkFiles(marked);
                return;
            }
            origin = e.GetPosition(Rows);
            dragging = false;
            file.CaptureMouse();
        };
        file.MouseMove += (_, e) =>
        {
            if (!file.IsMouseCaptured || !origin.HasValue || e.LeftButton != MouseButtonState.Pressed) return;
            Point p = e.GetPosition(Rows);
            if (!dragging && (p-origin.Value).Length < 5) return;
            dragging = true;
            if (e.GetPosition(ListScroll).Y < 12) ListScroll.LineUp();
            if (e.GetPosition(ListScroll).Y > ListScroll.ActualHeight - 12) ListScroll.LineDown();
            var last = rowViews.LastOrDefault(kv => kv.Value.TranslatePoint(new Point(), Rows).Y <= p.Y).Key;
            MarkRange(d, last ?? VisibleDocs().First());
        };
        file.MouseLeftButtonUp += (_, e) =>
        {
            if (!origin.HasValue) return;
            e.Handled = true;
            origin = null;
            file.ReleaseMouseCapture();
            if (!dragging) { MarkFiles(Array.Empty<Document>()); Select(d); }
        };
        file.LostMouseCapture += (_, _) => origin = null;
        file.MouseRightButtonUp += (_, e) =>
        {
            if (busy) return;
            e.Handled = true;
            if (!marked.Contains(d)) MarkFiles(new[] { d });
            EditBatch(marked.ToArray());
        };
    }

    void DrawQueueTools()
    {
        QueueTools.Children.Clear();
        QueueTools.IsEnabled = !busy && !importing && !printing;
        var left = Line();
        Button Add(string label, string glyph, Action run, bool blue = false)
        {
            var ink = blue ? "Blue" : "Sub";
            var content = Line();
            if (glyph != null) content.Children.Add(I(glyph, 14, ink));
            content.Children.Add(T((glyph == null ? "" : "  ") + Local(label), 13, ink, blue));
            var b = Btn(content, run, label);
            b.Padding = new Thickness(7,3,7,3);
            left.Children.Add(b);
            return b;
        }
        if (marked.Count > 0)
        {
            left.Children.Add(T(preferences.English ? $" {marked.Count} selected  " : $" 已选中 {marked.Count} 项  ", 13, "Blue", true));
            Add("批量设置", "\uE9E9", () => EditBatch(marked.ToArray()), true);
            Add("分组", "\uE8B7", () => GroupDialog(marked.ToArray()));
            Add("移除", "\uE74D", () => RemoveBatch(marked));
            Add("取消选择", null, () => MarkFiles(Array.Empty<Document>()));
        }
        else
        {
            Add("任务", "\uE8B7", TaskMenu);
            Button sort = null;
            sort = Add("排序分组", "\uE8CB", () => ShowPicker(sort,
                new[] { "名称自然排序", "文件类型", "修改时间 · 最新优先", "页数 · 从少到多", "反转打印顺序",
                    "按文件夹分组", "新建分组", "取消所有分组" }, -1, SortJobs, 210, true));
            Add("自动规则", "\uE713", RuleList);
            Add("整批预览", "\uECA5", BatchView);
            Add("打印检查", "\uE9D9", () => ReviewChecks(), true);
        }
        undoAction = Tool("\uE7A7", "撤销", () => Travel(false), "Sub", 14);
        redoAction = Tool("\uE7A6", "重做", () => Travel(true), "Sub", 14);
        UpdateJournalButtons();
        var right = Line(undoAction, redoAction);
        DockPanel.SetDock(right, Dock.Right);
        QueueTools.Children.Add(right);
        QueueTools.Children.Add(new Viewbox { Child = left, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left });
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int StrCmpLogicalW(string a, string b);
    static readonly IComparer<string> Natural = Comparer<string>.Create(StrCmpLogicalW);

    void SortJobs(int mode)
    {
        if (busy || docs.Count == 0) return;
        if (mode != 6 && VisibleDocs().Count != docs.Count)
        {
            Confirm("调整整个队列", "操作将影响搜索结果之外的文件。清除搜索并继续？", () => { Query.Clear(); SortJobs(mode); });
            return;
        }
        if (mode == 6) { GroupDialog(marked.Count > 0 ? marked.ToArray() : VisibleDocs().Where(d => d.Included).ToArray()); return; }
        Remember("排序与分组");
        if (mode == 5) foreach (var d in docs) d.Group = d.File == null ? d.Ext : Path.GetDirectoryName(d.File);
        if (mode == 7) foreach (var d in docs) d.Group = null;
        IEnumerable<Document> Sorted(IEnumerable<Document> set) => mode switch
        {
            0 => set.OrderBy(d => d.Name, Natural),
            1 => set.OrderBy(d => d.Ext).ThenBy(d => d.Name, Natural),
            2 => set.OrderByDescending(d => d.SourceTicks),
            3 => set.OrderBy(d => d.Count),
            _ => set
        };
        var ordered = mode == 4 ? docs.AsEnumerable().Reverse().ToArray() :
            docs.GroupBy(d => d.Group).SelectMany(g => Sorted(g)).ToArray();
        docs.Clear();
        docs.AddRange(ordered);
        RefreshAll();
    }

    void GroupDialog(Document[] selection)
    {
        if (selection.Length == 0) { Message("新建分组", "请先选择文件。"); return; }
        OpenDialog("文件分组");
        Note($"将 {selection.Length} 个文件放到同一组，输入已有组名可合并。");
        var name = new TextBox { MaxLength = 64, Text = selection[0].Group ?? "" };
        ContentStack.Children.Add(name);
        DialogFooter.Children.Add(ActionButton("移出分组", () => AssignGroup(selection, null)));
        Finish("保存分组", () => { if (name.Text.Trim().Length > 0) AssignGroup(selection, name.Text.Trim()); });
    }

    void AssignGroup(Document[] selection, string name)
    {
        CloseDialog();
        Remember("文件分组");
        foreach (var d in selection) d.Group = name;
        var grouped = docs.GroupBy(d => d.Group).SelectMany(g => g).ToList();
        docs.Clear();
        docs.AddRange(grouped);
        MarkFiles(Array.Empty<Document>());
        RefreshAll();
    }

    void AddGroupHeader(Border row, Document d)
    {
        var group = VisibleDocs().Where(x => x.Group == d.Group).ToArray();
        var head = new DockPanel { Background = B("Stripe"), Height = 32, Cursor = Cursors.SizeAll };
        var actions = Line(Btn(T(Query.Text.Trim().Length == 0 ? "整组选中" : "选中组内结果", 12, "Blue"), () => MarkFiles(group)),
            Btn(T("分组设置", 12, "Blue"), () => EditBatch(group)));
        DockPanel.SetDock(actions, Dock.Right);
        head.Children.Add(actions);
        head.Children.Add(T("    ≡    " + d.Group + $"    ·    {group.Length}", 13, "Ink", true));
        head.ToolTip = "拖动组标题调整整组顺序";
        head.IsEnabled = !busy;
        Point? down = null;
        head.MouseLeftButtonDown += (_,e) => { down = e.GetPosition(head); e.Handled = true; };
        head.MouseMove += (_,e) =>
        {
            if (busy || !down.HasValue || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(head)-down.Value).Length < 4) return;
            down = null;
            DragDrop.DoDragDrop(head, new DataObject("PrintPile.Group", d.Group), DragDropEffects.Move);
        };
        var content = row.Child;
        row.Child = null;
        var stack = new StackPanel();
        stack.Children.Add(head);
        stack.Children.Add(content);
        row.Child = stack;
    }

    void MoveGroup(string group, Document to)
    {
        if (group == to.Group || !docs.Any(d => d.Group == group)) return;
        Remember("移动分组");
        var items = docs.Where(d => d.Group == group).ToArray();
        bool down = docs.IndexOf(items[0]) < docs.IndexOf(to);
        docs.RemoveAll(d => d.Group == group);
        int pos = down ? docs.FindLastIndex(d => d.Group == to.Group) + 1 : docs.FindIndex(d => d.Group == to.Group);
        docs.InsertRange(pos, items);
        RefreshAll();
    }
}
