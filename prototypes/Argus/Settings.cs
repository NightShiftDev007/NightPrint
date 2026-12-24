using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    void Settings() => Navigate(section == Section.Settings ? returnSection : Section.Settings);

    double settingsOffset;
    string settingsGroup="外观与语言";
    void RenderSettings()
    {
        var back = ActionButton("返回", Settings, "\uE72B");
        var page = PageLayout(Local("设置"), settingWarning ?? Local("更改自动保存在本机"), back);
        var host=new DockPanel();
        page.Children.Add(host);
        var nav=new StackPanel{Margin=new Thickness(6)};
        var rail=Box(new ScrollViewer{Content=nav,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        rail.Width=193;
        rail.Margin=new Thickness(0,0,18,0);
        DockPanel.SetDock(rail,Dock.Left);
        host.Children.Add(rail);
        var content=new StackPanel{Margin=new Thickness(0,0,10,0)};
        var scroll=new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        host.Children.Add(scroll);
        scroll.ScrollToVerticalOffset(settingsOffset);
        scroll.ScrollChanged+=(_,_)=>{if(scroll.IsVisible)settingsOffset=scroll.VerticalOffset;};
        string query=Query.Text.Trim();
        void Card(string glyph,string title,string keys,params UIElement[] rows)
        {
            bool selected=query.Length==0 && settingsGroup==title;
            var icon=I(glyph,16,selected?"Blue":"Sub");
            icon.Margin=new Thickness(0,0,12,0);
            var action=Btn(Line(icon,T(title,14,selected?"Blue":"Ink",selected)),()=>
            {
                settingsGroup=title;
                settingsOffset=0;
                if(Query.Text.Length!=0)Query.Clear();else DrawSection();
            });
            action.HorizontalContentAlignment=HorizontalAlignment.Left;
            action.Padding=new Thickness(12,0,6,0);
            action.Margin=new Thickness(0,2,0,2);
            action.Height=37;
            if(selected)action.Background=B("Active");
            nav.Children.Add(action);
            if (!selected && (query.Length==0 || !(title+keys+Local(title)+Local(keys)).Contains(query,StringComparison.OrdinalIgnoreCase)))return;
            var heading=T(title,17,"Ink",true);
            heading.Margin=new Thickness(4,content.Children.Count>0?20:5,0,10);
            content.Children.Add(heading);
            foreach(var row in rows)
            {
                var card=Box(row,new Thickness(18,15,18,15),"Surface",8);
                card.Margin=new Thickness(0,0,0,6);
                content.Children.Add(card);
            }
        }
        FrameworkElement Toggle(bool value,Action<bool> set)
        {
            return Line(T(value?"开":"关",13,"Sub"),Switch(value,v=>{set(v);SavePreferences();DrawSection();}));
        }

        var language = Selector(preferences.English ? "English" : "简体中文", new[] { "简体中文", "English" },
            preferences.English ? 1 : 0, i =>
            {
                preferences.English = i == 1;
                SavePreferences();
                ApplyTheme();
            });
        Card("\uE790", "外观与语言", "主题 深色 浅色 跟随系统 颜色 中文 English language theme " +
            string.Join(" ", ThemeService.Builtin.Select(t => t.Name)), Swatches(),
            SettingRow("界面语言", null, language),
            SettingRow("窗口置顶","让 NightPrint 保持在其他普通窗口上方",Toggle(preferences.AlwaysOnTop,v=>{preferences.AlwaysOnTop=v;Topmost=v;})),
            SettingRow("界面动画","页面切换、弹窗和预览过渡",Toggle(preferences.Animations,v=>preferences.Animations=v)));

        string[] closeOptions = { "每次询问", "最小化到托盘", "退出程序" };
        var close = Selector(closeOptions[(int)preferences.Close], closeOptions, (int)preferences.Close, i =>
        {
            preferences.Close = (CloseBehavior)i;
            SavePreferences();
            DrawSection();
        });
        Card("\uE7E8", "启动与关闭", "登录 Windows 开机自启动 最小化 托盘 退出 每次询问 startup tray close",
            SettingRow("开机自启动", "登录 Windows 后启动 NightPrint", Switch(StartsWithWindows(), ChangeStartup)),
            SettingRow("登录后启动到托盘","仅在开机自启动时隐藏主窗口",Toggle(preferences.StartInTray,v=>preferences.StartInTray=v)),
            SettingRow("打印状态提醒","显示设备报告的完成、离线和异常信息",Toggle(preferences.Notifications,v=>preferences.Notifications=v)),
            SettingRow("关闭窗口时", null, close));

        var device = new Button { Height = 34, Background = B("Control"), BorderBrush = B("Line"), VerticalAlignment = Middle };
        device.HorizontalAlignment = HorizontalAlignment.Stretch;
        device.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        device.ToolTip = deviceName;
        var deviceText = T(deviceName ?? "选择本机打印机");
        var deviceLabel = new DockPanel();
        var arrow = I("\uE70D", 11, "Sub");
        DockPanel.SetDock(arrow, Dock.Right);
        deviceLabel.Children.Add(arrow);
        deviceLabel.Children.Add(deviceText);
        device.Content = deviceLabel;
        device.Click += (_, _) => PickDeviceAt(device, true);
        var properties = ActionButton("打印机属性", PrinterProperties, "\uE8A7");
        properties.IsEnabled = deviceName != null;
        var devices = new DockPanel();
        DockPanel.SetDock(properties, Dock.Right);
        devices.Children.Add(properties);
        devices.Children.Add(device);
        var selection = new StackPanel();
        selection.Children.Add(devices);
        var note = T("与打印队列同步，提交前可再次核对。", 12, "Sub");
        note.Margin = new Thickness(0, 8, 0, 1);
        note.TextWrapping = TextWrapping.Wrap;
        selection.Children.Add(note);
        Card("\uE713","权限与引导","设置引导 管理员权限 重新配置",
            SettingRow("配置向导","重新选择访问权限和保存位置",ActionButton("重新配置",()=>ShowSetup())),
            SettingRow("管理员权限",IsAdmin()?"当前已是管理员":"普通权限 · 默认推荐",ActionButton(IsAdmin()?"已授权":"请求授权",AdminPrompt)));
        Card("\uE81C","数据与历史","时间 空间 保留上限 保存位置 打开 清除 路径 虚拟打印机 PDF 队列 数据库 storage history",
            SettingRow("自动保存队列","更新队列快照，启动后可恢复。关闭后不再自动保存或提示恢复。",Toggle(preferences.RememberQueue,v=>
            { if(!v)FlushSave();preferences.RememberQueue=v;if(v)ScheduleSave(); })),
            Limits(),StorageRow(AppPaths.Root,ConfirmRoot),StoredRecords(),
            SettingRow("打印前询问保存位置","仅用于 Microsoft Print to PDF。临时选择不会更改默认位置。",Toggle(preferences.AskFolder,v=>preferences.AskFolder=v)));
        Card("\uE945","AI 访问","本地 MCP 客户端 访问 权限 配置 指令 命令",
            SettingRow("允许 AI 客户端访问","仅限本机只读统计。关闭后立即拒绝新查询。",Line(ActionButton("使用说明",AiDetails),Switch(preferences.AllowAi,ToggleAi))),
            AiStatusRow(),
            SettingRow("交给 AI 配置","将配置指令发给支持 MCP 的客户端。",ActionButton("复制指令",()=>CopyAi(AiInstruction))),
            SettingRow("客户端配置",McpCommand,Line(ActionButton("复制配置",()=>CopyAi(McpConfig)),ActionButton("复制命令",()=>CopyAi(McpCommand)))));
        Card("\uE749","本机打印机","打印机属性 设备 默认 printer "+deviceName,selection,
            SettingRow("打印机管理","校准、纸盒、设备偏好与 Windows 队列",ActionButton("管理设备",DeviceCenter)));

        bool routed=!reviewing && ManagedVerbs().Length>0;
        var route=Line(ActionButton("选择类型",()=>PrintVerbSettings(true)),Switch(routed,PrintVerbSettings));
        Card("\uE8A7", "Windows 集成", "右键 系统打印 接管 资源管理器 context menu print",
            SettingRow("接管系统右键「打印」", "所选文件类型改为加入本机队列，关闭可恢复",route),
            SettingRow("加入 NightPrint 打印队列", "独立的右键菜单，不改变原打印命令",ActionButton("管理",MenuSettings)));

        Card("\uE8A9", "打印设置", "监视文件夹 自动打印 版面体检 小册子 多版 高级 watch",
            SettingRow("高级打印", "缩放、纸盒、奇偶页、多版和小册子", ActionButton("调整参数", () => Navigate(Section.Advanced), "\uE76C")),
            SettingRow("文件夹监视", "按规则处理新文件", ActionButton("监视规则", () => Navigate(Section.Watch), "\uE76C")));
        Card("\uE765","快捷键","键盘 keyboard F1 Ctrl",ShortcutRows());
        Card("\uE8B5","导入与导出","偏好备份 迁移 恢复配置 backup",
            SettingRow("导出偏好设置","包含外观、语言、启动到托盘、关闭行为和通知。不会导出文档、路径、权限或历史。",ActionButton("导出 JSON",ExportOptions)),
            SettingRow("导入偏好设置","不会修改 AI 访问、管理员权限、开机启动、打印关联或存储位置。",ActionButton("导入 JSON",ImportOptions)));
        Card("\uE946", "关于 NightPrint", "版本 许可 开源 日志 更新 反馈 about logs update",
            SettingRow("检查更新","在 GitHub 查看当前发行版本",ActionButton("查看发布页",()=>OpenLocal(ProjectUrl+"/releases/latest"))),
            SettingRow("本机日志", "排查转换和打印失败", ActionButton("打开日志目录", () => OpenLocal(AppPaths.LogsDir))),
            SettingRow("NightPrint  " + EditionVersion, "基于 PrintPile 二次开发  ·  GNU GPLv3", Line(ActionButton("开源许可", () =>
                OpenLocal(System.IO.Path.Combine(Environment.SystemDirectory, "notepad.exe"), System.IO.Path.Combine(AppContext.BaseDirectory, "LICENSE"))), ActionButton("关于", () => Navigate(Section.About)))));
        if(content.Children.Count==0)
            scroll.Content=EmptyPage("\uE721",Local("未找到相关设置"),Local("换个关键词试试"),Local("清除搜索"),Query.Clear);
    }

    FrameworkElement SettingRow(string title, string hint, FrameworkElement control)
    {
        var row = new DockPanel { MinHeight = 34 };
        DockPanel.SetDock(control, Dock.Right);
        row.Children.Add(control);
        var text = new StackPanel { VerticalAlignment = Middle, Margin = new Thickness(0, 0, 8, 0) };
        text.Children.Add(T(title, 14));
        if (hint != null)
        {
            var caption = T(hint, 12, "Sub");
            caption.Margin = new Thickness(0, 4, 0, 0);
            caption.TextWrapping = TextWrapping.Wrap;
            text.Children.Add(caption);
        }
        row.Children.Add(text);
        return row;
    }

    FrameworkElement Switch(bool value, Action<bool> changed)
    {
        var track = new Border
        {
            Width = 40, Height = 21, CornerRadius = new CornerRadius(11),
            Background = B(value ? "Blue" : "Control"), BorderBrush = B(value ? "Blue" : "Sub"),
            BorderThickness = new Thickness(1), Padding = new Thickness(3),
            Child = new Border { Width = 13, Height = 13, Background = B(value ? "Surface" : "Sub"),
                HorizontalAlignment = value ? HorizontalAlignment.Right : HorizontalAlignment.Left, CornerRadius = new CornerRadius(7) }
        };
        var toggle = Btn(track, () => changed(!value), value ? Local("关闭") : Local("开启"));
        toggle.Padding = new Thickness(4, 5, 4, 5);
        return toggle;
    }

    Button Selector(string caption, string[] choices, int index, Action<int> changed)
    {
        var label = T(caption, 13);
        label.Width = 130;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.ToolTip = caption;
        var button = new Button { Content = Line(label, I("\uE70D", 10, "Sub")), Background = B("Control"),
            BorderBrush = B("Line"), VerticalAlignment = Middle, Height = 34 };
        button.Click += (_, _) => ShowPicker(button, choices, index, changed, 185, true);
        return button;
    }

    UIElement Swatches()
    {
        var grid = new UniformGrid { Columns = 3, Rows = 3 };
        for (int n = 0; n <= ThemeService.Builtin.Count; n++)
        {
            int index = n;
            var item = ThemeService.Builtin[n switch { 0 => 1, 1 or 2 => 0, _ => n - 1 }];
            bool active = index == theme;
            var sample = new Grid { Height = 31 };
            var colors = item.Tokens;
            sample.Children.Add(new Border { CornerRadius = new CornerRadius(4), Background = B(colors["bg.window"]),
                BorderBrush = B(colors["border"]), BorderThickness = new Thickness(1) });
            sample.Children.Add(new Border { Margin = new Thickness(9, 6, 9, 0), Background = B(colors["bg.card"]),
                CornerRadius = new CornerRadius(3, 3, 0, 0), BorderThickness = new Thickness(1, 1, 1, 0), BorderBrush = B(colors["border"]) });
            sample.Children.Add(new Border { Width = 21, Height = 5, Margin = new Thickness(16, 0, 0, 6),
                CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Left, Background = B(colors["accent"]) });
            sample.Children.Add(new Border { Width = 32, Height = 3, CornerRadius = new CornerRadius(2),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(16, 11, 0, 0), Background = B(colors["text.primary"]), Opacity = .64 });
            if (n == 2)
            {
                var split = new UniformGrid { Columns = 2 };
                split.Children.Add(new Border());
                split.Children.Add(new Border { Background = B("#25282C"), CornerRadius = new CornerRadius(0, 4, 4, 0) });
                sample.Children.Add(split);
            }
            var stack = new StackPanel();
            stack.Children.Add(sample);
            var label = T(n == 2 ? "跟随系统" : item.Name, 12, active ? "Blue" : "Ink", active);
            label.Margin = new Thickness(0, 3, 0, 0);
            label.TextAlignment = TextAlignment.Center;
            stack.Children.Add(label);
            var button = Btn(stack, () => SetTheme(index));
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Margin = new Thickness(3);
            button.Padding = new Thickness(5, 5, 5, 4);
            button.BorderBrush = B(active ? "Blue" : "Line");
            button.Background = B(active ? "Active" : "Control");
            grid.Children.Add(button);
        }
        return grid;
    }
}
