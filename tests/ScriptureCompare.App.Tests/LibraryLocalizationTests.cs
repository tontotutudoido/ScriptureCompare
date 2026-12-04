using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ScriptureCompare.App;
using ScriptureCompare.Core;

internal static class LibraryLocalizationTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("All eight translation-library interfaces preserve source names and original reading records", KeepsSourceDataAcrossLanguages);
        yield return ("Translation-library dialog actions remain reachable in Arabic RTL and the other seven languages", DialogActionsFitAcrossLanguages);
    }

    private static void KeepsSourceDataAcrossLanguages()
    {
        EnsureApplication();
        var entry = new BibleLibraryEntry(Guid.NewGuid(), "关闭", "中文-مرحبا.xml", "USFM", new string('A', 64), DateTimeOffset.UtcNow, 1);
        var report = NewReport();
        var before = JsonSerializer.Serialize(report);
        var previous = UiText.CurrentLanguage;
        try
        {
            foreach (var language in UiText.SupportedLanguages)
            {
                UiText.SetLanguage(language.Id);
                var rename = new BibleRenameWindow(entry);
                var input = (TextBox)typeof(BibleRenameWindow).GetField("_name", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(rename)!;
                Check(input.Text == entry.Name && input.FlowDirection == FlowDirection.LeftToRight, "A source name was translated or its input direction changed.");
                var read = new BibleImportReportWindow(report, true);
                var elements = Logical((DependencyObject)read.Content).OfType<FrameworkElement>().ToArray();
                var title = elements.OfType<TextBlock>().Single(block => block.Name == "ReportStatusTitle");
                Check(title.Text == UiText.T("读取完成，可以使用"), "Read status did not use the selected UI language.");
                if (language.Id != "zh") Check(title.Text != "读取完成，可以使用", "Missing translated status.");
                var details = elements.OfType<TextBox>().Single(box => box.Name == "ReportReadingDetails");
                Check(details.Text.Contains("关闭 1:2", StringComparison.Ordinal) && details.Text.Contains("原始记录：关闭", StringComparison.Ordinal) && details.FlowDirection == FlowDirection.LeftToRight,
                    "Source reference or observation was translated or mirrored.");
                Check(JsonSerializer.Serialize(report) == before, "Changing interface language rewrote source observations.");
                Check(read.FlowDirection == (language.Id == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight), "Report direction does not match its interface language.");
                read.Close();
                rename.Close();
            }
        }
        finally { UiText.SetLanguage(previous); }
    }

    private static void DialogActionsFitAcrossLanguages()
    {
        EnsureApplication();
        var directory = Path.Combine(FindRoot(), "tests", "ScriptureCompare.App.Tests", "obj", "library-localization", Guid.NewGuid().ToString("N"));
        var library = new BibleLibrary(directory);
        var entry = new BibleLibraryEntry(Guid.NewGuid(), "User title العربية", "sample.xml", "USFM", new string('A', 64), DateTimeOffset.UtcNow, 0);
        var previous = UiText.CurrentLanguage;
        try
        {
            foreach (var language in UiText.SupportedLanguages)
            {
                UiText.SetLanguage(language.Id);
                Window[] windows = [new BibleRenameWindow(entry), new BibleLibraryWindow(library, new BibleLibraryWorkflow(library)), new BibleImportReportWindow(NewReport(), true, confirmText: UiText.T("导入并使用"), cancelText: UiText.T("取消导入"))];
                foreach (var window in windows)
                {
                    var root = (FrameworkElement)window.Content!;
                    // Detached layout preserves the effective direction inherited
                    // from the real window instead of silently testing LTR only.
                    var direction = root.FlowDirection;
                    window.Content = null;
                    root.FlowDirection = direction;
                    foreach (var size in new[] { new Size(360, 300), new Size(640, 400), new Size(860, 680) })
                    {
                        foreach (var expander in Logical(root).OfType<Expander>()) expander.IsExpanded = true;
                        for (var i = 0; i < 3; i++) { root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout(); }
                        foreach (var button in Logical(root).OfType<Button>().Where(button => button.Visibility == Visibility.Visible))
                        {
                            var bounds = button.TransformToAncestor(root).TransformBounds(new Rect(button.RenderSize));
                            Check(bounds.Left >= -1 && bounds.Top >= -1 && bounds.Right <= root.ActualWidth + 1 && bounds.Bottom <= root.ActualHeight + 1 && button.ActualHeight > 0,
                                $"{language.Id} {window.GetType().Name}: button outside {size}: {button.Content} ({bounds}).");
                        }
                    }
                    window.Close();
                }
            }
        }
        finally { UiText.SetLanguage(previous); }
    }

    private static BibleImportReport NewReport() => JsonSerializer.Deserialize<BibleImportReport>(JsonSerializer.Serialize(new
    {
        SourcePath = "中文-مرحبا.xml", Format = "USFM", BookCount = 73, ChapterCount = 1334, VerseCount = 35811, BridgeCount = 2,
        Issues = new[] { new BibleImportIssue(BibleImportSeverity.Info, "EMPTY_VERSE", "原始记录：关闭", "关闭 1:2") }
    }))!;

    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var descendant in Logical(child)) yield return descendant;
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

    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
