using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScriptureCompare.App;
using ScriptureCompare.Core;

// Detached controls exercise real direction inheritance and the same resize
// helper used by the windows. No window, file picker or live display is opened.
internal static class LocalizedAuxiliaryWindowTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        foreach (var option in UiText.SupportedLanguages)
        {
            var language = option.Id;
            yield return ($"{language}: both localized pickers retain source Tobit, sparse chapters and reachable actions", () => Pickers(language));
            yield return ($"{language}: hymn and crop controls fit while names and image orientation remain unchanged", () => HymnAndCrop(language));
            yield return ($"{language}: projection tools use UI language while live content and stage direction remain unchanged", () => ProjectionTools(language));
        }
    }

    private static void Pickers(string language)
    {
        using var fixture = new Fixture(language);
        var bible = fixture.Bible;
        var originalText = bible.Books.SelectMany(book => bible.GetChapterNumbers(book.Id)
            .SelectMany(chapter => bible.GetChapter(book.Id, chapter).Select(verse => verse.Text))).ToArray();
        var picker = new PassagePickerWindow(bible);
        var root = Detach(picker);
        AssertDirection(root, language);
        var resize = AttachResize(picker, root, 920, 700);
        var choices = (Panel)picker.FindName("ChoicesPanel");
        Click(choices, UiText.F("旧约（{0}卷）", 2));
        Check(Labels(choices).Contains(Fixture.BookName), "Source book name was translated or omitted.");
        Click(choices, Fixture.BookName);
        Check(Labels(choices).SequenceEqual([UiText.F("第{0}章", 1), UiText.F("第{0}章", 3)]), "Sparse chapter numbers changed.");
        Click(choices, UiText.F("第{0}章", 3));
        Check(Labels(choices).SequenceEqual([UiText.F("第{0}节", 7)]), "Source verse number changed.");
        foreach (var size in new[] { new Size(860, 680), new Size(640, 400), new Size(360, 300) })
        {
            Resize(root, resize, size);
            NoHorizontalOverflow((ScrollViewer)root);
            foreach (var button in Logical(root).OfType<Button>().Where(button => Equals(button.Content, UiText.T("取消")) || ReferenceEquals(button, picker.FindName("BackButton"))))
                Inside(button, root);
            foreach (var button in choices.Children.OfType<Button>()) Inside(button, root);
            if (language is "ar" or "fr" && size.Width == 640) Screenshot(root, $"{language}-stepped-640x400", size);
        }
        Click(choices, UiText.F("第{0}节", 7));
        var singleVerse = (Button)picker.FindName("SingleVerseButton");
        Check(Equals(singleVerse.Content, UiText.F("无（只显示第{0}节）", 7)), "Pinned single-verse action lost its source verse label.");
        singleVerse.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var summary = choices.Children.OfType<StackPanel>().Single();
        Check(summary.FlowDirection == FlowDirection.LeftToRight && summary.Children.OfType<TextBlock>().Any(block => block.Text.Contains(Fixture.Body, StringComparison.Ordinal)),
            "Localized confirmation changed the passage body or its existing display direction.");
        picker.Close();

        var pinned = new SingleScreenPassagePickerWindow(bible);
        var pinnedRoot = Detach(pinned);
        AssertDirection(pinnedRoot, language);
        var pinnedResize = AttachResize(pinned, pinnedRoot, 1240, 680);
        Click((Panel)pinned.FindName("TestamentPanel"), UiText.T("旧约"));
        Click((Panel)pinned.FindName("BookPanel"), Fixture.BookName);
        Check(Labels((Panel)pinned.FindName("ChapterPanel")).SequenceEqual(["1", "3"]), "Pinned picker invented a chapter.");
        Click((Panel)pinned.FindName("ChapterPanel"), "3");
        Check(Labels((Panel)pinned.FindName("StartVersePanel")).SequenceEqual(["7"]), "Pinned picker changed a verse number.");
        Click((Panel)pinned.FindName("StartVersePanel"), "7");
        Check(((TextBlock)pinned.FindName("SelectionPathText")).Text.Contains(Fixture.BookName, StringComparison.Ordinal), "Pinned path changed the source book name.");
        foreach (var size in new[] { new Size(860, 680), new Size(640, 400), new Size(360, 300) })
        {
            Resize(pinnedRoot, pinnedResize, size);
            NoHorizontalOverflow((ScrollViewer)pinnedRoot);
            foreach (var button in ((Panel)pinned.FindName("TestamentPanel")).Children.OfType<Button>()) Inside(button, pinnedRoot);
            foreach (var button in Logical(pinnedRoot).OfType<Button>().Where(button => Equals(button.Content, UiText.T("取消")) || ReferenceEquals(button, pinned.FindName("SingleVerseButton"))))
                Inside(button, pinnedRoot);
            AssertButtonText((Button)pinned.FindName("WholeChapterButton"));
            if (language is "ar" or "fr" && size.Width == 860) Screenshot(pinnedRoot, $"{language}-pinned-860x680", size);
        }
        Check(originalText.SequenceEqual(bible.Books.SelectMany(book => bible.GetChapterNumbers(book.Id)
            .SelectMany(chapter => bible.GetChapter(book.Id, chapter).Select(verse => verse.Text)))), "Picker localization altered source text.");
        pinned.Close();
    }

    private static void HymnAndCrop(string language)
    {
        using var fixture = new Fixture(language);
        var hymn = new HymnLibraryWindow(fixture.Hymns);
        Invoke(hymn, "RefreshList", new object?[] { null });
        var hymnRoot = Detach(hymn);
        AssertDirection(hymnRoot, language);
        var resize = AttachResize(hymn, hymnRoot, 1180, 760);
        Check(((TextBlock)hymn.FindName("SelectedTitleText")).Text == Fixture.HymnName, "Library translated a user hymn name.");
        var preview = (Image)hymn.FindName("PreviewImage");
        Check(preview.FlowDirection == FlowDirection.LeftToRight, "UI direction mirrored the hymn preview.");
        AssertImage((BitmapSource)preview.Source);
        foreach (var size in new[] { new Size(860, 680), new Size(640, 400), new Size(360, 300) })
        {
            Resize(hymnRoot, resize, size);
            NoHorizontalOverflow((ScrollViewer)hymnRoot);
            foreach (var button in Logical(hymnRoot).OfType<Button>()) Inside(button, hymnRoot);
            if (language is "ar" or "fr" && size.Width == 860) Screenshot(hymnRoot, $"{language}-hymn-860x680", size);
        }
        hymn.Close();

        var page = fixture.Hymns.LoadPage(fixture.HymnId);
        var before = Convert.ToHexString(SHA256.HashData(page.ImageData));
        var crop = new CropImageWindow(page);
        var cropRoot = Detach(crop);
        AssertDirection(cropRoot, language);
        var cropResize = AttachResize(crop, cropRoot, 1120, 790);
        Check(((TextBox)crop.FindName("NameTextBox")).Text == Fixture.HymnName, "Crop editor translated the user name.");
        Check(((FrameworkElement)crop.FindName("ImageStage")).FlowDirection == FlowDirection.LeftToRight, "Crop coordinates inherited RTL.");
        AssertImage((BitmapSource)((Image)crop.FindName("SourceImage")).Source);
        foreach (var size in new[] { new Size(860, 680), new Size(640, 400), new Size(360, 300) })
        {
            Resize(cropRoot, cropResize, size);
            NoHorizontalOverflow((ScrollViewer)cropRoot);
            foreach (var button in Logical(cropRoot).OfType<Button>()) Inside(button, cropRoot);
            if (language is "ar" or "fr" && size.Width == 860) Screenshot(cropRoot, $"{language}-crop-860x680", size);
        }
        Check(before == Convert.ToHexString(SHA256.HashData(page.ImageData)) && page.Title == Fixture.HymnName, "Opening crop controls changed source image or title.");
        crop.Close();
    }

    private static void ProjectionTools(string language)
    {
        using var fixture = new Fixture(language);
        var controller = new MainWindow(fixture.Bible, new LocalDataStore(Path.Combine(fixture.Directory, "isolated-user-data")), new DisplaySettings());
        var page = controller.CurrentPage;
        page.ContentType = PageContentType.Lyrics;
        page.Title = Fixture.HymnName;
        page.Lyrics.AddRange(["旧约", "Cancel", "العربية — Original lyrics"]);
        var original = JsonSerializer.Serialize(page);
        var projection = new ProjectionWindow(controller, true);
        projection.LoadSnapshot(page.Id, 0, 0);
        Check(((FrameworkElement)projection.FindName("RootGrid")).FlowDirection == FlowDirection.LeftToRight &&
            ((FrameworkElement)projection.FindName("ProjectionSurface")).FlowDirection == FlowDirection.LeftToRight, "UI language mirrored the projection stage.");
        var menu = (ContextMenu)Invoke(projection, "BuildEmptyMenu")!;
        Invoke(projection, "PrepareMenu", menu);
        AssertDirection(menu, language);
        var labels = menu.Items.OfType<MenuItem>().Select(item => item.Header?.ToString() ?? "").ToArray();
        Check(labels.Contains(UiText.T("返回控制台")) && labels.Contains(UiText.T("黑屏")), "Projection tool labels did not use the UI language.");
        var displayed = new List<string>();
        // Legacy lyric mode intentionally displays two lines per small page.
        // Traverse those pages instead of expecting all source lines on page 1.
        for (var index = 0; index < 2; index++)
        {
            var content = (FrameworkElement)((ContentControl)projection.FindName("PassageContent")).Content;
            displayed.AddRange(Visual(content).OfType<TextBlock>().Select(block => block.Text));
            projection.NavigateRight();
        }
        Check(displayed.SequenceEqual(page.Lyrics), "UI localization changed or reordered lyric content.");
        Check(JsonSerializer.Serialize(page) == original, "Projection UI localization changed saved page data.");
        projection.Close();
        typeof(MainWindow).GetField("_allowClose", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(controller, true);
        controller.Close();
    }

    private static FrameworkElement Detach(Window window)
    {
        var root = (FrameworkElement)window.Content;
        var inheritedDirection = root.FlowDirection;
        window.Content = null;
        root.FlowDirection = inheritedDirection;
        // A detached control no longer receives its window's painted background.
        // Preserve that too so offscreen screenshots match the real dialog.
        if (root is Control control && control.Background is null) control.Background = window.Background;
        return root;
    }

    private static object AttachResize(Window window, FrameworkElement root, double width, double height)
    {
        var type = typeof(MainWindow).Assembly.GetType("ScriptureCompare.App.DialogResizeScaling")!;
        var constructor = type.GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var content = (FrameworkElement)window.FindName("ContentRoot");
        var instance = constructor.Invoke([window, (ScrollViewer)root, content, 1d]);
        Layout(root, new Size(width, height));
        Invoke(instance, "OnLoaded", window, new RoutedEventArgs());
        Layout(root, new Size(width, height));
        return instance;
    }

    private static void Resize(FrameworkElement root, object instance, Size size)
    {
        Layout(root, size);
        Invoke(instance, "Update");
        Layout(root, size);
    }

    private static void Layout(FrameworkElement root, Size size)
    {
        for (var pass = 0; pass < 5; pass++)
        {
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
        }
    }

    private static void Inside(FrameworkElement control, FrameworkElement root)
    {
        if (control.Visibility != Visibility.Visible) return;
        var bounds = control.TransformToAncestor(root).TransformBounds(new Rect(0, 0, control.ActualWidth, control.ActualHeight));
        Check(control.ActualWidth > 0 && control.ActualHeight > 0 && bounds.Left >= -1 && bounds.Top >= -1 &&
            bounds.Right <= root.ActualWidth + 1 && bounds.Bottom <= root.ActualHeight + 1,
            $"Control '{(control as ContentControl)?.Content}' outside {root.ActualWidth}×{root.ActualHeight}: {bounds}");
    }

    private static void NoHorizontalOverflow(ScrollViewer root) => Check(root.ScrollableWidth < 1, "Dialog requires horizontal scrolling.");
    private static void AssertButtonText(Button button)
    {
        foreach (var text in Visual(button).OfType<TextBlock>().Where(text => !string.IsNullOrWhiteSpace(text.Text)))
        {
            var measured = new FormattedText(text.Text, System.Globalization.CultureInfo.InvariantCulture, text.FlowDirection,
                new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch), text.FontSize,
                Brushes.Black, VisualTreeHelper.GetDpi(text).PixelsPerDip);
            if (text.TextWrapping == TextWrapping.NoWrap)
                Check(measured.WidthIncludingTrailingWhitespace <= text.ActualWidth + 1, "Button text is clipped: " + text.Text);
            else measured.MaxTextWidth = Math.Max(1, text.ActualWidth);
            Check(measured.Height <= text.ActualHeight + 1.5, "Button text height is clipped: " + text.Text);
        }
    }
    private static void AssertDirection(FrameworkElement root, string language) => Check(root.FlowDirection ==
        (language == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight), "Detached UI lost its real inherited direction.");
    private static string[] Labels(Panel panel) => panel.Children.OfType<Button>().Select(button => button.Content.ToString()!).ToArray();
    private static void Click(Panel panel, string text) => panel.Children.OfType<Button>().Single(button => Equals(button.Content, text)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static object? Invoke(object target, string method, params object?[] arguments) => target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, arguments);
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var descendant in Logical(child)) yield return descendant;
    }
    private static IEnumerable<DependencyObject> Visual(DependencyObject root)
    {
        yield return root;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var descendant in Visual(VisualTreeHelper.GetChild(root, index))) yield return descendant;
    }
    private static void AssertImage(BitmapSource bitmap)
    {
        var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[converted.PixelWidth * converted.PixelHeight * 4];
        converted.CopyPixels(pixels, converted.PixelWidth * 4, 0);
        Check(pixels[2] == 255 && pixels[0] == 0 && pixels[^4] == 255 && pixels[^2] == 0, "Asymmetric source image was flipped or changed.");
    }
    private static void Screenshot(FrameworkElement root, string name, Size size)
    {
        var folder = Path.Combine(FindRoot(), "obj", "localized-auxiliary-screenshots");
        System.IO.Directory.CreateDirectory(folder);
        var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(stream);
    }
    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "ScriptureCompare.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository root not found.");
    }

    private sealed class Fixture : IDisposable
    {
        public const string BookName = "多俾亚传 — Source Tobit";
        public const string Body = "Original Tobit text — العربية 中文, unchanged.";
        public const string HymnName = "原名 — Hymn العربية";
        private readonly string _previousLanguage;
        public Fixture(string language)
        {
            if (Application.Current is null) { var app = new TestApplication(); app.InitializeComponent(); }
            _previousLanguage = UiText.CurrentLanguage;
            UiText.SetLanguage(language);
            Directory = Path.Combine(FindRoot(), "tests", "ScriptureCompare.App.Tests", "obj", "localized-auxiliary", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(Directory);
            var path = Path.Combine(Directory, "source-books.zip");
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(archive.CreateEntry("TOB.usfm").Open(), new UTF8Encoding(false)))
                    writer.Write($"\\id TOB\n\\h {BookName}\n\\c 1\n\\p\n\\v 1 Original first.\n\\v 2-3 Original bridge.\n\\c 3\n\\p\n\\v 7 {Body}\n");
                using (var writer = new StreamWriter(archive.CreateEntry("GEN.usfm").Open(), new UTF8Encoding(false)))
                    writer.Write("\\id GEN\n\\h Source Genesis\n\\c 1\n\\p\n\\v 1 Original Genesis.\n");
            }
            var result = BibleImportService.Load(path);
            Check(result.CanUse, result.Report.ToText());
            Bible = result.Bible!;
            var pixels = new byte[8 * 4 * 4];
            for (var y = 0; y < 4; y++) for (var x = 0; x < 8; x++)
            {
                var position = (y * 8 + x) * 4;
                pixels[position + (x < 4 ? 2 : 0)] = 255;
                pixels[position + 3] = 255;
            }
            var bitmap = BitmapSource.Create(8, 4, 96, 96, PixelFormats.Bgra32, null, pixels, 8 * 4);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = new MemoryStream(); encoder.Save(stream);
            Hymns = new HymnLibraryService(Path.Combine(Directory, "isolated-hymns"));
            HymnId = Hymns.AddOrUpdate(new ProjectionPage { ContentType = PageContentType.HymnImage,
                Title = HymnName, ImageMimeType = "image/png", ImageFileName = "asymmetric.png", ImageData = stream.ToArray() }).Id;
        }
        public string Directory { get; }
        public IBible Bible { get; }
        public HymnLibraryService Hymns { get; }
        public Guid HymnId { get; }
        public void Dispose() => UiText.SetLanguage(_previousLanguage);
    }
}
