using System;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using BatchPrintCN;
using Microsoft.Win32;

namespace NightPrint;

public partial class Desk
{
    sealed record UiOptions(int Version,int Theme,bool English,CloseBehavior Close,bool Animations,
        bool AlwaysOnTop,bool StartInTray,bool Notifications);

    void ExportOptions()
    {
        var picker=new SaveFileDialog{FileName="NightPrint-preferences.json",DefaultExt=".json",Filter="JSON|*.json"};
        if(picker.ShowDialog(this)!=true)return;
        try
        {
            if(!picker.FileName.EndsWith(".json",StringComparison.OrdinalIgnoreCase) ||
                SameCommand(picker.FileName,PreferencePath) ||
                picker.FileName.StartsWith(AppPaths.DataDir+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) ||
                picker.FileName.StartsWith(AppPaths.HistoryDir+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) ||
                picker.FileName.StartsWith(AppPaths.ConfigDir+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                throw new IOException("请选择应用数据之外的 JSON 文件。");
            WriteJson(picker.FileName,new UiOptions(1,theme,preferences.English,preferences.Close,
                preferences.Animations,preferences.AlwaysOnTop,preferences.StartInTray,preferences.Notifications));
            StatusNotice("已导出偏好设置");
        }
        catch(Exception ex){Message("导出失败",ex.Message);}
    }
    void ImportOptions()
    {
        var picker=new OpenFileDialog{Filter="JSON|*.json"};
        if(picker.ShowDialog(this)!=true)return;
        try
        {
            if(new FileInfo(picker.FileName).Length>65536)throw new InvalidDataException("配置文件过大");
            var options=JsonSerializer.Deserialize<UiOptions>(File.ReadAllText(picker.FileName));
            if(options==null || options.Version!=1 || options.Theme<0 || options.Theme>ThemeService.Builtin.Count ||
                !Enum.IsDefined(options.Close))throw new InvalidDataException("请选择 NightPrint 导出的偏好文件。");
            Confirm("导入偏好设置","即将应用文件中的外观、语言、关闭行为和通知偏好，保留本机权限与数据。",()=>
            {
                theme=options.Theme;
                preferences.English=options.English;
                preferences.Close=options.Close;
                preferences.CloseChosen=true;
                preferences.Animations=options.Animations;
                Topmost=preferences.AlwaysOnTop=options.AlwaysOnTop;
                preferences.StartInTray=options.StartInTray;
                preferences.Notifications=options.Notifications;
                SavePreferences();ApplyTheme();
            });
        }
        catch(Exception ex){Message("导入失败",ex.Message);}
    }

    UIElement ShortcutRows()
    {
        var list=new StackPanel();
        foreach(var (label,keys) in new[]{
            ("搜索当前页面","Ctrl + F"),("添加文件","Ctrl + O"),("粘贴文件","Ctrl + V"),("保存打印任务","Ctrl + S"),
            ("核对打印清单","Ctrl + P"),("选择列表行","Ctrl + A"),("撤销 / 重做","Ctrl + Z / Y"),("移出队列","Delete"),
            ("适合窗口 / 实际大小","Ctrl + 0 / 1"),("上一个 / 下一个预览面","PgUp / PgDn"),("返回或退出预览","Esc"),("快捷键帮助","F1")})
        {
            var row=SettingRow(label,null,Box(T(keys,13,"Blue",true),new Thickness(10,4,10,4),"Control",6));
            row.Margin=new Thickness(0,4,0,4);list.Children.Add(row);
        }
        return list;
    }
    void ShortcutGuide()
    {
        OpenDialog("快捷键",520);
        ContentStack.Children.Add(ShortcutRows());
        Finish("完成",CloseDialog);
    }
}
