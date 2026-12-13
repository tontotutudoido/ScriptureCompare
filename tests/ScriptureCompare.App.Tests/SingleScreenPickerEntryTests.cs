using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScriptureCompare.App;
using ScriptureCompare.Core;

internal static class SingleScreenPickerEntryTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Single-screen actual modal entry returns through wide detailed steps and confirms back to its original fullscreen", () => RunEntry("zh", true));
        yield return ("Single-screen actual Arabic modal entry scrolls long source text and cancels back to its original fullscreen", () => RunEntry("ar", false));
    }

    private static void RunEntry(string language, bool confirm)
    {
        var previousLanguage = UiText.CurrentLanguage;
        UiText.SetLanguage(language);
        var folder = Path.Combine(Root(), "tests/ScriptureCompare.App.Tests/obj/single-screen-entry", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var bible = new ContextBible(language == "ar");
        var controller = new MainWindow(bible, new LocalDataStore(Path.Combine(folder, "profile")), new DisplaySettings(),
            new HymnLibraryService(Path.Combine(folder, "hymns"))) { ShowActivated = false, ShowInTaskbar = false };
        var initial = new PassageBlock { BookId = 1, Chapter = 1, StartVerse = 1, EndVerse = 1 };
        initial.Capture(bible);
        controller.CurrentPage.Passages.Add(initial);
        var projection = new ProjectionWindow(controller, true);
        SingleScreenPassagePickerWindow? picker = null;
        Exception? failure = null;
        var callbackCount = 0;
        var visited = false;
        var frame = new DispatcherFrame();
        var elapsed = Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(20) };
        try
        {
            controller.Show();
            Set(controller, "_projectionWindow", projection);
            projection.LoadSnapshot(controller.CurrentPage.Id, 0, 0);
            projection.ShowOnTargetScreen();
            var originalBounds = new Rect(projection.Left, projection.Top, projection.ActualWidth, projection.ActualHeight);
            var originalHandle = new WindowInteropHelper(projection).Handle;
            var originalLiveId = projection.LivePageId;
            var originalContent = projection.Content;
            string LiveJson() => JsonSerializer.Serialize(Get<object>(projection, "_livePages"));
            var originalLive = LiveJson();
            void CheckUncommitted()
            {
                Check(picker!.Result is null && callbackCount == 0 && LiveJson() == originalLive && controller.CurrentPage.Passages.Count == 1,
                    "Returning or browsing committed a selection or modified the projection.");
            }
            timer.Tick += (_, _) =>
            {
                try
                {
                    if (elapsed.Elapsed.TotalSeconds > 15) throw new TimeoutException("The isolated modal picker did not return.");
                    picker ??= Application.Current.Windows.OfType<SingleScreenPassagePickerWindow>().FirstOrDefault(w => w.Owner == projection && w.IsVisible);
                    if (picker is null) return;
                    if (!visited)
                    {
                        visited = true;
                        Check(new WindowInteropHelper(picker).Handle != IntPtr.Zero && !IsWindowEnabled(originalHandle), "The actual entry did not open an owned modal picker.");
                        ((VerseDisplaySwitch)picker.FindName("VerseModeSwitch")).IsDetailed = true;
                        Call(picker, "SelectBook", bible.Books[0]); Call(picker, "SelectChapter", 1);
                        picker.UpdateLayout();
                        Check(((Button)picker.FindName("BackButton")).IsVisible, "Detailed start view has no fixed back action.");
                        Call(picker, "SelectStartVerse", 40); picker.UpdateLayout();
                        var scroll = (ScrollViewer)picker.FindName("EndVerseScroll");
                        var fixedAction = (Button)picker.FindName("SingleVerseButton");
                        void CheckFirstRow(int number)
                        {
                            for (var i = 0; i < 3; i++) { picker.UpdateLayout(); Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle); }
                            var row = ((WrapPanel)picker.FindName("EndVersePanel")).Children.OfType<Button>().Single(b => VerseChoicePresentation.Number(b) == number);
                            Check(Math.Abs(row.TransformToAncestor(scroll).TransformBounds(new Rect(row.RenderSize)).Top) < 2,
                                "Actual modal endpoint did not position its start row first: " + number);
                        }
                        CheckFirstRow(40);
                        Call(picker, "SelectStartVerse", 80); CheckFirstRow(80);
                        Call(picker, "SelectStartVerse", 40); CheckFirstRow(40);
                        var top = fixedAction.TranslatePoint(new Point(), picker).Y;
                        scroll.ScrollToBottom(); picker.UpdateLayout();
                        Check(scroll.VerticalOffset > 0 && scroll.ScrollableWidth < 1 && Math.Abs(fixedAction.TranslatePoint(new Point(), picker).Y - top) < 1,
                            "The wide context does not scroll vertically below the fixed single-verse action.");
                        Screenshot(picker, Path.Combine(folder, "wide-end.png"));
                        CheckUncommitted();
                        ((Button)picker.FindName("BackButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); picker.UpdateLayout();
                        Check(((Border)picker.FindName("StartVerseColumn")).IsVisible && !((Border)picker.FindName("EndVerseColumn")).IsVisible,
                            "Back from end selection did not return to the start verse.");
                        CheckUncommitted();
                        ((Button)picker.FindName("BackButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); picker.UpdateLayout();
                        Check(((Border)picker.FindName("ChapterColumn")).IsVisible && !((Border)picker.FindName("StartVerseColumn")).IsVisible && Get<int?>(picker, "_chapter") == 1,
                            "Back from start did not restore compact chapter context.");
                        CheckUncommitted();
                        Call(picker, "SelectChapter", 1); Call(picker, "SelectStartVerse", 40);
                        if (confirm) fixedAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        else Call(picker, "Cancel_Click", picker, new RoutedEventArgs());
                    }
                    else if (!picker.IsVisible && IsWindowEnabled(originalHandle))
                    {
                        Check(projection.IsVisible && new WindowInteropHelper(projection).Handle == originalHandle && ReferenceEquals(projection.Content, originalContent)
                            && projection.LivePageId == originalLiveId && new Rect(projection.Left, projection.Top, projection.ActualWidth, projection.ActualHeight) == originalBounds,
                            "The modal picker failed to restore its original fullscreen surface.");
                        Check(callbackCount == (confirm ? 1 : 0) && controller.CurrentPage.Passages.Count == (confirm ? 2 : 1), "Confirm/cancel produced an unexpected commit count.");
                        if (!confirm) Check(LiveJson() == originalLive, "Cancel changed the live snapshot.");
                        frame.Continue = false;
                    }
                }
                catch (Exception error) { failure = error; picker?.Close(); frame.Continue = false; }
            };
            timer.Start();
            Action<PassageBlock> completed = block => { callbackCount++; controller.InsertPassage(block, controller.CurrentPage.Id, 1); };
            Call(projection, "OpenPinnedPassagePicker", completed, null);
            Dispatcher.PushFrame(frame);
            Check(failure is null && visited, failure?.ToString() ?? "The actual picker was not observed.");
            File.WriteAllText(Path.Combine(folder, "result.json"), JsonSerializer.Serialize(new { passed = true, language, confirm, callbackCount,
                actualOwnedModalEntry = true, actualSingleScreenSurface = true, physicalInputTested = false, originalHandle = originalHandle.ToInt64(),
                returnedToOriginalFullscreen = true, backDidNotCommit = true, isolatedProfile = true }, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("SINGLE-SCREEN ENTRY: " + folder);
        }
        finally
        {
            timer.Stop(); picker?.Close(); projection.Close(); Set(controller, "_allowClose", true); controller.Close(); UiText.SetLanguage(previousLanguage);
        }
    }

    private static object? Call(object target, string name, params object?[] arguments) => target.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(target, arguments);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(IntPtr handle);
    private static T Get<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target)!;
    private static void Set(object target, string name, object value) => target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(target, value);
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static string Root() { for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent) if (File.Exists(Path.Combine(d.FullName, "ScriptureCompare.sln"))) return d.FullName; throw new DirectoryNotFoundException(); }
    private static void Screenshot(FrameworkElement root, string path)
    {
        var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        var background = new DrawingVisual(); using (var drawing = background.RenderOpen())
            drawing.DrawRectangle((Brush)root.FindResource("PageBrush"), null, new Rect(root.RenderSize));
        image.Render(background); image.Render(root);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image)); using var stream = File.Create(path); encoder.Save(stream);
    }
    private sealed class ContextBible(bool arabic) : IBible
    {
        private readonly IReadOnlyList<BibleVerse> _verses = Enumerable.Range(1, 80).Select(n => new BibleVerse(n,
            string.Concat(Enumerable.Repeat(arabic ? "هَذَا نَصُّ الآيَةِ الأصليّ. ينبغي أن يبقى واضحًا عند قراءة السياق. " : "这是测试用的长经文上下文，应完整显示并自然换行。", n == 40 ? 18 : 2)))).ToArray();
        public string Title => "Isolated context";
        public string Abbreviation => "QA";
        public IReadOnlyList<BookInfo> Books { get; } = [new BookInfo(1, arabic ? "التكوين" : "创世记", 1) { Code = "GEN" }];
        public IReadOnlyList<BookInfo> GetBooks(Testament testament) => Books.Where(b => b.Testament == testament).ToArray();
        public BookInfo GetBook(int bookId) => Books.Single(b => b.Id == bookId);
        public IReadOnlyList<int> GetChapterNumbers(int bookId) => [1];
        public IReadOnlyList<BibleVerse> GetChapter(int bookId, int chapter) => _verses;
        public PassageSelection Select(int bookId, int chapter, int startVerse, int? endVerse = null) => new(GetBook(bookId), chapter, startVerse, endVerse ?? startVerse,
            _verses.Where(v => v.Number >= startVerse && v.Number <= (endVerse ?? startVerse)).ToArray());
        public PassageSelection Resolve(PassageBlock block) => Select(block.BookId, block.Chapter, block.StartVerse, block.EndVerse);
    }
}
