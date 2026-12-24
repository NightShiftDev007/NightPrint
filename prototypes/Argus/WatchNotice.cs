using System;
using System.Collections.Generic;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    // No owner: the tray prompt must remain visible when the main window is hidden.
    sealed class WatchNotice : Window
    {
        internal sealed class Row(WatchedFile item)
        {
            public readonly WatchedFile File = item;
            public readonly CheckBox Include = new();
            public readonly List<CheckBox> Sheets = new();
            public Border Card;
            public WrapPanel SheetList;
            public TextBlock Count, PageLabel;
            public int? Pages;
            public int Revision;
            public bool Selected => Include.IsChecked != false && Include.IsEnabled;
        }

        readonly Desk desk;
        readonly CancellationTokenSource lifetime = new();
        readonly bool english;
        readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        readonly TaskCompletionSource<WatchPick[]> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly StackPanel files = new();
        readonly TextBlock title, status, hint, allLabel, printerLabel;
        internal readonly Button printerButton;
        readonly TextBlock printerArrow;
        readonly ScrollViewer list;
        internal StackPanel printerList;
        public string PrinterName { get; private set; }
        bool printerChosen;
        internal readonly List<Row> rows = new();
        internal readonly Button print, cancel, open, all;
        WatchPick[] approved;
        bool manual, loading, rendered;
        int seconds = 3;
        public Task<WatchPick[]> Decision => completion.Task;
        public bool OpenInQueue { get; private set; }
        public event Action<WatchPick[]> OrdinaryReady;
        bool Counting => !manual && !loading && PrinterName != null &&
            rows.Any(r => r.Selected && !r.File.NeedsSheets) && rows.All(r => !r.Selected || r.Pages > 0);
        string L(string zh, string en) => english ? en : zh;

        public WatchNotice(Desk desk, params WatchedFile[] items)
        {
            this.desk = desk;
            english = desk.preferences.English;
            Title = L("NightPrint · 监视文件夹","NightPrint · Watched folder");
            ShowActivated = false;
            ShowInTaskbar = false;
            Topmost = true;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Height;
            Width = Math.Min(420, SystemParameters.WorkArea.Width - 28);
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            FontFamily = desk.FontFamily;
            FontSize = 14;
            Resources[typeof(Button)] = desk.Resources[typeof(Button)];
            var body = new StackPanel();
            var top = new DockPanel();
            var close = desk.Tool("\uE711", "取消", Close);
            DockPanel.SetDock(close, Dock.Right);
            top.Children.Add(close);
            open = desk.Btn(Line(desk.I("\uE8A7", 13, "Blue"), desk.T(L("  在主窗口打开", "  Open in main window"), 13, "Blue")),
                () => Finish(true), L("带入全部文件，保留勾选和选表，不自动打印", "Open all files with your selections, without printing"));
            open.Padding = new Thickness(8, 4, 8, 4);
            DockPanel.SetDock(open, Dock.Right);
            top.Children.Add(open);
            title = desk.T("", 15, "Blue", true);
            title.Margin = new Thickness(8, 0, 0, 0);
            top.Children.Add(Line(desk.BrandMark(20), title));
            body.Children.Add(top);
            var device = new DockPanel();
            printerArrow = desk.I("\uE70D", 11, "Sub");
            DockPanel.SetDock(printerArrow, Dock.Right);
            device.Children.Add(printerArrow);
            device.Children.Add(desk.I("\uE749", 15, "Sub"));
            printerLabel = desk.T("", 13);
            printerLabel.Margin = new Thickness(8, 0, 6, 0);
            device.Children.Add(printerLabel);
            printerButton = desk.Btn(device, PickPrinter);
            printerButton.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            printerButton.Background = desk.B("Control");
            printerButton.BorderBrush = desk.B("Line");
            printerButton.Padding = new Thickness(10, 0, 10, 0);
            printerButton.Height = 31;
            printerButton.Margin = new Thickness(0, 3, 0, 5);
            body.Children.Add(printerButton);
            hint = desk.T("", 12, "Sub");
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new Thickness(0, 0, 0, 3);
            body.Children.Add(hint);
            list = new ScrollViewer
            {
                Content = files, MaxHeight = Math.Min(330, SystemParameters.WorkArea.Height * .55),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            body.Children.Add(list);

            var footer = new DockPanel { Margin = new Thickness(0, 7, 0, 0) };
            status = desk.T("", 13, "Sub");
            print = desk.ActionButton("", () => Finish(false), null, true);
            cancel = desk.ActionButton("取消", BackOrCancel);
            var actions = Line(cancel, print);
            DockPanel.SetDock(actions, Dock.Right);
            footer.Children.Add(actions);
            allLabel = desk.T("", 13, "Blue", true);
            all = desk.Btn(allLabel, () =>
            {
                Interact();
                bool check = rows.Any(r => r.Include.IsEnabled && r.Include.IsChecked != true);
                foreach (var row in rows.Where(r => r.Include.IsEnabled)) SelectFile(row, check);
                UpdateSelection();
            });
            all.Padding = new Thickness(0, 4, 12, 4);
            footer.Children.Add(all);
            footer.Children.Add(status);
            body.Children.Add(footer);
            Content = desk.Box(body, new Thickness(13, 5, 13, 11), "Surface", 12);
            WindowStartupLocation = WindowStartupLocation.Manual;
            SizeChanged += (_, _) =>
            {
                var area = SystemParameters.WorkArea;
                Left = area.Right - ActualWidth - 14;
                Top = Math.Max(area.Top, area.Bottom - ActualHeight - 14);
            };
            timer.Tick += (_, _) => Tick();
            ContentRendered += (_, _) => { rendered = true; StartCountdown(); };
            MouseEnter += (_, _) => { if (rendered) Interact(); };
            PreviewMouseDown += (_, _) => Interact();
            PreviewMouseWheel += (_, _) => Interact();
            PreviewTouchDown += (_, _) => Interact();
            PreviewKeyDown += (_, e) =>
            {
                Interact();
                if (e.Key == Key.Escape) { e.Handled = true; BackOrCancel(); }
            };
            Closed += (_, _) => { timer.Stop(); lifetime.Cancel(); lifetime.Dispose(); completion.TrySetResult(approved); };
            Append(items);
        }

        void RefreshPrinter()
        {
            if (!printerChosen)
            {
                var targets = rows.Select(r => r.File.Printer).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
                PrinterName = targets.Length == 1 && !string.IsNullOrWhiteSpace(targets[0]) ? targets[0] : null;
            }
            printerLabel.Text = PrinterName ?? L("选择本批打印机", "Choose a printer for this batch");
            printerButton.ToolTip = PrinterName ?? printerLabel.Text;
        }

        void BackOrCancel()
        {
            if (printerList == null) Close();
            else ShowFiles();
        }

        void ShowFiles()
        {
            printerList = null;
            printerArrow.Text = "\uE70D";
            list.Content = files;
            RefreshPrinter();
            UpdateSelection();
        }

        internal void ChoosePrinter(string name)
        {
            Interact();
            printerChosen = true;
            PrinterName = name;
            ShowFiles();
        }

        async void PickPrinter()
        {
            Interact();
            if (printerList != null) { ShowFiles(); return; }
            var menu = printerList = new StackPanel();
            printerArrow.Text = "\uE70E";
            menu.Children.Add(desk.T("正在读取打印机…", 13, "Sub"));
            list.Content = menu;
            list.ScrollToTop();
            UpdateSelection();
            string[] names;
            try
            {
                names = desk.reviewing ? desk.printers : await Task.Run(() =>
                    PrinterSettings.InstalledPrinters.Cast<string>().OrderBy(n => n).ToArray());
            }
            catch { names = Array.Empty<string>(); }
            if (printerList != menu || Decision.IsCompleted) return;
            menu.Children.Clear();
            if (names.Length == 0)
                menu.Children.Add(desk.T("未找到可用的 Windows 打印机", 13, "Sub"));
            foreach (string name in names.OrderByDescending(n => desk.Profile(n).Favorite))
            {
                bool selected = string.Equals(name, PrinterName, StringComparison.OrdinalIgnoreCase);
                var label = desk.T("", 13, selected ? "Blue" : "Ink", selected);
                label.Text = (selected ? "✓  " : "     ") + desk.Friendly(name);
                var entry = desk.Btn(label, () => ChoosePrinter(name), name);
                entry.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                if (selected) entry.Background = desk.B("Active");
                menu.Children.Add(entry);
            }
        }

        void StartCountdown()
        {
            if (rendered && Counting && IsVisible && !Decision.IsCompleted) timer.Start();
        }

        void Interact()
        {
            if (manual || Decision.IsCompleted) return;
            manual = true;
            timer.Stop();
            UpdateSelection();
        }

        public void Hold()
        {
            timer.Stop();
            loading = true;
            UpdateSelection();
        }

        public void Append(WatchedFile[] items)
        {
            // Never restart a countdown the user has stopped. A new untouched batch
            // gets three full seconds from the time the last file is ready.
            bool selectOrdinary = !manual;
            timer.Stop();
            seconds = 3;
            loading = true;
            foreach (var item in items)
            {
                var row = new Row(item);
                rows.Add(row);
                AddRow(row, selectOrdinary);
                RefreshPages(row);
            }
            loading = false;
            RefreshPrinter();
            UpdateSelection();
            StartCountdown();
        }

        public void RemoveRule(string id)
        {
            foreach (var row in rows.Where(r => r.File.Rule.Id == id).ToArray())
            {
                row.Revision++;
                rows.Remove(row);
                files.Children.Remove(row.Card);
            }
            RefreshPrinter();
            if (!Counting) timer.Stop();
            UpdateSelection();
        }

        void AddRow(Row row, bool selectOrdinary)
        {
            var item = row.File;
            var box = row.Include;
            box.IsEnabled = item.Error == null;
            box.IsChecked = selectOrdinary && box.IsEnabled && !item.NeedsSheets;
            box.VerticalContentAlignment = VerticalAlignment.Center;
            box.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            box.Padding = new Thickness(6, 0, 0, 0);
            box.ToolTip = item.Path + "\n" + L("监视规则  ", "Rule  ") + item.Rule.Display;
            var name = desk.T("", 14);
            name.Text = Path.GetFileName(item.Path);
            box.Content = name;
            var head = new DockPanel { Height = 31 };
            var content = new StackPanel();
            content.Children.Add(head);
            row.PageLabel = desk.T("", 13, "Sub");
            row.PageLabel.Margin = new Thickness(8, 0, 3, 0);
            row.PageLabel.MinWidth = 42;
            row.PageLabel.TextAlignment = TextAlignment.Right;
            DockPanel.SetDock(row.PageLabel, Dock.Right);
            head.Children.Add(row.PageLabel);
            if (item.Error != null)
            {
                var error = desk.T("", 12, "Orange");
                error.Text = item.Error;
                error.ToolTip = item.Error;
                error.Margin = new Thickness(26, 0, 0, 3);
                content.Children.Add(error);
            }
            else if (!item.NeedsSheets && item.Workbook?.Sheets?.Length == 1)
            {
                var sheet = desk.T("", 12, "Sub");
                sheet.Text = item.Workbook.Sheets[0];
                sheet.ToolTip = sheet.Text;
                sheet.MaxWidth = 125;
                sheet.Margin = new Thickness(8, 0, 4, 0);
                DockPanel.SetDock(sheet, Dock.Right);
                head.Children.Add(sheet);
            }

            if (item.NeedsSheets && box.IsEnabled)
            {
                row.SheetList = new WrapPanel { Margin = new Thickness(26, 0, 0, 4) };
                row.Count = desk.T("", 12, "Blue", true);
                var arrow = desk.I("\uE70E", 11, "Sub");
                arrow.Margin = new Thickness(7, 0, 0, 0);
                var toggle = desk.Btn(Line(row.Count, arrow), () =>
                {
                    bool open = row.SheetList.Visibility != Visibility.Visible;
                    row.SheetList.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                    arrow.Text = open ? "\uE70E" : "\uE70D";
                }, L("展开或收起工作表", "Expand or collapse sheets"));
                toggle.Padding = new Thickness(6, 4, 3, 4);
                DockPanel.SetDock(toggle, Dock.Right);
                head.Children.Add(toggle);
                foreach (var sheet in item.Workbook.Sheets)
                {
                    var label = desk.T("", 13);
                    label.Text = sheet;
                    label.MaxWidth = 138;
                    var check = new CheckBox
                    {
                        Content = label, ToolTip = sheet, Tag = sheet, MinHeight = 26, Padding = new Thickness(4, 0, 0, 0),
                        Margin = new Thickness(0, 0, 16, 0),
                        VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Stretch
                    };
                    check.Click += (_, _) => { Interact(); UpdateParent(row); RefreshPages(row); UpdateSelection(); };
                    row.Sheets.Add(check);
                    row.SheetList.Children.Add(check);
                }
                UpdateParent(row);
                content.Children.Add(row.SheetList);
            }
            head.Children.Add(box);
            box.Click += (_, _) =>
            {
                Interact();
                SelectFile(row, box.IsChecked == true);
                UpdateSelection();
            };
            row.Card = new Border { Child = content, Padding = new Thickness(4, 0, 4, 0),
                BorderBrush = desk.B("Line"), BorderThickness = new Thickness(0, 0, 0, 1) };
            files.Children.Add(row.Card);
        }

        void SelectFile(Row row, bool include)
        {
            row.Include.IsChecked = include;
            foreach (var sheet in row.Sheets) sheet.IsChecked = include;
            UpdateParent(row);
            if (row.Sheets.Count > 0) RefreshPages(row);
        }

        void UpdateParent(Row row)
        {
            if (row.Sheets.Count == 0) return;
            int n = row.Sheets.Count(b => b.IsChecked == true);
            row.Include.IsChecked = n == 0 ? false : n == row.Sheets.Count ? true : null;
            row.Count.Text = L($"{n}/{row.Sheets.Count} 表", $"{n}/{row.Sheets.Count} sheets");
        }

        string PageText(long count) => L($"{count} 页", count == 1 ? "1 page" : $"{count} pages");

        // Count the same layout we'll submit. A sheet can span many pages, and a
        // rapid series of clicks must never let an older conversion win.
        async void RefreshPages(Row row)
        {
            var item = row.File;
            var label = row.PageLabel;
            if (item.Error != null) { label.Text = "—"; return; }
            int revision = ++row.Revision;
            var stop = lifetime.Token;
            row.Pages = null;
            label.Text = L("计算中", "…");
            label.ToolTip = null;
            try
            {
                var doc = item.Prepared;
                var options = item.Options ?? new PrintOptions();
                if (doc == null)
                {
                    var entry = new Document(Path.GetFileName(item.Path), 0);
                    if (entry.Picture)
                    {
                        row.Pages = 1;
                        label.Text = PageText(1);
                        return;
                    }
                    // Don't block the toast while Office paginates a long document.
                    var slot = entry.Ext == ".pdf" ? Document.FastSlots : Document.OfficeSlot;
                    await slot.WaitAsync(stop);
                    try
                    {
                        doc = await Task.Run(() => Document.Prepare(item.Path,
                            desk.reviewing ? "minipdf" : "auto", worksheetFit: options.WorksheetFit), stop);
                    }
                    finally { slot.Release(); }
                    if (stop.IsCancellationRequested || revision != row.Revision) { doc.ReleasePreview(); return; }
                    item.Prepared = doc;
                }
                if (doc.Excel)
                {
                    var selected = row.Sheets.Where(b => b.IsChecked == true).Select(b => (string)b.Tag).ToArray();
                    string[] names = selected.Length == 0 ? null : selected;
                    if (doc.ActiveLayout == null || doc.Fit != options.WorksheetFit ||
                        !(doc.SelectedSheets ?? Array.Empty<string>()).SequenceEqual(selected))
                    {
                        if (row.Sheets.Count > 0 && !desk.reviewing) await Task.Delay(180, stop);
                        if (revision != row.Revision) return;
                        doc.TrimLayouts(names);
                        bool quick = doc.Ext == ".xlsx" && (desk.reviewing || !EngineDetector.HasCom || doc.ActiveLayout?.Quick == true);
                        Document.Layout layout;
                        try { layout = await doc.RequestLayout(names, options.WorksheetFit, quick); }
                        catch (IOException) when (!quick && doc.Ext == ".xlsx" && !stop.IsCancellationRequested && revision == row.Revision)
                        {
                            layout = await doc.RequestLayout(names, options.WorksheetFit, true);
                        }
                        if (stop.IsCancellationRequested || revision != row.Revision) return;
                        doc.ApplyLayout(layout);
                    }
                }
                if (doc.File != null && item.Stamp != default && item.Stamp != (doc.SourceLength, doc.SourceTicks))
                    throw new IOException(desk.Local("等待期间文件已改变，已停止打印。"));
                int pages = PageTotal(doc, options);
                row.Pages = pages;
                label.Text = PageText(pages);
                label.ToolTip = row.Sheets.Count != 0 && row.Selected
                    ? L("所选工作表的打印页数", "Pages in selected sheets") : L("按当前规则排版的页数", "Pages with current settings");
            }
            catch (Exception ex)
            {
                if (stop.IsCancellationRequested || revision != row.Revision) return;
                label.Text = L("读取失败", "Failed");
                label.ToolTip = ex.Message;
                row.Pages = 0;
            }
            finally
            {
                if (!loading && !stop.IsCancellationRequested && revision == row.Revision)
                {
                    UpdateSelection();
                    StartCountdown();
                }
            }
        }

        void UpdateSelection()
        {
            int n = rows.Count(r => r.Selected);
            bool pending = rows.Any(r => r.Selected && !r.Pages.HasValue);
            bool invalid = rows.Any(r => r.Selected && r.Pages == 0);
            long total = rows.Where(r => r.Selected).Sum(r => (long)r.Pages.GetValueOrDefault());
            string pages = pending ? L("计算中", "Counting…") : invalid ? L("请检查页数", "Check pages") : PageText(total);
            bool counting = Counting;
            bool partial = counting && n < rows.Count;
            title.Text = english ? $"NightPrint  ·  {rows.Count} new file(s)" : $"NightPrint  ·  发现 {rows.Count} 个新文件";
            hint.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
            bool picking = printerList != null;
            all.Visibility = !picking && (rows.Count > 1 || rows.Any(r => r.Sheets.Count > 0)) ? Visibility.Visible : Visibility.Collapsed;
            hint.Text = L("正在读取新文件…", "Reading new files…");
            allLabel.Text = rows.Any(r => r.Include.IsEnabled && r.Include.IsChecked != true) ? L("全选","All") : L("清空","Clear");
            all.IsEnabled = rows.Any(r => r.Include.IsEnabled);
            open.IsEnabled = !picking && !loading && rows.Count != 0;
            print.IsEnabled = !picking && !loading && !pending && !invalid && n > 0 && PrinterName != null;
            print.Visibility = picking ? Visibility.Collapsed : Visibility.Visible;
            ((TextBlock)((StackPanel)cancel.Content).Children[0]).Text = desk.Local(picking ? "返回" : "取消");
            ((TextBlock)((StackPanel)print.Content).Children[0]).Text = !counting || partial ? L("打印所选","Print selected") : L("立即打印","Print now");
            status.Text = picking ? L("为本批文件选择打印机", "Choose a printer for this batch") :
                loading ? "" : !counting ? L($"已选 {n}/{rows.Count} · {pages}", $"{n}/{rows.Count} · {pages}")
                : L($"{seconds} 秒后打印 · {pages}", $"In {seconds}s · {pages}");
        }

        internal void Tick()
        {
            if (!Counting || Decision.IsCompleted) return;
            if (--seconds > 0) { UpdateSelection(); return; }
            if (rows.All(r => !r.File.NeedsSheets && r.Selected)) { Finish(false); return; }

            // Only the plain-file part of an untouched mixed batch can time out.
            // Keep the same window and every outstanding sheet choice alive.
            timer.Stop();
            var ready = rows.Where(r => !r.File.NeedsSheets && r.Selected).ToArray();
            foreach (var row in ready)
            {
                files.Children.Remove(row.Card);
                rows.Remove(row);
            }
            UpdateSelection();
            OrdinaryReady?.Invoke(ready.Select(r => new WatchPick(r.File, Array.Empty<string>(), true, PrinterName, r.Pages)).ToArray());
        }

        void Finish(bool openInQueue)
        {
            if (Decision.IsCompleted || !(openInQueue ? open : print).IsEnabled) return;
            timer.Stop();
            OpenInQueue = openInQueue;
            approved = rows.Where(r => openInQueue || r.Selected).Select(r => new WatchPick(r.File,
                r.Sheets.Where(b => b.IsChecked == true).Select(b => (string)b.Tag).ToArray(), r.Selected, PrinterName, r.Pages)).ToArray();
            Close();
        }
    }
}
