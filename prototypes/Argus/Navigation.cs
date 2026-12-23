using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NightPrint;

public partial class Desk
{
    enum Section { Print, Templates, History, Settings, Watch, Advanced, File, About, Tools, Studio }
    Section section;
    readonly string[] searches = new string[Enum.GetValues<Section>().Length];
    Section toolOrigin;
    Section returnSection;
    bool switching;

    FrameworkElement ModeControl()
    {
        var strip = Line();
        foreach (bool actual in new[] { false, true })
        {
            bool active = live == actual;
            var label = T(actual ? "本机" : "演示", 13, active ? "Blue" : "Sub", active);
            var button = Btn(label, () => SwitchMode(actual), actual ? "切换到本机打印" : "切换到模拟队列");
            button.Background = active ? B("Active") : Brushes.Transparent;
            button.Padding = new Thickness(12, 3, 12, 3);
            strip.Children.Add(button);
        }
        return Box(strip, new Thickness(2), "Stripe", 8);
    }

    Border Box(UIElement child, Thickness padding = default, string fill = "Surface", double radius = 10) => new()
    {
        Background = B(fill), BorderBrush = B("Line"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(radius), Padding = padding, Child = child
    };

    void Navigate(Section target)
    {
        if (busy || target == section) return;
        ClosePicker();
        Keyboard.ClearFocus();
        searches[(int)section] = Query.Text;
        if (target == Section.Settings) returnSection = section is Section.File or Section.Advanced or Section.About ? Section.Print : section;
        if (target is Section.Advanced or Section.File or Section.About) toolOrigin = section;
        if (section == Section.Advanced) { resumeReview = null; LoadTemplates(); }
        Title = target == Section.Settings ? "夜印 NightPrint · " + Local("设置") : live ? "夜印 NightPrint · 本机打印" : "夜印 NightPrint · 演示队列";
        ResetFit();
        section = target;
        switching = true;
        Query.Text = searches[(int)target];
        switching = false;
        UpdateSearchBox();
        Header();
        DrawSection();
        if (section == Section.Print) { DrawRows(); DrawPreview(); OfferRecovery(); }
        var content = section == Section.Print ? Body : PageHost;
        content.BeginAnimation(OpacityProperty, new DoubleAnimation(.55, 1, TimeSpan.FromMilliseconds(155)));
    }

    void UpdateSearchBox()
    {
        bool filled = Query.Text.Length > 0, compact = SearchHost.ActualWidth < 195;
        ClearQuery.Visibility = filled ? Visibility.Visible : Visibility.Collapsed;
        ClearQuery.ToolTip = Local("清除搜索");
        KeyHint.Visibility = filled || compact ? Visibility.Collapsed : Visibility.Visible;
        Hint.Visibility = filled || Query.IsKeyboardFocused ? Visibility.Hidden : Visibility.Visible;
        Hint.Margin = new Thickness(24, 0, compact ? 0 : 36, 0);
        Query.Margin = new Thickness(22, 0, filled ? 24 : compact ? 0 : 34, 0);
        Hint.Text = Local(section switch
        {
            Section.Tools => "搜索打印工具",
            Section.Templates => "搜索打印模板",
            Section.History => compact ? "搜索历史" : "搜索文件或打印机",
            Section.Settings => "搜索设置",
            Section.Watch => "搜索监视规则",
            _ => compact ? "搜索文件" : "搜索队列中的文件"
        });
    }

    void DrawSection()
    {
        if (switching) return;
        if (editingRule != null) readRuleDraft?.Invoke();
        readRuleDraft = null;
        SearchHost.Visibility = section is Section.Advanced or Section.File or Section.About or Section.Studio || (section == Section.Watch && editingRule != null)
            ? Visibility.Hidden : Visibility.Visible;
        bool printPage = section == Section.Print;
        Body.Visibility = Footer.Visibility = printPage ? Visibility.Visible : Visibility.Collapsed;
        Metrics.Visibility = printPage && !focus ? Visibility.Visible : Visibility.Collapsed;
        PageHost.Visibility = printPage ? Visibility.Collapsed : Visibility.Visible;
        PageHost.Children.Clear();
        if (printPage) return;
        if (section == Section.Tools) RenderTools();
        else if (section == Section.Studio) RenderStudio();
        else if (section == Section.History) RenderHistory();
        else if (section == Section.Settings) RenderSettings();
        else if (section == Section.Advanced) RenderAdvanced();
        else if (section == Section.File) RenderFileSettings();
        else if (section == Section.About) RenderAbout();
        else if (section == Section.Watch) RenderWatch();
        else RenderTemplates();
    }

    DockPanel PageLayout(string title, string subtitle, UIElement commands)
    {
        var page = new DockPanel();
        PageHost.Children.Add(page);
        var top = new DockPanel { Margin = new Thickness(4, 11, 1, 19) };
        DockPanel.SetDock(commands, Dock.Right);
        top.Children.Add(commands);
        var group = new StackPanel();
        group.Children.Add(T(title, 23, "Ink", true));
        var hint = T(subtitle, 13, "Sub");
        hint.Margin = new Thickness(0, 5, 0, 0);
        group.Children.Add(hint);
        top.Children.Add(group);
        DockPanel.SetDock(top, Dock.Top);
        page.Children.Add(top);
        return page;
    }

    Button Pill(string title, bool active, Action click)
    {
        var b = Btn(T(title, 13, active ? "Blue" : "Sub", active), click);
        b.Padding = new Thickness(12, 6, 12, 6);
        if (active) b.Background = B("Active");
        return b;
    }

    FrameworkElement EmptyPage(string icon, string title, string help, string action, Action click)
    {
        var panel = new StackPanel { VerticalAlignment = Middle, HorizontalAlignment = Center };
        var symbol = I(icon, 34, "Blue");
        symbol.HorizontalAlignment = Center;
        panel.Children.Add(symbol);
        void Add(FrameworkElement item)
        {
            item.HorizontalAlignment = Center;
            item.Margin = new Thickness(0, 13, 0, 0);
            panel.Children.Add(item);
        }
        Add(T(title, 17, "Ink", true));
        Add(T(help, 13, "Sub"));
        Add(ActionButton(action, click));
        return panel;
    }
}
