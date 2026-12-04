using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScriptureCompare.App;
using ScriptureCompare.Core;

// These checks create detached WPF content only: no startup, clipboard, dialogs or user settings.
internal static class BibleImportReportWindowTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Readable translations show a summary before collapsed reading and reference details", SummaryBeforeDetails);
        yield return ("Read-blocking reasons remain visible and cannot be confirmed as usable", BlockingReasonsRemainVisible);
        yield return ("Saved report review and custom confirmation keep their distinct actions", ReviewAndCustomActions);
        yield return ("Report actions remain reachable at 360 by 300 with all details expanded", SmallReportKeepsActionsVisible);
        yield return ("Saved Bible reports and the active header avoid grading the translation by warning count", LibraryAndHeaderDoNotGradeTranslation);
        yield return ("Copy payload and exported report retain every observation and cannot overwrite the scripture source", CopiesAndExportsCompleteReport);
    }

    private static void SummaryBeforeDetails()
    {
        EnsureApplication();
        var report = ManyNotes();
        var original = JsonSerializer.Serialize(report);
        var window = new BibleImportReportWindow(report, true);
        var root = (FrameworkElement)window.Content;
        Check(Find<TextBlock>(root, "ReportStatusTitle").Text == "读取完成，可以使用", "Reference numbering notes turned a usable Bible into a warning headline.");
        Check(Find<TextBlock>(root, "ReportSummary").Text.Contains("73", StringComparison.Ordinal), "The source book count is missing from the summary.");
        var expanders = Logical(root).OfType<Expander>().ToArray();
        Check(expanders.Length == 2 && expanders.All(expander => !expander.IsExpanded), "Normal notes should start collapsed in their two sections.");
        var referenceText = Find<TextBox>(root, "ReportReferenceDetails").Text;
        var readingText = Find<TextBox>(root, "ReportReadingDetails").Text;
        Check(referenceText.Contains("参考书卷 1000", StringComparison.Ordinal) && readingText.Contains("留空位置 250", StringComparison.Ordinal), "Collapsed details lost report entries.");
        Check(!referenceText.Contains("SUSPECT_CHAPTER_END", StringComparison.Ordinal) && !readingText.Contains("EMPTY_VERSE", StringComparison.Ordinal), "Internal issue codes are shown in the user report.");
        Check(Logical(root).OfType<TextBlock>().Count() < 30, "A long report expanded into hundreds of default rows instead of type summaries.");
        Check(JsonSerializer.Serialize(report) == original, "Displaying a saved report rewrote its original observations.");
        window.Close();
    }

    private static void BlockingReasonsRemainVisible()
    {
        EnsureApplication();
        var report = Report(new BibleImportIssue(BibleImportSeverity.Error, "READ_ERROR", "测试结构无法读取，详细原因必须保留。", "源文件第 12 行"));
        var window = new BibleImportReportWindow(report, true);
        var root = (FrameworkElement)window.Content;
        var details = Find<TextBox>(root, "ReportBlockingDetails");
        Check(Find<TextBlock>(root, "ReportStatusTitle").Text.Contains("本软件", StringComparison.Ordinal) &&
              details.Text.Contains("详细原因必须保留", StringComparison.Ordinal) && details.Text.Contains("第 12 行", StringComparison.Ordinal), "The report hid or diluted a blocking reason.");
        Check(Logical(root).OfType<Expander>().All(expander => !Logical(expander).Contains(details)), "Blocking reasons must not require opening an expander.");
        Check(!Buttons(root).Any(button => button.IsDefault) && Buttons(root).Any(button => Equals(button.Content, "选择其他文件")), "A failed read offered confirmation or asked for a different translation rather than another file.");
        window.Close();

        var unfinished = new BibleImportReportWindow(Report(), false);
        Check(!Buttons((FrameworkElement)unfinished.Content).Any(button => button.IsDefault), "A read without a usable Bible offered confirmation.");
        Check(Find<TextBlock>((FrameworkElement)unfinished.Content, "ReportStatusTitle").Text.Contains("尚未完成", StringComparison.Ordinal), "An unfinished read was labeled usable.");
        unfinished.Close();
    }

    private static void ReviewAndCustomActions()
    {
        EnsureApplication();
        var report = ManyNotes();
        var review = new BibleImportReportWindow(report, true, reviewOnly: true);
        var reviewButtons = Buttons((FrameworkElement)review.Content).ToArray();
        Check(reviewButtons.Length == 3 && reviewButtons.Any(button => Equals(button.Content, "关闭")) &&
              !reviewButtons.Any(button => Equals(button.Content, "选择其他文件") || Equals(button.Content, "使用这个译本")), "Reviewing a saved report should not activate or reimport a Bible.");
        review.Close();
        var recheck = new BibleImportReportWindow(report, true, confirmText: "确认读取并使用", cancelText: "取消本次读取");
        var actions = Buttons((FrameworkElement)recheck.Content).ToArray();
        Check(actions.Single(button => button.IsDefault).Content.Equals("确认读取并使用") && actions.Any(button => Equals(button.Content, "取消本次读取")), "Rechecking lost its caller-supplied confirmation and cancellation actions.");
        recheck.Close();
    }

    private static void SmallReportKeepsActionsVisible()
    {
        EnsureApplication();
        foreach (var reviewOnly in new[] { false, true })
        {
            var window = new BibleImportReportWindow(ManyNotes(), true, reviewOnly, "确认读取并使用", "取消本次读取");
            var root = (FrameworkElement)window.Content;
            window.Content = null;
            foreach (var size in new[] { new Size(640, 400), new Size(360, 300), new Size(860, 680) })
            foreach (var expanded in new[] { false, true })
            {
                foreach (var expander in Logical(root).OfType<Expander>()) expander.IsExpanded = expanded;
                Layout(root, size);
                var body = Find<ScrollViewer>(root, "ReportBodyScroll");
                Check(body.ScrollableWidth < 0.75, "Report requires horizontal scrolling on a supported small display.");
                foreach (var button in Buttons(root)) Inside(button, root);
                if (!reviewOnly && size.Width == 360 && expanded)
                    SaveScreenshot(root, "report-360x300-expanded.png", size);
                if (!reviewOnly && size.Width == 640 && !expanded)
                    SaveScreenshot(root, "report-640x400-summary.png", size);
            }
            window.Close();
        }
    }

    private static void LibraryAndHeaderDoNotGradeTranslation()
    {
        EnsureApplication();
        var directory = Path.Combine(FindRoot(), "tests", "ScriptureCompare.App.Tests", "obj", "report-library", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "sample.xml");
        File.WriteAllText(path, "<verseFile><v b=\"GEN\" c=\"1\" v=\"1\">Original text.</v></verseFile>");
        var store = new LocalDataStore(Path.Combine(directory, "isolated-user-data"));
        var library = new BibleLibrary(store.RootDirectory);
        using var prepared = library.PrepareImport(path);
        Check(prepared.Result.CanUse && prepared.Result.Report.WarningCount > 0, "The test needs a usable source with reference-numbering observations.");
        var entry = library.CommitImport(prepared);
        library.SetActive(entry.Id);
        var before = library.GetReport(entry.Id).ToText();
        var list = new BibleLibraryWindow(library, new BibleLibraryWorkflow(library));
        var listText = string.Join("\n", Logical((FrameworkElement)list.Content).OfType<TextBlock>().Select(block => block.Text));
        Check(listText.Contains("读取报告已保存", StringComparison.Ordinal) && !listText.Contains("待核对", StringComparison.Ordinal) && !listText.Contains("无检查警告", StringComparison.Ordinal), "The library still grades translations by their warning count.");
        Check(Buttons((FrameworkElement)list.Content).Any(button => Equals(button.Content, "查看读取报告") && button.IsEnabled), "A usable Bible's saved report cannot be opened.");
        list.Close();
        var result = library.Load(entry.Id);
        var controller = new MainWindow(result.Bible!, store, new DisplaySettings());
        controller.ConfigureBibleLibrary(library, new BibleLibrarySelection(entry, result));
        var tooltip = ((Button)controller.FindName("BibleImportReportButton")).ToolTip?.ToString() ?? "";
        Check(tooltip.Contains("读取范围与编号说明", StringComparison.Ordinal) && !tooltip.Contains("待核对", StringComparison.Ordinal), "The active Bible tooltip still frames numbering observations as problems.");
        Check(library.GetReport(entry.Id).ToText() == before && library.GetActiveEntry()?.Id == entry.Id, "Review UI changed the saved report or active translation.");
        controller.GetType().GetField("_allowClose", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(controller, true);
        controller.Close();
    }

    private static BibleImportReport ManyNotes() => Report(
        Enumerable.Range(1, 1000).Select(number => new BibleImportIssue(BibleImportSeverity.Warning, "SUSPECT_CHAPTER_END", "参考编号与来源不同。", $"参考书卷 {number}"))
            .Concat(Enumerable.Range(1, 250).Select(number => new BibleImportIssue(BibleImportSeverity.Info, "EMPTY_VERSE", "此位置在来源中留空。", $"留空位置 {number}")))
            .Append(new(BibleImportSeverity.Info, "VERSE_BRIDGES", "保留来源中的合节。"))
            .ToArray());

    private static void CopiesAndExportsCompleteReport()
    {
        EnsureApplication();
        var directory = Path.Combine(FindRoot(), "tests", "ScriptureCompare.App.Tests", "obj", "report-export", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var source = Path.Combine(directory, "original-source.xml");
        const string original = "Original Bible source must remain unchanged.";
        File.WriteAllText(source, original);
        var json = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(ManyNotes()))!;
        json["SourcePath"] = source;
        var report = JsonSerializer.Deserialize<BibleImportReport>(json.ToJsonString())!;
        var before = JsonSerializer.Serialize(report);
        var window = new BibleImportReportWindow(report, true);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var payload = (string)typeof(BibleImportReportWindow).GetMethod("GetReportText", flags)!.Invoke(window, null)!;
        var save = typeof(BibleImportReportWindow).GetMethod("SaveReportToFile", flags)!;
        var destination = Path.Combine(directory, "read-report.txt");
        save.Invoke(window, [destination]);
        var bytes = File.ReadAllBytes(destination);
        Check(bytes.Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }) && File.ReadAllText(destination) == payload && payload == report.ToText(true),
            "Copy payload and UTF-8 exported text diverged.");
        Check(payload.Contains("参考书卷 1000", StringComparison.Ordinal) && payload.Contains("留空位置 250", StringComparison.Ordinal),
            "Full copy/export truncated the last observations.");
        try { save.Invoke(window, [source]); throw new InvalidOperationException("Export overwrote scripture source."); }
        catch (TargetInvocationException exception) when (exception.InnerException is InvalidOperationException) { }
        Check(File.ReadAllText(source) == original && JsonSerializer.Serialize(report) == before, "Export changed source scripture or original observations.");
        window.Close();
    }

    private static BibleImportReport Report(params BibleImportIssue[] issues) => JsonSerializer.Deserialize<BibleImportReport>(JsonSerializer.Serialize(new
    {
        SourcePath = "example-usfm.zip", Format = "USFM", BookCount = 73, ChapterCount = 1334, VerseCount = 35811, BridgeCount = 2, Issues = issues
    }))!;

    private static IEnumerable<Button> Buttons(FrameworkElement root) => Logical(root).OfType<Button>();
    private static T Find<T>(DependencyObject root, string name) where T : FrameworkElement => Logical(root).OfType<T>().Single(element => element.Name == name);
    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var descendant in Logical(child)) yield return descendant;
    }
    private static void Layout(FrameworkElement root, Size size)
    {
        for (var i = 0; i < 4; i++)
        {
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
        }
    }
    private static void Inside(FrameworkElement control, FrameworkElement root)
    {
        var bounds = control.TransformToAncestor(root).TransformBounds(new Rect(0, 0, control.ActualWidth, control.ActualHeight));
        Check(control.ActualWidth > 0 && control.ActualHeight > 0 && bounds.Left >= -0.75 && bounds.Top >= -0.75 &&
              bounds.Right <= root.ActualWidth + 0.75 && bounds.Bottom <= root.ActualHeight + 0.75, $"Report action {((Button)control).Content} is outside {root.ActualWidth} by {root.ActualHeight}: {bounds}.");
    }
    private static void SaveScreenshot(FrameworkElement root, string filename, Size size)
    {
        var directory = Path.Combine(FindRoot(), "tests", "ScriptureCompare.App.Tests", "obj", "report-screenshots");
        Directory.CreateDirectory(directory);
        var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(directory, filename));
        encoder.Save(stream);
    }
    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "ScriptureCompare.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository root not found.");
    }
    private static void EnsureApplication()
    {
        if (Application.Current is not null) return;
        var app = new TestApplication();
        app.InitializeComponent();
    }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
