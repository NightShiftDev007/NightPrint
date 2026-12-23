using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NightPrint;

public partial class Desk
{
    int fitVersion;
    Document draft;
    bool draftOpen, applyingFit;
    readonly string[] shortFit = { "原始比例", "所有列一页", "所有行一页", "整表一页" };
    readonly string[] fitHints = { "保留工作簿中的打印设置", "横向只占一页，纵向可分页", "纵向只占一页，横向可分页", "每张工作表缩放到单页" };

    int ResetFit()
    {
        applyingFit = draftOpen = false;
        draft = null;
        Paper.Opacity = 1;
        Commit.IsEnabled = !importing;
        Pager.IsEnabled = !printing && !importing;
        FitStrip.Visibility = Visibility.Collapsed;
        FitEngine.Children.Clear();
        FitCards.IsEnabled = true;
        FitCards.Children.Clear();
        return ++fitVersion;
    }

    bool StillViewing(Document doc, int version) => version == fitVersion && current == doc &&
        !busy && section == Section.Print && docs.Contains(doc);

    void Caption(string message, bool error = false)
    {
        FitCaption.Text = Local(message);
        FitCaption.ToolTip = message;
        FitCaption.Foreground = B(error ? "Orange" : "Sub");
    }

    // Render only the chosen file. Native Office exports are deliberately on demand.
    async void CompareFits(Document doc, string[] names, int fit, bool isDraft = false)
    {
        int version = ResetFit();
        draftOpen = isDraft;
        bool quick = doc.ActiveLayout?.Quick == true;
        FitStrip.Visibility = Visibility.Visible;
        if (!doc.SheetDemo && doc.Ext == ".xlsx")
        {
            var engine = new Button { Content = Line(T(quick ? "快速排版" : "WPS / Excel", 12, "Blue"), I(" \uE70D", 10, "Blue")),
                ToolTip = "快速排版使用内置引擎，复杂格式可切换到 WPS / Excel 核对" };
            engine.Padding = new Thickness(5, 1, 5, 1);
            engine.Click += (_, _) => ShowPicker(engine, new[] { "快速排版", "WPS / Excel" }, quick ? 0 : 1,
                i => { if ((i == 0) != quick) ApplyWorkbookLayout(doc, names, fit, i == 0); }, 160);
            engine.IsHitTestVisible = engine.Focusable = !draftOpen;
            FitEngine.Children.Add(engine);
        }

        var thumbs = new Image[4];
        var labels = new TextBlock[4];
        var layouts = new Document.Layout[4];
        void Fill(int index, Document.Layout layout)
        {
            layouts[index] = layout;
            thumbs[index].Source = layout.Thumbnail;
            labels[index].Text = preferences.English ? $"{layout.Pages} pp." : $"{layout.Pages} 页";
        }
        for (int i = 0; i < 4; i++)
        {
            int index = i;
            bool chosen = fit == i;
            var stack = new StackPanel();
            thumbs[i] = new Image { Height = ActualHeight < 730 ? 27 : 40, Stretch = Stretch.Uniform,
                Margin = new Thickness(0, 0, 0, 3), SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(thumbs[i], BitmapScalingMode.HighQuality);
            if (!doc.SheetDemo) stack.Children.Add(thumbs[i]);
            var title = T(shortFit[i], 12, chosen ? "Blue" : "Ink", chosen);
            title.TextAlignment = TextAlignment.Center;
            stack.Children.Add(title);
            labels[i] = T(doc.SheetDemo ? "示例" : quick ? "计算中" : "按需生成", 11, chosen ? "Blue" : "Sub");
            labels[i].TextAlignment = TextAlignment.Center;
            stack.Children.Add(labels[i]);
            var button = Btn(stack, () =>
            {
                if (chooseWorksheetFit != null) chooseWorksheetFit(index);
                else if (doc.SheetDemo) { Remember("表格排版"); doc.Fit = index; DrawPreview(); }
                else ApplyWorkbookLayout(doc, names, index, quick);
            }, fitHints[i] + "。切换排版会重置选页范围。");
            button.Padding = new Thickness(1, 4, 1, 4);
            button.Margin = new Thickness(2, 0, 2, 0);
            button.Background = B(chosen ? "Active" : "Stripe");
            button.BorderBrush = B(chosen ? "Blue" : "Line");
            FitCards.Children.Add(button);
            if (doc.Cached(names, i, quick) is Document.Layout found) Fill(i, found);
        }

        void Describe()
        {
            var selected = layouts[fit];
            string prefix = draftOpen ? Local("试排") + " · " : "";
            string hint = Local(fitHints[fit]);
            if (selected != null)
            {
                if (layouts.All(selected.SameFirstPage)) hint = Local("四种排版页数相同，首页看起来一致");
                else if (fit != 0 && selected.SameFirstPage(layouts[0])) hint = Local("与原比例页数相同，首页看起来一致");
                else if (fit != 0 && layouts[0] is { } original && selected.Pages != original.Pages)
                    hint = preferences.English ? $"{original.Pages} → {selected.Pages} pages" : $"原始 {original.Pages} 页 → {selected.Pages} 页";
            }
            Caption(prefix + hint);
        }
        Describe();
        if (doc.SheetDemo) return;
        doc.TrimLayouts(names);
        if (draftOpen)
        {
            Pager.IsEnabled = false;
            if (layouts[fit] == null)
            {
                Caption(quick ? "正在试排…" : "正在使用本机 Office 试排…");
                Paper.Opacity = .5;
                await Task.Delay(150);
                if (!StillViewing(doc, version)) return;
            }
            try
            {
                var result = await doc.RequestLayout(names, fit, quick);
                if (!StillViewing(doc, version)) return;
                Paper.Opacity = 1;
                Fill(fit, result);
                draft = doc.PreviewLayout(result);
                Sheet.Child = PrintPreview(draft);
                if (Pager.Children[1] is Button { Content: TextBlock text }) text.Text = $"1  /  {draft.Count}";
                Fit();
                Describe();
            }
            catch (Exception ex)
            {
                if (!StillViewing(doc, version)) return;
                Paper.Opacity = 1;
                draft = null;
                Sheet.Child = PrintPreview(doc);
                if (Pager.Children[1] is Button { Content: TextBlock page }) page.Text = $"{doc.Page + 1}  /  {doc.Count}";
                Fit();
                Caption("试排失败，已恢复原预览", true);
                FitCaption.ToolTip = ex.Message;
                labels[fit].Text = "失败";
                return;
            }
        }
        if (!quick || layouts.All(x => x != null)) return;
        await Task.Delay(210);
        for (int i = 0; i < 4; i++)
        {
            if (!StillViewing(doc, version)) return;
            if (layouts[i] != null) continue;
            try
            {
                var ready = await doc.RequestLayout(names, i, quick);
                if (!StillViewing(doc, version)) return;
                Fill(i, ready);
                Describe();
            }
            catch (Exception ex)
            {
                if (!StillViewing(doc, version)) return;
                labels[i].Text = Local("点击重试");
                labels[i].ToolTip = ex.Message;
            }
        }
    }

    async void ApplyWorkbookLayout(Document doc, string[] names, int fit, bool quick)
    {
        if (busy || current != doc) return;
        int version = ++fitVersion;
        applyingFit = true;
        Commit.IsEnabled = false;
        Caption(quick ? "正在应用排版…" : "正在使用 WPS / Excel 排版…");
        try
        {
            var result = await doc.RequestLayout(names, fit, quick);
            if (!StillViewing(doc, version)) return;
            Remember("工作表排版");
            doc.ApplyLayout(result);
            draftOpen = false;
            ClosePicker();
            doc.TrimLayouts(names);
            zoom = 0;
            RefreshAll();
        }
        catch (Exception ex)
        {
            if (!StillViewing(doc, version)) return;
            DrawPreview();
            Caption(ex.Message, true);
        }
        finally
        {
            if (version == fitVersion) { applyingFit = false; Commit.IsEnabled = !importing; }
        }
    }
}
