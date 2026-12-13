using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScriptureCompare.App;
using ScriptureCompare.Core;

internal static class FreeNoticeFooterTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("All functional dialog footers remain readable at the physical bottom left without covering actions", DialogFooters);
        yield return ("The actual Bible loading window receives the same operator footer", LoadingFooter);
        yield return ("Free notices are absent from projection surfaces and unthemed system-style windows", OperatorOnly);
    }

    private static void DialogFooters()
    {
        using var fixture = new Fixture();
        var previous = UiText.CurrentLanguage;
        try
        {
            foreach (var language in new[] { "zh", "ar" })
            {
                UiText.SetLanguage(language);
                Window[] windows = [new PassagePickerWindow(fixture.Bible), new SingleScreenPassagePickerWindow(fixture.Bible),
                    new HymnLibraryWindow(fixture.Hymns), new CropImageWindow(fixture.Page),
                    new BibleLibraryWindow(fixture.Library, new BibleLibraryWorkflow(fixture.Library)),
                    new BibleImportReportWindow(fixture.Report, true), new BibleRenameWindow(fixture.Entry)];
                foreach (var window in windows)
                {
                    var content = window.Content;
                    try
                    {
                        window.ShowActivated = false; window.ShowInTaskbar = false; window.Topmost = false;
                        window.Show(); Pump(window);
                        foreach (var size in new[] { new Size(900, 680), new Size(400, 300) })
                        {
                            window.MinWidth = 0; window.MinHeight = 0;
                            window.Width = size.Width; window.Height = size.Height;
                            foreach (var expander in Logical((DependencyObject)content).OfType<Expander>()) expander.IsExpanded = true;
                            Pump(window);
                            var footer = CheckFooter(window);
                            Check(ReferenceEquals(content, window.Content), "Adding the footer replaced the original dialog content.");
                            var footerBounds = Bounds(footer, window);
                            foreach (var button in Logical((DependencyObject)content).OfType<Button>().Where(button => button.IsVisible && !InChoicePanel(button)))
                            {
                                var bounds = Bounds(button, window);
                                Check(bounds.Bottom <= footerBounds.Top + 1 && !bounds.IntersectsWith(footerBounds),
                                    window.GetType().Name + ": the free notice covers an operation button.");
                            }
                            if (size.Width == 400 && window is HymnLibraryWindow or CropImageWindow)
                                Screenshot(window, Path.Combine(fixture.DirectoryPath, language + "-" + window.GetType().Name + "-small.png"));
                        }
                    }
                    finally { window.Close(); }
                }
            }
        }
        finally { UiText.SetLanguage(previous); }
        Console.WriteLine("FREE NOTICE FOOTER SCREENSHOTS: " + fixture.DirectoryPath);
    }

    private static void LoadingFooter()
    {
        using var release = new ManualResetEventSlim(false);
        var previous = UiText.CurrentLanguage;
        var previousContext = SynchronizationContext.Current;
        Window? loading = null;
        Task? task = null;
        try
        {
            UiText.SetLanguage("ar");
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var method = typeof(BibleLibraryWorkflow).GetMethod("WithProgressAsync", BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(typeof(bool));
            task = (Task)method.Invoke(null, [new Func<bool>(() => { release.Wait(TimeSpan.FromSeconds(5)); return true; }),
                "QA footer loading", "Original progress details", null, false])!;
            loading = Application.Current.Windows.OfType<Window>().Single(window => window.IsVisible && window.Content is StackPanel panel &&
                panel.Children.OfType<TextBlock>().Any(text => text.Text == "QA footer loading"));
            Pump(loading);
            CheckFooter(loading);
            Check(Visual(loading).OfType<ProgressBar>().Any(progress => progress.IsVisible && progress.ActualWidth > 0),
                "The free notice displaced the actual loading indicator.");
        }
        finally
        {
            try
            {
                release.Set();
                if (task is not null)
                {
                    var frame = new DispatcherFrame();
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
                    var elapsed = System.Diagnostics.Stopwatch.StartNew();
                    timer.Tick += (_, _) => { if (task.IsCompleted || elapsed.Elapsed.TotalSeconds > 7) frame.Continue = false; };
                    timer.Start(); Dispatcher.PushFrame(frame); timer.Stop();
                    Check(task.IsCompletedSuccessfully && loading?.IsVisible == false, "The progress workflow failed to finish and close its own window: " + task.Exception);
                }
            }
            finally { UiText.SetLanguage(previous); SynchronizationContext.SetSynchronizationContext(previousContext); }
        }
    }

    private static void OperatorOnly()
    {
        using var fixture = new Fixture();
        var controller = new MainWindow(fixture.Bible, new LocalDataStore(Path.Combine(fixture.DirectoryPath, "user")), new DisplaySettings(), fixture.Hymns);
        var projection = new ProjectionWindow(controller, true) { Width = 640, Height = 400, Topmost = false, ShowActivated = false, ShowInTaskbar = false };
        var unthemed = new Window { Content = new TextBlock { Text = "System-style test content" }, Width = 320, Height = 180, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            projection.LoadSnapshot(controller.CurrentPage.Id, 0, 0); projection.Show(); Pump(projection);
            unthemed.Show(); Pump(unthemed);
            Check(!Visual(projection).OfType<FreeNoticeFooter>().Any(), "The free notice leaked into the live projection window.");
            Check(!Visual((DependencyObject)projection.FindName("ProjectionSurface")).OfType<FreeNoticeFooter>().Any(), "The free notice leaked into projected content.");
            Check(!Visual(unthemed).OfType<FreeNoticeFooter>().Any(), "The free notice was applied to windows outside the shared functional theme.");
        }
        finally
        {
            projection.Close(); unthemed.Close();
            typeof(MainWindow).GetField("_allowClose", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(controller, true);
            controller.Close();
        }
    }

    private static FreeNoticeFooter CheckFooter(Window window)
    {
        var footer = window.Template.FindName("DialogFreeNoticeFooter", window) as FreeNoticeFooter
            ?? throw new InvalidOperationException("The dialog free notice is missing.");
        Check(footer.Text == FreeNoticeFooter.NoticeText && footer.IsVisible,
            window.GetType().Name + ": the exact free notice is missing.");
        Check(AutomationProperties.GetAutomationId(footer!) == "FreeNoticeFooter" && !footer!.Focusable && !footer.IsHitTestVisible,
            "The footer steals keyboard or pointer input.");
        var transform = footer.TransformToAncestor(window);
        var origin = transform.Transform(new Point());
        var unit = transform.Transform(new Point(1, 0));
        var effectiveSize = footer.FontSize * (unit - origin).Length;
        Check(effectiveSize >= 10.5 && effectiveSize <= 11.5 && footer.Foreground is SolidColorBrush gray && gray.Color == Color.FromRgb(101, 112, 138),
            "The small free notice was scaled into unreadable text or changed its gray presentation.");
        var bounds = Bounds(footer, window);
        Check(bounds.Left >= 0 && bounds.Left <= 17 && bounds.Right <= window.ActualWidth - 1 && bounds.Bottom <= window.ActualHeight - 1 &&
            bounds.Bottom >= window.ActualHeight - 10,
            window.GetType().Name + ": the free notice is not at the physical bottom-left of the window.");
        return footer;
    }

    private static bool InChoicePanel(FrameworkElement element)
    {
        for (DependencyObject? parent = VisualTreeHelper.GetParent(element); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is FrameworkElement { Name: "ChoicesPanel" or "TestamentPanel" or "BookPanel" or "ChapterPanel" or "StartVersePanel" or "EndVersePanel" }) return true;
        return false;
    }
    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    { yield return root; foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) foreach (var item in Logical(child)) yield return item; }
    private static IEnumerable<DependencyObject> Visual(DependencyObject root)
    { yield return root; for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Visual(VisualTreeHelper.GetChild(root, i))) yield return child; }
    private static Rect Bounds(FrameworkElement element, FrameworkElement root) => element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
    private static void Pump(Window window) { for (var i = 0; i < 3; i++) { window.UpdateLayout(); Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle); } }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static string Root()
    { for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent) if (File.Exists(Path.Combine(directory.FullName, "ScriptureCompare.sln"))) return directory.FullName; throw new DirectoryNotFoundException(); }
    private static void Screenshot(Window window, string path)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight), 96, 96, PixelFormats.Pbgra32); bitmap.Render(window);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var stream = File.Create(path); encoder.Save(stream);
    }

    private sealed class Fixture : IDisposable
    {
        public Fixture()
        {
            DirectoryPath = Path.Combine(Root(), "tests/ScriptureCompare.App.Tests/obj/free-notice-footer", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(DirectoryPath);
            var source = Path.Combine(DirectoryPath, "qa.zip");
            using (var zip = ZipFile.Open(source, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(zip.CreateEntry("GEN.usfm").Open(), new UTF8Encoding(false)))
                writer.Write("\\id GEN\n\\h Original Genesis\n\\c 1\n\\v 1 Original text\n");
            Library = new BibleLibrary(Path.Combine(DirectoryPath, "library"));
            using var prepared = Library.PrepareImport(source);
            Entry = Library.CommitImport(prepared);
            Bible = Library.Load(Entry.Id).Bible!;
            Report = JsonSerializer.Deserialize<BibleImportReport>(JsonSerializer.Serialize(new { SourcePath = source, Format = "USFM", BookCount = 1, ChapterCount = 1, VerseCount = 1 }))!;
            var bitmap = BitmapSource.Create(40, 20, 96, 96, PixelFormats.Bgra32, null, Enumerable.Repeat((byte)255, 40 * 20 * 4).ToArray(), 40 * 4);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var stream = new MemoryStream(); encoder.Save(stream);
            Page = new ProjectionPage { ContentType = PageContentType.HymnImage, Title = "QA footer image", ImageData = stream.ToArray(), ImageMimeType = "image/png", ImageFileName = "qa.png" };
            Hymns = new HymnLibraryService(Path.Combine(DirectoryPath, "hymns")); Hymns.AddOrUpdate(Page);
        }
        public string DirectoryPath { get; }
        public BibleLibrary Library { get; }
        public BibleLibraryEntry Entry { get; }
        public IBible Bible { get; }
        public BibleImportReport Report { get; }
        public HymnLibraryService Hymns { get; }
        public ProjectionPage Page { get; }
        public void Dispose() { }
    }
}
