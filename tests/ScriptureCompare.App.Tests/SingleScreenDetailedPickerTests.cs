using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScriptureCompare.App;
using ScriptureCompare.Core;

internal static class SingleScreenDetailedPickerTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Single-screen detailed picker returns through start and compact chapter stages without committing", BackStages);
        yield return ("Single-screen detailed picker dedicates available width to readable Chinese and Arabic verses", VisibleDetailedLayout);
    }

    private static void BackStages()
    {
        using var scope = new LanguageScope("zh");
        var bible = new FixtureBible();
        var seed = new PassageBlock { BookId = 1, Chapter = 3, StartVerse = 40, EndVerse = 44 };
        seed.Capture(bible);
        var original = JsonSerializer.Serialize(seed);
        var picker = new SingleScreenPassagePickerWindow(bible, seed);
        try
        {
            Switch(picker).IsDetailed = true;
            Check(Visible(picker, "EndVerseColumn") && !Visible(picker, "StartVerseColumn") && Visible(picker, "BackButton"), "The seeded detailed endpoint does not have one wide verse stage and a return action.");
            Invoke(picker, "Back_Click", picker, new RoutedEventArgs());
            Check(Visible(picker, "StartVerseColumn") && !Visible(picker, "EndVerseColumn") && Visible(picker, "BackButton"), "End did not return to the start stage.");
            Check(picker.Result is null && picker.DialogResult is null, "Returning from end submitted a new projection.");
            Invoke(picker, "Back_Click", picker, new RoutedEventArgs());
            Check(Visible(picker, "BookColumn") && Visible(picker, "ChapterColumn") && !Visible(picker, "StartVerseColumn") && !Visible(picker, "EndVerseColumn") && !Visible(picker, "BackButton"), "Start did not return to compact chapter selection.");
            Check(Field<BookInfo>(picker, "_book").Id == 1 && Field<int?>(picker, "_chapter") == 3 && Field<int?>(picker, "_startVerse") == 40 && Field<int?>(picker, "_endVerse") == 44,
                "Returning discarded the selected book, chapter or original range.");
            var compactWidth = picker.Width;
            Invoke(picker, "SelectChapter", 3);
            Check(Visible(picker, "StartVerseColumn") && picker.Width >= compactWidth && !Visible(picker, "BookColumn"), "Choosing a chapter did not reopen the wider start list.");
            Invoke(picker, "SelectStartVerse", 40);
            var current = ((WrapPanel)picker.FindName("EndVersePanel")).Children.OfType<Button>().Single(button => VerseChoicePresentation.Number(button) == 40);
            Check(!current.IsEnabled && current.Cursor == System.Windows.Input.Cursors.Arrow && current.Background is SolidColorBrush gray && gray.Color == Color.FromRgb(245, 246, 248), "The adapted endpoint lost readable read-only context.");
            Check(picker.Result is null && picker.DialogResult is null && JsonSerializer.Serialize(seed) == original, "Navigating the picker submitted or rewrote the seeded passage.");
        }
        finally { picker.Close(); }
    }

    private static void VisibleDetailedLayout()
    {
        foreach (var language in new[] { "zh", "ar" })
        {
            using var scope = new LanguageScope(language);
            var bible = new FixtureBible(arabic: language == "ar");
            var picker = new SingleScreenPassagePickerWindow(bible);
            try
            {
                picker.Show(); Pump(picker);
                Switch(picker).IsDetailed = true; Pump(picker);
                Invoke(picker, "SelectBook", bible.Books[0]); Invoke(picker, "SelectChapter", 3); Pump(picker);
                Check(Visible(picker, "StartVerseColumn") && !Visible(picker, "BookColumn") && !Visible(picker, "ChapterColumn"), "Detailed start still competes with book/chapter columns.");
                var compactWidth = Math.Min(900, UiScaleService.GetWorkArea(picker).Width);
                Check(picker.Width >= compactWidth && picker.Width <= UiScaleService.GetWorkArea(picker).Width + 1, "Detailed width exceeds the DPI-adjusted work area or became narrower than compact chapters.");
                Check(Grid.GetColumnSpan((Border)picker.FindName("StartVerseColumn")) == 5, "The detailed scripture region did not occupy the full available column span.");
                Check(SourceBody(picker, "StartVersePanel", 40, bible).FlowDirection == (language == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight), "Source text direction changed with the adapted layout.");
                Invoke(picker, "SelectStartVerse", 40); Pump(picker);
                var scroll = (ScrollViewer)picker.FindName("EndVerseScroll");
                var back = (Button)picker.FindName("BackButton");
                var single = (Button)picker.FindName("SingleVerseButton");
                var backTop = Bounds(back, picker).Top;
                var singleTop = Bounds(single, picker).Top;
                scroll.ScrollToBottom(); Pump(picker);
                Check(Math.Abs(Bounds(back, picker).Top - backTop) < 1 && Math.Abs(Bounds(single, picker).Top - singleTop) < 1, "The return or single-verse action scrolls with the detailed context.");
                var outer = (ScrollViewer)picker.FindName("ContentScroll");
                Check(outer.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled && outer.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled,
                    "The whole picker can scroll its fixed navigation off screen.");
                var context = ((WrapPanel)picker.FindName("EndVersePanel")).Children.OfType<Button>().Single(button => VerseChoicePresentation.Number(button) == 40);
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + context.TransformToAncestor(scroll).TransformBounds(new Rect(context.RenderSize)).Top); Pump(picker);
                foreach (var small in new[] { false, true })
                {
                    if (small) { picker.Width = 640; picker.Height = 460; Pump(picker); }
                    var viewport = (ScrollViewer)picker.FindName("EndVerseScroll");
                    Check(viewport.ViewportWidth > 0 && viewport.ViewportHeight > 0 && viewport.ExtentWidth <= viewport.ViewportWidth + 1, "Detailed scripture requires horizontal scrolling or has no usable viewport.");
                    CheckInside(back, picker); CheckInside(single, picker); CheckInside(Switch(picker), picker);
                    var body = SourceBody(picker, "EndVersePanel", 40, bible);
                    Check(body.TextWrapping == TextWrapping.Wrap && body.ActualHeight > 24, "The long source verse does not wrap.");
                    var readableScale = ((FrameworkElement)picker.FindName("ContentRoot")).LayoutTransform.Value.M11;
                    Check(body.FontSize * readableScale >= 13, "Detailed source text was reduced below a readable size in the narrow window.");
                    Screenshot(picker, language + "-single-detail-" + (small ? "small" : "normal"));
                }
                Invoke(picker, "Back_Click", picker, new RoutedEventArgs()); Pump(picker);
                Invoke(picker, "Back_Click", picker, new RoutedEventArgs()); Pump(picker);
                Check(picker.Result is null && picker.DialogResult is null && Visible(picker, "ChapterColumn") && Field<int?>(picker, "_chapter") == 3,
                    "Returning after visible scrolling submitted or forgot the chapter context.");
            }
            finally { picker.Close(); }
        }
    }

    private static TextBlock SourceBody(Window picker, string panelName, int number, FixtureBible bible)
    {
        var button = ((WrapPanel)picker.FindName(panelName)).Children.OfType<Button>().Single(item => VerseChoicePresentation.Number(item) == number);
        return Descendants((DependencyObject)button.Content).OfType<TextBlock>().Single(text => text.Text == bible.GetChapter(1, 3).Single(verse => verse.Number == number).Text);
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        foreach (var descendant in Descendants(child)) yield return descendant;
    }
    private static VerseDisplaySwitch Switch(Window window) => (VerseDisplaySwitch)window.FindName("VerseModeSwitch");
    private static bool Visible(Window window, string name) => ((UIElement)window.FindName(name)).Visibility == Visibility.Visible;
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
    private static void Invoke(object target, string name, params object[] args) => target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);
    private static void Pump(Window window)
    {
        for (var i = 0; i < 4; i++)
        {
            window.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
            TestApplication.DrainBindings();
        }
    }
    private static Rect Bounds(FrameworkElement element, Window window) => element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));
    private static void CheckInside(FrameworkElement element, Window window)
    {
        var bounds = Bounds(element, window);
        Check(element.IsVisible && bounds.Left >= -1 && bounds.Top >= -1 && bounds.Right <= window.ActualWidth + 1 && bounds.Bottom <= window.ActualHeight + 1,
            element.Name + " is clipped outside the real picker window.");
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static void Screenshot(FrameworkElement root, string name)
    {
        var project = new DirectoryInfo(AppContext.BaseDirectory);
        while (project is not null && !File.Exists(Path.Combine(project.FullName, "ScriptureCompare.sln"))) project = project.Parent;
        if (project is null) throw new DirectoryNotFoundException();
        var directory = Path.Combine(project.FullName, "tests/ScriptureCompare.App.Tests/obj/verse-display-screenshots"); Directory.CreateDirectory(directory);
        var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        var background = new DrawingVisual(); using (var drawing = background.RenderOpen())
            drawing.DrawRectangle((Brush)root.FindResource("PageBrush"), null, new Rect(root.RenderSize));
        image.Render(background); image.Render(root);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image)); using var file = File.Create(Path.Combine(directory, name + ".png")); encoder.Save(file);
    }
    private sealed class LanguageScope : IDisposable
    {
        private readonly string _previous = UiText.CurrentLanguage;
        public LanguageScope(string language) { if (Application.Current is null) new TestApplication().InitializeComponent(); UiText.SetLanguage(language); }
        public void Dispose() => UiText.SetLanguage(_previous);
    }
    private sealed class FixtureBible : IBible
    {
        private readonly IReadOnlyList<BibleVerse> _verses;
        public FixtureBible(bool arabic = false) => _verses = Enumerable.Range(1, 80).Select(number => new BibleVerse(number, arabic
            ? number + " … «" + string.Concat(Enumerable.Repeat("هَذَا نَصُّ الآيَةِ الأصليّ ويجب أن يظل واضحًا عند اختيار النهاية. ", number == 40 ? 16 : 2))
            : number + " … 「" + string.Concat(Enumerable.Repeat("这是当前译本的原文，长经文应自然换行，返回步骤保留书卷章节。", number == 40 ? 16 : 2)))).ToArray();
        public string Title => "隔离单屏选经测试";
        public string Abbreviation => "QA";
        public IReadOnlyList<BookInfo> Books { get; } = [new BookInfo(1, "创世记 / التكوين", 3) { Code = "GEN" }];
        public IReadOnlyList<BookInfo> GetBooks(Testament testament) => Books.Where(book => book.Testament == testament).ToArray();
        public BookInfo GetBook(int id) => Books.Single(book => book.Id == id);
        public IReadOnlyList<int> GetChapterNumbers(int bookId) => [1, 3];
        public IReadOnlyList<BibleVerse> GetChapter(int bookId, int chapter) => _verses;
        public PassageSelection Select(int bookId, int chapter, int startVerse, int? endVerse = null)
        {
            var verses = _verses.Where(verse => verse.Number >= startVerse && verse.Number <= (endVerse ?? startVerse)).ToArray();
            return new PassageSelection(GetBook(bookId), chapter, verses[0].Number, verses[^1].EndNumber, verses);
        }
        public PassageSelection Resolve(PassageBlock block) => Select(block.BookId, block.Chapter, block.StartVerse, block.EndVerse);
    }
}
