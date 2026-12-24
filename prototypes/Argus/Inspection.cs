using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    bool showSourceEdges;
    readonly System.Collections.Generic.List<Canvas> sourceEdgeLayers = new();

    void MarkEdges(Grid content, Document doc, int index)
    {
        var report = doc.Scan?.Pages.FirstOrDefault(p => p.Index == index);
        if (report == null || report.WidthMm <= 0 || report.HeightMm <= 0 ||
            (!showSourceEdges && report.Kind == PageOverflowKind.NearEdge)) return;
        var layer = new Canvas { IsHitTestVisible = false };
        foreach (var rect in PreviewWindow.HatchRects(report, report.WidthMm, report.HeightMm, OverflowScan.UnprintableBandMm))
        {
            var stripe = new Border { Width = rect.Wmm * content.Width / report.WidthMm,
                Height = rect.Hmm * content.Height / report.HeightMm, Background = PreviewWindow.HatchBrush() };
            Canvas.SetLeft(stripe, rect.Xmm * content.Width / report.WidthMm);
            Canvas.SetTop(stripe, rect.Ymm * content.Height / report.HeightMm);
            layer.Children.Add(stripe);
        }
        content.Children.Add(layer);
        if (report.Kind == PageOverflowKind.NearEdge) sourceEdgeLayers.Add(layer);
    }

    string LayoutSummary(Document doc)
    {
        if (doc.Scan?.Scanned != true) return doc.Scan?.Error ?? "未完成体检";
        int near = doc.Scan.Pages.Count(p => p.Kind == PageOverflowKind.NearEdge);
        string summary = $"原稿检查 {doc.Scan.ScannedPages}/{doc.Count} 页";
        if (doc.Scan.BeyondPageCount > 0) summary += $"  ·  {doc.Scan.BeyondPageCount} 页超出原稿边界";
        if (near > 0) summary += $"  ·  {near} 页内容靠近原稿边缘（{OverflowScan.UnprintableBandMm} mm 参考带），不代表打印会裁切。";
        if (doc.SourceLayout?.Found == true)
            summary += "  ·  " + PreviewWindow.WarningText(null, doc.SourceLayout, key => Application.Current.TryFindResource(key) as string ?? key);
        return summary;
    }

    static bool SourceWarning(Document doc) => doc.Scan?.BeyondPageCount > 0 || doc.SourceLayout?.Found == true;

    void DrawInspection(bool showEdges)
    {
        showSourceEdges = showEdges;
        try { DrawPreview(); }
        finally { showSourceEdges = false; }
    }

    async void InspectLayout(Document doc, bool showPanel = true)
    {
        if (busy || !doc.IsPagePreview) return;
        if (doc.Scan == null)
        {
            busy = true;
            LayoutRoot.IsEnabled = false;
            PreviewHeading.Text = "检查中…";
            try
            {
                await Task.Run(doc.Inspect);
            }
            catch (Exception ex) { doc.Scan = OverflowScan.Fail(ex.Message); }
            finally { busy = false; LayoutRoot.IsEnabled = true; PreviewHeading.Text = Local("打印预览"); }
        }
        if (showPanel && doc.Scan.HasOverflow) doc.Page = doc.Scan.Pages[0].Index;
        DrawInspection(showPanel);
        if (!showPanel) return;
        var panel = new DockPanel();
        var bar = new DockPanel();
        var close = Tool("\uE8BB", "关闭", HidePages);
        DockPanel.SetDock(close, Dock.Right);
        bar.Children.Add(close);
        bar.Children.Add(T("版面体检", 16, "Ink", true));
        DockPanel.SetDock(bar, Dock.Top);
        panel.Children.Add(bar);
        var info = T(LayoutSummary(doc), 13, SourceWarning(doc) ? "Orange" : "Sub");
        info.TextWrapping = TextWrapping.Wrap;
        info.Margin = new Thickness(5, 10, 5, 15);
        DockPanel.SetDock(info, Dock.Top);
        panel.Children.Add(info);
        var list = new StackPanel();
        foreach (var problem in doc.Scan.Pages)
        {
            string kind = problem.Kind == PageOverflowKind.BeyondPage ? "原稿超界" : "靠近原稿边缘";
            var item = Btn(T($"第 {problem.Page} 页     {problem.WorstEdgeText} {kind}    ·    查看标注", 14, "Blue"),
                () =>
                {
                    doc.Page = problem.Index;
                    DrawInspection(true);
                    Thumbnails.Child = panel;
                    Thumbnails.Visibility = Visibility.Visible;
                });
            item.HorizontalAlignment = HorizontalAlignment.Left;
            list.Children.Add(item);
        }
        var actions = Line(ActionButton("文件参数", () => EditFile(doc)), ActionButton("查看预览", DrawPreview, null, true));
        DockPanel.SetDock(actions, Dock.Bottom);
        panel.Children.Add(actions);
        panel.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Thumbnails.Child = panel;
        Thumbnails.Visibility = Visibility.Visible;
    }
}
