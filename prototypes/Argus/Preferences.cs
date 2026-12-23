using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using BatchPrintCN;
using Microsoft.Win32;

namespace NightPrint;

public partial class Desk
{
    sealed class Preferences
    {
        public System.Collections.Generic.Dictionary<string,DeviceProfile> Profiles {get;set;}=new();
        public bool SetupDone {get;set;}
        public bool AllowAi {get;set;}
        public string DataFolder {get;set;}
        public string HistoryFolder {get;set;}
        public int Theme { get; set; }
        public bool English { get; set; }
        public string Printer { get; set; }
        public string Folder { get; set; }
        public bool AskFolder { get; set; } = true;
        public CloseBehavior Close { get; set; } = CloseBehavior.Exit;
    }

    Preferences preferences = new();
    bool reviewing, exitRequested;
    string settingWarning;
    string OutputFolder => string.IsNullOrWhiteSpace(preferences.Folder) ? AppPaths.PrintoutDir : preferences.Folder;
    static string PreferencePath => Path.Combine(AppPaths.ConfigDir, "desktop-settings.json");

    void LoadPreferences(bool review)
    {
        reviewing = review;
        if (review) return;
        try
        {
            if (File.Exists(PreferencePath))
                preferences = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(PreferencePath)) ?? new();
            else if (File.Exists(AppPaths.SettingsPath))
            {
                // Reuse the portable settings once, never write into the installed client's config.
                SettingsService.Load();
                preferences.Printer = SettingsService.LastPrinter;
                preferences.AskFolder = SettingsService.AskPrintoutEveryTime;
                preferences.Folder = SettingsService.PrintoutDirectory;
                preferences.Close = SettingsService.CloseBehavior;
                preferences.English = SettingsService.Language == AppLanguage.EnUS;
                int index = ThemeService.Builtin.FindIndex(t => t.Name == SettingsService.ThemeName);
                if (index >= 0) preferences.Theme = index == 0 ? 1 : index == 1 ? 0 : index + 1;
            }
        }
        catch (Exception ex) { settingWarning = "读取设置失败  " + ex.Message; }
        theme = Math.Clamp(preferences.Theme, 0, ThemeService.Builtin.Count);
        if (!Enum.IsDefined(preferences.Close)) preferences.Close = CloseBehavior.Exit;
        deviceName = preferences.Printer;
        TrayIcon.ExitRequested = () => { if (!busy) { exitRequested = true; Close(); } };
    }

    void SavePreferences()
    {
        preferences.Theme = theme;
        preferences.Printer = deviceName;
        if (reviewing) return;
        try
        {
            string tmp = PreferencePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(preferences));
            File.Move(tmp, PreferencePath, true);
            settingWarning = null;
        }
        catch (Exception ex) { settingWarning = "设置未保存  " + ex.Message; }
    }

    void SetTheme(int next)
    {
        theme = next;
        SavePreferences();
        ApplyTheme();
    }

    void ApplyPalette(ThemeService.ThemeDef palette)
    {
        Brush Token(string key) => Paint(palette.Tokens[key]);
        Resources["Base"] = Token("bg.window");
        Resources["Surface"] = Token("bg.card");
        Resources["Control"] = Resources["Hover"] = Token("bg.subtle");
        Resources["Stripe"] = Resources["Stage"] = Token("bg.nav");
        Resources["Ink"] = Token("text.primary");
        Resources["Sub"] = Token("text.secondary");
        Resources["Line"] = Token("border");
        Resources["Green"] = Token("status.success");
        Resources["Orange"] = Token("status.warning");
        Resources["Blue"] = Token("accent");
        var accent = ((SolidColorBrush)Resources["Blue"]).Color;
        var bg = ((SolidColorBrush)Resources["Surface"]).Color;
        byte Mix(byte a, byte b) => (byte)((a + 6 * b) / 7);
        Resources["Active"] = new SolidColorBrush(Color.FromRgb(Mix(accent.R,bg.R), Mix(accent.G,bg.G), Mix(accent.B,bg.B)));
    }

    void HandleClose(object sender, CancelEventArgs e)
    {
        if (busy) { e.Cancel = true; return; }
        if (wizard!=null && !preferences.SetupDone) return;
        if (exitRequested || preferences.Close == CloseBehavior.Exit) return;
        e.Cancel = true;
        if (preferences.Close == CloseBehavior.Minimize) { MinimizeToTray(); return; }
        OpenDialog(Local("关闭夜印"));
        Note(Local("当前队列会自动保存。"));
        DialogFooter.Children.Add(ActionButton("取消", CloseDialog));
        DialogFooter.Children.Add(ActionButton("退出程序", () => { exitRequested = true; Close(); }));
        Finish(Local("最小化到托盘"), () => { CloseDialog(); MinimizeToTray(); });
    }

    void MinimizeToTray()
    {
        Application.Current.Resources["s.TrayTip"] = "夜印 NightPrint";
        Application.Current.Resources["s.TrayOpen"] = Local("打开夜印");
        Application.Current.Resources["s.TrayExit"] = Local("退出程序");
        try { TrayIcon.HideToTray(this); }
        catch (Exception) { WindowState = WindowState.Minimized; }
    }

    const string StartupKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string StartupName = "NightPrint";
    static string DesktopPath => Path.Combine(AppContext.BaseDirectory, "NightPrint.exe");
    static void RemoveOwnStartup()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupKey, writable:true);
        if (string.Equals(key?.GetValue(StartupName) as string, $"\"{DesktopPath}\"",StringComparison.OrdinalIgnoreCase))
            key.DeleteValue(StartupName, false);
    }

    bool StartsWithWindows()
    {
        if (reviewing) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupKey);
            return string.Equals(key?.GetValue(StartupName) as string, $"\"{DesktopPath}\"", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    static void WriteStartup(bool enable)
    {
        if (!enable) { RemoveOwnStartup(); return; }
        using var key = Registry.CurrentUser.CreateSubKey(StartupKey);
        key.SetValue(StartupName, $"\"{DesktopPath}\"");
    }

    void ChangeStartup(bool enable)
    {
        if (reviewing) return;
        try
        {
            WriteStartup(enable);
            settingWarning = null;
        }
        catch (Exception ex) { settingWarning = "无法修改启动项  " + ex.Message; }
        DrawSection();
    }

    void BrowseOutput()
    {
        var dialog = new OpenFolderDialog { Title = Local("选择 PDF 输出文件夹") };
        if (Directory.Exists(OutputFolder)) dialog.InitialDirectory = OutputFolder;
        if (dialog.ShowDialog(this) != true) return;
        preferences.Folder = dialog.FolderName;
        SavePreferences();
        DrawSection();
    }

    void OpenLocal(string file, params string[] args)
    {
        if (reviewing) return;
        try
        {
            var info = new ProcessStartInfo(file) { UseShellExecute = true };
            foreach (string arg in args) info.ArgumentList.Add(arg);
            Process.Start(info);
        }
        catch (Exception ex) { Message(Local("无法打开"), ex.Message); }
    }

    void PrinterProperties()
    {
        if (deviceName == null) return;
        OpenLocal(Path.Combine(Environment.SystemDirectory, "rundll32.exe"), "printui.dll,PrintUIEntry", "/e", "/n", deviceName);
    }

}
