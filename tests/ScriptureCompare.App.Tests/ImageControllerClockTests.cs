using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScriptureCompare.App;
using ScriptureCompare.Core;

// Measures the actual controller path, including synchronous settings writes
// and live-to-preview notification. It never invokes normal application startup
// or ShowOnTargetScreen, and creates only owned, non-fullscreen test windows.
internal static class ImageControllerClockTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Owned controller image zoom responds to repeated plus/minus on a prepared page", () => Observe(false));
        yield return ("Owned controller image zoom responds to repeated plus/minus through the live and preview surfaces", () => Observe(true));
    }

    private static void Observe(bool live)
    {
        var folder = Path.Combine(Root(), "tests/ScriptureCompare.App.Tests/obj/phase1-controller-clock", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var controller = new MainWindow(EmptyBible.Instance, new LocalDataStore(Path.Combine(folder, "profile")),
            new DisplaySettings(), new HymnLibraryService(Path.Combine(folder, "hymns")))
        {
            Width = 940, Height = 660, ShowActivated = false, ShowInTaskbar = false,
            WindowState = WindowState.Normal
        };
        ProjectionWindow? projection = null;
        DispatcherTimer? timer = null;
        var requests = new List<object>();
        var samples = new List<object>();
        var stopwatch = new Stopwatch();
        var directions = live ? new[] { -1, -1, 1, -1 } : new[] { 1, 1, -1, 1 };
        var target = 1 + directions.Sum() * 0.05;
        var count = 0;
        var lastCallStarted = 0d;
        var lastCallReturned = 0d;
        var firstObservedChange = -1d;
        var intermediate = false;
        var identitiesKept = true;
        var targetsImmediate = true;
        var complete = false;
        var settled = 0d;
        Exception? failure = null;
        try
        {
            var page = controller.CurrentPage;
            page.ContentType = PageContentType.HymnImage;
            page.ImageData = ImageBytes();
            page.ImageMimeType = "image/png";
            page.ImageFileName = "isolated-controller-clock.png";
            Invoke(controller, "RefreshPassages");
            controller.Show(); Pump(); controller.UpdateLayout();
            Check(new WindowInteropHelper(controller).Handle != IntPtr.Zero && controller.IsVisible,
                "The controller clock test has no real owned native window.");
            if (live)
            {
                projection = new ProjectionWindow(controller, false)
                {
                    Width = 640, Height = 400, Left = controller.Left + 48, Top = controller.Top + 48,
                    WindowStyle = WindowStyle.SingleBorderWindow, WindowState = WindowState.Normal,
                    ShowActivated = false, ShowInTaskbar = false, Topmost = false
                };
                Set(controller, "_projectionWindow", projection);
                projection.LoadSnapshot(page.Id, 0, 0);
                projection.Show(); Pump(); projection.UpdateLayout();
            }
            var preview = Field<SmoothImagePresenter>(controller, "_previewImagePresenter");
            var presenters = live
                ? new[] { preview, Field<SmoothImagePresenter>(projection!, "_imagePresenter") }
                : new[] { preview };
            var elements = presenters.Select(item => item.ImageElement).ToArray();
            var sources = presenters.Select(item => item.ImageElement.Source).ToArray();
            Check(sources.All(item => item is not null), "The controller did not display the initial image.");
            var frame = new DispatcherFrame();
            stopwatch.Start();

            void Request()
            {
                var index = count++;
                var previousTarget = page.ImageZoom;
                var started = stopwatch.Elapsed.TotalMilliseconds;
                controller.AdjustPageScale(page.Id, directions[index]);
                var returned = stopwatch.Elapsed.TotalMilliseconds;
                var expected = Math.Round(previousTarget + directions[index] * 0.05, 2);
                var immediate = Math.Abs(page.ImageZoom - expected) < 0.00001 &&
                    presenters.All(item => Math.Abs(item.TargetZoom - expected) < 0.00001);
                targetsImmediate &= immediate;
                lastCallStarted = started;
                lastCallReturned = returned;
                requests.Add(new { index, direction = directions[index], scheduledMilliseconds = index * 24,
                    startedMilliseconds = started, returnedMilliseconds = returned,
                    callMilliseconds = returned - started, expectedTarget = expected, targetImmediate = immediate });
            }

            Request();
            timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(4) };
            timer.Tick += (_, _) =>
            {
                try
                {
                    var elapsed = stopwatch.Elapsed.TotalMilliseconds;
                    // One request per callback lets pending input/render work run;
                    // a busy handler remains visible in the actual start times.
                    if (count < directions.Length && elapsed >= count * 24) Request();
                    elapsed = stopwatch.Elapsed.TotalMilliseconds;
                    var zooms = presenters.Select(item => item.CurrentZoom).ToArray();
                    if (firstObservedChange < 0 && zooms.Any(zoom => Math.Abs(zoom - 1) > 0.0001)) firstObservedChange = elapsed;
                    intermediate |= zooms.Any((zoom) => Math.Abs(zoom - 1) > 0.001 && Math.Abs(zoom - target) > 0.001);
                    for (var i = 0; i < presenters.Length; i++)
                        identitiesKept &= ReferenceEquals(elements[i], presenters[i].ImageElement) && ReferenceEquals(sources[i], presenters[i].ImageElement.Source);
                    samples.Add(new { milliseconds = elapsed, zooms,
                        targets = presenters.Select(item => item.TargetZoom).ToArray(),
                        active = presenters.Select(item => item.IsAnimating).ToArray() });
                    if (count == directions.Length && presenters.All(item => !item.IsAnimating && Math.Abs(item.CurrentZoom - target) < 0.0001))
                    {
                        complete = true; settled = elapsed; frame.Continue = false;
                    }
                    else if (elapsed > 1200) frame.Continue = false;
                }
                catch (Exception exception) { failure = exception; frame.Continue = false; }
            };
            timer.Start(); Dispatcher.PushFrame(frame); timer.Stop();
            if (failure is not null) throw failure;
            Check(targetsImmediate, "A controller request returned without updating the actual image target.");
            Check(complete && intermediate, "The actual controller path skipped interpolation or did not settle after the latest key.");
            Check(settled - lastCallStarted < 500, "The actual controller path took 500ms or longer to settle after the latest request.");
            Check(identitiesKept, "The actual controller path replaced an image element or decoded its bitmap during repeated zoom.");
            foreach (var presenter in presenters)
                Check(Math.Abs(presenter.ImageElement.Width - presenter.TargetWidth) < 0.1 &&
                    Math.Abs(presenter.ImageElement.Height - presenter.TargetHeight) < 0.1,
                    "The controller zoom settled at dimensions other than its latest target.");
        }
        catch (Exception exception) { failure = exception; }
        finally
        {
            timer?.Stop(); stopwatch.Stop();
            Field<SmoothImagePresenter>(controller, "_previewImagePresenter").StopAnimation();
            if (projection is not null) { Field<SmoothImagePresenter>(projection, "_imagePresenter").StopAnimation(); projection.Close(); }
            Set(controller, "_projectionWindow", null);
            Set(controller, "_allowClose", true); controller.Close(); Pump();
            File.WriteAllText(Path.Combine(folder, "result.json"), JsonSerializer.Serialize(new
            {
                scenario = live ? "controller-live-and-preview" : "controller-prepared-preview", passed = failure is null,
                failure = failure?.ToString(), configuredMilliseconds = SmoothImagePresenter.ZoomDurationMilliseconds,
                requests, samples, firstObservedChangeMilliseconds = firstObservedChange,
                settledMillisecondsAfterLastRequest = complete ? settled - lastCallStarted : (double?)null,
                settledMillisecondsAfterLastReturn = complete ? settled - lastCallReturned : (double?)null,
                withinSuggested180Milliseconds = complete && settled - lastCallStarted <= 180,
                targetsImmediate, intermediate, identitiesKept, complete,
                physicalInputTested = false, productionStartupInvoked = false, normalProfileUsed = false,
                fullscreenInvoked = false,
                measurementScope = "Actual MainWindow.AdjustPageScale, including isolated settings persistence and live/preview notification; observed on owned non-fullscreen HWNDs. Hardware input and external displays are not tested."
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        Console.WriteLine($"CONTROLLER ZOOM {(live ? "live+preview" : "prepared")}: first change={firstObservedChange:F1}ms; settled after latest call={settled - lastCallStarted:F1}ms; suggested180={complete && settled - lastCallStarted <= 180}; result={folder}");
        if (failure is not null) throw failure;
    }

    private static byte[] ImageBytes()
    {
        var pixels = new byte[320 * 180 * 4];
        for (var i = 0; i < pixels.Length; i += 4) { pixels[i] = 220; pixels[i + 1] = 240; pixels[i + 2] = 255; pixels[i + 3] = 255; }
        var bitmap = BitmapSource.Create(320, 180, 96, 96, PixelFormats.Bgra32, null, pixels, 320 * 4);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream(); encoder.Save(stream); return stream.ToArray();
    }
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target)!;
    private static void Set(object target, string name, object? value) => target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(target, value);
    private static void Invoke(object target, string name) => target.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(target, null);
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
    private static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "ScriptureCompare.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository not found.");
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
