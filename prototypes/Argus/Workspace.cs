using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    static ResourceDictionary SharedResource(string path) => new()
    {
        Source = new Uri("/PrintPile;component/" + path, UriKind.Relative)
    };

    ResourceDictionary sharedTheme, sharedLanguage;
    void SyncResources()
    {
        var resources = Application.Current.Resources.MergedDictionaries;
        if (sharedTheme != null) resources.Remove(sharedTheme);
        if (sharedLanguage != null) resources.Remove(sharedLanguage);
        resources.Add(sharedTheme = SharedResource(light ? "Themes/LightTheme.xaml" : "Themes/DarkTheme.xaml"));
        resources.Add(sharedLanguage = SharedResource(preferences.English ? "Localization/en-US.xaml" : "Localization/zh-CN.xaml"));
        var palette = ThemeService.Builtin[theme > 2 ? theme - 1 : light ? 0 : 1];
        ThemeService.ApplyTokens(palette);
        var app = Application.Current.Resources;
        app["s.TrayTip"] = "NightPrint";
        app["s.TrayOpen"] = Local("打开 NightPrint");
        app["s.TrayExit"] = Local("退出程序");
        app["WindowBgBrush"] = B("Base");
        app["CardBgBrush"] = B("Surface");
        app["TextPrimaryBrush"] = B("Ink");
        app["TextSecondaryBrush"] = B("Sub");
        app["BorderBrush"] = B("Line");
        app["AccentBrush"] = B("Blue");
    }

    void RestoreDesktop()
    {
        if (TrayIcon.IsVisible) TrayIcon.Restore();
        if (IsActive && IsVisible) return;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    void ShowDesktopTray()
    {
        try { TrayIcon.ShowPersistent(this); }
        catch (Exception ex)
        {
            FileLogger.Write("托盘图标注册失败：" + ex.Message);
            StatusNotice(Local("托盘图标未能显示，请检查系统通知区域。"));
        }
    }

    void StartServices()
    {
        if (reviewing) return;
        SyncWatch();
    }

    void StopServices()
    {
        CancelWatchNotice();
        aiListener?.Cancel();
        WatchEngine.Stop();
        WatchEngine.Fire = null;
        WatchEngine.Busy = null;
        TrayIcon.Dispose();
        FileLogger.Shutdown();
    }

    const string ProjectUrl = "https://github.com/NightShiftDev007/NightPrint";
    static string EditionVersion => typeof(Desk).Assembly.GetName().Version.ToString(3);

    Image BrandMark(double size)
    {
        var source = size <= 24
            ? new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/NightPrint;component/Assets/NightPrint-small.png"))
            : Icon;
        var mark = new Image { Source = source, Width = size, Height = size };
        System.Windows.Media.RenderOptions.SetBitmapScalingMode(mark, System.Windows.Media.BitmapScalingMode.HighQuality);
        return mark;
    }

    void RenderAbout()
    {
        var page = PageLayout("NightPrint", "v" + EditionVersion + "   ·   Windows x64   ·   GNU GPLv3",
            ActionButton("返回", BackFromTool, "\uE72B"), BrandMark(52));
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(T("项目来源", 18, "Ink", true));
        panel.Children.Add(T("基于 PrintPile 二次开发，界面设计灵感来自 Argus。", 15));
        panel.Children.Add(T("本项目由 NightShiftDev007 独立维护。更新请前往本项目的 GitHub Releases。", 14, "Sub"));
        var buttons = Line(ActionButton("项目主页", () => OpenLocal(ProjectUrl)),
            ActionButton("上游 PrintPile", () => OpenLocal("https://github.com/xmmtr/printpile")),
            ActionButton("反馈问题", () => OpenLocal(ProjectUrl + "/issues")),
            ActionButton("查看新版本", () => OpenLocal(ProjectUrl + "/releases/latest"), null, true));
        buttons.Margin = new Thickness(-7,20,0,32);
        panel.Children.Add(buttons);
        panel.Children.Add(T("本机数据", 16, "Ink", true));
        var path = T(AppPaths.Root, 14, "Sub");
        path.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(path);
        var files = Line(ActionButton("打开数据目录", () => OpenLocal(AppPaths.Root)),
            ActionButton("开源许可", () => OpenLocal(System.IO.Path.Combine(Environment.SystemDirectory, "notepad.exe"),
                System.IO.Path.Combine(AppContext.BaseDirectory, "LICENSE"))));
        files.Margin = new Thickness(-7,16,0,0);
        panel.Children.Add(files);
        page.Children.Add(Box(panel));
    }

    void BackFromTool()
    {
        Navigate(toolOrigin is Section.Settings or Section.Templates ? toolOrigin : Section.Print);
    }

    void RenderAdvanced()
    {
        var draft = CurrentOptions();
        var settings = new PrintSettingsPanel(draft, live ? deviceName : null);
        var fit = new ComboBox { ItemsSource = fitNames.Select(Local).ToArray(), Width = 190,
            SelectedIndex = draft.WorksheetFit, Margin = Pad };
        fit.SelectionChanged += (_, _) => settings.SelectWorksheetFit(fit.SelectedIndex);
        settings.WorksheetFitChanged += value => fit.SelectedIndex = value;
        var page = PageLayout("高级打印", live ? DeviceLabel : "演示队列  ·  逐文件参数优先于全局设置",
            Line(T("表格排版", 13, "Sub"), fit, ActionButton("返回", BackFromTool, "\uE72B")));
        ((Grid)settings.Content).Margin = new Thickness(0);
        settings.ConfirmRequested += async () =>
        {
            if (busy) return;
            settings.ApplyTo(draft);
            var pending = resumeReview;
            if (settings.WorksheetFitChosen)
            {
                busy = true;
                LayoutRoot.IsEnabled = false;
                try { await ApplyPreset(draft); }
                catch (Exception ex) { Message("无法应用表格排版", ex.Message); return; }
                finally { busy = false; LayoutRoot.IsEnabled = true; }
            }
            else { Remember("高级打印"); SetOptions(draft); }
            RefreshAll();
            BackFromTool();
            if (pending != null)
            {
                if (live) ConfirmLocal(pending);
                else PrepareDemo(pending.Where(d => docs.Contains(d) && d.Included).ToList());
            }
        };
        settings.CancelRequested += BackFromTool;
        page.Children.Add(settings);
    }

    void EditFile(Document doc)
    {
        Select(doc);
        Navigate(Section.File);
    }

    static string RangeString(Document doc)
    {
        if (doc.Skipped.Count == 0) return "";
        var result = new System.Collections.Generic.List<string>();
        for (int i = 0; i < doc.Count; i++)
        {
            if (doc.Skipped.Contains(i)) continue;
            int start = i;
            while (i + 1 < doc.Count && !doc.Skipped.Contains(i + 1)) i++;
            result.Add(start == i ? $"{i+1}" : $"{start+1}-{i+1}");
        }
        return string.Join(",", result);
    }

    void RenderFileSettings()
    {
        var doc = current;
        if (doc == null) { Navigate(Section.Print); return; }
        var page = PageLayout("文件参数", doc.Name, ActionButton("返回", BackFromTool, "\uE72B"));
        var row = new RowVm(new PrintJob { FilePath = doc.File ?? doc.Name, Kind = doc.Picture ? DocKind.Image : DocKind.Text })
            { Override = CopyOverride(doc.Overrides) };
        var editor = new RowParamsPanel(CurrentOptions(), live ? deviceName : null, row);
        editor.Resources["s.RowParamsNote"] = preferences.English ? "Unchanged options follow the global print settings." : "未修改的选项跟随全局打印设置。";
        var fields = Line();
        var range = new TextBox { Text = doc.InvalidRange ?? RangeString(doc), Width = 196, ToolTip = "例如 1-3,5,8，留空选择全部" };
        var copies = new TextBox { Text = doc.Copies.ToString(), Width = 72, MaxLength = 2 };
        var orientation = new ComboBox { Width = 130, ItemsSource = new[] { "跟随全局", "自动", "纵向", "横向" },
            SelectedIndex = doc.Overrides?.Orientation is OrientationMode mode ? (int)mode + 1 : 0 };
        void Field(string name, Control control)
        {
            var label = T(name, 13, "Sub");
            label.Margin = new Thickness(10, 0, 10, 0);
            fields.Children.Add(label);
            fields.Children.Add(control);
        }
        Field("份数", copies);
        Field(doc.SheetDemo ? "工作表序号" : "页码范围", range);
        Field("纸张方向", orientation);
        var hint = T("", 13, "Sub");
        hint.Margin = Pad;
        fields.Children.Add(hint);
        void CheckRange()
        {
            var verdict = RangeVerdict.Build(range.Text, doc.Count);
            hint.Text = verdict.Mark switch
            {
                RangeMark.Empty => $"全部 {doc.Count} 页",
                RangeMark.Invalid => "范围无效",
                RangeMark.Partial => $"有效 {verdict.Valid} 页，忽略 {verdict.Ignored} 页",
                _ => $"已选 {verdict.Valid} / {doc.Count} 页"
            };
            hint.Foreground = B(verdict.Mark is RangeMark.Invalid or RangeMark.Partial ? "Orange" : "Sub");
            editor.BtnSave.IsEnabled = verdict.Mark != RangeMark.Invalid && int.TryParse(copies.Text, out int n) && n is >= 1 and <= 99;
        }
        range.TextChanged += (_, _) => CheckRange();
        copies.TextChanged += (_, _) => CheckRange();
        CheckRange();
        editor.BtnRowReset.Click += (_, _) => { orientation.SelectedIndex = 0; range.Clear(); copies.Text = "1"; };
        editor.CancelRequested += BackFromTool;
        editor.ConfirmRequested += () =>
        {
            var draft = row.Override ?? new PerFileOverride();
            draft.Orientation = orientation.SelectedIndex > 0 ? (OrientationMode)(orientation.SelectedIndex - 1) : null;
            var chosen = BatchPrinter.ParseRange(range.Text, doc.Count)?.ToHashSet();
            if (chosen?.Count == 0 || !int.TryParse(copies.Text, out int number) || number is < 1 or > 99) return;
            Remember("文件参数");
            doc.Overrides = draft.HasAny ? draft : null;
            doc.MatchedRule = null;
            doc.Copies = number;
            doc.InvalidRange = null;
            doc.Skipped = Enumerable.Range(0, doc.Count).Where(i => chosen != null && !chosen.Contains(i)).ToHashSet();
            if (doc.Skipped.Contains(doc.Page)) doc.Page = chosen.Min();
            doc.State = null;
            RefreshAll();
            BackFromTool();
        };
        var group = new StackPanel { MaxWidth = 1080 };
        group.Children.Add(fields);
        editor.Margin = new Thickness(10, 18, 10, 0);
        group.Children.Add(editor);
        page.Children.Add(Box(new ScrollViewer { Content = group, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, new Thickness(18)));
    }
}
