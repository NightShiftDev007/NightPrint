using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace NightPrint;

public partial class Desk : Window
{

    Document current;
    int theme, printer, paper;
    bool light, duplex = true, color = true, wide, focus;
    double zoom;
    readonly string[] printers = { "HP Color LaserJet Pro", "Canon iR-ADV C3530", "Microsoft Print to PDF" };
    readonly string[] sizes = { "A4", "A3", "A5", "Letter", "B5", "Legal" };
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(68) };
    static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    static readonly Thickness Pad = new(8, 0, 8, 0);
    const HorizontalAlignment Center = HorizontalAlignment.Center;
    const VerticalAlignment Middle = VerticalAlignment.Center;

    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length==1 && args[0]=="--mcp") { ServeMcp(); return; }
        if (args.Length>=2 && args[0]=="--admin-restart" && int.TryParse(args[1],out var oldPid))
        {
            try { using var parent=System.Diagnostics.Process.GetProcessById(oldPid); parent.WaitForExit(10000); }
            catch (ArgumentException) { }
            args=args.Skip(2).ToArray();
        }
        if (args.Length == 1 && args[0] is "--register-menu" or "--unregister-menu" or "--uninstall-integration")
        {
            try
            {
                RegisterMenu(args[0] == "--register-menu");
                if (args[0] == "--uninstall-integration") { ReleasePrintVerbs(); RemoveOwnStartup(); }
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); Environment.ExitCode = 1; }
            return;
        }
        var incoming = args.FirstOrDefault() == "--enqueue" ? args.Skip(1).ToArray() : Array.Empty<string>();
        BatchPrintCN.AppPaths.Init();
        BatchPrintCN.EngineDetector.Detect();
        var app = new Application();
        app.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
        app.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary { Theme = Wpf.Ui.Appearance.ApplicationTheme.Dark });
        bool review = args.Length == 2 && args[0] == "--review";
        if (!review)
        {
            string path = BatchPrintCN.SingleInstance.CurrentExePath;
            if (!BatchPrintCN.SingleInstance.TryAcquire(path))
            {
                if (incoming.Length > 0 && !ForwardFiles(incoming))
                    MessageBox.Show("未能连接到正在运行的 NightPrint。请将文件拖到队列。","NightPrint");
                BatchPrintCN.SingleInstance.NotifyExisting(path);
                return;
            }
            BatchPrintCN.SettingsService.Load();
        }
        app.Resources.MergedDictionaries.Add(SharedResource("Styles.xaml"));
        var window = new Desk(review);
        window.startPage = args.FirstOrDefault();
        bool trayStartup = window.startPage == "--startup" && window.preferences.SetupDone && window.preferences.StartInTray;
        if (window.startPage == "--startup")
        {
            // The display driver may still be initializing at sign-in. Limit the
            // software fallback to this window, leaving normal launches unchanged.
            window.SourceInitialized += (_, _) =>
            {
                if (PresentationSource.FromVisual(window) is System.Windows.Interop.HwndSource source)
                    source.CompositionTarget.RenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            };
        }
        if (!review)
        {
            BatchPrintCN.SingleInstance.Watch(() => window.Dispatcher.InvokeAsync(window.RestoreDesktop));
            window.receiveDelay.Tick += window.DrainPaths;
            _ = window.ListenForFiles();
            void InitializeDesktop(object sender, EventArgs e)
            {
                window.ShowDesktopTray();
                window.EnqueuePaths(incoming);
                if (!window.preferences.SetupDone) window.ShowSetup();
                else window.StartDesktop();
                if (trayStartup && (!window.started || !BatchPrintCN.TrayIcon.IsVisible))
                    window.Show();
            }
            // Never hide a newly created HWND in Loaded before its first frame.
            // Keep services alive without showing a window until a restore request.
            if (trayStartup) app.Startup += InitializeDesktop;
            else window.Loaded += InitializeDesktop;
            window.Closed += (_, _) => { window.pipeStop.Cancel(); window.receiveDelay.Stop(); };
        }
        if (args.Length == 2 && args[0] == "--review")
        {
            window.Review(args[1]);
            return;
        }
        try { if (trayStartup) app.Run(); else app.Run(window); }
        finally { BatchPrintCN.SingleInstance.Release(); }
    }

    public Desk(bool review = false)
    {
        InitializeComponent();
        live=!review;
        if (review) demoQueue.AddRange(Document.Samples());
        LoadPreferences(review);
        SetUpPickers();

        undoTimer.Tick += (_, _) => ForgetRemoval();
        clock.Tick += (s, e) => onTick?.Invoke(s, e);
        Closing += HandleClose;
        Closed += (_, _) => StopServices();
        Closed += (_, _) => { ForgetRemoval(); ReleaseQueues(); };
        current = docs.FirstOrDefault();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 32);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 30);
        StateChanged += (_, _) =>
        {
            Frame.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            Header();
        };
        SizeChanged += (_, _) => Responsive();
        Frame.SizeChanged += (_, _) =>
        {
            bool compact = Frame.ActualWidth < 1110;
            if (smallNavigation == compact) return;
            smallNavigation = compact;
            Header();
        };
        SearchHost.SizeChanged += (_, _) => UpdateSearchBox();
        ClearQuery.Click += (_, _) => { Query.Clear(); Query.Focus(); };
        QueueSpace.SizeChanged += (_, _) =>
        {
            // Bound the scrolling list, leaving the rest of the dock (at least one drop target) free.
            ListScroll.MaxHeight = Math.Max(0, QueueSpace.ActualHeight - DropZone.MinHeight - DropZone.Margin.Top - DropZone.Margin.Bottom);
            bool compact = QueueSpace.ActualWidth < 714;
            if (compactQueue == compact || focus) return;
            compactQueue = compact;
            if (chooseWorksheetFit != null) ClosePicker();
            DrawRows();
        };
        ListScroll.ScrollChanged += (_, e) =>
        {
            if (e.VerticalChange != 0 && pickerOwner != null && sheetButtons.ContainsValue(pickerOwner)) ClosePicker();
            double inset = ListScroll.ScrollableHeight > 0 ? 10 : 0;
            Rows.Margin = new Thickness(0, 0, inset, 0);
            Columns.Margin = new Thickness(0, 0, inset + Math.Max(0, ListScroll.ActualWidth - ListScroll.ViewportWidth), 0);
        };
        DropZone.SizeChanged += (_, _) => UpdateDropZone();
        Viewport.SizeChanged += (_, _) => Fit();
        Query.TextChanged += (_, _) =>
        {
            UpdateSearchBox();
            if (switching) return;
            if (section == Section.Settings) settingsOffset = 0;
            if (section == Section.History) historyPage = 0;
            if (section != Section.Print) { DrawSection(); return; }
            marked.Clear();
            ListScroll.ScrollToTop();
            var previous = current;
            DrawRows();
            if (focus && !busy) ToggleFocus();
            else if (current != previous) DrawPreview();
        };
        Query.GotKeyboardFocus += (_, _) => UpdateSearchBox();
        Query.LostKeyboardFocus += (_, _) => UpdateSearchBox();
        DropZone.Click += (_, _) => { if (!busy) AddFiles(); };
        DropZone.DragOver += (_, e) =>
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop) || busy) return;
            e.Effects = DragDropEffects.Copy;
            DropZone.Background = B("Active");
            DropOutline.Stroke = B("Blue");
            e.Handled = true;
        };
        DropZone.DragLeave += (_, _) => UpdateDropZone();
        Queue.Drop += (_, e) =>
        {
            UpdateDropZone();
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) Import(files);
        };
        Shade.MouseLeftButtonDown += (_, e) => { if (wizard==null && e.OriginalSource == Shade) CloseDialog(); };
        PreviewKeyDown += Shortcuts;
        SetUpPreviewMouse();
        Activated += (_, _) => { if (!busy && theme == 2 && light != SystemLight()) ApplyTheme(); };
        ApplyTheme();
    }

    void Shortcuts(object sender, KeyEventArgs e)
    {
        if (busy) return;
        if (picker != null)
        {
            if (e.Key == Key.Escape)
            {
                var owner = pickerOwner;
                ClosePicker();
                owner.Focus();
                e.Handled = true;
            }
            return;
        }
        if (Shade.IsVisible)
        {
            if (wizard!=null && e.Key==Key.Escape) { e.Handled=true;return; }
            if (Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true }) return;
            if (e.Key == Key.Escape) { CloseDialog(); e.Handled = true; }
            return;
        }
        // Let native dropdowns handle Esc before cancelling the whole editor.
        if (e.Key == Key.Escape && Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true }) return;
        if (e.Key==Key.F1) { ShortcutGuide(); e.Handled=true; return; }
        if (section == Section.Print && Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.P)
        {
            if (docs.Any(d => d.Included) || pageDraftChanged) PrintDialog();
            e.Handled = true;
            return;
        }
        if (section == Section.Print && Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S)
        { SaveTask(); e.Handled = true; return; }
        if (Keyboard.FocusedElement is TextBox input && input != Query && section == Section.Print)
        {
            if (e.Key == Key.Escape) { Pan.Focus(); e.Handled = true; }
            return;
        }
        if (e.Key == Key.Escape)
        {
            if (section == Section.Print && marked.Count > 0) { MarkFiles(Array.Empty<Document>()); e.Handled = true; return; }
            if (section == Section.Studio) { Navigate(Section.Tools); return; }
            if (section == Section.Tools && Query.Text.Length == 0) { Navigate(Section.Print); return; }
            if (section is Section.Advanced or Section.File or Section.About) { BackFromTool(); return; }
            if (section == Section.Watch && editingRule != null) { editingRule = null; DrawSection(); return; }
            if (section == Section.Settings && Query.Text.Length == 0) { Navigate(returnSection); return; }
            if (Thumbnails.Visibility == Visibility.Visible && section == Section.Print) { HidePages(); return; }
            if (focus && section == Section.Print) ToggleFocus();
            else { Query.Clear(); if (section == Section.Print) Pan.Focus(); else Keyboard.ClearFocus(); }
        }
        if (section != Section.Print)
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && SearchHost.IsVisible) { Query.Focus(); Query.SelectAll(); e.Handled = true; }
            return;
        }
        if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase && !Query.IsKeyboardFocused) return;
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (e.Key == Key.V && !Query.IsKeyboardFocused && Clipboard.ContainsFileDropList())
            {
                Import(Clipboard.GetFileDropList().Cast<string>().ToArray());
                e.Handled = true;
                return;
            }
            if (!Query.IsKeyboardFocused && current != null)
            {
                if (e.Key is Key.D0 or Key.NumPad0) { SetZoom(0); e.Handled = true; }
                if (e.Key is Key.D1 or Key.NumPad1) { SetZoom(100); e.Handled = true; }
            }
            if (e.Key == Key.F) { Query.Focus(); Query.SelectAll(); e.Handled = true; }
            if (e.Key == Key.O) AddFiles();
        }
        if (Query.IsKeyboardFocused) return;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.Z or Key.Y or Key.A)
        {
            e.Handled = true;
            if (e.Key == Key.A) MarkFiles(VisibleDocs());
            else Travel(e.Key == Key.Y);
            return;
        }
        if (current == null || Thumbnails.Visibility == Visibility.Visible) return;
        if (e.Key == Key.Delete && VisibleDocs().Contains(current)) RemoveBatch(marked.Count == 0 ? new[] { current } : marked);
        if (e.Key == Key.PageDown) PageBy(1);
        if (e.Key == Key.PageUp) PageBy(-1);
    }

    void Responsive()
    {
        Stats.Height = ActualHeight < 760 ? 68 : 86;
        UpdateDropZone();
        if (!focus)
        {
            LeftColumn.MinWidth = 570;
            Body.ColumnDefinitions[2].MinWidth = 368;
        }
        DrawFooter();
    }

    static bool SystemLight() => (int?)Registry.GetValue(
        @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
        "AppsUseLightTheme", 1) != 0;

    void ApplyTheme()
    {
        var palette = theme > 2 ? BatchPrintCN.ThemeService.Builtin[theme - 1] : null;
        light = palette != null ? !palette.IsDark : theme == 1 || (theme == 2 && SystemLight());
        ((Wpf.Ui.Markup.ThemesDictionary)Application.Current.Resources.MergedDictionaries[1]).Theme =
            light ? Wpf.Ui.Appearance.ApplicationTheme.Light : Wpf.Ui.Appearance.ApplicationTheme.Dark;
        void Register(string key, string dark, string pale) => Resources[key] = Paint(light ? pale : dark);
        Register("Base", "#1C1F22", "#F1F4F8");
        Register("Surface", "#25282C", "#FFFFFF");
        Register("Control", "#303439", "#F6F8FA");
        Register("Stage", "#1A1D21", "#E5EAF0");
        Register("Stripe", "#212428", "#F6F8FB");
        Register("Line", "#3A3E43", "#DDE2E9");
        Register("Edge", "#515860", "#BDC8D4");
        Register("Sub", "#ABB3C0", "#566577");
        Register("Ink", "#F3F5F7", "#1A2734");
        Register("Blue", "#54C9FF", "#006EB5");
        Register("Active", "#233E50", "#DDF1FF");
        Register("Green", "#55D9A0", "#128358");
        Register("Orange", "#FFBB55", "#A76000");
        Register("Purple", "#B098FF", "#7754C7");
        Register("Hover", "#30353B", "#F1F5FA");
        if (palette != null) ApplyPalette(palette);
        SyncResources();
        UpdateSearchBox();
        QueueHeading.Text = Local("文件队列");
        UpdateDropZone();
        PreviewHeading.Text = Local("打印预览");
        Empty.Text = Local("选择文件查看预览");
        Header();
        RefreshAll();
        DrawSection();
    }

    static SolidColorBrush Paint(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
    Brush B(string key) => key.StartsWith('#') ? Paint(key) : (Brush)Resources[key];
    TextBlock T(string text, double size = 14, string ink = "Ink", bool bold = false) => new()
    {
        Text = Local(text), Foreground = B(ink), FontSize = size, VerticalAlignment = Middle,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    TextBlock I(string code, double size = 16, string ink = "Ink")
    {
        var t = T(code, size, ink);
        t.FontFamily = Icons;
        return t;
    }

    static StackPanel Line(params UIElement[] items)
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = Middle };
        foreach (var item in items) stack.Children.Add(item);
        return stack;
    }

    Button Btn(object content, Action action, string tip = null)
    {
        var b = new Button { Content = content, ToolTip = Local(tip), HorizontalContentAlignment = Center, VerticalAlignment = Middle };
        b.Click += (_, _) => action();
        return b;
    }

    Button Tool(string glyph, string tip, Action onClick, string ink = "Ink", double size = 16)
    {
        var button = Btn(I(glyph, size, ink), onClick, tip);
        button.Padding = new Thickness(0);
        button.Height = button.Width = 32;
        return button;
    }

    Button ActionButton(string label, Action onClick, string glyph = null, bool primary = false)
    {
        var ink = !primary ? "Ink" : light ? "#FFFFFF" : "#09273B";
        var row = Line();
        if (glyph != null)
        {
            var icon = I(glyph, 16, ink);
            icon.Margin = new Thickness(0, 0, 7, 0);
            row.Children.Add(icon);
        }
        row.Children.Add(T(label, 14, ink, primary));
        var b = Btn(row, onClick);
        b.Margin = new Thickness(7, 0, 0, 0);
        b.Height = 34;
        b.Padding = new Thickness(13, 0, 13, 0);
        b.Background = B(primary ? "Blue" : "Control");
        b.BorderBrush = B(primary ? "Blue" : "Line");
        return b;
    }

    Border Divider() => new() { Width = 1, Background = B("Line"), Height = 22, Margin = Pad };

    bool smallNavigation;
    void Header()
    {
        Tabs.Children.Clear();
        void Tab(string title, Action open, bool selected = false)
        {
            var shortTitle = !smallNavigation || preferences.English ? title : title switch
            {
                "打印工具箱" => "工具箱","打印模板" => "模板","打印历史" => "历史","文件夹监视" => "监视",_ => title
            };
            var titleText = T(shortTitle, 14, selected ? "Ink" : "Sub", selected);
            var panel = new Grid { Height = 42, Margin = new Thickness(8, 0, 8, 0) };
            panel.Children.Add(titleText);
            if (selected) panel.Children.Add(new Border
            {
                Width = 23, Height = 3, CornerRadius = new CornerRadius(2), Background = B("Blue"),
                VerticalAlignment = VerticalAlignment.Bottom
            });
            var button = Btn(panel, open, title);
            button.Padding = new Thickness(0);
            Tabs.Children.Add(button);
        }
        Tab("批量打印", () => Navigate(Section.Print), section == Section.Print);
        Tab("打印工具箱", () => Navigate(Section.Tools), section is Section.Tools or Section.Studio);
        Tab("打印模板", () => Navigate(Section.Templates), section == Section.Templates);
        Tab("打印历史", () => Navigate(Section.History), section == Section.History);
        Tab("文件夹监视", () => Navigate(Section.Watch), section == Section.Watch);
        Chrome.Children.Clear();
        var themeButton = Tool(light ? "\uE708" : "\uE706", "切换深浅主题", () => SetTheme(light ? 0 : 1));
        themeButton.IsEnabled = !busy;
        Chrome.Children.Add(themeButton);
        var gear = Tool("\uE713", Local("设置"), Settings, section == Section.Settings ? "Blue" : "Ink");
        if (section == Section.Settings) gear.Background = B("Active");
        gear.IsEnabled = !busy;
        Chrome.Children.Add(gear);
        Chrome.Children.Add(Divider());
        Chrome.Children.Add(Tool("\uE921", "最小化", () => WindowState = WindowState.Minimized, "Ink", 12));
        Chrome.Children.Add(Tool(WindowState == WindowState.Maximized ? "\uE923" : "\uE922", "最大化 / 还原",
            () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, "Ink", 12));
        Chrome.Children.Add(Tool("\uE8BB", "关闭", Close, "Ink", 12));
        Actions.IsEnabled = !printing && !importing;
        Actions.Children.Clear();
        var files = ActionButton("添加文件", AddFiles, "\uE710");
        files.ToolTip = Local("添加文件") + "  (Ctrl+O)";
        files.Background = B("Active");
        files.BorderBrush = B("Active");
        foreach (TextBlock text in ((StackPanel)files.Content).Children) text.Foreground = B("Blue");
        var folder = ActionButton("添加文件夹", AddFolder, "\uE8B7");
        folder.ToolTip = Local("添加文件夹（含子文件夹）");
        Actions.Children.Add(Line(files, folder, Divider()));
        Actions.Children.Add(Tool("\uE712", "队列操作", QueueActions));
        UpdateQueueActions();
        DrawQueueTools();
    }

    void UpdateQueueActions()
    {
        if (Actions.Children.Count > 0)
            Actions.Children[0].Visibility = FilterInfo.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void RefreshAll()
    {
        DrawRows();
        Totals();
        DrawPreview();
    }

    void Totals()
    {
        Stats.Children.Clear();
        var active = docs.Where(d => d.Included).ToList();
        int sides = active.Sum(PrintedPages);
        int sheets = active.Sum(PaperCount);
        double elapsed = 0;
        Metric("已选文件", docs.Count(CheckedInQueue).ToString(), preferences.English ? $"/ {docs.Count}" : $"/ {docs.Count} 个", "Blue",
            docs.Select(d => d.Included ? (double)d.Count : 0).ToArray(), "各文件原始页数，未选文件记为 0", true);
        Metric("打印页数", sides.ToString(), "页", "Purple",
            docs.Select(d => (double)PrintedPages(d)).ToArray(), "按文件计入选择的页面和份数");
        Metric("预计用纸", sheets.ToString(), "张", "Orange",
            docs.Select(d => (double)PaperCount(d)).ToArray(), "按每份文件的页码、单双面和每页版数估算", true);
        Metric("预计耗时", $"{sides / 24}:{(int)Math.Ceiling(sides % 24 * 2.5):00}", "分 : 秒", "Green",
            docs.Select(d => elapsed += PrintedPages(d) * 2.5).Prepend(0).ToArray(), "按每分钟 24 页估算的累计时间，不含预热");
        DrawFooter();
    }

    void Metric(string title, string value, string unit, string ink, double[] series, string hint, bool bars = false)
    {
        var panel = new Grid { Margin = new Thickness(19, 8, 16, 8), ToolTip = hint };
        var dot = new Border { Background = B(ink), CornerRadius = new CornerRadius(5), Height = 7, Width = 7, Margin = new Thickness(0, 1, 8, 0) };
        var number = T(value, 29, "Ink", true);
        number.FontFamily = new FontFamily("Segoe UI");
        var suffix = T(unit, 13, "Sub");
        suffix.Margin = new Thickness(7, 9, 0, 0);
        var label = new StackPanel { VerticalAlignment = Middle };
        label.Children.Add(Line(dot, T(title, 13, "Sub")));
        var reading = Line(number, suffix);
        reading.Margin = new Thickness(0, 3, 0, 0);
        label.Children.Add(reading);
        panel.Children.Add(label);
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        panel.ColumnDefinitions.Add(new ColumnDefinition());
        var graph = new Canvas { Width = 130, Height = 46 };
        double max = Math.Max(1, series.DefaultIfEmpty().Max());
        int count = series.Any(v => v > 0) ? Math.Min(36, series.Length) : 0;
        var points = new PointCollection();
        for (int k = 0; k < count; k++)
        {
            double val = series[(int)((long)k * (series.Length - 1) / Math.Max(1, count - 1))] / max;
            if (bars)
            {
                double w = 130.0 / Math.Max(8, count);
                var bar = new Border { Background = B(ink), CornerRadius = new CornerRadius(2), Width = w * .64,
                    Height = Math.Max(2, val * 44), Opacity = .48 + .5 * val };
                Canvas.SetLeft(bar, 130 - w * (count - k));
                Canvas.SetBottom(bar, 0);
                graph.Children.Add(bar);
            }
            else points.Add(new Point(k * 130.0 / Math.Max(1, count - 1), 45 - 42 * val));
        }
        if (!bars && count > 0)
        {
            if (count == 1) points.Add(new Point(130, points[0].Y));
            var fill = new PointCollection(points) { new Point(130, 46), new Point(0, 46) };
            graph.Children.Add(new System.Windows.Shapes.Polygon { Points = fill,
                Fill = new LinearGradientBrush(((SolidColorBrush)B(ink)).Color, Colors.Transparent, 90) { Opacity = .36 } });
            graph.Children.Add(new System.Windows.Shapes.Polyline { Points = points, Stroke = B(ink), StrokeThickness = 2.1, StrokeLineJoin = PenLineJoin.Round });
        }
        var view = new Viewbox { Child = graph, Margin = new Thickness(16, 10, 0, 0), MaxHeight = 51, HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetColumn(view, 1);
        panel.Children.Add(view);
        Stats.Children.Add(new Border { Child = panel, BorderThickness = new Thickness(Stats.Children.Count == 0 ? 0 : 1, 0, 0, 0), BorderBrush = B("Line") });
    }

    void DrawFooter()
    {
        ClosePicker();
        Options.Children.Clear();
        Commit.Children.Clear();
        var device = ActionButton(DeviceLabel, PickDevice, "\uE749");
        device.ToolTip = DeviceLabel;
        device.Margin = new Thickness(0);
        device.Height = 40;
        var printerLine = (StackPanel)device.Content;
        ((TextBlock)printerLine.Children[1]).MaxWidth = ActualWidth < 1140 ? 155 : 210;
        printerLine.Children.Add(I("\uE70E", 11, "Sub"));
        ((TextBlock)printerLine.Children[^1]).Margin = new Thickness(12, 0, 0, 0);
        Options.Children.Add(device);
        Options.Children.Add(Divider());
        AddFooterOption("\uE8A5", sizes[paper], sizes, paper, i => paper = i);
        AddFooterOption("\uE8EB", !duplex ? "单面" : shortEdge ? "短边" : "双面", new[] { "单面", "双面 · 长边翻转", "双面 · 短边翻转" }, !duplex ? 0 : shortEdge ? 2 : 1, i => { duplex = i != 0; shortEdge = i == 2; }, 196);
        AddFooterOption("\uE790", color ? "彩色" : "黑白", new[] { "彩色", "黑白" }, color ? 0 : 1, i => color = i == 0);
        AddFooterOption("\uE7AD", autoOrientation ? "自动" : wide ? "横向" : "纵向", new[] { "纵向", "横向", "自动" }, autoOrientation ? 2 : wide ? 1 : 0, i => { wide = i == 1; autoOrientation = i == 2; });
        var advancedButton = ActionButton("高级打印", () => Navigate(Section.Advanced), "\uE9E9");
        advancedButton.ToolTip = CurrentOptions().Summary();
        Options.Children.Add(advancedButton);
        bool paused = live && docs.Any(d => d.State == "未发送" && d.Included);
        var print = ActionButton(!live ? "模拟打印" : deviceName == null ? "选择打印机" : paused ? "继续打印" : "检查并打印", PrintDialog, "\uE749", true);
        print.Height = 42;
        print.Width = 140;
        print.IsEnabled = !importing && docs.Any(d => d.Included);
        Commit.Children.Add(print);
        Button more = null;
        more = Tool("\uE70E", "导出 PDF 或保存任务", () => ShowPicker(more,
            new[] { "整批预览", "打印检查", "导出合并 PDF", "分别导出 PDF", "另存为打印任务", "试打与补打", "整套打印", "手动双面", "跨文件拼版" }, -1,
            i => { if (i == 0) BatchView(); else if (i == 1) ReviewChecks(); else if (i == 4) SaveTask(); else if (i >= 5) OpenStudio(new[] { Kit.Proof, Kit.Sets, Kit.Manual, Kit.Grid }[i-5]); else ExportDialog(i == 3); }, 192));
        more.Background = B("Active");
        more.Margin = new Thickness(3, 0, 0, 0);
        more.Height = 42;
        Commit.Children.Add(more);
    }


}
