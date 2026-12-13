using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScriptureCompare.App;
using ScriptureCompare.Core;

internal static class MapNavigationTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Owned 800-percent map previews keep both scroll axes inside a stable main window", LargeMapsStayWithinPreview);
        yield return ("Owned enlarged map gesture coordinates move both live axes and preserve a different prepared page", BothAxesAndIsolation);
        yield return ("Owned image zoom keys reach 800 percent without decoding a larger bitmap or changing the source", ZoomBeyondOldLimit);
    }

    private static void LargeMapsStayWithinPreview()
    {
        var demo = Demo();
        foreach (var page in demo.Pages)
        {
            using var fixture = new Fixture(page);
            var controller = fixture.Controller;
            var before = new Size(controller.ActualWidth, controller.ActualHeight);
            var viewport = (ScrollViewer)controller.FindName("PreviewScrollViewport");
            Check(viewport.ScrollableWidth > 100 && viewport.ScrollableHeight > 100,
                "An enlarged map has no two-dimensional scrolling extent.");
            var border = (Border)controller.FindName("PreviewBorder");
            var bounds = border.TransformToAncestor(controller).TransformBounds(new Rect(border.RenderSize));
            Check(bounds.Left >= -1 && bounds.Top >= -1 && bounds.Right <= controller.ActualWidth + 1 && bounds.Bottom <= controller.ActualHeight + 1,
                "The enlarged image pushes its preview outside the actual main window.");
            Check(new Size(controller.ActualWidth, controller.ActualHeight) == before,
                "The image resized the native main window.");
            var presenter = Get<SmoothImagePresenter>(controller, "_previewImagePresenter");
            var bitmap = (BitmapSource)presenter.ImageElement.Source;
            Check(bitmap.PixelWidth <= 2400 && bitmap.PixelHeight <= 2400 && presenter.TargetZoom == page.ImageZoom,
                "Enlarging decoded a synthetic giant bitmap instead of sizing the original map visual.");
        }
    }

    private static void BothAxesAndIsolation()
    {
        var demo = Demo();
        using var fixture = new Fixture(demo.Pages[2]);
        var controller = fixture.Controller;
        var livePage = controller.CurrentPage;
        var prepared = demo.Pages[0].DuplicateForEditing();
        controller.CurrentPlan.Pages.Add(prepared);
        var live = new ProjectionWindow(controller, false)
        {
            Width = 640, Height = 400, ShowActivated = false, ShowInTaskbar = false, Topmost = false,
            WindowStyle = WindowStyle.SingleBorderWindow
        };
        try
        {
            Set(controller, "_projectionWindow", live);
            live.LoadSnapshot(livePage.Id, 0, 0); live.Show(); Pump(controller); Pump(live);
            var liveViewport = (ScrollViewer)live.FindName("ScrollViewport");
            live.PanContentTo(new Point(400, 400)); Pump(controller); Pump(live);
            var surface = (Grid)controller.FindName("PreviewSurface");
            var previewBorder = (Border)controller.FindName("PreviewBorder");
            var transform = surface.TransformToAncestor(previewBorder).Inverse!;
            var start = transform.Transform(new Point(80, 80));
            var next = transform.Transform(new Point(60, 50));
            var origin = (Point)Call(controller, "BeginPreviewPan")!;
            var state = new PanGestureState();
            Check(state.Begin(true, true, true, false, start, origin), "The map gesture did not start.");
            var target = state.Move(true, true, next)!.Value;
            var updated = controller.CurrentPlan.UpdatedAt;
            Call(controller, "PanPreviewTo", target); Pump(controller); Pump(live);
            Check(Math.Abs(liveViewport.HorizontalOffset - target.X) < 1 && Math.Abs(liveViewport.VerticalOffset - target.Y) < 1
                && target.X > origin.X + 20 && target.Y > origin.Y + 30,
                "Scaled preview coordinates failed to move both live map axes.");
            var previewViewport = (ScrollViewer)controller.FindName("PreviewScrollViewport");
            Check(Math.Abs(previewViewport.HorizontalOffset - liveViewport.HorizontalOffset) < 1 &&
                Math.Abs(previewViewport.VerticalOffset - liveViewport.VerticalOffset) < 1,
                "The preview does not follow the live map position on both axes.");
            Check(controller.CurrentPlan.UpdatedAt == updated && live.LivePageId == livePage.Id,
                "Panning committed content changes or switched the live page.");
            Call(controller, "PanPreviewTo", new Point(double.MaxValue, double.MaxValue)); Pump(controller); Pump(live);
            Check(Math.Abs(liveViewport.HorizontalOffset - liveViewport.ScrollableWidth) < 1 &&
                Math.Abs(liveViewport.VerticalOffset - liveViewport.ScrollableHeight) < 1,
                "Both-axis map panning failed to clamp to its far edges.");
            var frozen = new Point(liveViewport.HorizontalOffset, liveViewport.VerticalOffset);
            Set(controller, "_currentPage", prepared); Call(controller, "RefreshPassages"); Pump(controller);
            Call(controller, "BeginPreviewPan"); Call(controller, "PanPreviewTo", new Point(600, 700)); Pump(controller);
            Check(previewViewport.HorizontalOffset > 0 && previewViewport.VerticalOffset > 0 &&
                new Point(liveViewport.HorizontalOffset, liveViewport.VerticalOffset) == frozen && live.LivePageId == livePage.Id,
                "Preparing another enlarged map changed the live map position.");
        }
        finally { live.Close(); Set(controller, "_projectionWindow", null); }
    }

    private static void ZoomBeyondOldLimit()
    {
        var page = Demo().Pages[2]; page.ImageZoom = ProjectionPage.MaxImageZoom - .05;
        using var fixture = new Fixture(page);
        var controller = fixture.Controller;
        var presenter = Get<SmoothImagePresenter>(controller, "_previewImagePresenter");
        var element = presenter.ImageElement;
        var bitmap = element.Source;
        var hash = SHA256.HashData(controller.CurrentPage.ImageData);
        controller.AdjustPageScale(controller.CurrentPage.Id, 1);
        Check(controller.CurrentPage.ImageZoom == ProjectionPage.MaxImageZoom && presenter.TargetZoom == ProjectionPage.MaxImageZoom,
            "The actual key path still stops at the old image zoom limit.");
        controller.AdjustPageScale(controller.CurrentPage.Id, 1);
        Check(controller.CurrentPage.ImageZoom == ProjectionPage.MaxImageZoom, "A repeated plus exceeds the new maximum.");
        controller.AdjustPageScale(controller.CurrentPage.Id, -1);
        Check(Math.Abs(controller.CurrentPage.ImageZoom - (ProjectionPage.MaxImageZoom - .05)) < .00001 &&
            ReferenceEquals(element, presenter.ImageElement) && ReferenceEquals(bitmap, element.Source),
            "Minus or repeated high zoom replaced the source image instead of updating its size.");
        Check(SHA256.HashData(controller.CurrentPage.ImageData).SequenceEqual(hash), "High zoom changed source image bytes.");
    }

    // Also writes a self-contained synthetic meeting for the actual EXE / CUA
    // check. Its maps contain only generated grids, never user or Bible data.
    private static ComparisonPlan Demo()
    {
        var directory = Path.Combine(Root(), "tests/ScriptureCompare.App.Tests/obj/map-navigation-demo");
        Directory.CreateDirectory(directory);
        var plan = new ComparisonPlan { Name = "地图双向拖动演示（隔离资料）" };
        foreach (var item in new[] { ("wide-map.png", 2400, 1200, ImageViewMode.FitHeight, 4d),
            ("tall-map.png", 1200, 2400, ImageViewMode.FitWidth, 4d), ("square-map.png", 1600, 1600, ImageViewMode.FitHeight, 8d) })
        {
            var bytes = Map(item.Item2, item.Item3);
            File.WriteAllBytes(Path.Combine(directory, item.Item1), bytes);
            plan.Pages.Add(new ProjectionPage { Title = item.Item1 + " · " + item.Item5.ToString("P0", CultureInfo.InvariantCulture),
                ContentType = PageContentType.HymnImage, ImageData = bytes, ImageMimeType = "image/png", ImageFileName = item.Item1,
                ImageViewMode = item.Item4, ImageZoom = item.Item5 });
        }
        var path = Path.Combine(directory, "map-pan-demo.scsermon");
        new SermonFileService().Export(path, plan);
        var imported = new SermonFileService().Import(path, EmptyBible.Instance);
        Check(imported.Pages.Count == 3 && imported.Pages.Select(page => page.ImageZoom).SequenceEqual([4d, 4d, 8d]),
            "The synthetic actual-entry meeting did not preserve its high zoom pages.");
        return plan;
    }

    private static byte[] Map(int width, int height)
    {
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            for (var y = 0; y < height; y += 200)
            for (var x = 0; x < width; x += 200)
            {
                var color = Color.FromRgb((byte)(160 + (x / 200 % 3) * 28), (byte)(180 + (y / 200 % 3) * 24), 230);
                drawing.DrawRectangle(new SolidColorBrush(color), new Pen(Brushes.SlateGray, 3), new Rect(x, y, 200, 200));
                var label = new FormattedText($"C{x / 200 + 1} / R{y / 200 + 1}", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 32, Brushes.MidnightBlue, 1);
                drawing.DrawText(label, new Point(x + 12, y + 70));
            }
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream(); encoder.Save(stream); return stream.ToArray();
    }

    private sealed class Fixture : IDisposable
    {
        internal MainWindow Controller { get; }
        internal Fixture(ProjectionPage source)
        {
            var directory = Path.Combine(Root(), "tests/ScriptureCompare.App.Tests/obj/map-navigation", Guid.NewGuid().ToString("N"));
            Controller = new MainWindow(EmptyBible.Instance, new LocalDataStore(Path.Combine(directory, "profile")), new DisplaySettings(),
                new HymnLibraryService(Path.Combine(directory, "hymns"))) { Width = 940, Height = 660, ShowActivated = false, ShowInTaskbar = false };
            var page = Controller.CurrentPage;
            page.ContentType = PageContentType.HymnImage; page.Title = source.Title; page.ImageData = source.ImageData;
            page.ImageFileName = source.ImageFileName; page.ImageMimeType = "image/png";
            page.ImageViewMode = source.ImageViewMode; page.ImageZoom = source.ImageZoom;
            Call(Controller, "RefreshPassages"); Controller.Show(); Pump(Controller);
        }
        public void Dispose() { Set(Controller, "_allowClose", true); Controller.Close(); }
    }
    private static void Pump(Window window) { for (var i = 0; i < 3; i++) { window.UpdateLayout(); Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle); } }
    private static object? Call(object target, string name, params object?[] args) => target.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(target, args);
    private static T Get<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target)!;
    private static void Set(object target, string name, object? value) => target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(target, value);
    private static string Root() { for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent) if (File.Exists(Path.Combine(directory.FullName, "ScriptureCompare.sln"))) return directory.FullName; throw new DirectoryNotFoundException(); }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
