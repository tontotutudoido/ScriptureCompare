using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScriptureCompare.App;
using ScriptureCompare.Core;

// Offscreen WPF layout checks: no native window is shown and no user settings are read.
internal static class MainWindowLayoutTests
{
    public static void ResizingKeepsWholeInterfaceVisible()
    {
        if (Application.Current is null)
        {
            var app = new TestApplication();
            app.InitializeComponent();
        }

        var repo = FindRoot();
        var bible = SpbBible.Load(Path.Combine(repo, "data", "CHI_US_corrected.spb"));
        var testStore = Path.Combine(repo, "tests", "ScriptureCompare.App.Tests", "obj", "isolated", Guid.NewGuid().ToString("N"));
        var window = new MainWindow(bible, new LocalDataStore(testStore), new DisplaySettings());
        var root = (FrameworkElement)window.Content;
        root.Resources.MergedDictionaries.Add(window.Resources);
        window.Content = null;
        var viewport = (ScrollViewer)window.FindName("UiViewport");
        var content = (FrameworkElement)window.FindName("UiContent");

        foreach (var lyrics in new[] { false, true })
        {
            double? normalScale = null;
            if (lyrics)
            {
                var page = window.CurrentPage;
                page.ContentType = PageContentType.Lyrics;
                page.Lyrics.AddRange(["第一句", "", "第二句", "第三句"]);
                page.LyricsSelectionEnabled = true;
                page.LyricsSelectedIndices.AddRange([0, 2]);
                typeof(MainWindow).GetMethod("RefreshPassages", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);
            }

            // Include the reported narrow/tall shape, a short/wide shape, common
            // sizes, minimum dimensions, and a return to the initial dimensions.
            foreach (var (width, height) in new[] { (1200, 760), (660, 900), (1200, 350), (400, 300), (900, 600), (1200, 760) })
            {
                Layout(root, width, height);
                var label = $"{(lyrics ? "lyrics" : "scripture")} {width}x{height}";
                var scale = content.LayoutTransform.Value.M11;
                if (width == 1200 && height == 760) normalScale = scale;
                if ((width == 660 && height == 900) || (width == 1200 && height == 350))
                    Require(scale < normalScale, $"{label}: contents did not shrink from the normal window size.");
                if (width == 660 && height == 900)
                    SaveScreenshot(root, repo, lyrics ? "narrow-lyrics.png" : "narrow-scripture.png", width, height);
                if (width == 1200 && height == 760)
                    SaveScreenshot(root, repo, lyrics ? "normal-lyrics.png" : "normal-scripture.png", width, height);
                Require(viewport.ScrollableWidth < 0.75 && viewport.ScrollableHeight < 0.75,
                    $"{label}: outer scrolling remains ({viewport.ScrollableWidth:F2}, {viewport.ScrollableHeight:F2}).");
                Inside(content, root, label + " content");
                foreach (var name in new[] { "SermonNameTextBox", "PagesList", "QuickReferenceTextBox", "PreviewBorder", "GoLiveButton", "PreviousLargePageButton", "NextLargePageButton" })
                {
                    if (lyrics && name == "QuickReferenceTextBox") continue;
                    var control = window.FindName(name) as FrameworkElement ?? throw new InvalidOperationException($"Missing {name}");
                    Inside(control, root, label + " " + name);
                    Inside(control, content, label + " " + name + " within content");
                }
                if (lyrics)
                {
                    foreach (var name in new[] { "LyricsClearSelectionButton", "LyricsLinesList", "LyricsIncludeBlankCheck", "LyricsSubtitleRadio" })
                    {
                        var control = (FrameworkElement)window.FindName(name);
                        Inside(control, root, label + " " + name);
                        Inside(control, content, label + " " + name + " within content");
                    }
                }

                foreach (var text in new[] { "歌篇库", "导入 ▾", "导出", "译本 ▾", "外观 ▾", "黑屏", "结束投影" })
                {
                    var control = Descendants(content).OfType<Button>().FirstOrDefault(b => Equals(b.Content, text));
                    Require(control is not null, $"{label}: missing button {text}.");
                    Inside(control!, root, label + " " + text);
                    Inside(control!, content, label + " " + text + " within content");
                }

                var appearanceMenu = ((Button)window.FindName("ThemeButton")).ContextMenu;
                Require(appearanceMenu is not null, $"{label}: the appearance menu is missing.");
                foreach (var text in new[] { "文字颜色", "背景颜色" })
                {
                    var item = appearanceMenu!.Items.OfType<MenuItem>().SingleOrDefault(menuItem => Equals(menuItem.Header, text));
                    Require(item is { IsEnabled: true }, $"{label}: missing or disabled appearance action {text}.");
                }

                // ScrollChanged is a bubbling event. A change inside a list or
                // preview must never be mistaken for resizing the outer window.
                var innerScroll = Descendants(content).OfType<ScrollViewer>().First();
                var oldWidth = content.Width;
                var oldHeight = content.Height;
                var innerChange = (ScrollChangedEventArgs)Activator.CreateInstance(typeof(ScrollChangedEventArgs),
                    BindingFlags.Instance | BindingFlags.NonPublic, null,
                    [new Vector(), new Vector(), new Size(100, 100), new Vector(), new Size(100, 100), new Vector(100, 100)], null)!;
                innerChange.RoutedEvent = ScrollViewer.ScrollChangedEvent;
                innerScroll.RaiseEvent(innerChange);
                Require(Math.Abs(content.LayoutTransform.Value.M11 - scale) < 0.000001 && content.Width == oldWidth && content.Height == oldHeight,
                    $"{label}: inner scroll changed the outer UI scale or dimensions.");
            }
        }
    }

    private static void Layout(FrameworkElement root, double width, double height)
    {
        for (var i = 0; i < 5; i++)
        {
            root.Measure(new Size(width, height));
            root.Arrange(new Rect(0, 0, width, height));
            root.UpdateLayout();
        }
    }

    private static void Inside(FrameworkElement element, FrameworkElement root, string label)
    {
        Require(element.ActualWidth > 0 && element.ActualHeight > 0, $"{label} has no size.");
        var rect = element.TransformToAncestor(root).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        Require(rect.Left >= -0.75 && rect.Top >= -0.75 && rect.Right <= root.ActualWidth + 0.75 && rect.Bottom <= root.ActualHeight + 0.75,
            $"{label} outside {root.ActualWidth:F2}x{root.ActualHeight:F2}: {rect}.");
    }

    private static void SaveScreenshot(FrameworkElement root, string repo, string name, int width, int height)
    {
        var directory = Path.Combine(repo, "tests", "ScriptureCompare.App.Tests", "obj", "layout-screenshots");
        Directory.CreateDirectory(directory);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(directory, name));
        encoder.Save(stream);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "ScriptureCompare.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static void Require(bool result, string message)
    {
        if (!result) throw new InvalidOperationException(message);
    }
}
