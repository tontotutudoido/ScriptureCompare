using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScriptureCompare.App;
using ScriptureCompare.Core;

internal static class VerseDisplayModeTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("One verse-display slider exposes two persistent labels and one toggle state", OneSwitch);
        yield return ("Both picker modes produce identical single-bridge and continuous-range source snapshots", SameSelections);
        yield return ("Both pickers retain seeded chapter, range and source text while changing verse display", SeedAndBody);
        yield return ("End-verse menus pin single-verse action and retain readable disabled context in source order", FixedSingleAndContext);
        yield return ("End-verse opening positions the start row first, including the chapter's last verse", InitialPosition);
        yield return ("Switching verse display restores the visible source verse rather than a stale pixel offset", PreserveReadingAnchor);
        yield return ("Chinese long verses and Arabic source text wrap within stable verse viewports", LongTextAndDirection);
    }

    private static void OneSwitch()
    {
        using var scope = new LanguageScope("zh");
        var control = new VerseDisplaySwitch();
        Layout(control, new Size(188, 38));
        var toggle = (ToggleButton)control.FindName("ModeToggle");
        Check(Visual(control).OfType<ToggleButton>().Count() == 1 && !Visual(control).OfType<Button>().Any(), "The selector became two independent buttons.");
        Check(Visual(control).OfType<TextBlock>().Any(t => t.Text == "简略") && Visual(control).OfType<TextBlock>().Any(t => t.Text == "详细"), "A mode label is hidden.");
        var provider = (IToggleProvider)new ToggleButtonAutomationPeer(toggle).GetPattern(PatternInterface.Toggle);
        provider.Toggle(); Pump();
        Check(control.IsDetailed && toggle.IsChecked == true, "The accessible toggle did not select detailed mode.");
        provider.Toggle(); Pump();
        Check(!control.IsDetailed && toggle.IsChecked == false, "The selector did not return to brief mode.");
    }

    private static void SameSelections()
    {
        using var scope = new LanguageScope("zh");
        var bible = new FixtureBible();
        foreach (var pinned in new[] { false, true })
        foreach (var single in new[] { false, true })
        {
            var brief = Select(bible, pinned, false, single);
            var detailed = Select(bible, pinned, true, single);
            Check(brief.BookId == detailed.BookId && brief.Chapter == detailed.Chapter && brief.StartVerse == detailed.StartVerse &&
                  brief.EndVerse == detailed.EndVerse && JsonSerializer.Serialize(brief.Snapshot) == JsonSerializer.Serialize(detailed.Snapshot), "Display mode changed the resulting selection/snapshot.");
            Check(brief.StartVerse == 2 && brief.EndVerse == (single ? 3 : 5), "A bridge was split or the range endpoint changed.");
        }
    }

    private static PassageBlock Select(FixtureBible bible, bool pinned, bool detail, bool single)
    {
        var window = NewPicker(bible, pinned);
        try
        {
            Invoke(window, "SelectBook", bible.Books[0]);
            Invoke(window, "SelectChapter", 1);
            Switch(window).IsDetailed = detail;
            Invoke(window, "SelectStartVerse", 2);
            var panel = Panel(window, pinned, end: true);
            if (single) Click((Button)window.FindName("SingleVerseButton"));
            else Click(panel.Children.OfType<Button>().Single(button => VerseChoicePresentation.Number(button) == 5));
            if (!pinned) Invoke(window, "Confirm_Click", window, new RoutedEventArgs());
            return pinned ? ((SingleScreenPassagePickerWindow)window).Result! : ((PassagePickerWindow)window).Result!;
        }
        finally { window.Close(); }
    }

    private static void SeedAndBody()
    {
        using var scope = new LanguageScope("zh");
        var bible = new FixtureBible();
        var seed = new PassageBlock { BookId = 1, Chapter = 3, StartVerse = 40, EndVerse = 44 };
        seed.Capture(bible);
        var original = JsonSerializer.Serialize(seed);
        foreach (var pinned in new[] { false, true })
        {
            var window = NewPicker(bible, pinned, seed);
            try
            {
                if (!pinned) Invoke(window, "Back_Click", window, new RoutedEventArgs());
                Switch(window).IsDetailed = true;
                Check(Field<BookInfo>(window, "_book").Id == 1 && Field<int?>(window, "_chapter") == 3 &&
                      Field<int?>(window, "_startVerse") == 40 && Field<int?>(window, "_endVerse") == 44, "Switching mode cleared a seeded source range.");
                // This state-only check intentionally never lays out the window.
                // Read the populated content tree; the button's visual template
                // is not created until a later layout/rendering check.
                var bodies = Panel(window, pinned, end: true).Children.OfType<Button>()
                    .SelectMany(button => button.Content is DependencyObject content ? Logical(content) : Enumerable.Empty<DependencyObject>())
                    .OfType<TextBlock>().Select(t => t.Text).ToArray();
                Check(bible.GetChapter(1, 3).All(verse => bodies.Contains(verse.Text)), "Detailed mode omitted source context or changed its text.");
                Switch(window).IsDetailed = false;
                Check(Field<int?>(window, "_startVerse") == 40 && Field<int?>(window, "_endVerse") == 44, "Returning to brief mode cleared the range.");
            }
            finally { window.Close(); }
        }
        Check(JsonSerializer.Serialize(seed) == original, "Opening a picker mutated its original passage snapshot.");
    }

    private static void FixedSingleAndContext()
    {
        using var scope = new LanguageScope("zh");
        var bible = new FixtureBible();
        foreach (var pinned in new[] { false, true })
        foreach (var detail in new[] { false, true })
        {
            var window = NewPicker(bible, pinned);
            try
            {
                Invoke(window, "SelectBook", bible.Books[0]); Invoke(window, "SelectChapter", 3);
                Switch(window).IsDetailed = detail; Invoke(window, "SelectStartVerse", 40);
                using var harness = new LayoutHarness(window, pinned);
                harness.Layout();
                var panel = Panel(window, pinned, true);
                var scroll = Scroll(window, pinned, true);
                var single = (Button)window.FindName("SingleVerseButton");
                Check(!Ancestors(single).Contains(scroll), "The single-verse action scrolls away with the context rows.");
                Check(Equals(single.Content, UiText.F("无（只显示第{0}节）", 40)), "The fixed action does not identify the current source verse.");
                var buttons = panel.Children.OfType<Button>().ToArray();
                Check(buttons.Select(VerseChoicePresentation.Number).SequenceEqual(Enumerable.Range(1, 80)), "End context is not the complete source chapter order.");
                var current = buttons[39];
                Check(!current.IsEnabled && !current.Focusable && !current.IsTabStop && !buttons[38].IsEnabled && buttons[40].IsEnabled,
                    "Current or earlier context can be accepted as an invalid endpoint.");
                Check(current.Cursor == System.Windows.Input.Cursors.Arrow && buttons.Take(40).All(button =>
                    button.Background is SolidColorBrush brush && brush.Color == Color.FromRgb(245, 246, 248)), "Read-only context did not keep a consistent light-gray, non-clickable presentation.");
                Check(System.Windows.Automation.AutomationProperties.GetName(current).Contains(UiText.T("起始节"), StringComparison.Ordinal), "The start row has no readable marker.");
                Check(Visual(current).OfType<Border>().First().Opacity == 1, "Disabled context was faded into unreadable text.");
                var before = Field<int?>(window, "_endVerse");
                current.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(Field<int?>(window, "_endVerse") == before, "A disabled start row accepted a synthetic click.");
                var rejected = false;
                try { ((IInvokeProvider)new ButtonAutomationPeer(current).GetPattern(PatternInterface.Invoke)).Invoke(); }
                catch (System.Windows.Automation.ElementNotEnabledException) { rejected = true; }
                Check(rejected, "Accessible/keyboard invocation can accept the disabled start row.");
                var fixedBefore = Bounds(single, harness.Root);
                scroll.ScrollToBottom(); harness.Layout(); Pump(); harness.Layout();
                Check(Math.Abs(Bounds(single, harness.Root).Top - fixedBefore.Top) < 0.5, "The fixed single-verse button moved while scrolling.");
                scroll.ScrollToTop(); harness.Layout(); Pump(); harness.Layout();
                Check(FirstVisible(panel, scroll) == 1, "The user cannot scroll back to preceding context.");
                if (detail && !pinned) Screenshot(harness.Root, "zh-end-context");
            }
            finally { window.Close(); }
        }
    }

    private static void InitialPosition()
    {
        using var scope = new LanguageScope("zh");
        var bible = new FixtureBible();
        foreach (var pinned in new[] { false, true })
        foreach (var detail in new[] { false, true })
        foreach (var start in new[] { 40, 80 })
        {
            var window = NewPicker(bible, pinned);
            try
            {
                Invoke(window, "SelectBook", bible.Books[0]); Invoke(window, "SelectChapter", 3);
                Switch(window).IsDetailed = detail;
                using var harness = new LayoutHarness(window, pinned);
                harness.Layout();
                Invoke(window, "SelectStartVerse", start);
                harness.Layout(); Pump(); harness.Layout();
                // The detached fixture has no Window.Loaded event. Deliver
                // deferred positioning once its endpoint viewport exists.
                if (pinned && Field<bool>(window, "_initialEndPositionPending"))
                { Invoke(window, "RequestInitialEndPosition"); Pump(); harness.Layout(); }
                var panel = Panel(window, pinned, true); var scroll = Scroll(window, pinned, true);
                Check(FirstVisible(panel, scroll) == start, $"{window.GetType().Name}/{detail}: end menu opened at {FirstVisible(panel, scroll)} instead of {start}.");
                var target = panel.Children.OfType<Button>().Single(button => VerseChoicePresentation.Number(button) == start);
                Check(Math.Abs(Bounds(target, scroll).Top) < 2, "The initial start row is not directly below the pinned action.");
            }
            finally { window.Close(); }
        }
    }

    private static void PreserveReadingAnchor()
    {
        using var scope = new LanguageScope("zh");
        var bible = new FixtureBible();
        foreach (var pinned in new[] { false, true })
        {
            var window = NewPicker(bible, pinned);
            try
            {
                Invoke(window, "SelectBook", bible.Books[0]); Invoke(window, "SelectChapter", 3); Invoke(window, "SelectStartVerse", 40);
                using var harness = new LayoutHarness(window, pinned);
                harness.Layout(); Pump(); harness.Layout();
                var panel = Panel(window, pinned, true); var scroll = Scroll(window, pinned, true);
                // The user intentionally reads preceding context, away from n.
                var row = panel.Children.OfType<Button>().Single(button => VerseChoicePresentation.Number(button) == 20);
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + Bounds(row, scroll).Top); harness.Layout(); Pump(); harness.Layout();
                var anchor = FirstVisible(panel, scroll);
                var viewport = scroll.RenderSize;
                Switch(window).IsDetailed = true; harness.Layout(); Pump(); harness.Layout();
                Check(FirstVisible(panel, scroll) == anchor && (pinned ? scroll.RenderSize.Width >= viewport.Width : scroll.RenderSize == viewport),
                    "Detailed mode lost the reading anchor or did not retain the intended normal/wide viewport.");
                Switch(window).IsDetailed = false; harness.Layout(); Pump(); harness.Layout();
                Check(FirstVisible(panel, scroll) == anchor && Field<int?>(window, "_startVerse") == 40,
                    "Returning to brief mode reset to n or changed the chosen start verse.");
            }
            finally { window.Close(); }
        }
    }

    private static void LongTextAndDirection()
    {
        foreach (var language in new[] { "zh", "ar" })
        foreach (var pinned in new[] { false, true })
        {
            using var scope = new LanguageScope(language);
            var bible = new FixtureBible(arabic: language == "ar");
            var window = NewPicker(bible, pinned);
            try
            {
                Invoke(window, "SelectBook", bible.Books[0]); Invoke(window, "SelectChapter", 3); Invoke(window, "SelectStartVerse", 40);
                Switch(window).IsDetailed = true;
                using var harness = new LayoutHarness(window, pinned);
                foreach (var size in new[] { new Size(pinned ? 1240 : 920, 680), new Size(400, 300) })
                {
                    harness.Layout(size); Pump(); harness.Layout(size);
                    var panel = Panel(window, pinned, true); var scroll = Scroll(window, pinned, true);
                    Check(scroll.ScrollableWidth < 1, "Detailed verse rows require horizontal scrolling.");
                    var body = panel.Children.OfType<Button>().SelectMany(Visual).OfType<TextBlock>().First(t => t.Text == bible.GetChapter(1, 3)[39].Text);
                    Check(body.TextWrapping == TextWrapping.Wrap && body.FlowDirection == (language == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight), "Source text follows the wrong direction or does not wrap.");
                    Check(body.ActualHeight > 24 && body.ActualWidth > 0, "Long source text was clipped to a one-line number tile.");
                    Screenshot(harness.Root, language + (pinned ? "-pinned" : "-stepped") + (size.Width == 400 ? "-small" : "-normal"));
                }
            }
            finally { window.Close(); }
        }
        Check(VerseChoicePresentation.TextDirection("123 … (هَذَا نص)") == FlowDirection.RightToLeft &&
              VerseChoicePresentation.TextDirection("١٢٣ … Hello") == FlowDirection.LeftToRight, "Digits or punctuation incorrectly determined scripture direction.");
    }

    private static Window NewPicker(IBible bible, bool pinned, PassageBlock? seed = null) => pinned ? new SingleScreenPassagePickerWindow(bible, seed) : new PassagePickerWindow(bible, seed);
    private static VerseDisplaySwitch Switch(Window window) => (VerseDisplaySwitch)window.FindName("VerseModeSwitch");
    private static WrapPanel Panel(Window window, bool pinned, bool end) => (WrapPanel)window.FindName(pinned ? end ? "EndVersePanel" : "StartVersePanel" : "ChoicesPanel");
    private static ScrollViewer Scroll(Window window, bool pinned, bool end) => (ScrollViewer)window.FindName(pinned ? end ? "EndVerseScroll" : "StartVerseScroll" : "ChoicesScroll");
    private static void Click(Button button) { try { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); } catch (InvalidOperationException e) when (e.Message.Contains("DialogResult", StringComparison.Ordinal)) { } }
    private static object? Invoke(object target, string name, params object?[] args)
    {
        try { return target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args); }
        catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException invalid && invalid.Message.Contains("DialogResult", StringComparison.Ordinal)) { return null; }
    }
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
    private static void Layout(FrameworkElement root, Size size) { for (var i = 0; i < 5; i++) { root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout(); TestApplication.DrainBindings(); } }
    private static Rect Bounds(FrameworkElement target, FrameworkElement root) => target.TransformToAncestor(root).TransformBounds(new Rect(target.RenderSize));
    private static int FirstVisible(Panel panel, ScrollViewer scroll) => panel.Children.OfType<Button>().First(button => Bounds(button, scroll).Bottom > 0.5 && Bounds(button, scroll).Top < scroll.ViewportHeight - 0.5) is { } first ? VerseChoicePresentation.Number(first) : -1;
    private static IEnumerable<DependencyObject> Ancestors(DependencyObject element) { for (var parent = VisualTreeHelper.GetParent(element); parent is not null; parent = VisualTreeHelper.GetParent(parent)) yield return parent; }
    private static IEnumerable<DependencyObject> Visual(DependencyObject root) { yield return root; for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Visual(VisualTreeHelper.GetChild(root, i))) yield return child; }
    private static IEnumerable<DependencyObject> Logical(DependencyObject root) { yield return root; foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) foreach (var descendant in Logical(child)) yield return descendant; }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static string Root() { for (var p = new DirectoryInfo(AppContext.BaseDirectory); p is not null; p = p.Parent) if (File.Exists(Path.Combine(p.FullName, "ScriptureCompare.sln"))) return p.FullName; throw new DirectoryNotFoundException(); }
    private static void Screenshot(FrameworkElement root, string name)
    {
        var directory = Path.Combine(Root(), "tests/ScriptureCompare.App.Tests/obj/verse-display-screenshots"); Directory.CreateDirectory(directory);
        var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        var background = new DrawingVisual(); using (var drawing = background.RenderOpen())
            drawing.DrawRectangle((Brush)root.FindResource("PageBrush"), null, new Rect(root.RenderSize));
        image.Render(background); image.Render(root);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image)); using var stream = File.Create(Path.Combine(directory, name + ".png")); encoder.Save(stream);
    }

    private sealed class LanguageScope : IDisposable
    {
        private readonly string _previous = UiText.CurrentLanguage;
        public LanguageScope(string language) { if (Application.Current is null) new TestApplication().InitializeComponent(); UiText.SetLanguage(language); }
        public void Dispose() => UiText.SetLanguage(_previous);
    }
    private sealed class LayoutHarness : IDisposable
    {
        private readonly object _resize;
        private readonly Size _normal;
        public FrameworkElement Root { get; }
        public LayoutHarness(Window window, bool pinned)
        {
            Root = (FrameworkElement)window.Content; var direction = Root.FlowDirection; window.Content = null; Root.FlowDirection = direction;
            Root.Resources.MergedDictionaries.Add(window.Resources);
            var type = typeof(MainWindow).Assembly.GetType("ScriptureCompare.App.DialogResizeScaling")!;
            _resize = type.GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single().Invoke([window, Root, window.FindName("ContentRoot"), 1d]);
            _normal = new Size(pinned ? 1240 : 920, 680); Layout(); Invoke(_resize, "OnLoaded", window, new RoutedEventArgs()); Layout();
            if (Field<int?>(window, "_startVerse") is not null)
            {
                Invoke(window, "RequestInitialEndPosition"); Layout(); Pump(); Layout();
            }
        }
        public void Layout(Size? size = null) { var area = size ?? _normal; VerseDisplayModeTests.Layout(Root, area); Invoke(_resize, "Update"); VerseDisplayModeTests.Layout(Root, area); }
        public void Dispose() { }
    }
    private sealed class FixtureBible : IBible
    {
        private readonly IReadOnlyList<BibleVerse> _short = [new(1, "前文"), new(2, "不可拆开的合节正文", 3), new(4, "第四节"), new(5, "第五节")];
        private readonly IReadOnlyList<BibleVerse> _long;
        public FixtureBible(bool arabic = false) => _long = Enumerable.Range(1, 80).Select(n => new BibleVerse(n,
            arabic ? $"{n} … «هَذَا نَصُّ الآيَةِ الأصليّ. " + string.Concat(Enumerable.Repeat("ينبغي أن يظل الكلام الأصلي واضحًا ولا يتغير عند تبديل العرض. ", n == 40 ? 18 : 2))
                   : $"{n} … 「这是当前译本的原文，" + string.Concat(Enumerable.Repeat("应保留每一个字，并按可用宽度自然换行以便阅读上下文。", n == 40 ? 18 : 2)))).ToArray();
        public string Title => "当前译本 — Original";
        public string Abbreviation => "QA";
        public IReadOnlyList<BookInfo> Books { get; } = [new BookInfo(1, "创世记 / التكوين", 3) { Code = "GEN" }];
        public IReadOnlyList<BookInfo> GetBooks(Testament testament) => Books.Where(book => book.Testament == testament).ToArray();
        public BookInfo GetBook(int bookId) => Books.Single(book => book.Id == bookId);
        public IReadOnlyList<int> GetChapterNumbers(int bookId) => [1, 3];
        public IReadOnlyList<BibleVerse> GetChapter(int bookId, int chapter) => chapter switch { 1 => _short, 3 => _long, _ => throw new ArgumentOutOfRangeException(nameof(chapter)) };
        public PassageSelection Select(int bookId, int chapter, int startVerse, int? endVerse = null)
        {
            var end = endVerse ?? startVerse;
            var verses = GetChapter(bookId, chapter).Where(verse => verse.Number <= end && verse.EndNumber >= startVerse).ToArray();
            return new PassageSelection(GetBook(bookId), chapter, verses[0].Number, verses[^1].EndNumber, verses);
        }
        public PassageSelection Resolve(PassageBlock block) => Select(block.BookId, block.Chapter, block.StartVerse, block.EndVerse);
    }
}
