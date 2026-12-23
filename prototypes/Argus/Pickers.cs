using System;
using System.Drawing.Printing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;


namespace NightPrint;

public partial class Desk
{
    Button pickerOwner;
    Border picker;
    Brush ownerBackground;
    int pickerVersion;

    Action onPickerClosed;

    void ClosePicker()
    {
        if (picker == null) return;
        pickerOwner.Background = ownerBackground;
        PickerLayer.Children.Clear();
        picker = null;
        pickerOwner = null;
        pickerVersion++;
        onPickerClosed?.Invoke();
        onPickerClosed = null;
    }

    void SetUpPickers()
    {
        Deactivated += (_, _) => ClosePicker();
        PreviewMouseDown += (_, _) =>
        {
            if (chooseWorksheetFit != null && FitCards.IsMouseOver) return;
            if (picker != null && !picker.IsMouseOver && !pickerOwner.IsMouseOver) ClosePicker();
        };
        PreviewMouseWheel += (_, _) => { if (picker != null && !picker.IsMouseOver) ClosePicker(); };
    }

    void ShowPicker(Button anchor, string[] choices, int selected, Action<int> apply, double width = 158, bool below = false)
    {
        if (pickerOwner == anchor) { ClosePicker(); return; }
        ClosePicker();
        var list = new StackPanel();
        var menu = new Border
        {
            Width = Math.Max(anchor.ActualWidth, width), CornerRadius = new CornerRadius(9),
            Background = B("Surface"), BorderBrush = B("Line"), BorderThickness = new Thickness(1),
            Padding = new Thickness(4),
            Child = new ScrollViewer { Content = list, MaxHeight = 286, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        for (int i = 0; i < choices.Length; i++)
        {
            int index = i;
            bool active = i == selected;
            var check = I("\uE73E", 13, "Blue");
            check.Margin = new Thickness(3, 0, 11, 0);
            check.Opacity = active ? 1 : 0;
            var item = new DockPanel();
            item.Children.Add(check);
            item.Children.Add(T(choices[i], 14, active ? "Blue" : "Ink", active));
            var button = Btn(item, () =>
            {
                ClosePicker();
                anchor.Focus();
                apply?.Invoke(index);
            }, choices[i].Length > 23 ? choices[i] : null);
            button.IsEnabled = apply != null;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Height = 36;
            button.Margin = new Thickness(0, 1, 0, 1);
            if (active) button.Background = B("Active");
            list.Children.Add(button);
        }
        PlacePicker(anchor, menu, below);
        KeyboardNavigation.SetDirectionalNavigation(list, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetTabNavigation(list, KeyboardNavigationMode.Cycle);
        if (apply != null && list.Children.Count > 0) list.Children[Math.Max(0, selected)].Focus();
    }

    void PlacePicker(Button anchor, Border menu, bool below)
    {
        picker = menu;
        pickerOwner = anchor;
        ownerBackground = anchor.Background;
        anchor.Background = B("Active");
        PickerLayer.Children.Add(menu);
        var origin = anchor.TranslatePoint(new Point(), PickerLayer);
        double down = origin.Y + anchor.ActualHeight + 5;
        double roomBelow = Math.Max(0, PickerLayer.ActualHeight - down - 10);
        double roomAbove = Math.Max(0, origin.Y - 17);
        menu.Measure(new Size(menu.Width, double.PositiveInfinity));
        double desired = menu.DesiredSize.Height;
        if (below && desired > roomBelow && roomAbove > roomBelow) below = false;
        menu.MaxHeight = below ? roomBelow : roomAbove;
        menu.Measure(new Size(menu.Width, menu.MaxHeight));
        Canvas.SetLeft(menu, Math.Clamp(origin.X, 10, Math.Max(10, PickerLayer.ActualWidth - menu.Width - 10)));
        Canvas.SetTop(menu, below ? down : Math.Max(10, origin.Y - menu.DesiredSize.Height - 7));
        var offset = new TranslateTransform();
        menu.RenderTransform = offset;
        if(preferences.Animations) offset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(below ? -5 : 6, 0, TimeSpan.FromMilliseconds(115))
            { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        KeyboardNavigation.SetTabNavigation(menu, KeyboardNavigationMode.Cycle);
    }

    void PickDevice() => PickDeviceAt((Button)Options.Children[0]);

    async void PickDeviceAt(Button anchor, bool localDevice = false)
    {
        if (!live && !localDevice)
        {
            ShowPicker(anchor, printers, printer, i => { printer = i; DrawFooter(); }, 265);
            return;
        }
        if (pickerOwner == anchor) { ClosePicker(); return; }
        ShowPicker(anchor, new[] { "正在读取打印机…" }, -1, null, 320, localDevice);
        int request = pickerVersion;
        string[] names;
        try { names = await Task.Run(() => PrinterSettings.InstalledPrinters.Cast<string>().OrderBy(s => s).ToArray()); }
        catch (Exception) { names = Array.Empty<string>(); }
        if (request != pickerVersion || anchor != pickerOwner) return;
        ClosePicker();
        if (names.Length == 0)
        {
            ShowPicker(anchor, new[] { "未找到可用的 Windows 打印机" }, -1, null, 320, localDevice);
            return;
        }
        names=names.OrderByDescending(n=>Profile(n).Favorite).ToArray();
        ShowPicker(anchor, names.Select(Friendly).ToArray(), Array.IndexOf(names, deviceName), i =>
        {
            if (live) SelectPrinter(names[i]);
            else { deviceName=names[i];SavePreferences();DrawFooter(); }
            if (section == Section.Settings) DrawSection();
        }, 345, localDevice);
    }

    void AddFooterOption(string icon, string caption, string[] choices, int selected, Action<int> apply, double width = 158)
    {
        var glyph = I(icon, 16, "Sub");
        glyph.Visibility = ActualWidth is > 0 and < 1070 ? Visibility.Collapsed : Visibility.Visible;
        var inner = Line(glyph, new Border { Margin = Pad, Child = T(caption) }, I("\uE70E", 10, "Sub"));
        var button = new Button { Content = inner, Height = 38, VerticalAlignment = Middle };
        button.Click += (_, _) => ShowPicker(button, choices, selected, i =>
        {
            Remember("打印设置");
            apply(i);
            Totals();
            DrawPreview();
        }, width);
        double pad = ActualWidth < 1140 ? 4 : 10;
        button.Padding = new Thickness(pad, 2, pad, 2);
        Options.Children.Add(button);
    }
}
