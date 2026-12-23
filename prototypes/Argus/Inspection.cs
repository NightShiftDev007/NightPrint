using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    static void MarkEdges(Grid content, Document doc, int index)
    {
        var report = doc.Scan?.Pages.FirstOrDefault(p => p.Index == index);
        if (report == null || report.WidthMm <= 0 || report.HeightMm <= 0) return;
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
    }

    string LayoutSummary(Document doc)
    {
        if (doc.Scan?.Scanned != true) return doc.Scan?.Error ?? "未完成体检";
        string warning = PreviewWindow.WarningText(doc.Scan, doc.SourceLayout, key => Application.Current.TryFindResource(key) as string ?? key);
        return $"已检查 {doc.Scan.ScannedPages}/{doc.Count} 页  ·  " + (string.IsNullOrWhiteSpace(warning) ? "未发现贴边或超界" : warning);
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
        DrawPreview();
        if (!showPanel) return;
        var panel = new DockPanel();
        var bar = new DockPanel();
        var close = Tool("\uE8BB", "关闭", HidePages);
        DockPanel.SetDock(close, Dock.Right);
        bar.Children.Add(close);
        bar.Children.Add(T("版面体检", 16, "Ink", true));
        DockPanel.SetDock(bar, Dock.Top);
        panel.Children.Add(bar);
        var info = T(LayoutSummary(doc), 13, doc.Scan.HasOverflow ? "Orange" : "Sub");
        info.TextWrapping = TextWrapping.Wrap;
        info.Margin = new Thickness(5, 10, 5, 15);
        DockPanel.SetDock(info, Dock.Top);
        panel.Children.Add(info);
        var list = new StackPanel();
        foreach (var problem in doc.Scan.Pages)
        {
            string kind = problem.Kind == PageOverflowKind.BeyondPage ? "超界" : "贴边";
            var item = Btn(T($"第 {problem.Page} 页     {problem.WorstEdgeText} {kind}    ·    查看标注", 14, "Blue"),
                () => { doc.Page = problem.Index; DrawPreview(); });
            item.HorizontalAlignment = HorizontalAlignment.Left;
            list.Children.Add(item);
        }
        var actions = Line(ActionButton("文件参数", () => EditFile(doc)), ActionButton("查看预览", HidePages, null, true));
        DockPanel.SetDock(actions, Dock.Bottom);
        panel.Children.Add(actions);
        panel.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Thumbnails.Child = panel;
        Thumbnails.Visibility = Visibility.Visible;
    }
}
