using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScriptureCompare.App;
using ScriptureCompare.Core;

// An owned HWND and the real WPF animation clock, never global input or a live display.
// These measurements describe the local test host, not physical keyboard latency.
internal static class ImageZoomClockTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Owned image zoom clock shows intermediate frames and settles at its immediate target", () => Observe(false));
        yield return ("Owned image zoom clock replaces rapid targets without replaying queued animations", () => Observe(true));
        yield return ("Owned image key routing leaves text-entry space and plus/minus untouched while outside plus/minus updates zoom", RoutedImageKeys);
    }

    private static void Observe(bool rapid)
    {
        var folder = Path.Combine(Root(), "tests/ScriptureCompare.App.Tests/obj/phase1-zoom-clock", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var image = new SmoothImagePresenter();
        var bytes = ImageBytes();
        ScripturePage Page(double zoom) => ScripturePage.ForImage(bytes, ImageViewMode.FitHeight, zoom, new Size(640, 360), 640);
        var viewport = new ScrollViewer { Content = image, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, CanContentScroll = false };
        var window = new Window { Width = 700, Height = 460, Content = viewport, ShowActivated = false,
            ShowInTaskbar = false, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        var samples = new List<object>();
        var stopwatch = new Stopwatch();
        var target = rapid ? 1.8 : 1.4;
        var lastRequest = 0d;
        var firstChange = -1d;
        var observedIntermediate = false;
        var immediateTargets = true;
        var complete = false;
        Exception? failure = null;
        var frame = new DispatcherFrame();
        DispatcherTimer? timer = null;
        try
        {
            image.Show(Page(1), false);
            window.Show(); Pump(); window.UpdateLayout();
            Check(new WindowInteropHelper(window).Handle != IntPtr.Zero && window.IsVisible, "Owned zoom test window has no real HWND.");
            var originalElement = image.ImageElement;
            var originalSource = image.ImageElement.Source;
            Check(SmoothImagePresenter.ZoomDurationMilliseconds <= 180, "The configured zoom transition exceeds 180ms.");
            stopwatch.Start();
            image.Show(Page(rapid ? 1.2 : target), true);
            immediateTargets &= Math.Abs(image.TargetZoom - (rapid ? 1.2 : target)) < 0.00001;
            var requestCount = 1;
            timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(4) };
            timer.Tick += (_, _) =>
            {
                var elapsed = stopwatch.Elapsed.TotalMilliseconds;
                if (rapid && requestCount < 4 && elapsed >= requestCount * 24)
                {
                    var next = 1 + (requestCount + 1) * 0.2;
                    image.Show(Page(next), true);
                    immediateTargets &= Math.Abs(image.TargetZoom - next) < 0.00001;
                    lastRequest = elapsed;
                    requestCount++;
                }
                var current = image.CurrentZoom;
                if (firstChange < 0 && current > 1.0001) firstChange = elapsed;
                observedIntermediate |= current > 1.001 && current < target - 0.001;
                samples.Add(new { milliseconds = elapsed, zoom = current, target = image.TargetZoom, active = image.IsAnimating });
                if ((!rapid || requestCount == 4) && Math.Abs(current - target) < 0.0001 && !image.IsAnimating)
                { complete = true; frame.Continue = false; }
                else if (elapsed > 700) frame.Continue = false;
            };
            timer.Start(); Dispatcher.PushFrame(frame); timer.Stop();
            Check(immediateTargets, "A zoom request did not update its target before returning.");
            Check(complete && observedIntermediate, "The real animation clock skipped interpolation or did not settle.");
            Check(stopwatch.Elapsed.TotalMilliseconds - lastRequest < 500, "Zoom did not settle promptly after the latest request.");
            Check(ReferenceEquals(originalElement, image.ImageElement) && ReferenceEquals(originalSource, image.ImageElement.Source), "Zoom replaced or decoded the bitmap on every frame.");
            Check(Math.Abs(image.ImageElement.Width - image.TargetWidth) < 0.1 && Math.Abs(image.ImageElement.Height - image.TargetHeight) < 0.1,
                "Final rendered dimensions do not match the latest target.");
        }
        catch (Exception exception) { failure = exception; }
        finally
        {
            timer?.Stop();
            stopwatch.Stop();
            var elapsed = stopwatch.Elapsed.TotalMilliseconds;
            image.StopAnimation(); window.Close(); Pump();
            File.WriteAllText(Path.Combine(folder, "result.json"), JsonSerializer.Serialize(new
            {
                scenario = rapid ? "rapid-targets" : "single-target", passed = failure is null, failure = failure?.ToString(),
                configuredMilliseconds = SmoothImagePresenter.ZoomDurationMilliseconds, firstObservedChangeMilliseconds = firstChange,
                settledMillisecondsAfterLastRequest = complete ? elapsed - lastRequest : (double?)null,
                immediateTargets, observedIntermediate, complete, requestedTarget = target, samples,
                physicalInputTested = false, productionStartupInvoked = false, normalProfileUsed = false,
                measurementScope = "Observed WPF clock on an owned native window on this computer; scheduling/refresh can add wall-clock delay."
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        if (failure is not null) throw failure;
        Console.WriteLine($"ZOOM CLOCK {(rapid ? "rapid" : "single")}: duration={SmoothImagePresenter.ZoomDurationMilliseconds}ms; first change={firstChange:F1}ms; settled after latest target={stopwatch.Elapsed.TotalMilliseconds - lastRequest:F1}ms; result={folder}");
    }

    private static byte[] ImageBytes()
    {
        var pixels = new byte[96 * 64 * 4];
        for (var i = 0; i < pixels.Length; i += 4) { pixels[i] = 220; pixels[i + 1] = 240; pixels[i + 2] = 255; pixels[i + 3] = 255; }
        var bitmap = BitmapSource.Create(96, 64, 96, 96, PixelFormats.Bgra32, null, pixels, 96 * 4);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream(); encoder.Save(stream); return stream.ToArray();
    }

    private static void RoutedImageKeys()
    {
        var folder = Path.Combine(Root(), "tests/ScriptureCompare.App.Tests/obj/phase1-image-keys", Guid.NewGuid().ToString("N"));
        var controller = new MainWindow(EmptyBible.Instance, new LocalDataStore(Path.Combine(folder, "user")),
            new DisplaySettings(), new HymnLibraryService(Path.Combine(folder, "hymns")))
            { ShowActivated = false, ShowInTaskbar = false };
        try
        {
            var page = controller.CurrentPage;
            page.ContentType = PageContentType.HymnImage;
            page.ImageData = ImageBytes(); page.ImageMimeType = "image/png"; page.ImageFileName = "key-test.png";
            typeof(MainWindow).GetMethod("RefreshPassages", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(controller, null);
            controller.Show(); Pump();
            var source = PresentationSource.FromVisual(controller) ?? throw new InvalidOperationException("Owned key test has no input source.");
            var input = (TextBox)controller.FindName("SermonNameTextBox");
            input.Text = "Original + - space";
            Keyboard.Focus(input); Pump();
            var before = page.ImageZoom;
            foreach (var key in new[] { Key.Space, Key.OemPlus, Key.OemMinus, Key.Add, Key.Subtract })
            {
                var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                input.RaiseEvent(args);
                Check(!args.Handled && page.ImageZoom == before && input.Text == "Original + - space",
                    "An actual routed text-entry key was captured by image navigation: " + key);
            }
            var outside = (Button)controller.FindName("NextPrimaryButton");
            Keyboard.Focus(outside); Pump();
            var plus = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Add)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            outside.RaiseEvent(plus);
            Check(plus.Handled && page.ImageZoom > before, "Outside-text plus did not update image zoom immediately.");
            var minus = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Subtract)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            outside.RaiseEvent(minus);
            Check(minus.Handled && Math.Abs(page.ImageZoom - before) < 0.000001, "Outside-text minus did not preserve the original zoom step.");
        }
        finally
        {
            typeof(MainWindow).GetField("_allowClose", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(controller, true);
            controller.Close(); Pump();
        }
    }
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
    private static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "ScriptureCompare.sln"))) return d.FullName;
        throw new DirectoryNotFoundException("Repository not found.");
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
