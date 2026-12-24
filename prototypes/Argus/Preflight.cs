using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BatchPrintCN;

namespace NightPrint;

public partial class Desk
{
    sealed record Issue(Document Doc, string Text, bool Error = false, int[] Blank = null, bool Reload = false);
    int sensitivity = 1;
    static string BlankType(PageRaster image, int level)
    {
        int interior = 0, edge = 0;
        int threshold = level == 0 ? 250 : level == 1 ? 235 : 215;
        int budget = level == 0 ? 0 : Math.Max(2, image.Width*image.Height/(level == 1 ? 50000 : 5000));
        for (int y = 0; y < image.Height; y++)
        {
            bool margin = y < image.Height * .1 || y >= image.Height * .9;
            for (int x = 0; x < image.Width; x++)
            {
                int i = y*image.Stride + x*4;
                if (Math.Min(image.Pixels[i],Math.Min(image.Pixels[i+1],image.Pixels[i+2])) >= threshold) continue;
                if (margin) edge++;
                else if (++interior > budget) return null;
            }
        }
        return edge+interior <= budget ? "疑似空白" : "仅页眉或页脚区域有内容";
    }

    static List<Issue> ScanJobs((Document Doc, PrintOptions Options)[] plan, string printerName, bool actual,
        int level, int paperCount, CancellationToken token, double offsetX = 0, double offsetY = 0)
    {
        var issues = new List<Issue>();
        var known = new Dictionary<string, string>();
        var duplicateSizes = plan.Where(p => p.Doc.File != null).GroupBy(p => p.Doc.SourceLength)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var devices = new Dictionary<(DuplexMode, ColorMode, System.Drawing.Printing.PaperKind),string>();
        var areas = new Dictionary<(System.Drawing.Printing.PaperKind, string, ColorMode, double, double), Rect?>();
        if (paperCount >= 200) issues.Add(new(null,$"预计用纸 {paperCount} 张，请核对打印份数。"));
        foreach (var (d,o) in plan)
        {
            token.ThrowIfCancellationRequested();
            if (d.InvalidRange != null || PageTotal(d,o) == 0)
                issues.Add(new(d,"页码范围无效或与奇偶页设置没有交集",true));
            if (d.Copies >= 20) issues.Add(new(d,$"份数较多，共 {d.Copies} 份"));
            if (d.State == "已提交") issues.Add(new(d,"此文件已经提交过，请确认是否需要重打。"));
            if (actual && printerName != null)
            {
                var key = (o.Duplex,o.Color,o.Paper);
                if (!devices.TryGetValue(key, out string problem))
                {
                    try { problem = ValidateDevice(printerName,o); }
                    catch (Exception ex) { problem = ex.Message; }
                    devices[key] = problem;
                }
                if (problem.Length != 0) issues.Add(new(d,problem,true));
            }
            if (d.File == null) continue;
            try
            {
                d.RequireUnchanged();
                if (duplicateSizes.Contains(d.SourceLength))
                {
                    using var source = File.OpenRead(d.File);
                    string digest = Convert.ToHexString(SHA256.HashData(source));
                    if (!known.TryAdd(digest,d.Name)) issues.Add(new(d,"内容重复，与「" + known[digest] + "」相同"));
                }
                if (d.Picture)
                {
                    var info = BitmapFrame.Create(new Uri(d.File), BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
                    if (Math.Min(info.PixelWidth,info.PixelHeight)*25.4/PaperShortSide(o) < 120)
                        issues.Add(new(d,$"图片 {info.PixelWidth} × {info.PixelHeight}，满幅打印可能模糊"));
                    continue;
                }
                if (!d.IsPagePreview) { issues.Add(new(d,"文档尚未完成转换。")); continue; }
                if (actual) d.Inspect();
                if (d.Scan?.Scanned == false) issues.Add(new(d,"未完成版面体检  " + d.Scan.Error));
                if (d.Scan?.Truncated == true) issues.Add(new(d,$"边界检查仅覆盖前 {d.Scan.ScannedPages} 页。"));
                if (d.Excel && d.Count > (d.SelectedSheets ?? d.Sheets)?.Length)
                    issues.Add(new(d,"工作表跨页，可到预览区调整排版。"));
                bool portrait = false, landscape = false;
                var white = new List<int>();
                var margins = new List<int>();
                var overflow = new List<int>();
                var clipped = new List<int>();
                var slots = new Dictionary<int,(Rect Cell,Rect Printable)>();
                if (!FitsPrintableArea(o) && PageTotal(d,o) > 0)
                {
                    var selected = Enumerable.Range(0,d.Count).Where(p => !d.Skipped.Contains(p)).ToArray();
                    var order = new SheetOrder(PrintPlan.PageSequence(d.Count,null,selected,o),o.Booklet ? 2 : o.PagesPerSheet);
                    var run = new RunPlan(d,o,order,1);
                    for (int side = 0; side < order.Sides; side++)
                    {
                        token.ThrowIfCancellationRequested();
                        var face = StandardFace(new Side(run,1,side));
                        var key = (o.Paper,o.PaperSourceName,o.Color,face.Width,face.Height);
                        if (!areas.TryGetValue(key,out var area))
                            areas[key] = area = actual ? DeviceBounds(printerName,o,face.Width,face.Height) : null;
                        var printable = area ?? new Rect(0,0,face.Width,face.Height);
                        printable.Offset(-offsetX,-offsetY);
                        foreach (var cell in face.Cells)
                            if (cell.Source.Page >= 0) slots[cell.Source.Page] = (cell.Bounds,printable);
                    }
                }

                for (int i = 0; i < d.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    if (d.Skipped.Contains(i) || !o.Booklet && (o.PageParity == PageParityMode.Odd && i%2==1 ||
                        o.PageParity == PageParityMode.Even && i%2==0)) continue;
                    PageRaster image;
                    lock (Document.PdfGate) image = PdfRaster.Rasterize(d.PrintablePath,i,42,d.PdfPassword);
                    if (image == null) throw new IOException($"无法渲染第 {i+1} 页");
                    landscape |= image.Width > image.Height;
                    portrait |= image.Width <= image.Height;
                    if (d.Scan?.Pages.Any(x => x.Index == i && x.Kind == PageOverflowKind.BeyondPage) == true) overflow.Add(i+1);
                    else if (slots.TryGetValue(i,out var slot) && InkOutside(image,slot.Cell,slot.Printable,o,d.Angle(o)))
                        clipped.Add(i+1);
                    var kind = BlankType(image,level);
                    if (kind == "疑似空白") white.Add(i);
                    else if (kind != null) margins.Add(i);
                }
                if (overflow.Count > 0) issues.Add(new(d,"原稿内容超出页面边界，请核对第 " + RangeVerdict.PageList(overflow,",",10) + " 页"));
                if (clipped.Count > 0) issues.Add(new(d,"第 " + RangeVerdict.PageList(clipped,",",10) +
                    " 页按当前比例打印可能被裁切，建议选择「缩放到合适页面」。"));
                if (landscape && portrait) issues.Add(new(d,"横向和纵向页面混排，请确认纸张方向。"));
                void Report(string title, List<int> list)
                {
                    if (list.Count > 0) issues.Add(new(d,title + "  ·  第 " +
                        RangeVerdict.PageList(list.Select(i=>i+1).ToList(),",",10) + " 页",Blank:list.ToArray()));
                }
                Report("疑似空白",white);
                Report("仅页眉或页脚区域有内容",margins);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { issues.Add(new(d,ex.Message,true,Reload:true)); }
        }
        return issues;
    }

    async void ReviewChecks(List<Document> subset = null, bool automatic = false)
    {
        if (busy || applyingFit || ReviewPageDraft(() => ReviewChecks(subset,automatic))) return;
        var chosen = (subset ?? docs).Where(d => d.Included && docs.Contains(d)).ToList();
        if (chosen.Count == 0) { Message("打印检查","请先勾选需要打印的文件。"); return; }
        if (live && deviceName == null && automatic) { CloseDialog(); PickDevice(); return; }
        var plan = chosen.Select(d => (d,Effective(d))).ToArray();
        int sheets = chosen.Sum(PaperCount);
        BeginWork("打印检查");
        Note("正在检查源文件、重复内容、页面边界、空白页和打印参数…");
        using var stop = new CancellationTokenSource();
        Finish("取消检查",stop.Cancel);
        try
        {
            var profile = deviceName == null ? null : Profile(deviceName);
            var issues = await Task.Run(() => ScanJobs(plan,deviceName,live,sensitivity,sheets,stop.Token,
                profile?.X ?? 0,profile?.Y ?? 0));
            EndWork();
            RefreshAll();
            if (stop.IsCancellationRequested) return;
            if (automatic && issues.Count == 0) { ContinuePlan(chosen); return; }
            ShowChecks(chosen,issues);
        }
        catch (OperationCanceledException) { EndWork(); }
        catch (Exception ex) { EndWork(); Message("打印检查未通过",ex.Message); }
    }

    void ContinuePlan(List<Document> chosen)
    {
        CloseDialog();
        if (live) ConfirmLocal(chosen,true);
        else ConfirmDemo(chosen);
    }

    void ShowChecks(List<Document> chosen, List<Issue> issues)
    {
        OpenDialog("打印检查", 660);
        int errors = issues.Count(i => i.Error);
        var summary = T($"已检查 {chosen.Count} 个文件    {issues.Count-errors} 条提醒    {errors} 项错误",16,issues.Count>0?"Orange":"Green",true);
        ContentStack.Children.Add(summary);
        if (errors == 0 && issues.Count > 0) Note("提醒不影响提交，核对后可以继续打印。");
        NoteHiddenSelections(chosen);
        if (live && deviceName == null) Note("未选择打印机，尚未检查设备能力。");
        else if (!live) Note("演示模式不检查真实设备。内置示例仅核对打印参数。");
        var level = Dropdown("空白判定",new[] {"严格 · 保留浅色痕迹","标准","宽松 · 忽略少量噪点"},sensitivity);
        level.SelectionChanged += (_,_) => { if (level.SelectedIndex >= 0) { sensitivity = level.SelectedIndex; ReviewChecks(chosen); } };
        foreach (var issue in issues.OrderByDescending(i => i.Error))
        {
            var d = issue.Doc;
            var card = new DockPanel();
            if (d != null)
            {
                var actions = Line();
                if (issue.Blank != null) actions.Children.Add(ActionButton("查看选页", () => ReviewBlanks(d,issue.Blank,0)));
                else if (issue.Reload) actions.Children.Add(ActionButton("重新加载", () => ReloadFile(d)));
                else
                {
                    actions.Children.Add(ActionButton("定位", () => Locate(d)));
                    actions.Children.Add(ActionButton("调整", () => { Locate(d); EditFile(d); }));
                }
                DockPanel.SetDock(actions,Dock.Right);
                card.Children.Add(actions);
            }
            var copy = new StackPanel();
            copy.Children.Add(T((issue.Error ? "错误   " : "提醒   ") + (d?.Name ?? "整批任务"),14,issue.Error ? "Orange":"Ink",true));
            var text = T(issue.Text,13,"Sub");
            text.TextWrapping = TextWrapping.Wrap;
            copy.Children.Add(text);
            card.Children.Add(copy);
            var block = Box(card,new Thickness(12),"Stripe");
            block.Margin = new Thickness(0,7,0,0);
            ContentStack.Children.Add(block);
        }
        DialogFooter.Children.Add(ActionButton("返回队列",CloseDialog));
        DialogFooter.Children.Add(ActionButton("高级打印",() => ModifyPlan(chosen)));
        if (errors == 0) Finish("继续核对", () => ContinuePlan(chosen));
    }

    void SkipPages(Document d, int[] pages)
    {
        Remember("排除页面");
        var excluded = d.Skipped.Union(pages).ToHashSet();
        if (excluded.Count == d.Count) d.Enabled = false;
        else
        {
            d.Skipped = excluded;
            if (d.Skipped.Contains(d.Page)) d.Page = Enumerable.Range(0,d.Count).First(i => !excluded.Contains(i));
        }
    }

    void ReviewBlanks(Document d, int[] pages, int start, HashSet<int> picked = null)
    {
        picked ??= pages.ToHashSet();
        OpenDialog("核对疑似空白页",670);
        Note(d.Name + "  ·  仅跳过勾选页。若全篇被排除，文件会取消打印勾选。双面与小册子补位不参与检测。");
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        ContentStack.Children.Add(grid);
        foreach (int i in pages.Skip(start).Take(6))
        {
            var stack = new StackPanel();
            stack.Children.Add(new Viewbox { Child = PageVisual(d,i,true), Height = 162, MaxWidth = 160 });
            var check = new CheckBox { IsChecked = picked.Contains(i), Content = $"跳过第 {i+1} 页", HorizontalAlignment = Center };
            check.Click += (_,_) => { if (check.IsChecked == true) picked.Add(i); else picked.Remove(i); };
            stack.Children.Add(check);
            grid.Children.Add(Box(stack,new Thickness(6),"Stage"));
        }
        if (start>0) DialogFooter.Children.Add(ActionButton("上一组", () => ReviewBlanks(d,pages,start-6,picked)));
        if (start+6<pages.Length) DialogFooter.Children.Add(ActionButton("下一组", () => ReviewBlanks(d,pages,start+6,picked)));
        DialogFooter.Children.Add(ActionButton("保留全部",CloseDialog));
        Finish("跳过勾选页", () => { CloseDialog(); if (picked.Count>0) SkipPages(d,picked.ToArray()); RefreshAll(); });
    }

    async void ReloadFile(Document old)
    {
        BeginWork("重新加载");
        try
        {
            var fresh = await Task.Run(() => live ? Document.Prepare(old.File,"quick",old.PdfPassword,old.Fit) : Document.Open(old.File));
            Remember("重新加载");
            fresh.Overrides = CopyOverride(old.Overrides);
            fresh.Group = old.Group;
            fresh.Copies = old.Copies;
            fresh.Enabled = false;
            docs[docs.IndexOf(old)] = fresh;
            EndWork();
            Locate(fresh);
            Message("已重新加载","源文件内容可能变化，已重置选页和工作表。核对后请重新勾选。");
        }
        catch (Exception ex) { EndWork(); Message("重新加载失败",ex.Message); }
    }
}
