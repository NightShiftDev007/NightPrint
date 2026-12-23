using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    double Ratio => Effective(current).Paper switch
    {
        System.Drawing.Printing.PaperKind.Letter => 8.5 / 11,
        System.Drawing.Printing.PaperKind.Legal => 8.5 / 14,
        _ => 210d / 297
    };
    bool Landscape(Document d)
    {
        var opt = Effective(d);
        if (opt.Orientation != OrientationMode.Auto) return opt.Orientation == OrientationMode.Landscape;
        if (d?.Picture == true)
        {
            bool landscape = d.Photo == null || d.Photo.PixelWidth > d.Photo.PixelHeight;
            return landscape ^ (d.Angle(opt) is 90 or 270);
        }
        if (opt.Booklet || opt.PagesPerSheet > 1) return opt.Booklet || opt.PagesPerSheet is 2 or 6;
        if (!busy && d?.File != null && d.IsPagePreview && d.Page != 0)
        {
            lock (Document.PdfGate)
                if (PdfRaster.PageSize(d.PrintablePath, d.Page, out double w, out double h, d.PdfPassword)) return w > h;
        }
        if (d?.Scan?.Scanned == true) return d.Scan.WidthMm > d.Scan.HeightMm;
        return d?.SourceWide ?? false;
    }
    readonly string[] fitNames = { "原始比例", "所有列放在一页", "所有行放在一页", "整张表放在一页" };

    GridLength queueWidth;

    void ToggleFocus()
    {
        if (!focus) queueWidth = LeftColumn.Width;
        focus = !focus;
        Queue.Visibility = Split.Visibility = Metrics.Visibility = focus ? Visibility.Collapsed : Visibility.Visible;
        LeftColumn.MinWidth = focus ? 0 : 570;
        LeftColumn.Width = focus ? new GridLength(0) : queueWidth;
        Gap.Width = new GridLength(focus ? 0 : 12);
        DrawPreview();
    }

    SheetOrder sheetOrder;
    int displayedIndex, displayedCount;

    void PageBy(int delta)
    {
        if (current == null || displayedCount == 0 || busy) return;
        int index = Math.Clamp(displayedIndex + delta, 0, displayedCount - 1);
        int source = sheetOrder?.FirstPage(index) ?? index;
        if (source >= 0) current.Page = source;
        DrawPreviewAt(index);
    }

    void Fit()
    {
        if (current == null || Viewport.ActualWidth <= 38 || Viewport.ActualHeight <= 38) return;
        double aspect = Landscape(draft ?? current) ? 1 / Ratio : Ratio;
        double w = Math.Min(Viewport.ActualWidth - 38, (Viewport.ActualHeight - 38) * aspect);
        double width = horizontalWidth();
        Paper.Width = zoom == 0 ? w : width * zoom / 100;
        Paper.Height = Paper.Width / aspect;
        if (percent != null) percent.Text = $"{Paper.Width / width * 100:0}%";
        PositionPage(zoom == 0 ? default : pageOffset);
        double horizontalWidth()
        {
            double shortSide = PaperShortSide(Effective(current)) * 96 / 25.4;
            return aspect > 1 ? shortSide * aspect : shortSide;
        }
    }

    static double PaperShortSide(PrintOptions opt) => opt.Paper switch
    {
        System.Drawing.Printing.PaperKind.A3 => 297,
        System.Drawing.Printing.PaperKind.A5 => 148,
        System.Drawing.Printing.PaperKind.B5 => 182,
        System.Drawing.Printing.PaperKind.Letter or System.Drawing.Printing.PaperKind.Legal => 215.9,
        _ => 210
    };

    void UpdatePreviewName(Document d)
    {
        string reason = d == null ? "" : !d.Included ? "未勾选" : d.InvalidRange != null ? "页码无效" :
            d.Skipped.Contains(d.Page) || ExcludedByParity(d) ? "此页未选" : "";
        PreviewName.Visibility = d == null ? Visibility.Collapsed : Visibility.Visible;
        PreviewName.Text = d == null ? "" : (reason.Length > 0 ? Local(reason) + " · " : "") + d.Name;
        PreviewName.Foreground = B(reason.Length > 0 ? "Orange" : "Sub");
        PreviewName.ToolTip = d?.File ?? d?.Name;
    }

    bool ExcludedByParity(Document d)
    {
        var options = Effective(d);
        return !d.Picture && !options.Booklet && options.PageParity != PageParityMode.All
            && d.Page % 2 != (options.PageParity == PageParityMode.Odd ? 0 : 1);
    }

    bool JumpToPage(Document doc, string value)
    {
        if (current != doc || busy || !int.TryParse(value.Normalize(System.Text.NormalizationForm.FormKC), out int page)
            || page < 1 || page > displayedCount) return false;
        Pan.Focus();
        PageBy(page - 1 - displayedIndex);
        return true;
    }

    FrameworkElement PageNavigator(Document doc)
    {
        int index = displayedIndex, total = displayedCount;
        string suffix = sheetOrder == null ? "" : preferences.English ? " sides" : " 面";
        if (total <= 1) return T($"1  /  1{suffix}", 13, "Sub");
        var field = PageEntry((index + 1).ToString(), preferences.English
            ? $"Enter a number (1–{total}) and press Enter" : $"输入 1–{total}，按回车跳转");
        field.TextAlignment = TextAlignment.Center;
        field.Padding = new Thickness(1, 0, 1, 0);
        field.Width = Math.Clamp(total.ToString().Length * 8 + 12, 32, 60);
        field.Foreground = B(doc.Skipped.Contains(doc.Page) || ExcludedByParity(doc) ? "Orange" : "Ink");
        field.GotKeyboardFocus += (_, _) => { field.SelectAll(); field.BorderBrush = B("Blue"); };
        field.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!field.IsKeyboardFocused) { field.Focus(); e.Handled = true; }
        };
        field.LostKeyboardFocus += (_, _) =>
        {
            field.Text = (index + 1).ToString();
            field.BorderBrush = B("Line");
        };
        field.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            e.Handled = true;
            if (JumpToPage(doc, field.Text)) return;
            field.BorderBrush = B("Orange");
            field.SelectAll();
        };
        return Line(field, T($"  /  {total}{suffix}", 13, "Sub"));
    }

    TextBlock percent;
    void DrawPreview() => DrawPreviewAt(null);

    void DrawPreviewAt(int? requestedSide)
    {
        ResetPreviewMouse();
        ResetFit();
        HidePages();
        var d = current;
        sheetOrder = OrderFor(d);
        displayedCount = sheetOrder?.Sides ?? d?.Count ?? 0;
        displayedIndex = sheetOrder == null ? d?.Page ?? 0 :
            requestedSide.HasValue ? Math.Clamp(requestedSide.Value, 0, displayedCount - 1) : sheetOrder.SideFor(d.Page);
        if (sheetOrder != null && (d.Skipped.Contains(d.Page) || ExcludedByParity(d)))
            d.Page = Math.Max(0, sheetOrder.FirstPage(displayedIndex));
        UpdatePreviewName(d);
        Empty.Text = section == Section.Print && docs.Count > 0 && Query.Text.Trim().Length != 0
            ? Local("未找到匹配的文件") : Local("选择文件查看预览");
        ViewButtons.Children.Clear();
        PageTools.Children.Clear();
        Pager.Children.Clear();
        PageConfig.Children.Clear();
        Paper.Visibility = d == null ? Visibility.Collapsed : Visibility.Visible;
        Empty.Visibility = d == null ? Visibility.Visible : Visibility.Collapsed;
        Sheet.Child = null;
        WordNote.Visibility = d?.WordWithoutMarkup == true ? Visibility.Visible : Visibility.Collapsed;
        WordSummary.Text = Local("最终正文 · 不打印批注和修订标记");
        WordNote.ToolTip = Local("保留修订后的文字、页眉和页脚。原文件及其审阅记录不会更改。");
        Paper.BorderBrush = B("Blue");
        Paper.BorderThickness = new Thickness(d?.WordWithoutMarkup == true ? 1 : 0);
        if (d == null)
        {
            if (focus) ViewButtons.Children.Add(Tool("\uE73F", "退出大图预览 (Esc)", ToggleFocus));
            return;
        }
        if (d.File != null && (d.Picture || d.IsPagePreview))
        {
            var ocr = Btn(T("OCR",12,"Blue",true), () => InspectText(d,d.Page), "离线识别当前页文字");
            ocr.Padding = new Thickness(5,5,5,5);
            ViewButtons.Children.Add(ocr);
        }
        ViewButtons.Children.Add(Tool("\uE738", "缩小", () => ZoomStep(-1), "Ink", 13));
        percent = T("", 13);
        percent.Width = 46;
        percent.TextAlignment = TextAlignment.Center;
        var reset = Btn(percent, () => SetZoom(zoom == 0 ? 100 : 0), "滚轮缩放 · 左键拖动 · 双击适合窗口\nCtrl+0 适合窗口 · Ctrl+1 实际大小");
        reset.Padding = new Thickness(0);
        ViewButtons.Children.Add(reset);
        ViewButtons.Children.Add(Tool("\uE710", "放大", () => ZoomStep(1), "Ink", 13));
        if (live && d.IsPagePreview)
        {
            var scan = Tool("\uE9D9", d.Scan == null ? "版面体检" : LayoutSummary(d), () => InspectLayout(d),
                d.Scan == null ? "Sub" : d.Scan.HasOverflow || d.SourceLayout?.Found == true ? "Orange" : "Green");
            ViewButtons.Children.Add(scan);
        }
        else ViewButtons.Children.Add(Divider());
        ViewButtons.Children.Add(Tool("\uE7AD", "顺时针旋转", () => { Remember("旋转"); d.Rotation = (d.Angle(Effective(d)) + 90) % 360; d.AutoRotate = false; DrawPreview(); }));
        ViewButtons.Children.Add(Tool(focus ? "\uE73F" : "\uE740", focus ? "退出大图预览 (Esc)" : "大图预览", ToggleFocus));
        PageTools.Children.Add(Btn(Line(I("\uECA5", 15, "Blue"), T(d.SheetDemo ? "  工作表" : "  选页", 13, "Blue")), ChoosePages));
        var prev = Tool("\uE76B", "上一页", () => PageBy(-1), "Ink", 12);
        var next = Tool("\uE76C", "下一页", () => PageBy(1), "Ink", 12);
        prev.IsEnabled = displayedIndex > 0;
        next.IsEnabled = displayedIndex < displayedCount - 1;
        Pager.Children.Add(prev);
        Pager.Children.Add(PageNavigator(d));
        Pager.Children.Add(next);
        if (d.Picture) PageConfig.Children.Add(Btn(T(d.AutoRotate ? "✓ 自动旋转" : "自动旋转", 13, d.AutoRotate ? "Blue" : "Sub"), () =>
        {
            Remember("自动旋转");
            d.AutoRotate = !d.AutoRotate;
            d.Rotation = 0;
            DrawPreview();
        }, "按图片与纸张方向自动调整，手动旋转后关闭"));
        else if (!d.Excel) PageConfig.Children.Add(Btn(T(Effective(d).PaperDisplayName + Local(Landscape(d) ? "  横向" : "  纵向"), 12, "Blue"), () => EditFile(d), Effective(d).Summary()));
        if (d.Excel && !busy && !focus && section == Section.Print)
            CompareFits(d, d.SelectedSheets, d.Fit);
        Sheet.Child = PrintPreview(d, sheetOrder, displayedIndex);
        Paper.BeginAnimation(OpacityProperty, !preferences.Animations ? null : new DoubleAnimation(.6, 1, TimeSpan.FromMilliseconds(150)));
        Fit();
    }

    FrameworkElement PageVisual(Document d, int page, bool thumbnail, double cellW = 0, double cellH = 0)
    {
        var options = Effective(d);
        bool horizontal = Landscape(d);
        var root = new Grid { Width = horizontal ? 840 : 840 * Ratio, Height = horizontal ? 840 * Ratio : 840,
            Background = Brushes.White, ClipToBounds = true };
        if (cellW > 0) { root.Width = cellW; root.Height = cellH; }
        ImageSource source = d.Photo;
        if (d.File != null && d.IsPagePreview)
        {
            PageRaster bitmap;
            lock (Document.PdfGate) bitmap = PdfRaster.Rasterize(d.PrintablePath, page, thumbnail ? 15 : cellW > 0 ? 72 : 135, d.PdfPassword);
            if (bitmap != null)
                source = BitmapSource.Create(bitmap.Width, bitmap.Height, 96, 96, PixelFormats.Bgr32, null, bitmap.Pixels, bitmap.Stride);
        }
        else if (source == null) source = SamplePage(d, page);
        if (source == null)
        {
            var warning = T("此页无法预览", 22, "#606E80");
            warning.HorizontalAlignment = Center;
            root.Children.Add(warning);
        }
        else
        {
            if (options.Color == ColorMode.BlackWhite)
            {
                if (source is DrawingImage drawing)
                {
                    var visual = new DrawingVisual();
                    using (var dc = visual.RenderOpen()) dc.DrawImage(drawing, new Rect(0, 0, drawing.Width, drawing.Height));
                    var target = new RenderTargetBitmap((int)drawing.Width, (int)drawing.Height, 96, 96, PixelFormats.Pbgra32);
                    target.Render(visual);
                    source = target;
                }
                source = new FormatConvertedBitmap((BitmapSource)source, PixelFormats.Gray8, null, 0);
            }
            var img = new Image { Source = source, Stretch = Stretch.Fill };
            var content = new Grid { Width = Math.Max(1,source.Width), Height = Math.Max(1,source.Height) };
            content.Children.Add(img);
            if (!thumbnail)
            {
                MarkEdges(content, d, page);
                if (d.TextMargins != null && cellW == 0) DrawTextMargins(content, d.TextMargins, page);
            }
            var view = new Viewbox { Child = content, Stretch = options.EffectiveScale == ScaleMode.StretchFill ? Stretch.Fill : Stretch.Uniform,
                LayoutTransform = new RotateTransform(d.Angle(options)) };
            if (!thumbnail && options.EffectiveScale is ScaleMode.None or ScaleMode.ShrinkOnly)
            {
                bool flip = d.Angle(options) is 90 or 270;
                double scale = 840 * Ratio * 25.4 / PaperShortSide(options);
                double dpi = d.Photo != null ? 96 : d.File == null ? 72 : cellW > 0 ? 72 : 135;
                double naturalW = d.NaturalWidth > 0 ? d.NaturalWidth : source.Width / dpi;
                double naturalH = d.NaturalHeight > 0 ? d.NaturalHeight : source.Height / dpi;
                double ratio = Math.Min(root.Width / (flip ? naturalH : naturalW), root.Height / (flip ? naturalW : naturalH));
                double factor = scale / ratio;
                if (options.EffectiveScale == ScaleMode.ShrinkOnly) factor = Math.Min(1, factor);
                view.RenderTransformOrigin = new Point(.5, .5);
                view.RenderTransform = new ScaleTransform(factor, factor);
            }
            if (!thumbnail && options.EffectiveScale == ScaleMode.Custom)
            {
                double factor = options.ScalePercent / 100d;
                view.RenderTransformOrigin = new Point(.5, .5);
                view.RenderTransform = new ScaleTransform(factor, factor);
            }
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            root.Children.Add(view);
        }
        bool excluded = !d.Picture && !options.Booklet &&
            (options.PageParity == PageParityMode.Odd && page % 2 == 1 || options.PageParity == PageParityMode.Even && page % 2 == 0);
        if (!thumbnail && (excluded || d.Skipped.Contains(page) || !d.Enabled))
            root.Children.Add(new Border { Background = Paint("#E34B5060"), Padding = new Thickness(16, 6, 16, 6),
                Child = T("此页不打印", 24, "#FFFFFF"), HorizontalAlignment = Center, VerticalAlignment = VerticalAlignment.Top });
        return root;
    }

    // Preview-only corner marks follow the document through zoom, scaling and rotation.
    void DrawTextMargins(Grid content, WordMargins m, int page)
    {
        double w = content.Width, h = content.Height;
        if (Math.Abs(w / h - (double)m.Width / m.Height) > .015) return;
        bool reverse = m.Mirror && page % 2 == 1;
        double left = w * (reverse ? m.Right : m.Left) / m.Width;
        double right = w * (reverse ? m.Left : m.Right) / m.Width;
        double top = h * m.Top / m.Height, bottom = h * m.Bottom / m.Height;
        var corners = new StreamGeometry();
        using (var pen = corners.Open())
        {
            foreach (int x in new[] { -1, 1 })
            foreach (int y in new[] { -1, 1 })
            {
                var point = new Point(x < 0 ? left : w - right, y < 0 ? top : h - bottom);
                double length = w * .027;
                pen.BeginFigure(point + new Vector(x * length, 0), false, false);
                pen.LineTo(point, true, false);
                pen.LineTo(point + new Vector(0, y * length), true, false);
            }
        }
        corners.Freeze();
        content.Children.Add(new System.Windows.Shapes.Path
        {
            Data = corners, Stroke = Paint("#90849AAF"), StrokeThickness = Math.Max(1, w / 480),
            IsHitTestVisible = false, Stretch = Stretch.None
        });
        content.ToolTip = Local("四角线表示文档正文页边距，仅在预览中显示。");
    }

    // Draw the bundled examples as vectors, independent of Office and printer drivers.
    DrawingImage SamplePage(Document d, int page)
    {
        var group = new DrawingGroup();
        using var g = group.Open();
        const string navy = "#102C51", blue = "#1266EF", muted = "#697B91", white = "#FFFFFF";
        var face = new FontFamily("Segoe UI, Microsoft YaHei UI");
        void Rect(double x, double y, double w, double h, string ink) => g.DrawRectangle(B(ink), null, new Rect(x, y, w, h));
        void Text(string str, double x, double y, double size, string ink = navy, bool bold = false)
        {
            var font = new Typeface(face, FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
            var text = new FormattedText(str, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, font, size, B(ink), 1);
            text.MaxTextWidth = Math.Max(10, 580 - x);
            text.MaxLineCount = 1;
            text.Trimming = TextTrimming.CharacterEllipsis;
            g.DrawText(text, new Point(x, y));
        }
        void Shape(string data, string ink) => g.DrawGeometry(B(ink), null, Geometry.Parse(data));
        Rect(0, 0, 594, 840, white);
        if (d.Picture || d.Ext == ".pptx" && !d.Placeholder)
        {
            g.DrawRectangle(new LinearGradientBrush(Color.FromRgb(60,143,226), Color.FromRgb(255,213,176), 90), null, new Rect(0, 0, 594, 334));
            g.DrawEllipse(B("#FFEBBC"), null, new Point(425, 145), 56, 56);
            Shape("M0,240 L98,117 146,173 214,126 391,245 556,152 594,182 V334 H0Z", "#6586B9");
            Shape("M0,225 L76,183 256,282 435,215 512,227 594,168 V334 H0Z", "#2F578A");
            Shape("M0,246 Q172,334 360,266 L594,224 V334 H0Z", "#153556");
            if (d.Ext == ".pptx") Text(page == 0 ? "品牌视觉升级方案" : $"设计提案  /  {page + 1:00}", 46, 44, 36, white, true);
            group.ClipGeometry = Geometry.Parse("M0,0 H594 V334 H0Z");
            return new DrawingImage(group);
        }
        for (int i = 0; i < 3; i++) Rect(42 + i * 10, 51 - i * 6, 7, 12 + i * 6, blue);
        Text("NORTHLINE", 82, 39, 17, navy, true);
        Text("2026     /     BUSINESS", 419, 41, 12, muted, true);
        Rect(42, 84, 510, 1, "#CBD8E8");
        bool report = d == docs.FirstOrDefault(x => x.File == null && x.Name.Contains("年度经营"));
        string name = System.IO.Path.GetFileNameWithoutExtension(d.Name);
        if (report && page == 0)
        {
            Text("2026 年度经营分析报告", 40, 113, 41, navy, true);
            Text("ANNUAL BUSINESS REPORT     /     FY 2026", 44, 178, 15, blue, true);
            g.DrawRectangle(new LinearGradientBrush(Color.FromRgb(9, 37, 96), Color.FromRgb(23, 120, 240), 335), null, new Rect(0, 243, 594, 250));
            Shape("M0,421 C150,246 258,566 594,258 L594,493 H0Z", "#257BF6");
            Shape("M0,365 C225,570 322,271 594,341 V493 H0Z", "#1351BA");
            Shape("M0,415 C202,607 368,206 594,322 C370,265 200,631 0,434Z", "#50D5FB");
            for (int i = 0; i < 32; i++)
            {
                var path = new StreamGeometry();
                using (var c = path.Open())
                {
                    c.BeginFigure(new Point(0, 312 + i * 4), false, false);
                    c.BezierTo(new Point(182, 546 - i * 5), new Point(413, 254 + i * 11), new Point(594, 249 + i * 4), true, true);
                }
                g.DrawGeometry(null, new Pen(B("#7791EDFF"), 1.15), path);
            }
            Text("01    经营概览", 42, 531, 23, navy, true);
            Rect(42, 582, 510, 100, "#F0F5FC");
            string[] labels = { "营业收入", "同比增长", "年度目标达成率" };
            string[] values = { "¥ 8,620 万", "+ 18.6%", "106.2%" };
            for (int i = 0; i < 3; i++)
            {
                Text(labels[i], 59 + i * 171, 599, 14, muted);
                Text(values[i], 58 + i * 171, 625, 24, blue, true);
            }
            Text("本年度各业务板块保持稳定增长，整体收入及交付规模均超过预期。", 42, 709, 15, muted);
        }
        else
        {
            string caption = d.Sheets != null ? d.Sheets[page] : report ? $"经营分析   /   {page + 1:00}" : name;
            Text(caption, 40, 118, 32, navy, true);
            Text(d.Placeholder ? "排版示意   /   未加载 Office 正文" : $"2026 年度资料     /     {page + 1:00}", 42, 176, 16, blue);
            if (d.Excel || report || name.Contains("报销"))
            {
                if (d.Excel) Text(fitNames[d.Fit], 380, 180, 13, muted);
                var scale = d.Fit switch { 1 => .88, 2 => .78, 3 => .72, _ => 1.0 };
                g.PushTransform(new ScaleTransform(scale, scale, 42, 225));
                var header = new[] { "业务单元", "第一季度", "第二季度", "第三季度", "第四季度" };
                var regions = new[] { "北京", "上海", "杭州", "广州", "深圳", "南京", "成都", "苏州", "武汉", "合肥", "天津", "重庆" };
                Rect(42, 225, 510, 40, d.Excel ? "#138261" : blue);
                for (int col = 0; col < 5; col++) Text(header[col], 56 + col * 101, 234, 15, white, true);
                for (int r = 0; r < regions.Length; r++)
                {
                    if (r % 2 == 0) Rect(42, 265 + r * 38, 510, 38, "#EFF5FA");
                    Text(regions[r], 56, 275 + r * 38, 15);
                    for (int col = 1; col < 5; col++)
                        Text($"{(r * 9871 + page * 1397 + col * 5611) % 23000 + 5000:N0}", 56 + col * 101, 275 + r * 38, 15, muted);
                }
                g.Pop();
            }
            else
            {
                for (int j = 0; j < 3; j++)
                {
                    Text($"0{j + 1}   " + new[] { "项目目标", "工作内容与安排", "交付及验收" }[j], 42, 228 + 170 * j, 19, navy, true);
                    for (int i = 0; i < 4; i++) Rect(42, 277 + 170 * j + 24 * i, i == 3 ? 287 : 496 - (j + i) * 8, 7, "#DCE4EE");
                }
            }
        }
        Rect(42, 768, 510, 1, "#CBD8E8");
        Text("NORTHLINE     /     内部资料", 42, 786, 12, muted);
        Text($"{page + 1:00}    /    {d.Count:00}", 495, 786, 12, muted);
        return new DrawingImage(group);
    }
}
