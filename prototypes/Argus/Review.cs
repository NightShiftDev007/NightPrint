using System;
using System.IO;
using BatchPrintCN;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NightPrint;

public partial class Desk
{
    // Off-screen rendering for visual review, without creating a visible desktop window.
    void Review(string folder)
    {
        folder = Path.GetFullPath(folder);
        Directory.CreateDirectory(folder);
        void Capture(string name, int w = 1360, int h = 856)
        {
            Frame.Background = B("Base");
            Frame.Measure(new Size(w, h));
            Frame.Arrange(new Rect(0, 0, w, h));
            Frame.UpdateLayout();
            Fit();
            Frame.UpdateLayout();
            Dialog.BeginAnimation(OpacityProperty, null);
            Paper.BeginAnimation(OpacityProperty, null);
            if (SearchHost.Visibility == Visibility.Visible)
            {
                double end = Tabs.TranslatePoint(new Point(Tabs.ActualWidth, 0), Bar).X;
                double start = SearchHost.TranslatePoint(new Point(), Bar).X;
                if (start < end) throw new InvalidOperationException($"Search overlaps navigation: {name}, start={start} end={end} width={SearchHost.ActualWidth} compact={smallNavigation}");
            }
            var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(Frame);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(folder, name + ".png"));
            encoder.Save(stream);
        }
        TControl Find<TControl>(DependencyObject root, Func<TControl, bool> predicate = null) where TControl : DependencyObject
        {
            if (root is TControl match && (predicate == null || predicate(match))) return match;
            for (int n = 0; n < VisualTreeHelper.GetChildrenCount(root); n++)
            {
                var child = Find<TControl>(VisualTreeHelper.GetChild(root, n), predicate);
                if (child != null) return child;
            }
            return null;
        }
        Frame.Background = B("Base");
        Stats.Height = 86;
        DrawFooter();
        LeftColumn.MinWidth = 570;
        Body.ColumnDefinitions[2].MinWidth = 368;
        Capture("dark");
        ReviewQueue(folder,Capture);
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var sequence = docs.ToArray();
        var savedWidth = LeftColumn.Width;
        LeftColumn.Width = new GridLength(1.21, GridUnitType.Star);
        Click((Button)ViewButtons.Children[^1]);
        if (!focus || Queue.Visibility == Visibility.Visible) throw new InvalidOperationException("Focus mode");
        Query.Text = "报销";
        if (focus || LeftColumn.Width.Value != 1.21) throw new InvalidOperationException("Focus mode lost split width");
        LeftColumn.Width = savedWidth;
        Capture("filtered", 1000, 650);
        if (current != docs[4] || PreviewName.Text != current.Name || FileCount.Text != "1 / 8" ||
            FilterInfo.Children.Count != 2 || ClearQuery.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Filtered preview or hidden file count");
        Click((Button)FilterInfo.Children[1]);
        if (docs.Count(d => d.Included) != 1 || !current.Included) throw new InvalidOperationException("Uncheck hidden");
        Query.Text = "no-results";
        if (current != null || Paper.Visibility != Visibility.Collapsed) throw new InvalidOperationException("Stale search preview");
        Click(ClearQuery);
        foreach (var item in docs) item.Enabled = true;
        Query.Text = ".pdf";
        Click((Button)Actions.Children[^1]);
        var menu = (StackPanel)((ScrollViewer)picker.Child).Content;
        Click((Button)menu.Children[3]);
        Capture("filteredUndo", 1000, 650);
        if (docs.Count != 6 || UndoNotice.Visibility != Visibility.Visible || current != null ||
            FilterInfo.Visibility != Visibility.Visible || FilterInfo.Children.Count != 2)
            throw new InvalidOperationException("Filtered removal affected unrelated files");
        Click(Find<Button>(UndoNotice));
        if (!docs.SequenceEqual(sequence) || current != docs[0] || Query.Text != ".pdf")
            throw new InvalidOperationException("Restore multiple files");
        Click(ClearQuery);
        RemoveBatch(docs, true);
        UndoRemoval();
        if (!docs.SequenceEqual(sequence)) throw new InvalidOperationException("Restore cleared queue");
        Capture("restored");
        var previousSelection = current.Selected;
        if (!JumpToPage(current, "１２") || current.Page != 11 || current.Selected != previousSelection ||
            JumpToPage(current, "13") || current.Page != 11 || !JumpToPage(current, "1"))
            throw new InvalidOperationException("Page navigation must not change print selection");
        var inline = Find<TextBox>(Rows);
        inline.Text = "１－３，５";
        if (docs[0].Selected != 4) throw new InvalidOperationException("Inline ranges");
        inline.Text = "999";
        Query.Text = "报销";
        if (CheckRanges(docs)) throw new InvalidOperationException("Out of bounds range");
        Click((Button)DialogFooter.Children[0]);
        Capture("invalidPages", 1000, 650);
        Button ApplyPagesButton() => ((DockPanel)((DockPanel)Thumbnails.Child).Children[2]).Children.OfType<Button>().First();
        if (current != docs[0] || Query.Text.Length > 0 || Find<TextBox>(Thumbnails).Text != "999" ||
            PrintedPages(current) != 0 || PaperCount(current) != 0 ||
            ApplyPagesButton().IsEnabled || !pageDraftChanged)
            throw new InvalidOperationException("Editing a hidden invalid range restored stale selection");
        PrintDialog();
        if (DialogFooter.Children.Count != 1 || applyPageDraft != null || current.Selected != 4)
            throw new InvalidOperationException("Invalid draft allowed printing");
        CloseDialog();
        var draftRange = Find<TextBox>(Thumbnails);
        draftRange.Text = "2,4-5";
        PrintDialog();
        Capture("pendingPages", 1000, 650);
        if (DialogFooter.Children.Count != 2 || current.Selected != 4)
            throw new InvalidOperationException("Page draft bypassed review");
        Click((Button)DialogFooter.Children[0]);
        if (draftRange.Text != "2,4-5" || !pageDraftChanged) throw new InvalidOperationException("Lost page draft");
        PrintDialog();
        Click((Button)DialogFooter.Children[^1]);
        if (RangeString(current) != "2,4-5" || pageDraftChanged || current.InvalidRange != null ||
            DialogFooter.Children.Count != 3 || Thumbnails.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Print plan ignored pending page changes");
        CloseDialog();
        inline = Find<TextBox>(Rows);
        inline.Clear();
        if (docs[0].Selected != docs[0].Count || docs[0].InvalidRange != null) throw new InvalidOperationException("Reset ranges");
        Capture("correctedPages");
        // Exercise the actual WPF wheel route without moving the desktop mouse.
        var fitWidth = Paper.Width;
        var wheel = new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, 120)
        {
            RoutedEvent = System.Windows.Input.Mouse.PreviewMouseWheelEvent
        };
        Pan.RaiseEvent(wheel);
        if (!wheel.Handled || Paper.Width <= fitWidth) throw new InvalidOperationException("Preview wheel zoom");
        SetZoom(0);
        var point = new Point(Viewport.ActualWidth * .6, Viewport.ActualHeight * .37);
        var before = Paper.TranslatePoint(new Point(), Pan);
        var relative = new Point((point.X - before.X) / Paper.Width, (point.Y - before.Y) / Paper.Height);
        var scaleBefore = CurrentOptions().ScalePercent;
        var firstPage = Sheet.Child;
        for (int i = 0; i < 6; i++) ZoomWheel(120, point);
        Frame.UpdateLayout();
        var after = Paper.TranslatePoint(new Point(relative.X * Paper.Width, relative.Y * Paper.Height), Pan);
        if ((point - after).Length > 1.5 || PanX.Visibility != Visibility.Visible || PanY.Visibility != Visibility.Visible)
            throw new InvalidOperationException("Cursor anchor drifted");
        dragPointer = point;
        var travel = new Vector(48, 72);
        DragPage(point + travel);
        EndPan();
        var moved = Paper.TranslatePoint(new Point(relative.X * Paper.Width, relative.Y * Paper.Height), Pan);
        if ((moved - after - travel).Length > 1.5 || dragPointer != null || Sheet.Child != firstPage ||
            CurrentOptions().ScalePercent != scaleBefore) throw new InvalidOperationException("Preview drag");
        Capture("zoomPan");
        ZoomWheel(-60, moved);
        ZoomWheel(60, moved);
        if ((moved - new Point(PagePosition.X + relative.X * Paper.Width, PagePosition.Y + relative.Y * Paper.Height)).Length > 1.5)
            throw new InvalidOperationException("Fractional wheel zoom");
        PositionPage(new Vector(1e6, -1e6));
        if (PagePosition.X >= Viewport.ActualWidth || PagePosition.Y + Paper.Height <= 0)
            throw new InvalidOperationException("Paper lost outside viewport");
        SetZoom(0);
        if (pageOffset.Length > .01 || Math.Abs(Paper.Width - fitWidth) > 1)
            throw new InvalidOperationException("Fit reset");
        SetZoom(100);
        if (Math.Abs(Paper.Width - 210 * 96 / 25.4) > 1) throw new InvalidOperationException("Actual size");
        SetZoom(0);
        Navigate(Section.Advanced);
        Capture("advanced");
        var original = CurrentOptions();
        var panel = Find<PrintSettingsPanel>(PageHost);
        panel.PagesBox.SelectedIndex = 1;
        panel.ParityBox.SelectedIndex = 1;
        panel.BtnOk.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (section != Section.Print || CurrentOptions().PagesPerSheet != 2 || CurrentOptions().PageParity != PageParityMode.Odd)
            throw new InvalidOperationException("Global print options");
        Capture("nup");
        if (Sheet.Child is not System.Windows.Controls.Primitives.UniformGrid multi || multi.Children.Count != 2)
            throw new InvalidOperationException("N-up preview");
        if (displayedCount != 3 || !JumpToPage(current, "2") || current.Page != 4 || displayedIndex != 1)
            throw new InvalidOperationException("Two-up odd-page navigation");
        Capture("secondSide", 1000, 650);
        Click((Button)Pager.Children[0]);
        if (current.Page != 0 || displayedIndex != 0) throw new InvalidOperationException("Back to first printed side");
        var sheetOptions = CurrentOptions();
        var leaflet = sheetOptions.Clone();
        leaflet.Booklet = true;
        current.Skipped = Enumerable.Range(1, current.Count - 1).ToHashSet();
        var evenOnly = sheetOptions.Clone();
        evenOnly.PageParity = PageParityMode.Even;
        SetOptions(evenOnly);
        PrintDialog();
        if (DialogFooter.Children.Count != 2 || PrintedPages(current) != 0)
            throw new InvalidOperationException("Empty parity selection allowed simulation");
        CloseDialog();
        SetOptions(leaflet);
        DrawPreview();
        Click((Button)Pager.Children[2]);
        if (displayedIndex != 1 || displayedCount != 2 || current.Page < 0 ||
            Sheet.Child is not System.Windows.Controls.Primitives.UniformGrid blank ||
            blank.Children.OfType<Border>().Any(b => b.Child != null)) throw new InvalidOperationException("Blank booklet side");
        current.Skipped.Clear();
        SetOptions(sheetOptions);
        DrawPreview();
        EditFile(docs[0]);
        Capture("file", 1000, 650);
        var row = Find<RowParamsPanel>(PageHost);
        row.RdParityBox.SelectedIndex = 3;
        row.RdPagesBox.SelectedIndex = 2;
        row.BtnSave.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (section != Section.Print || Effective(docs[0]).PageParity != PageParityMode.Even ||
            Effective(docs[1]).PageParity != PageParityMode.Odd || PrintedPages(docs[0]) != 6 || PaperCount(docs[0]) != 2)
            throw new InvalidOperationException("Per-file overrides");
        docs[0].Overrides = null;
        SetOptions(original);
        RefreshAll();
        Navigate(Section.Watch);
        Capture("watch");
        editingRule = BatchPrintCN.WatchRule.New("");
        editingRule.Enabled = false;
        DrawSection();
        Capture("rule", 1000, 650);
        var pickerBox = Find<ComboBox>(PageHost, c => c.Items.Count > 2 && c.Items[2] is ComboBoxItem { Tag: Preset });
        pickerBox.SelectedIndex = 2;
        pickerBox.SelectedIndex = 1;
        Capture("ruleStart", 1000, 650);
        ComboBox LayoutChoice() => Find<ComboBox>(PageHost, c => c.Items.Count == 4 && c.Items[1] as string == Local(fitNames[1]));
        LayoutChoice().SelectedIndex = 1;
        pickerBox.SelectedIndex = 2;
        pickerBox.SelectedIndex = 1;
        Capture("ruleCustom", 1180, 760);
        if (LayoutChoice().SelectedIndex != 1 || presets[0].Fit != 0) throw new InvalidOperationException("Independent rule draft");
        Navigate(Section.About);
        Capture("about");
        Navigate(Section.Watch);
        Capture("returnedRule", 1000, 650);
        if (LayoutChoice().SelectedIndex != 1 || editingRule.Enabled || editingRule.CustomOptions.WorksheetFit != 1)
            throw new InvalidOperationException("Lost unsaved watch settings");
        editingRule = null;
        Navigate(Section.Print);
        Settings();
        Capture("settings");
        settingsGroup="数据与历史";DrawSection();Capture("settings-storage",1100,740);
        settingsGroup="AI 访问";DrawSection();Capture("settings-mcp",1100,740);
        settingsGroup="外观与语言";DrawSection();
        Query.Text="接管";
        Capture("printing-menu",1100,700);
        Query.Clear();
        if (section != Section.Settings || PageHost.Children.Count != 1 || Shade.Visibility == Visibility.Visible)
            throw new InvalidOperationException("Settings should be a page");
        Query.Text = "虚拟打印机";
        if (PageHost.Children.Count != 1) throw new InvalidOperationException("Filter settings");
        Query.Clear();
        SetTheme(6);
        Capture("settingsPurple");
        preferences.English = true;
        SetTheme(1);
        Capture("settingsLight", 1000, 650);
        if (Hint.Text != "Search settings") throw new InvalidOperationException("Settings language");
        Settings();
        Capture("english", 1000, 650);
        Settings();
        preferences.English = false;
        SetTheme(0);
        Settings();
        if (section != Section.Print || current != docs[0]) throw new InvalidOperationException("Settings navigation");
        ((Button)Options.Children[4]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (picker == null || Shade.Visibility == Visibility.Visible) throw new InvalidOperationException("Footer flyout");
        Capture("picker");
        var choices = (StackPanel)((ScrollViewer)picker.Child).Content;
        ((Button)choices.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (color || picker != null) throw new InvalidOperationException("Inline color choice");
        color = true;
        RefreshAll();
        var deleted = docs[0];
        RemoveWithUndo(deleted);
        UndoRemoval();
        if (docs[0] != deleted) throw new InvalidOperationException("Undo");
        Navigate(Section.History);
        Capture("history");
        Query.Text = "预算";
        if (PageHost.Children.Count != 1 || Shade.Visibility == Visibility.Visible) throw new InvalidOperationException("History page");
        Query.Clear();
        Navigate(Section.Templates);
        Capture("templates");
        Navigate(Section.Print);
        ChoosePages();
        Capture("pages");
        var typed = Find<TextBox>(Thumbnails);
        typed.Text = "2,4-6";
        var applyPages = ApplyPagesButton();
        applyPages.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (current.Selected != 4 || RangeString(current) != "2,4-6") throw new InvalidOperationException("Thumbnail ranges");
        current.Skipped.Clear();
        current.Page = 0;
        RefreshAll();
        HidePages();
        sheetButtons[docs[1]].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Capture("darkSheets");
        if (picker == null || pickerOwner != sheetButtons[docs[1]] || Rows.Children.Count != docs.Count ||
            Shade.Visibility == Visibility.Visible) throw new InvalidOperationException("Worksheet dropdown");
        void UncheckFirstSheet()
        {
            var list = (StackPanel)((ScrollViewer)((DockPanel)picker.Child).Children.OfType<ScrollViewer>().Single()).Content;
            var check = (CheckBox)list.Children[0];
            check.IsChecked = false;
            check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        UncheckFirstSheet();
        sheetButtons[docs[1]].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (picker != null || docs[1].Selected != 4) throw new InvalidOperationException("Worksheet cancellation");
        theme = 1;
        ApplyTheme();
        Frame.Background = B("Base");
        Stats.Height = 68;
        Capture("light", 1000, 650);
        if (ListScroll.ScrollableHeight <= 0 || DropZone.ActualHeight + 1 < DropZone.MinHeight ||
            Actions.Children.Count != 2 || Actions.Children[0].Visibility != Visibility.Visible ||
            Actions.ActualWidth + QueueHeading.ActualWidth + FileCount.ActualWidth + 75 > Queue.ActualWidth)
            throw new InvalidOperationException("Drop target or queue actions do not fit");
        var y = DropZone.TranslatePoint(new Point(), Frame).Y;
        ListScroll.ScrollToEnd();
        Frame.UpdateLayout();
        if (ListScroll.VerticalOffset <= 0 || Math.Abs(DropZone.TranslatePoint(new Point(), Frame).Y - y) > 1)
            throw new InvalidOperationException("Independent queue scroll");
        ListScroll.ScrollToTop();
        Frame.UpdateLayout();
        ChoosePages();
        Capture("sheets", 1000, 650);
        UncheckFirstSheet();
        var footer = (StackPanel)((DockPanel)picker.Child).Children.OfType<Border>().Last().Child;
        ((Button)((DockPanel)footer.Children[^1]).Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (docs[1].Selected != 3 || picker != null) throw new InvalidOperationException("Worksheet selection");
        Navigate(Section.History);
        Capture("historyLight", 1000, 650);
        Navigate(Section.Templates);
        creating = true;
        DrawSection();
        Capture("newTemplate", 1000, 650);
        var draftName = Find<TextBox>(PageHost, t => t.MaxLength == 32);
        draftName.Text = "财务报销专用";
        LayoutChoice().SelectedIndex = 2;
        Query.Text = "合同";
        Query.Clear();
        Navigate(Section.History);
        Navigate(Section.Templates);
        Capture("templateDraft", 1000, 650);
        if (Find<TextBox>(PageHost, t => t.MaxLength == 32).Text != "财务报销专用" || LayoutChoice().SelectedIndex != 2)
            throw new InvalidOperationException("Lost preset draft");
        newTemplateDraft = null;
        creating = false;
        Navigate(Section.Print);
        if (current != docs[1] || picker != null || current.Selected != 3) throw new InvalidOperationException("Page state");
        CloseDialog();
        Query.Text = ".pdf";
        if (Rows.Children.Count != 2) throw new InvalidOperationException("Search");
        Query.Clear();
        var first = docs[0];
        first.Copies = 3;
        first.Skipped.Add(0);
        if (first.Sides != 33 || first.Paper(true) != 18) throw new InvalidOperationException("Duplex");
        Move(first, 4);
        if (docs[4] != first) throw new InvalidOperationException("Reorder");
        color = false;
        foreach (var doc in docs) { Select(doc); PageBy(1); }
        int selectedCount = docs.Count(x => x.Included);
        PrintDialog();
        Capture("plan");
        ((Button)DialogFooter.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Capture("modify");
        if (section != Section.Advanced) throw new InvalidOperationException("Modify plan");
        Find<PrintSettingsPanel>(PageHost).BtnOk.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (section != Section.Print || Shade.Visibility != Visibility.Visible) throw new InvalidOperationException("Plan return");
        ((Button)DialogFooter.Children[^1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (int i = 0; i < 50; i++) onTick?.Invoke(null, EventArgs.Empty);
        if (history.Count != selectedCount) throw new InvalidOperationException("Print simulation");
        CloseDialog();
        var recorded = history.Single(e => e.Name == first.Name);
        var saved = System.Text.Json.JsonSerializer.Deserialize<Entry[]>(System.Text.Json.JsonSerializer.Serialize(history,TaskJson),TaskJson);
        if (saved.Select(e => e.BatchId).Distinct().Count() != 1 || saved.Single(e => e.Name == first.Name).Job.Skipped.Single() != 0)
            throw new InvalidOperationException("History batch restore data");
        first.Skipped.Clear();
        if (recorded.PageRange != "2-12" || recorded.Pages != 11 ||
            HistoryRange(first, new PrintOptions { PageParity = PageParityMode.Odd }) != "1,3,5,7,9,11")
            throw new InvalidOperationException("History page selection");
        using var csv = new StringWriter();
        WriteHistoryCsv(csv, new[] { recorded with { PageRange = "1,3,5" } });
        if (!csv.ToString().TrimEnd().EndsWith(",\"1,3,5\"", StringComparison.Ordinal))
            throw new InvalidOperationException("CSV split page numbers into separate columns");
        details = recorded;
        Navigate(Section.History);
        Capture("recordedRange", 1000, 650);
        Navigate(Section.Print);
        foreach (var file in docs.ToArray()) Remove(file);
        if (current != null || docs.Any()) throw new InvalidOperationException("Remove");
        Restore();
        try { docs[0].ToJob(); throw new InvalidDataException("Sample was accepted"); }
        catch (InvalidOperationException) { }
        SwitchMode(true);
        if (docs.Count != 0 || !live) throw new InvalidOperationException("Isolated local queue");
        Capture("emptyQueue", 1180, 760);
        if (Rows.Children.Count != 0 || ListScroll.ActualHeight > 1 || DropZone.ActualHeight < QueueSpace.ActualHeight - 25)
            throw new InvalidOperationException("Empty drop area");
        double emptyHeight = DropZone.ActualHeight;
        BeginWork("检查打印参数");
        CloseDialog();
        if (!busy || Shade.Visibility != Visibility.Visible) throw new InvalidOperationException("Busy dialog");
        EndWork();
        var picture = Document.Prepare(Path.Combine(folder, "dark.png"));
        picture.Copies = 4;
        var portrait = new PrintOptions { Orientation = OrientationMode.Portrait };
        if (picture.ToJob(portrait).RotationDegrees != 90) throw new InvalidOperationException("Auto rotate portrait");
        portrait.Orientation = OrientationMode.Landscape;
        if (picture.ToJob(portrait).RotationDegrees != 0) throw new InvalidOperationException("Auto rotate landscape");
        picture.AutoRotate = false;
        picture.Rotation = 90;
        var job = picture.ToJob();
        if (job.Kind != BatchPrintCN.DocKind.Image || job.RotationDegrees != 90 || job.Copies != 4)
            throw new InvalidOperationException("Image job");
        docs.Add(picture);
        Select(picture);
        Totals();
        Capture("local", 1180, 760);
        if (Math.Abs(emptyHeight - DropZone.ActualHeight - 52) > 2)
            throw new InvalidOperationException("Single-row drop area");
        BeginSubmission(T("1 / 1"), new ProgressBar(), T("等待"), () => { });
        Capture("submitting");
        if (!ListScroll.IsEnabled || Rows.IsEnabled || Shade.Visibility == Visibility.Visible || !busy)
            throw new InvalidOperationException("Scroll during submission");
        EndWork();
        LockQueue(false);
        ReviewOffice(folder, Capture);
        ReviewWatcher(Path.Combine(folder, "invoice.pdf"));
        ReviewWorkbook(Capture, folder);
        SwitchMode(false);
        if (docs.Any(d => d.File != null)) throw new InvalidOperationException("Isolated demo queue");
        File.WriteAllText(Path.Combine(folder, "passed.txt"), "OK");
    }
}
