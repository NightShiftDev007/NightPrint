using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NightPrint;

public partial class Desk
{
    readonly Dictionary<Document, Button> sheetButtons = new();
    Action<int> chooseWorksheetFit;

    Button SheetButton(Document doc)
    {
        var names = doc.SheetDemo ? doc.Sheets?.Where((_, i) => !doc.Skipped.Contains(i)).ToArray() :
            doc.SelectedSheets ?? doc.Sheets;
        int count = names?.Length ?? doc.Selected;
        string label = doc.Sheets == null ? Local("工作表") :
            count == doc.Sheets.Length ? (preferences.English ? "All sheets" : "全部工作表") :
            count == 1 ? names[0] : (preferences.English ? $"{count} sheets" : $"已选 {count} 张");
        var text = T("", 12, "Blue");
        text.Text = label;
        text.MaxWidth = 64;
        var button = Btn(Line(text, I(" \uE70D", 10, "Blue")), () => ToggleSheets(doc));
        button.IsEnabled = doc.SheetDemo || names?.Length > 0;
        button.ToolTip = Local("选择工作表") + (names?.Length > 0 ? $"  {count}/{doc.Sheets.Length}\n" +
            string.Join("、", names.Take(12)) + (count > 12 ? "…" : "") : "");
        button.Padding = new Thickness(3, 2, 3, 2);
        button.Height = 28;
        button.BorderBrush = B(doc == current ? "Blue" : "Line");
        button.Background = B(doc == current ? "Surface" : "Control");
        sheetButtons[doc] = button;
        return button;
    }

    void ToggleSheets(Document doc)
    {
        if (busy) return;
        if (sheetButtons.TryGetValue(doc, out var prior) && pickerOwner == prior)
        {
            ClosePicker();
            return;
        }
        ClosePicker();
        if (focus) ToggleFocus();
        if (!VisibleDocs().Contains(doc)) Query.Clear();
        Select(doc);
        if (!sheetButtons.TryGetValue(doc, out var anchor)) return;
        LayoutRoot.UpdateLayout();
        anchor.BringIntoView();
        LayoutRoot.UpdateLayout();
        var arrow = (TextBlock)((StackPanel)anchor.Content).Children[1];
        arrow.Text = " \uE70E";
        onPickerClosed = () =>
        {
            chooseWorksheetFit = null;
            arrow.Text = " \uE70D";
            if ((draftOpen || applyingFit) && current == doc) DrawPreview();
        };
        var menu = WorksheetMenu(doc);
        PlacePicker(anchor, menu, true);
        double right = Queue.TranslatePoint(new Point(Queue.ActualWidth, 0), PickerLayer).X;
        Canvas.SetLeft(menu, Math.Max(8, Math.Min(Canvas.GetLeft(menu), right - menu.Width - 8)));
        menu.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    Border WorksheetMenu(Document doc)
    {
        var names = doc.Sheets ?? (doc.SheetDemo
            ? Enumerable.Range(1, doc.Count).Select(i => $"工作表 {i}").ToArray()
            : Array.Empty<string>());
        var panel = new DockPanel();
        var choices = new StackPanel();
        var checks = new List<CheckBox>();
        int fit = doc.Fit;
        var footer = new StackPanel { Margin = new Thickness(0, 6, 0, 2) };
        var count = T("", 12, "Sub");
        var apply = ActionButton("确定", Apply, null, true);
        chooseWorksheetFit = index =>
        {
            if (!apply.IsEnabled || index < 0 || index >= fitNames.Length) return;
            fit = index;
            Apply();
        };
        var cancel = Btn(T("取消", 13, "Sub"), ClosePicker);
        var buttons = new DockPanel { Margin = new Thickness(6, 0, 2, 0) };
        DockPanel.SetDock(apply, Dock.Right);
        DockPanel.SetDock(cancel, Dock.Right);
        buttons.Children.Add(apply);
        buttons.Children.Add(cancel);
        buttons.Children.Add(count);

        var all = new CheckBox { Content = T("全选", 13, "Ink", true), VerticalContentAlignment = Middle,
            Margin = new Thickness(6, 1, 6, 4), Height = 31 };
        void Update(bool preview = true)
        {
            int selected = checks.Count(x => x.IsChecked == true);
            all.IsChecked = selected == names.Length ? true : selected == 0 ? false : null;
            count.Text = names.Length == 0 ? "" : preferences.English ? $"{selected}/{names.Length}" : $"已选 {selected}/{names.Length}";
            apply.IsEnabled = selected > 0 || names.Length == 0;
            if (!preview) return;
            if (!apply.IsEnabled)
            {
                DrawPreview();
                FitCards.IsEnabled = false;
                draftOpen = true;
                count.Text = preferences.English ? "Select a sheet" : "至少选一张";
                return;
            }
            FitCards.IsEnabled = true;
            if (doc.SheetDemo) return;
            var included = selected == names.Length ? null : names.Where((_, i) => checks[i].IsChecked == true).ToArray();
            CompareFits(doc, included, fit, isDraft: true);
        }

        if (names.Length > 0)
        {
            all.Click += (_, _) =>
            {
                bool value = checks.Any(x => x.IsChecked != true);
                foreach (var check in checks) check.IsChecked = value;
                Update();
            };
            var head = new Border { BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = B("Line"), Child = all };
            DockPanel.SetDock(head, Dock.Top);
            panel.Children.Add(head);
            for (int i = 0; i < names.Length; i++)
            {
                var label = T("", 13);
                label.Text = names[i];
                label.MaxWidth = doc.SheetDemo ? 173 : 215;
                var option = new CheckBox
                {
                    Content = label, ToolTip = names[i], Height = 34, Margin = new Thickness(6, 0, 6, 0),
                    VerticalContentAlignment = Middle, Cursor = Cursors.Hand,
                    IsChecked = doc.SheetDemo ? !doc.Skipped.Contains(i) : doc.SelectedSheets?.Contains(names[i]) ?? true
                };
                option.Click += (_, _) => Update();
                checks.Add(option);
                choices.Children.Add(option);
            }
        }
        footer.Children.Add(buttons);
        var bottom = new Border { BorderBrush = B("Line"), BorderThickness = new Thickness(0, 1, 0, 0), Child = footer };
        DockPanel.SetDock(bottom, Dock.Bottom);
        panel.Children.Add(bottom);
        panel.Children.Add(new ScrollViewer { Content = choices, MaxHeight = 238, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Update(false);
        var menu = Box(panel, new Thickness(6), "Surface", 8);
        menu.Width = doc.SheetDemo ? 238 : 280;
        return menu;

        void Apply()
        {
            if (busy) return;
            var excluded = Enumerable.Range(0, names.Length).Where(i => checks[i].IsChecked != true).ToHashSet();
            if (names.Length > 0 && excluded.Count == names.Length) return;
            if (doc.SheetDemo)
            {
                Remember("选择工作表");
                doc.Fit = fit;
                doc.Skipped = excluded;
                doc.Enabled = true;
                if (excluded.Contains(doc.Page)) doc.Page = Enumerable.Range(0, doc.Count).First(i => !excluded.Contains(i));
                ClosePicker();
                RefreshAll();
                return;
            }
            var included = excluded.Count == 0 ? null : names.Where((_, i) => !excluded.Contains(i)).ToArray();
            if (fit == doc.Fit && (included ?? names).SequenceEqual(doc.SelectedSheets ?? names))
            {
                ClosePicker();
                return;
            }
            draftOpen = false;
            ClosePicker();
            ApplyWorkbookLayout(doc, included, fit, doc.ActiveLayout.Quick);
        }
    }
}
