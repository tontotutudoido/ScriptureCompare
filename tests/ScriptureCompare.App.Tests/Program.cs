using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ScriptureCompare.App;
using ScriptureCompare.Core;

internal static class Program
{
    private static readonly Size LogicalSize = new(1920, 1080);

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        // Fail once with the real resource error instead of allowing an
        // uninitialized Application.Current to cause many missing-style errors.
        try { new TestApplication().InitializeComponent(); }
        catch (Exception exception)
        {
            Console.Error.WriteLine("FAIL resources-only test application initialization: " + exception);
            return 1;
        }
        var tests = new (string Name, Action Run)[]
        {
            ("Subtitle selected lines use a left 3 / right 2 layout", SubtitleGroups),
            ("Subtitle preserves selected empty lines", SubtitleEmptyLines),
            ("A single subtitle line appears in the left group", SubtitleSingleLine),
            ("An empty selection produces an empty page", EmptySelection),
            ("Normal layout paginates and retains all selected lines", LargeSelection),
            ("Selected lyric pages retain the requested font and source order", LyricsPaginationTests.SelectedLinesKeepFontAndOrder),
            ("Enlarged lyrics remain visibly larger after WPF layout", VisibleFontSize),
            ("Very long lyric lines split without losing text", LyricsPaginationTests.LongLineIsSplitWithoutLosingText),
            ("An empty selection yields a blank page", LyricsPaginationTests.EmptySelectionIsOneBlankPage),
            ("A short final selection keeps the original navigation step", ShortFinalSelection),
            ("Selecting all and enlarging paginates without changing another live page", SelectAllAndEnlarge),
            ("Projection navigation updates only the matching live page", ProjectionSelection),
            ("Clear selected lyrics and reselect without changing another live page", ClearLyricsSelection),
            ("Main UI remains in view as its viewport is resized", MainWindowLayoutTests.ResizingKeepsWholeInterfaceVisible)
        }.Concat(BibleLibrarySwitchTests.All()).Concat(BibleRenameTests.All()).Concat(BibleDeleteTests.All()).Concat(DesignRefreshTests.All()).Concat(InnerMenuThemeTests.All()).Concat(VerseDisplayModeTests.All()).Concat(ImageNavigationTests.All()).Concat(MapNavigationTests.All()).Concat(ImageDialogViewportTests.All()).Concat(DeclarationNoticeTests.All()).Concat(DeclarationIntegrationTests.All()).Concat(ChromeVisualCorrectionTests.All()).Concat(BibleSourceDiscoveryTests.All()).Concat(FreeNoticeFooterTests.All()).Concat(ImageZoomClockTests.All()).Concat(ImageControllerClockTests.All()).Concat(SingleScreenPickerEntryTests.All()).Concat(SingleScreenDetailedPickerTests.All()).Concat(NativeChromeReleaseTests.All()).Concat(ExtendedBookPickerTests.All()).Concat(BibleImportReportWindowTests.All()).Concat(UiLocalizationTests.All()).Concat(LibraryLocalizationTests.All()).Concat(LocalizedAuxiliaryWindowTests.All()).Concat(MainWindowLocalizationTests.All()).Concat(StartupProfileTests.All()).Concat(WindowPlacementLifecycleTests.All()).ToArray();

        if (args.Length == 2 && args[0] == "--filter")
        {
            tests = tests.Where(test => test.Name.Contains(args[1], StringComparison.OrdinalIgnoreCase)).ToArray();
            if (tests.Length == 0) { Console.Error.WriteLine("No checks match the requested filter."); return 2; }
        }
        else if (args.Length != 0) { Console.Error.WriteLine("Usage: ScriptureCompare.App.Tests [--filter text]"); return 2; }

        var failed = 0;
        foreach (var (name, run) in tests)
        {
            try
            {
                run();
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception ex)
            {
                failed++;
                Console.Error.WriteLine($"FAIL {name}: {ex}");
            }
        }

        Console.WriteLine($"App checks: {tests.Length - failed}/{tests.Length} passed.");
        return failed == 0 ? 0 : 1;
    }

    private static void SubtitleGroups()
    {
        var page = NewPage(LyricsPresentation.Subtitle,
            ["第一句", "不选", "第二句", "", "第三句", "第四句", "第五句"],
            [0, 2, 4, 5, 6]);
        var layout = ScriptureLayoutEngine.BuildSelectedLyricsPage(page, LogicalSize);
        Check(layout.Lyrics.SequenceEqual(["第一句", "第二句", "第三句", "第四句", "第五句"]), "Selected lines are not in document order.");
        var root = MakeVisual(layout);
        var blocks = Descendants(root).OfType<TextBlock>().ToArray();
        Check(blocks.Length == 2, "Expected two subtitle groups.");
        Check(blocks[0].Text == "第一句\n第二句\n第三句" && blocks[0].TextAlignment == TextAlignment.Left, "The upper group should contain the first three lines, aligned left.");
        Check(blocks[1].Text == "第四句\n第五句" && blocks[1].TextAlignment == TextAlignment.Right, "The lower group should contain the last two lines, aligned right.");
        var rects = blocks.Select(block => Bounds(block, root)).ToArray();
        Check(rects[0].Bottom < rects[1].Top, "Subtitle groups overlap vertically.");
        Check(rects.All(IsVisible), "Subtitle text extends outside the logical display.");
    }

    private static void SubtitleEmptyLines()
    {
        var page = NewPage(LyricsPresentation.Subtitle, ["一", "", "三", "四", "五"], [0, 1, 2, 3, 4]);
        var layout = ScriptureLayoutEngine.BuildSelectedLyricsPage(page, LogicalSize);
        var blocks = Descendants(MakeVisual(layout)).OfType<TextBlock>().ToArray();
        Check(layout.Lyrics.SequenceEqual(["一", "", "三", "四", "五"]), "The selected empty line was lost.");
        Check(blocks.Length == 2 && blocks[0].Text == "一\n\n三" && blocks[1].Text == "四\n五", "The selected empty line should occupy its original position in the first group.");

        var blankOnly = NewPage(LyricsPresentation.Subtitle, [""], [0]);
        var blankBlock = Descendants(MakeVisual(ScriptureLayoutEngine.BuildSelectedLyricsPage(blankOnly, LogicalSize))).OfType<TextBlock>().Single();
        Check(blankBlock.ActualHeight > 0, "A selected empty line should have height.");
    }

    private static void SubtitleSingleLine()
    {
        var page = NewPage(LyricsPresentation.Subtitle, ["一句"], [0]);
        var root = MakeVisual(ScriptureLayoutEngine.BuildSelectedLyricsPage(page, LogicalSize));
        var block = Descendants(root).OfType<TextBlock>().Single();
        Check(block.Text == "一句" && block.TextAlignment == TextAlignment.Left, "A single line should appear in the left group.");
        Check(Bounds(block, root).Top < LogicalSize.Height / 2, "A single line should appear in the upper half.");
    }

    private static void EmptySelection()
    {
        var page = NewPage(LyricsPresentation.Subtitle, ["没有选中"], []);
        var layout = ScriptureLayoutEngine.BuildSelectedLyricsPage(page, LogicalSize);
        Check(layout.Lyrics.Count == 0, "An empty selection should not display lyrics.");
    }

    private static void LargeSelection()
    {
        var lines = Enumerable.Repeat("很长的歌词文字", 80).ToArray();
        var page = NewPage(LyricsPresentation.Normal, lines, Enumerable.Range(0, lines.Length).ToArray());
        var layouts = ScriptureLayoutEngine.BuildSelectedLyricsPages(page, LogicalSize);
        Check(layouts.Count > 1, "The selection should be divided into small pages.");
        Check(layouts.SelectMany(layout => layout.Page.Lyrics).SequenceEqual(lines), "Pagination lost or reordered selected lines.");
        foreach (var layout in layouts)
        {
            var root = MakeVisual(layout.Page);
            var block = Descendants(root).OfType<TextBlock>().Single();
            Check(IsVisible(Bounds(block, root)), "Selected lyrics extend outside the display.");
        }
    }

    private static void ShortFinalSelection()
    {
        var controller = NewController();
        var live = controller.CurrentPage;
        live.ContentType = PageContentType.Lyrics;
        live.Lyrics.AddRange(["一", "二", "三", "四", "五", "六", "七", "八"]);
        live.LyricsSelectionEnabled = true;
        live.LyricsSelectedIndices.AddRange([0, 1, 2]);
        live.LyricsPageSize = 3;
        var projection = new ProjectionWindow(controller, true);
        projection.LoadSnapshot(live.Id, 0, 0);
        projection.NavigateRight();
        Check(live.LyricsSelectedIndices.SequenceEqual([3, 4, 5]), "The first forward move should select three lines.");
        projection.NavigateRight();
        Check(live.LyricsSelectedIndices.SequenceEqual([6, 7]), "The last selection should contain the two remaining lines.");
        Check(live.LyricsPageSize == 3, "The short last selection must not change the original page size.");
        projection.NavigateLeft();
        Check(live.LyricsSelectedIndices.SequenceEqual([3, 4, 5]), "Moving backward from two remaining lines must restore three lines.");
        projection.NavigateLeft();
        Check(live.LyricsSelectedIndices.SequenceEqual([0, 1, 2]), "Moving backward again should restore the original selection.");

        // The same boundary is exercised while editing, without opening a projection.
        var editor = NewController();
        var page = editor.CurrentPage;
        page.ContentType = PageContentType.Lyrics;
        page.Lyrics.AddRange(live.Lyrics);
        page.LyricsSelectionEnabled = true;
        page.LyricsSelectedIndices.AddRange([0, 1, 2]);
        page.LyricsPageSize = 3;
        InvokePrivate(editor, "MoveEditingLyricsSelection", true);
        InvokePrivate(editor, "MoveEditingLyricsSelection", true);
        Check(page.LyricsSelectedIndices.SequenceEqual([6, 7]), "The editor did not reach the short final selection.");
        InvokePrivate(editor, "MoveEditingLyricsSelection", false);
        Check(page.LyricsSelectedIndices.SequenceEqual([3, 4, 5]), "The editor did not restore the three-line step.");
    }

    private static void VisibleFontSize()
    {
        foreach (var presentation in new[] { LyricsPresentation.Normal, LyricsPresentation.Subtitle })
        foreach (var lines in new[]
        {
            Enumerable.Range(0, 80).Select(i => $"第{i:D3}句歌词").ToArray(),
            new[] { string.Concat(Enumerable.Repeat("这是一句很长的歌词", 120)) }
        })
        {
            var source = NewPage(presentation, lines, Enumerable.Range(0, lines.Length));
            var before = ScriptureLayoutEngine.BuildSelectedLyricsPages(source, LogicalSize);
            source.FontAdjustment = 4;
            var after = ScriptureLayoutEngine.BuildSelectedLyricsPages(source, LogicalSize);
            Check(before.Count > 1 && after.Count > 1, "Test input must span multiple pages.");
            var oldFont = RenderedFontSize(before[0].Page);
            var newFont = RenderedFontSize(after[0].Page);
            Check(newFont > oldFont + 3.5,
                $"The visible font failed to grow for {presentation}: before={oldFont:F2}, after={newFont:F2}.");
            foreach (var page in after)
                Check(RenderedFontSize(page.Page) >= page.Page.BodyFontSize - 0.5, "A page shrank the requested font to fit.");
        }
    }

    private static double RenderedFontSize(ScripturePage page)
    {
        var root = MakeVisual(page);
        var block = Descendants(root).OfType<TextBlock>().First();
        var transform = block.TransformToAncestor(root);
        var start = transform.Transform(new Point(0, 0));
        var end = transform.Transform(new Point(0, 1));
        return block.FontSize * (end - start).Length;
    }

    private static void SelectAllAndEnlarge()
    {
        var controller = NewController();
        var live = controller.CurrentPage;
        live.ContentType = PageContentType.Lyrics;
        live.Lyrics.AddRange(Enumerable.Range(1, 80).Select(i => $"第{i:D3}句歌词"));
        live.LyricsSelectionEnabled = true;
        live.LyricsSelectedIndices.AddRange([0, 1, 2]);
        live.LyricsPageSize = 3;
        var projection = new ProjectionWindow(controller, true);
        typeof(MainWindow).GetField("_projectionWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(controller, projection);
        projection.LoadSnapshot(live.Id, 0, 0);

        // This is the same selection operation used by the Ctrl+A handler. It avoids
        // sending real keyboard input to the user's desktop during the test.
        InvokePrivate(controller, "SetLyricsSelection", LyricsSelection.SelectAll(live.Lyrics, live.LyricsIncludeBlankLines), true, false);
        Check(live.LyricsSelectedIndices.Count == live.Lyrics.Count, "Select all did not select every line.");
        var baseline = CurrentProjectedText(projection);
        controller.AdjustPageScale(live.Id, 1);
        var enlarged = CurrentProjectedText(projection);
        Check(enlarged.FontSize > baseline.FontSize, "Increasing font size did not enlarge the projected text.");
        Check(live.FontAdjustment == 4, "The live page font adjustment was not saved.");
        Check(live.LyricsSelectedIndices.Count == live.Lyrics.Count, "Enlarging must not alter the selected lines.");

        var expected = ScriptureLayoutEngine.BuildSelectedLyricsPages(live, LogicalSize);
        Check(expected.Count > 1, "The full selection should automatically produce multiple pages.");
        var forwards = new List<string>();
        for (var i = 0; i < expected.Count; i++)
        {
            var current = CurrentProjectedText(projection);
            forwards.Add(current.Text);
            Check(current.Text == string.Join("\n", expected[i].Page.Lyrics), $"Forward page {i + 1} differs from its layout.");
            if (i + 1 < expected.Count) projection.NavigateRight();
        }
        Check(string.Join("\n", forwards).Split('\n').SequenceEqual(live.Lyrics), "Forward navigation lost or reordered lines.");
        for (var i = expected.Count - 2; i >= 0; i--)
        {
            projection.NavigateLeft();
            Check(CurrentProjectedText(projection).Text == string.Join("\n", expected[i].Page.Lyrics), $"Backward page {i + 1} differs from its layout.");
        }

        var liveBeforePreparation = CurrentProjectedText(projection);
        var preparation = live.DuplicateForEditing();
        controller.CurrentPlan.Pages.Add(preparation);
        controller.AdjustPageScale(preparation.Id, 1);
        var liveAfterPreparation = CurrentProjectedText(projection);
        Check(preparation.FontAdjustment == live.FontAdjustment + 4, "The preparation page should receive the adjustment.");
        Check(liveAfterPreparation == liveBeforePreparation && projection.LivePageId == live.Id,
            "Changing the preparation page must not change the live projection.");
    }

    private static (string Text, double FontSize) CurrentProjectedText(ProjectionWindow projection)
    {
        var host = (ContentControl)projection.FindName("PassageContent");
        var visual = (DependencyObject)host.Content;
        var block = Descendants(visual).OfType<TextBlock>().Single();
        return (block.Text, block.FontSize);
    }

    private static MainWindow NewController()
    {
        EnsureTestApplication();
        var root = FindRepositoryRoot();
        var dataRoot = Path.Combine(root, "tests", "ScriptureCompare.App.Tests", "obj", "isolated", Guid.NewGuid().ToString("N"));
        var bible = SpbBible.Load(Path.Combine(root, "data", "CHI_US_corrected.spb"));
        return new MainWindow(bible, new LocalDataStore(dataRoot), new DisplaySettings());
    }

    private static void ProjectionSelection()
    {
        // No application startup or actual display is opened. MainWindow receives
        // a fresh, isolated store so it cannot read or change the user's data.
        EnsureTestApplication();
        var root = FindRepositoryRoot();
        var dataRoot = Path.Combine(root, "tests", "ScriptureCompare.App.Tests", "obj", "isolated", Guid.NewGuid().ToString("N"));
        var bible = SpbBible.Load(Path.Combine(root, "data", "CHI_US_corrected.spb"));
        var controller = new MainWindow(bible, new LocalDataStore(dataRoot), new DisplaySettings());
        var live = controller.CurrentPage;
        live.ContentType = PageContentType.Lyrics;
        live.Lyrics.AddRange(["一", "二", "三", "四", "五"]);
        live.LyricsSelectionEnabled = true;
        live.DisplayMode = PageDisplayMode.Scroll;
        live.LyricsSelectedIndices.AddRange([0, 1]);
        var projection = new ProjectionWindow(controller, true);
        projection.LoadSnapshot(live.Id, 0, 0);
        Check(projection.CurrentMode == PageDisplayMode.Paginated, "A selected group should use pagination.");
        projection.NavigateRight();
        Check(live.LyricsSelectedIndices.SequenceEqual([2, 3]), "Next page did not update the live selection.");
        projection.NavigateLeft();
        Check(live.LyricsSelectedIndices.SequenceEqual([0, 1]), "Previous page did not update the live selection.");
        var other = live.DuplicateForEditing();
        other.LyricsSelectedIndices.Clear();
        other.LyricsSelectedIndices.Add(4);
        Check(!projection.TryApplyLyricsSelection(other), "A different page should not change the projection.");
        var modified = live.Clone();
        modified.Lyrics[0] = "新内容";
        Check(!projection.TryApplyLyricsSelection(modified), "Changed text should not change the projection.");
        live.LyricsSelectedIndices.Clear();
        live.LyricsSelectedIndices.Add(4);
        live.LyricsPageSize = 1;
        Check(projection.TryApplyLyricsSelection(live), "The matching live page should update the projection.");
        projection.NavigateLeft();
        Check(live.LyricsSelectedIndices.SequenceEqual([3]), "Navigation should use the newly applied selection.");
    }

    private static void ClearLyricsSelection()
    {
        // All data for this controller is written to an isolated test directory.
        EnsureTestApplication();
        var root = FindRepositoryRoot();
        var dataRoot = Path.Combine(root, "tests", "ScriptureCompare.App.Tests", "obj", "isolated", Guid.NewGuid().ToString("N"));
        var bible = SpbBible.Load(Path.Combine(root, "data", "CHI_US_corrected.spb"));
        var controller = new MainWindow(bible, new LocalDataStore(dataRoot), new DisplaySettings());
        var live = controller.CurrentPage;
        live.ContentType = PageContentType.Lyrics;
        live.Lyrics.AddRange(["第一句", "", "第二句", "第三句", "第四句"]);
        live.LyricsIncludeBlankLines = true;
        InvokePrivate(controller, "RefreshPassages");

        var clear = controller.FindName("LyricsClearSelectionButton") as Button ?? throw new InvalidOperationException("Clear button not found.");
        var lines = controller.FindName("LyricsLinesList") as ListBox ?? throw new InvalidOperationException("Lyrics list not found.");
        Check(!clear.IsEnabled, "A legacy page should not offer clear before selection begins.");
        clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!live.LyricsSelectionEnabled && live.LyricsSelectedIndices.Count == 0, "Clearing a legacy page must not change its existing display mode.");

        live.LyricsSelectionEnabled = true;
        live.LyricsSelectedIndices.AddRange([0, 1, 2]);
        InvokePrivate(controller, "RefreshPassages");
        Check(clear.IsEnabled, "Clear must be available when lyrics are selected.");
        Check(lines.SelectedItems.Count == 3, "Initial UI selection does not match the page.");
        clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(live.LyricsSelectionEnabled && live.LyricsSelectedIndices.Count == 0, "Clear should leave selection mode enabled with no selected lines.");
        Check(lines.SelectedItems.Count == 0 && !clear.IsEnabled, $"Clear should reset the list and disable the clear button (selected={lines.SelectedItems.Count}, enabled={clear.IsEnabled}).");
        Check(live.LyricsIncludeBlankLines, "Clearing selection changed the empty-line option.");

        lines.SelectedItems.Add(lines.Items[1]);
        Check(live.LyricsSelectedIndices.SequenceEqual([1]) && clear.IsEnabled, "A selected blank line should enable clear.");
        clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(live.LyricsSelectedIndices.Count == 0 && lines.SelectedItems.Count == 0, "A selected blank line was not cleared.");

        lines.SelectedItems.Add(lines.Items[2]);
        lines.SelectedItems.Add(lines.Items[4]);
        Check(live.LyricsSelectedIndices.SequenceEqual([2, 4]) && clear.IsEnabled, "Reselecting lines after clearing failed.");

        // Load an offscreen projection snapshot and prepare a different lyrics page.
        // Editing and clearing the preparation page must leave the live snapshot intact.
        var projection = new ProjectionWindow(controller, true);
        projection.LoadSnapshot(live.Id, 0, 0);
        typeof(MainWindow).GetField("_projectionWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(controller, projection);
        var indicator = (TextBlock)projection.FindName("PageIndicator");
        var before = indicator.Text;
        Check(before.Contains("已选 2 行"), "The live snapshot should show two selected lines.");
        var preparation = live.DuplicateForEditing();
        preparation.LyricsSelectedIndices.Clear();
        preparation.LyricsSelectedIndices.AddRange([0, 1, 2]);
        controller.CurrentPlan.Pages.Add(preparation);
        typeof(MainWindow).GetField("_currentPage", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(controller, preparation);
        InvokePrivate(controller, "RefreshPassages");
        clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(preparation.LyricsSelectedIndices.Count == 0, "The preparation page was not cleared.");
        Check(indicator.Text == before && projection.LivePageId == live.Id, "Clearing a different page changed the live projection.");
        lines.SelectedItems.Add(lines.Items[3]);
        Check(preparation.LyricsSelectedIndices.SequenceEqual([3]), "Preparing a new selection failed.");
        Check(indicator.Text == before, "Reselecting on a different page changed the live projection.");

        // The currently projected page follows the same existing live-selection
        // behavior: clearing it refreshes the projection to an empty selection.
        typeof(MainWindow).GetField("_currentPage", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(controller, live);
        InvokePrivate(controller, "RefreshPassages");
        clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(live.LyricsSelectedIndices.Count == 0 && indicator.Text.Contains("已选 0 行"), "Clearing the live page should update its projected selection.");
    }

    private static void InvokePrivate(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);

    private static void EnsureTestApplication()
    {
        if (Application.Current is not null) return;
        var app = new TestApplication();
        app.InitializeComponent();
    }

    private static ProjectionPage NewPage(LyricsPresentation presentation, IEnumerable<string> lines, IEnumerable<int> indices)
    {
        var page = new ProjectionPage { ContentType = PageContentType.Lyrics, LyricsSelectionEnabled = true, LyricsPresentation = presentation };
        page.Lyrics.AddRange(lines);
        page.LyricsSelectedIndices.AddRange(indices);
        return page;
    }

    private static Grid MakeVisual(ScripturePage page)
    {
        var root = new Grid { Width = LogicalSize.Width, Height = LogicalSize.Height, Background = Brushes.Black };
        root.Children.Add(ScriptureLayoutEngine.CreateVisual(page, Brushes.White, false));
        root.Measure(LogicalSize);
        root.Arrange(new Rect(LogicalSize));
        root.UpdateLayout();
        return root;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static Rect Bounds(FrameworkElement element, FrameworkElement root) =>
        element.TransformToAncestor(root).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    private static bool IsVisible(Rect rect) =>
        rect.Left >= 0 && rect.Top >= 0 && rect.Right <= LogicalSize.Width && rect.Bottom <= LogicalSize.Height;

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ScriptureCompare.sln"))) return directory.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate ScriptureCompare.sln above the test executable.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
