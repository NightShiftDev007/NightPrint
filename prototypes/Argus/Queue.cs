using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace NightPrint;

public partial class Desk
{
    void Layout(Grid grid)
    {
        grid.ColumnDefinitions.Clear();
        foreach (int width in compactQueue ? new[] { 20, 28, 0, 155, 84, 54, 31, 31 } : new[] { 24, 30, 0, 155, 92, 66, 36, 36 })
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = width == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(width)
            });
    }

    static void Cell(Grid grid, FrameworkElement item, int col, bool left = false)
    {
        Grid.SetColumn(item, col);
        item.HorizontalAlignment = left ? HorizontalAlignment.Left : Center;
        item.VerticalAlignment = Middle;
        grid.Children.Add(item);
    }

    Button Tick(bool check, Action click, bool some = false)
    {
        var mark = new Border
        {
            Height = 16, Width = 16, CornerRadius = new CornerRadius(4),
            BorderBrush = B(check || some ? "Blue" : "Sub"), BorderThickness = new Thickness(1),
            Background = check || some ? B("Blue") : Brushes.Transparent,
            Child = check || some ? I(check ? "\uE73E" : "\uE738", 11, light ? "#FFFFFF" : "#102D40") : null
        };
        if (mark.Child != null) ((TextBlock)mark.Child).HorizontalAlignment = Center;
        var b = Btn(mark, click, check ? "取消勾选" : "勾选");
        b.Padding = new Thickness(6);
        return b;
    }

    FrameworkElement TypeIcon(Document doc)
    {
        var (ink, letter) = doc.Ext switch
        {
            ".pdf" => ("#E64C56", "PDF"),
            ".xls" or ".xlsx" or ".csv" or ".ods" => ("#119668", "X"),
            ".docx" or ".doc" or ".odt" or ".rtf" => ("#327CE9", "W"),
            ".pptx" or ".ppt" or ".odp" => ("#E76833", "P"),
            ".txt" => ("#64748B", "T"),
            _ => ("#9063E7", "IMG")
        };
        var canvas = new Canvas { Width = 28, Height = 30, Margin = new Thickness(3, 0, 10, 0) };
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M7,1 H20 L27,8 V27 Q27,29 25,29 H7 Q5,29 5,27 V3 Q5,1 7,1Z"),
            Fill = new LinearGradientBrush(((SolidColorBrush)B(ink)).Color, Colors.White, 235) { Opacity = .9 }
        };
        canvas.Children.Add(path);
        canvas.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M19,1 L27,9 H19Z"), Fill = Paint("#99FFFFFF") });
        var tag = new Border
        {
            Background = B(ink), CornerRadius = new CornerRadius(3), Width = letter.Length > 1 ? 24 : 19, Height = 18,
            Child = T(letter, letter.Length > 1 ? 9 : 12, "#FFFFFF", true)
        };
        ((TextBlock)tag.Child).HorizontalAlignment = Center;
        Canvas.SetTop(tag, 9);
        canvas.Children.Add(tag);
        return canvas;
    }

    List<Document> VisibleDocs() => docs.Where(d => d.Name.Contains(Query.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

    readonly Dictionary<Document, TextBlock> statusLabels = new();
    void SetRowState(Document doc)
    {
        if (!statusLabels.TryGetValue(doc, out var label)) return;
        label.Text = doc.State;
        label.Foreground = B(doc.State == "失败" ? "Orange" : doc.State == "已提交" ? "Green" : "Blue");
        label.ToolTip = doc.Error;
    }

    // Pending rows are selected in the UI, but have no printable pages yet.
    bool CheckedInQueue(Document d) => d.Included || (importing && d.Enabled && d.Count == 0 && d.State != "失败");

    void DrawRows()
    {
        rowViews.Clear();
        marked.IntersectWith(docs);
        DrawQueueTools();
        statusLabels.Clear();
        sheetButtons.Clear();
        var visible = VisibleDocs();
        bool filtered = visible.Count != docs.Count;
        FileCount.Text = filtered ? $"{visible.Count} / {docs.Count}" : visible.Count.ToString();
        if (!busy && section == Section.Print && (current == null || !visible.Contains(current)))
        {
            current = visible.FirstOrDefault();
            zoom = 0;
        }
        FilterInfo.Children.Clear();
        if (filtered && section == Section.Print)
        {
            var hidden = docs.Except(visible).Where(d => d.Included).ToArray();
            if (hidden.Length > 0)
            {
                FilterInfo.Children.Add(T(preferences.English ? $"{hidden.Length} selected outside results" :
                    $"另有 {hidden.Length} 个已勾选", 12, "Orange"));
                var exclude = Btn(T("取消隐藏项勾选", 12, "Blue"), () =>
                {
                    Remember("取消隐藏项勾选");
                    foreach (var doc in hidden) doc.Enabled = false;
                    RefreshAll();
                }, "保留搜索结果中的勾选，其他文件不参与打印");
                exclude.IsEnabled = !busy;
                FilterInfo.Children.Add(exclude);
            }
        }
        UpdateQueueActions();
        Rows.Children.Clear();
        Columns.Children.Clear();
        Layout(Columns);
        bool all = visible.Count > 0 && visible.All(CheckedInQueue);
        var toggleAll = Tick(all, () =>
        {
            Remember("批量勾选");
            foreach (var doc in visible)
            {
                doc.Enabled = !all;
                if (!all && doc.Selected == 0) doc.Skipped.Clear();
            }
            RefreshAll();
        }, !all && visible.Any(CheckedInQueue));
        toggleAll.IsEnabled = visible.Count > 0;
        toggleAll.ToolTip = Local(filtered ? "仅勾选或取消勾选搜索结果" : "全选或取消全选");
        Cell(Columns, toggleAll, 1);
        Cell(Columns, T(" 文件名称", 13, "Sub"), 2, true);
        var labels = Line();
        foreach (var (title, width) in new[] { ("页数", 59), ("页码范围", 96) })
        {
            var label = T(title, 13, "Sub");
            label.Width = width;
            label.TextAlignment = TextAlignment.Center;
            labels.Children.Add(label);
        }
        Cell(Columns, labels, 3);
        Cell(Columns, T("份数", 13, "Sub"), 4);
        Cell(Columns, T("状态", 13, "Sub"), 5);
        string previous = null;
        foreach (var d in visible)
        {
            var row = QueueRow(d);
            rowViews[d] = row;
            if (!importing && d.Group != null && d.Group != previous) AddGroupHeader(row, d);
            previous = d.Group;
            Rows.Children.Add(row);
        }
        if (docs.Count > 0 && visible.Count == 0 && !importing)
        {
            int included = docs.Count(d => d.Included);
            string noMatches = included == 0 ? Local("未找到匹配的文件") : preferences.English ?
                $"No results · {included} still selected" : $"无匹配文件，队列仍勾选了 {included} 个文件";
            var reset = Btn(Line(T(noMatches, 13, included > 0 ? "Orange" : "Sub"), T("  " + Local("清除搜索"), 13, "Blue")), Query.Clear);
            reset.Margin = new Thickness(0, 8, 0, 0);
            reset.HorizontalAlignment = Center;
            Rows.Children.Add(reset);
        }
    }

    Border QueueRow(Document d, Border existing = null)
    {
        var grid = new Grid { Height = 51 };
        Layout(grid);
        var row = existing ?? new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = B("Line"), AllowDrop = true
        };
        row.Background = RowBrush(d);
        row.Child = grid;
        row.ToolTip = null;
        row.Cursor = Cursors.Hand;
        if (importing && d.Count == 0)
        {
            row.Cursor = Cursors.Arrow;
            row.ToolTip = d.File;
            var check = Tick(CheckedInQueue(d), () => { });
            check.IsEnabled = false;
            Cell(grid, check, 1);
            var pending = new DockPanel { VerticalAlignment = Middle };
            pending.Children.Add(TypeIcon(d));
            var name = T("", 14);
            name.Text = d.Name;
            pending.Children.Add(name);
            Grid.SetColumn(pending, 2);
            grid.Children.Add(pending);
            var empty = T("—", 13, "Sub");
            empty.Width = 59;
            empty.TextAlignment = TextAlignment.Center;
            Cell(grid, empty, 3, true);
            Cell(grid, T("1", 13, "Sub"), 4);
            var state = T(d.State, 12, d.State == "失败" ? "Orange" : d.State == "等待" ? "Sub" : "Blue");
            statusLabels[d] = state;
            Cell(grid, state, 5);
            return row;
        }
        var grip = I("\uE700", 12, "Sub");
        grip.Opacity = .62;
        grip.Margin = new Thickness(7, 0, 0, 0);
        grip.Cursor = Cursors.SizeAll;
        grip.ToolTip = "拖动调整打印顺序";
        Cell(grid, grip, 0);
        if (d == current)
            grid.Children.Add(new Border { Width = 3, Height = 29, CornerRadius = new CornerRadius(2), Background = B("Blue"), HorizontalAlignment = HorizontalAlignment.Left });
        Cell(grid, Tick(d.Included, () =>
        {
            Remember("文件勾选");
            d.Enabled = !d.Included;
            if (d.Selected == 0) d.Skipped.Clear();
            RefreshAll();
        }), 1);

        var file = new DockPanel { ToolTip = d.File ?? d.Name, VerticalAlignment = Middle };
        AttachSelection(file, d);
        file.Children.Add(TypeIcon(d));
        if (d.MatchedRule != null)
        {
            var badge = I("\uE945", 14, "Blue");
            badge.ToolTip = Local("匹配规则") + "  " + d.MatchedRule;
            badge.Margin = new Thickness(3);
            DockPanel.SetDock(badge, Dock.Right);
            file.Children.Add(badge);
        }
        var filename = T(d.Name, 14, d.Included ? "Ink" : "Sub", d == current);
        filename.TextWrapping = TextWrapping.NoWrap;
        file.Children.Add(filename);
        Grid.SetColumn(file, 2);
        grid.Children.Add(file);
        var pages = Btn(T("", 14),
            () => { Select(d); ChoosePages(); }, d.SheetDemo ? "选择工作表" : "选择页面");
        var status = new Grid();
        status.Children.Add(RowStatus(d));
        void UpdateRangeStatus()
        {
            bool invalid = d.InvalidRange != null;
            var label = (TextBlock)pages.Content;
            label.Text = invalid ? $"0/{d.Count}" : d.Selected == d.Count ? $"{d.Count}" : $"{d.Selected}/{d.Count}";
            label.Foreground = B(invalid ? "Orange" : d.Skipped.Count == 0 ? "Ink" : "Blue");
            bool warn = invalid && d.Enabled && !printing;
            if (warn && status.Children.Count == 1)
            {
                var fix = Btn(T(preferences.English ? "Invalid" : "页码错误", 12, "Orange"), () => { Select(d); ChoosePages(); }, "修改页码");
                fix.Padding = new Thickness(0, 5, 0, 5);
                status.Children.Add(fix);
            }
            status.Children[0].Visibility = warn ? Visibility.Collapsed : Visibility.Visible;
            if (status.Children.Count > 1) status.Children[1].Visibility = warn ? Visibility.Visible : Visibility.Collapsed;
        }
        UpdateRangeStatus();
        Cell(grid, QueuePages(d, pages, UpdateRangeStatus), 3);
        var count = new TextBox
        {
            Style = null, Text = d.Copies.ToString(), MaxLength = 2, Width = 27, Height = 24,
            TextAlignment = TextAlignment.Center, VerticalContentAlignment = Middle, Foreground = B("Ink"),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
            CaretBrush = B("Ink"), ToolTip = "直接输入份数（1–99）"
        };
        var minus = Tool("\uE738", "减少份数", () => Change(-1), "Ink", 13);
        var plus = Tool("\uE710", "增加份数", () => Change(1), "Ink", 13);
        minus.Height = minus.Width = plus.Height = plus.Width = 25;
        bool editingCopies = false;
        void Change(int delta)
        {
            count.Text = Math.Clamp(d.Copies + delta, 1, 99).ToString();
        }
        count.TextChanged += (_, _) =>
        {
            if (!int.TryParse(count.Text, out int value) || value is < 1 or > 99) return;
            if (value != d.Copies)
            {
                if (!editingCopies) Remember("份数"); else ScheduleSave();
                editingCopies = count.IsKeyboardFocused;
            }
            d.Copies = value;
            minus.IsEnabled = d.Copies > 1;
            plus.IsEnabled = d.Copies < 99;
            Totals();
        };
        count.GotKeyboardFocus += (_, _) => count.SelectAll();
        count.LostKeyboardFocus += (_, _) => { editingCopies = false; count.Text = d.Copies.ToString(); };
        count.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { Pan.Focus(); e.Handled = true; }
        };
        minus.IsEnabled = d.Copies > 1;
        plus.IsEnabled = d.Copies < 99;
        Cell(grid, new Border
        {
            Child = Line(minus, count, plus), Background = B("Control"), BorderBrush = B("Line"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6)
        }, 4);
        Cell(grid, status, 5);
        var remove = Tool("\uE74D", "从队列移除，不删除本机文件", () => RemoveWithUndo(d), "Sub", 15);
        remove.MouseEnter += (_, _) => ((TextBlock)remove.Content).Foreground = B(light ? "#C52D37" : "#FF7C85");
        remove.MouseLeave += (_, _) => ((TextBlock)remove.Content).Foreground = B("Sub");
        var edit = Tool("\uE70F", Local("文件参数") + "\n" + Effective(d).Summary(), () => EditFile(d), d.Overrides == null ? "Sub" : "Blue", 14);
        if (d.Overrides != null) edit.Background = B("Active");
        Cell(grid, edit, 6);
        Cell(grid, remove, 7);

        row.MouseEnter += (_, _) => { if (d != current && !marked.Contains(d)) row.Background = B("Hover"); };
        row.MouseLeave += (_, _) => { row.Background = RowBrush(d); dragStart = null; };
        row.MouseLeftButtonDown += (_, e) =>
        {
            if (importing) { Select(d); return; }
            if (e.ClickCount == 2)
            {
                dragStart = null;
                Select(d);
                ToggleFocus();
                if (live && d.IsPagePreview) InspectLayout(d, showPanel: false);
                e.Handled = true;
            }
            else dragStart = e.GetPosition(row);
        };
        row.MouseLeftButtonUp += (_, _) => { if (dragStart != null) Select(d); dragStart = null; };
        row.MouseMove += (_, e) =>
        {
            if (dragStart is not Point start || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(row) - start).Length < 5) return;
            dragStart = null;
            DragDrop.DoDragDrop(row, new DataObject("PrintPile.Row", d), DragDropEffects.Move);
        };
        row.DragOver += (_, e) => { if (e.Data.GetDataPresent("PrintPile.Row")) row.BorderBrush = B("Blue"); };
        row.DragLeave += (_, _) => row.BorderBrush = B("Line");
        row.Drop += (_, e) =>
        {
            row.BorderBrush = B("Line");
            if (busy) return;
            if (e.Data.GetDataPresent("PrintPile.Group") && e.Data.GetData("PrintPile.Group") is string group) { MoveGroup(group, d); e.Handled = true; return; }
            if (e.Data.GetData("PrintPile.Row") is not Document moving || !docs.Contains(moving)) return;
            e.Handled = true;
            Move(moving, docs.IndexOf(d));
        };
        if (importing)
        {
            foreach (UIElement cell in grid.Children) cell.IsHitTestVisible = false;
            grid.IsEnabled = false;
        }
        return row;
    }

    FrameworkElement RowStatus(Document d)
    {
        if (printing)
        {
            var label = T(d.State ?? (d.Included ? "就绪" : "跳过"), 13, "Sub");
            statusLabels[d] = label;
            return label;
        }
        if (live && d.State is "失败" or "未发送")
            return Btn(T(d.State == "失败" ? "重试" : "继续", 13, d.State == "失败" ? "Orange" : "Blue"),
                () => Retry(new[] { d }), d.Error ?? d.State);
        if (d.Included && SourceWarning(d))
            return Btn(T(d.Scan?.BeyondPageCount > 0 ? "超界" : "表格过宽", 13, "Orange"),
                () => { Select(d); InspectLayout(d); }, (d.State ?? "就绪") + " · " + LayoutSummary(d));
        string tint = !d.Included ? "Sub" : d.Placeholder || d.State == "失败" ? "Orange" : "Green";
        var dot = new Border { Background = B(tint), Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 6, 0) };
        return Line(dot, T(!d.Included ? "跳过" : d.Placeholder ? "示意" : d.State ?? "就绪", 13, tint));
    }

    Point? dragStart;
    void Move(Document d, int position)
    {
        Remember("移动文件");
        if (position >= 0 && position < docs.Count) d.Group = docs[position].Group;
        docs.Remove(d);
        docs.Insert(Math.Clamp(position, 0, docs.Count), d);
        RefreshAll();
    }

    void Select(Document d)
    {
        if (importing) pickedDuringImport = true;
        if (current == d) return;
        current = d;
        zoom = 0;
        DrawRows();
        DrawPreview();
    }

    readonly System.Windows.Threading.DispatcherTimer undoTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    void ForgetRemoval()
    {
        undoTimer.Stop();
        UndoNotice.Child = null;
        UndoNotice.Visibility = Visibility.Collapsed;
    }

    void UndoRemoval() => Travel(false);

    void RemoveWithUndo(Document d) => RemoveBatch(new[] { d });

    void RemoveBatch(IEnumerable<Document> selection, bool clearSearch = false)
    {
        if (busy) return;
        var set = selection.ToHashSet();
        var batch = docs.Select((doc, index) => (Doc: doc, Index: index)).Where(x => set.Contains(x.Doc)).ToList();
        if (batch.Count == 0) return;
        Remember("移除文件");
        marked.Clear();
        int next = docs.IndexOf(current);
        docs.RemoveAll(set.Contains);
        if (set.Contains(current))
            current = docs.Count > 0 ? docs[Math.Clamp(next, 0, docs.Count - 1)] : null;
        if (clearSearch || docs.Count == 0) Query.Clear();
        if (focus) ToggleFocus();
        RefreshAll();
        var description = batch.Count == 1 ? batch[0].Doc.Name :
            preferences.English ? $"{batch.Count} files" : $"{batch.Count} 个文件";
        var label = T((preferences.English ? "Removed  " : "已移除  ") + description, 13);
        label.ToolTip = description;
        var notice = new DockPanel();
        var undo = Btn(T(Local("撤销") + "  Ctrl+Z", 13, "Blue", true), UndoRemoval);
        DockPanel.SetDock(undo, Dock.Right);
        notice.Children.Add(undo);
        notice.Children.Add(label);
        UndoNotice.Child = notice;
        UndoNotice.Visibility = Visibility.Visible;
        undoTimer.Start();
    }

    void Remove(Document d)
    {
        int position = docs.IndexOf(d);

        docs.Remove(d);
        d.ReleasePreview();
        if (current == d) current = docs.Count == 0 ? null : docs[Math.Min(position, docs.Count - 1)];
        RefreshAll();
    }

    void Restore()
    {
        if (live) return;
        ForgetRemoval();

        Remember("载入示例");
        docs.Clear();
        docs.AddRange(Document.Samples());
        current = docs[0];
        Query.Clear();
        zoom = 0;
        RefreshAll();
    }

    void AddFiles()
    {
        var picker = new OpenFileDialog
        {
            Multiselect = true, Title = "批量添加文件（可按 Ctrl 或 Shift 多选）",
            Filter = "支持的文件|*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.xlsx;*.xls;*.docx;*.doc;*.ppt;*.pptx;*.txt;*.rtf;*.odt;*.ods;*.odp;*.csv;*.gif;*.tif;*.tiff;*.jpe;*.jfif;*.webp;*.emf;*.wmf"
        };
        if (picker.ShowDialog(this) == true) Import(picker.FileNames);
    }

    void AddFolder()
    {
        var picker = new OpenFolderDialog { Multiselect = true, Title = "批量添加文件夹（含子文件夹）" };
        if (picker.ShowDialog(this) == true) Import(picker.FolderNames);
    }

}
