using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    bool compactQueue;

    static string[] ExpandFiles(string path, System.Threading.CancellationToken stop = default)
    {
        if (!Directory.Exists(path)) return new[] { path };
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
        return Directory.EnumerateFiles(path, "*", options)
            .TakeWhile(_ => !stop.IsCancellationRequested)
            .Where(f => !Path.GetFileName(f).StartsWith("~$", StringComparison.Ordinal))
            .OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    TextBox PageEntry(string text, string hint) => new()
    {
        Style = null, Text = text, ToolTip = hint, VerticalContentAlignment = Middle, Height = 28,
        Foreground = B("Ink"), CaretBrush = B("Ink"), FontSize = 13,
        Background = B("Control"), BorderBrush = B("Line"), Padding = new Thickness(5, 0, 4, 0)
    };

    string RangeHint(RangeVerdict v) => preferences.English ? v.Mark switch
    {
        RangeMark.Invalid => $"Enter page numbers from 1 to {v.Total}",
        RangeMark.Partial => $"{v.Valid} valid, {v.Ignored} ignored",
        RangeMark.Empty => $"All {v.Total} pages, e.g. 1-3,5",
        _ => $"{v.Valid}/{v.Total} selected  " + RangeVerdict.PageList(v.Pages, ",", 6)
    } : v.Mark switch
    {
        RangeMark.Invalid => $"没有有效页码，请输入 1 至 {v.Total} 之间的页码",
        RangeMark.Partial => $"有效 {v.Valid} 页，忽略 {v.Ignored} 页",
        RangeMark.Empty => $"全部 {v.Total} 页，示例 1-3,5",
        _ => $"已选 {v.Valid}/{v.Total} 页  " + RangeVerdict.PageList(v.Pages, ",", 6)
    };

    FrameworkElement QueuePages(Document doc, Button pages, Action updateRangeStatus)
    {
        var host = new Grid { Width = 155 };
        pages.HorizontalAlignment = HorizontalAlignment.Left;
        pages.Width = 59;
        pages.Padding = new Thickness(1);
        host.Children.Add(pages);
        if (doc.Excel)
        {
            var sheets = SheetButton(doc);
            sheets.Margin = new Thickness(61, 0, 4, 0);
            host.Children.Add(sheets);
            return host;
        }
        if (doc.Picture)
        {
            var fixedLabel = T("—", 12, "Sub");
            fixedLabel.Margin = new Thickness(60, 0, 0, 0);
            fixedLabel.TextAlignment = TextAlignment.Center;
            host.Children.Add(fixedLabel);
            return host;
        }
        var field = PageEntry(doc.InvalidRange ?? RangeString(doc), "留空全部，例如 1-3,5");
        field.Margin = new Thickness(61, 0, 4, 0);
        var placeholder = T("全部", 12, "Sub");
        placeholder.Margin = new Thickness(68, 0, 0, 0);
        placeholder.IsHitTestVisible = false;
        host.Children.Add(field);
        host.Children.Add(placeholder);
        var tip = new ToolTip { PlacementTarget = field, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            StaysOpen = true, IsHitTestVisible = false };
        void Feedback()
        {
            var verdict = RangeVerdict.Build(field.Text, doc.Count);
            placeholder.Visibility = field.Text.Length == 0 && !field.IsKeyboardFocused ? Visibility.Visible : Visibility.Hidden;
            field.BorderBrush = B(verdict.Mark is RangeMark.Invalid or RangeMark.Partial ? "Orange" : field.IsKeyboardFocused ? "Blue" : "Line");
            field.ToolTip = tip.Content = RangeHint(verdict);
            tip.IsOpen = field.IsKeyboardFocused && field.IsLoaded;
        }
        field.Unloaded += (_, _) => tip.IsOpen = false;
        field.GotKeyboardFocus += (_, _) => { field.SelectAll(); Feedback(); };
        field.LostKeyboardFocus += (_, _) => Feedback();
        field.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Pan.Focus(); e.Handled = true; } };
        bool recorded = false;
        field.LostKeyboardFocus += (_, _) => recorded = false;
        field.TextChanged += (_, _) =>
        {
            if (!recorded) Remember("页码范围");
            else ScheduleSave();
            recorded = true;
            Feedback();
            var verdict = RangeVerdict.Build(field.Text, doc.Count);
            doc.InvalidRange = verdict.Mark == RangeMark.Invalid ? field.Text : null;
            if (doc.InvalidRange != null && doc == current) UpdatePreviewName(doc);
            if (doc.InvalidRange == null)
            {
                doc.Skipped = verdict.Mark == RangeMark.Empty ? new() :
                    Enumerable.Range(0, doc.Count).Except(verdict.Pages.Select(p => p - 1)).ToHashSet();
                if (doc.Skipped.Contains(doc.Page)) doc.Page = verdict.Pages[0] - 1;
                if (current == doc) DrawPreview();
            }
            updateRangeStatus();
            Totals();
        };
        Feedback();
        return host;
    }

    bool CheckRanges(System.Collections.Generic.IEnumerable<Document> files)
    {
        var invalid = files.FirstOrDefault(d => d.Enabled && d.InvalidRange != null);
        if (invalid == null) return true;
        Message("请修改页码范围", invalid.Name + "  ·  " + invalid.InvalidRange + $"，有效范围为 1–{invalid.Count}。");
        DialogFooter.Children.Insert(0, ActionButton("修改页码", () =>
        {
            CloseDialog();
            if (!VisibleDocs().Contains(invalid)) Query.Clear();
            Select(invalid);
            int index = VisibleDocs().IndexOf(invalid);
            if (index >= 0) ((FrameworkElement)Rows.Children[index]).BringIntoView();
            ChoosePages();
        }));
        return false;
    }
}
