using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScriptureCompare.App;
using ScriptureCompare.Core;

internal static class ImageNavigationTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Image zoom replaces its target and reuses the decoded bitmap and image element", ZoomReplacesTarget);
        yield return ("Image dimensions retain FitHeight and FitWidth semantics for wide and tall sources", ImageSizing);
        yield return ("Space pan requires both inputs and releasing either input ends movement", PanRequiresBothInputs);
        yield return ("Space pan uses logical surface coordinates and never changes its anchor on each move", PanUsesLogicalCoordinates);
        yield return ("Navigation input guards include nested, readonly, password and editable combo text entry", InputGuards);
        yield return ("Space pan cancels on focus loss, deactivation, language change and window close", PanCancellation);
        yield return ("Owned pan surface routes either Space-up or left-mouse-up to end the gesture", RoutedPanRelease);
        yield return ("Image keyboard steps update only the intended editor and live snapshot without changing source bytes", ImageZoomTargetsCorrectPage);
        yield return ("Wide image pan clamps horizontal bounds and preview pan follows the live surface without dirtying the plan", ImagePanBoundsAndPreviewRouting);
        yield return ("Text scroll pan clamps vertically and follows its matching preview without changing the saved page", TextScrollPan);
        yield return ("Beginning a drag stops an in-flight wheel clock at its displayed position", PanInterruptsWheel);
        yield return ("Panning an unprojected image keeps the live image position and source unchanged", PreparedPanIsolation);
    }

    private static void ZoomReplacesTarget()
    {
        var bytes = Png(600, 100);
        var original = SHA256.HashData(bytes);
        var presenter = new SmoothImagePresenter();
        presenter.Show(Page(bytes, ImageViewMode.FitHeight, 1), false);
        var image = presenter.ImageElement;
        var bitmap = image.Source;
        presenter.Show(Page(bytes, ImageViewMode.FitHeight, 1.05), true);
        Check(presenter.TargetZoom == 1.05 && presenter.IsAnimating, "The first key has no immediate animation target.");
        var generation = presenter.AnimationGeneration;
        presenter.Show(Page(bytes, ImageViewMode.FitHeight, 1.05), true);
        Check(presenter.AnimationGeneration == generation, "An unchanged render restarts the running transition.");
        presenter.Show(Page(bytes, ImageViewMode.FitHeight, 1.1), true);
        presenter.Show(Page(bytes, ImageViewMode.FitHeight, 1.15), true);
        Check(presenter.TargetZoom == 1.15 && presenter.AnimationGeneration > generation, "Repeat keys did not replace the latest target.");
        Check(ReferenceEquals(image, presenter.ImageElement) && ReferenceEquals(bitmap, image.Source) && presenter.Children.Count == 1,
            "Zoom decoded or rebuilt the image element instead of updating dimensions.");
        SmoothImagePresenter.TargetSize(Page(bytes, ImageViewMode.FitHeight, 1.15));
        Check(ReferenceEquals(bitmap, presenter.ImageElement.Source), "Measuring a target replaced the current decoded image.");
        presenter.StopAnimation();
        Check(!presenter.IsAnimating && Math.Abs(presenter.CurrentZoom - 1.15) < 0.000001, "Replacing/removing the animation lost the final base target.");
        Check(SHA256.HashData(bytes).SequenceEqual(original), "Displaying the image modified its source bytes.");
    }

    private static void ImageSizing()
    {
        var wide = Png(600, 100);
        var tall = Png(100, 1200);
        var heightFit = SmoothImagePresenter.TargetSize(Page(wide, ImageViewMode.FitHeight, 1));
        Check(heightFit == new Size(6480, 1080), "FitHeight changed the source aspect ratio or logical height.");
        var widthFit = SmoothImagePresenter.TargetSize(Page(tall, ImageViewMode.FitWidth, 0.5));
        Check(widthFit == new Size(960, 11520), "FitWidth or zoom changed the original aspect ratio.");
    }

    private static void PanRequiresBothInputs()
    {
        var state = new PanGestureState();
        Check(!state.Begin(false, true, true, false, new Point(), new Point()), "Ordinary clicking starts a pan.");
        Check(!state.Begin(true, false, true, false, new Point(), new Point()), "Space alone starts a pan.");
        Check(!state.Begin(true, true, true, true, new Point(), new Point()), "A text entry starts a pan.");
        Check(!state.Begin(true, true, false, false, new Point(), new Point()), "A non-scroll surface starts a pan.");
        Check(state.Begin(true, true, true, false, new Point(100, 200), new Point(300, 400)), "Both inputs cannot start the pan.");
        Check(state.Move(false, true, new Point(70, 150)) is null && !state.IsDragging, "Releasing Space leaves the drag active.");
        Check(state.Move(true, true, new Point()) is null, "A released gesture resumes without another mouse-down.");
        state.Begin(true, true, true, false, new Point(), new Point());
        Check(state.Move(true, false, new Point()) is null && !state.IsDragging, "Releasing the left button leaves the drag active.");
    }

    private static void PanUsesLogicalCoordinates()
    {
        var surface = new Grid { Width = 1920, Height = 1080 };
        var viewbox = new Viewbox { Width = 480, Height = 270, Child = surface };
        viewbox.Measure(new Size(480, 270)); viewbox.Arrange(new Rect(0, 0, 480, 270)); viewbox.UpdateLayout();
        var transform = surface.TransformToAncestor(viewbox).Inverse!;
        var start = transform.Transform(new Point(100, 100));
        var moved = transform.Transform(new Point(80, 75));
        var state = new PanGestureState(); state.Begin(true, true, true, false, start, new Point(500, 200));
        Check(state.Move(true, true, moved) == new Point(580, 300), "A scaled preview drag used physical pixels as logical offsets.");
        Check(state.Move(true, true, moved) == new Point(580, 300), "Repeated move events accumulate displacement instead of using the fixed anchor.");
    }

    private static void InputGuards()
    {
        var text = new TextBox { IsReadOnly = true };
        text.Template = new ControlTemplate(typeof(TextBox))
        {
            VisualTree = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost")
        };
        text.ApplyTemplate();
        var host = text.Template.FindName("PART_ContentHost", text);
        Check(NavigationInput.IsTextEntry(text) && NavigationInput.IsTextEntry(host), "A nested/readonly text input is not protected.");
        Check(NavigationInput.IsTextEntry(new PasswordBox()) && NavigationInput.IsTextEntry(new ComboBox { IsEditable = true }), "Password or editable combo input is not protected.");
        Check(!NavigationInput.IsTextEntry(new Button()) && !NavigationInput.IsTextEntry(new ComboBox { IsEditable = false }), "Non-input controls block normal navigation.");
    }

    private static void PanCancellation()
    {
        var window = new Window(); var surface = new Border(); window.Content = surface;
        var gesture = new SpacePanGesture(window, surface, surface, () => true, () => new Point(), _ => { });
        var state = Field<PanGestureState>(gesture, "_state");
        var previousLanguage = UiText.CurrentLanguage;
        try
        {
            void Start() { state.Begin(true, true, true, false, new Point(), new Point()); Set(gesture, "_space", true); }
            Start(); Invoke(gesture, "OnDeactivated", window, EventArgs.Empty);
            Check(!gesture.IsDragging && !gesture.IsSpaceHeld, "Deactivation leaves a pan active.");
            Start(); Invoke(gesture, "OnLostKeyboardFocus", window, null);
            Check(!gesture.IsDragging && !gesture.IsSpaceHeld, "Focus loss leaves a pan active.");
            Start(); UiText.SetLanguage(previousLanguage == "en" ? "zh" : "en");
            Check(!gesture.IsDragging && !gesture.IsSpaceHeld, "Language refresh leaves a pan active.");
            Start(); window.Close();
            Check(!gesture.IsDragging && !gesture.IsSpaceHeld, "Window close leaves a pan active.");
        }
        finally { window.Close(); UiText.SetLanguage(previousLanguage); }
        using var fixture = new Fixture();
        var liveGesture = Field<SpacePanGesture>(fixture.Projection, "_panGesture");
        var liveState = Field<PanGestureState>(liveGesture, "_state");
        liveState.Begin(true, true, true, false, new Point(), new Point()); Set(liveGesture, "_space", true);
        fixture.Projection.NavigateRight();
        Check(!liveGesture.IsDragging && !liveGesture.IsSpaceHeld, "Changing the live page leaves a pan active.");
        liveState.Begin(true, true, true, false, new Point(), new Point()); Set(liveGesture, "_space", true);
        fixture.Projection.ToggleBlackout();
        Check(!liveGesture.IsDragging && !liveGesture.IsSpaceHeld, "Blackout leaves a pan active.");
    }

    private static void ImageZoomTargetsCorrectPage()
    {
        using var fixture = new Fixture();
        var controller = fixture.Controller;
        var livePage = controller.CurrentPage;
        var imageBytes = SHA256.HashData(livePage.ImageData);
        var other = fixture.Other;
        var projection = fixture.Projection;
        for (var i = 0; i < 4; i++) controller.AdjustPageScale(livePage.Id, 1);
        Check(Math.Abs(livePage.ImageZoom - 1.2) < 0.00001 && Math.Abs(LiveSource(projection, livePage.Id).ImageZoom - 1.2) < 0.00001,
            "Repeat zoom keys failed to update the current image and its live snapshot.");
        Check(Math.Abs(other.ImageZoom - 1) < 0.00001, "Zooming the live image changed another page.");
        controller.AdjustPageScale(other.Id, 1);
        Check(Math.Abs(other.ImageZoom - 1.05) < 0.00001 && Math.Abs(LiveSource(projection, other.Id).ImageZoom - 1) < 0.00001,
            "An unprojected image edit leaked into the live snapshot.");
        Check(SHA256.HashData(livePage.ImageData).SequenceEqual(imageBytes), "Zoom modified original image bytes.");
    }

    private static void RoutedPanRelease()
    {
        var surface = new Border { Background = Brushes.White };
        var window = new Window { Width = 240, Height = 180, ShowActivated = false, ShowInTaskbar = false, Content = surface };
        var gesture = new SpacePanGesture(window, surface, surface, () => true, () => new Point(), _ => { });
        var state = Field<PanGestureState>(gesture, "_state");
        try
        {
            window.Show(); window.UpdateLayout();
            var source = PresentationSource.FromVisual(window) ?? throw new InvalidOperationException("Owned pan surface has no native input source.");
            Check(new WindowInteropHelper(window).Handle != IntPtr.Zero, "The pan fixture has no HWND.");
            void Start() { state.Begin(true, true, true, false, new Point(), new Point()); Set(gesture, "_space", true); }
            Start();
            var keyUp = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Space)
                { RoutedEvent = Keyboard.PreviewKeyUpEvent };
            surface.RaiseEvent(keyUp);
            Check(keyUp.Handled && !gesture.IsDragging && !gesture.IsSpaceHeld, "Routed Space-up did not cancel the gesture.");
            Start();
            var mouseUp = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseUpEvent };
            surface.RaiseEvent(mouseUp);
            Check(mouseUp.Handled && !gesture.IsDragging, "Routed left-mouse-up did not end the gesture.");
        }
        finally { window.Close(); }
    }

    private static void ImagePanBoundsAndPreviewRouting()
    {
        using var fixture = new Fixture();
        fixture.LayoutProjection();
        var projection = fixture.Projection;
        var viewport = (ScrollViewer)projection.FindName("ScrollViewport");
        Check(viewport.ScrollableWidth > 0, "A wide FitHeight image has no horizontal scrolling extent.");
        var updated = fixture.Controller.CurrentPlan.UpdatedAt;
        Invoke(fixture.Controller, "BeginPreviewPan");
        Invoke(fixture.Controller, "PanPreviewTo", new Point(double.MaxValue, -200));
        Check(Math.Abs(viewport.HorizontalOffset - viewport.ScrollableWidth) < 1 && viewport.VerticalOffset == 0,
            "Preview drag did not clamp the live image to its two-dimensional bounds.");
        Check(fixture.Controller.CurrentPlan.UpdatedAt == updated, "Panning changed saved plan metadata.");
        projection.ToggleBlackout();
        var oldOffset = viewport.HorizontalOffset;
        projection.PanContentTo(new Point(0, 0));
        Check(viewport.HorizontalOffset == oldOffset, "A blacked-out live surface still pans.");
    }

    private static void TextScrollPan()
    {
        using var fixture = new Fixture();
        var page = fixture.Controller.CurrentPage;
        page.ContentType = PageContentType.Lyrics;
        page.DisplayMode = PageDisplayMode.Scroll;
        page.Lyrics.AddRange(Enumerable.Range(1, 80).Select(n => $"{n} 这是滚动模式的歌词原文。"));
        fixture.Projection.LoadSnapshot(page.Id, 0, 0);
        fixture.LayoutProjection();
        var viewport = (ScrollViewer)fixture.Projection.FindName("ScrollViewport");
        Check(viewport.ScrollableHeight > 200 && viewport.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled,
            "The text scrolling fixture has no vertical extent or incorrectly permits horizontal scrolling.");
        var updated = fixture.Controller.CurrentPlan.UpdatedAt;
        Invoke(fixture.Controller, "BeginPreviewPan");
        Invoke(fixture.Controller, "PanPreviewTo", new Point(900, double.MaxValue));
        Check(Math.Abs(viewport.VerticalOffset - viewport.ScrollableHeight) < 1 && viewport.HorizontalOffset == 0,
            "Text pan did not clamp to its vertical-only bounds.");
        var preview = (ScrollViewer)fixture.Controller.FindName("PreviewScrollViewport");
        Check(Math.Abs(preview.VerticalOffset - viewport.VerticalOffset) < 1,
            "The matching text preview did not follow live pan.");
        Check(fixture.Controller.CurrentPlan.UpdatedAt == updated && page.Lyrics.Count == 80,
            "Text pan changed saved metadata or source content.");
    }

    private static void PanInterruptsWheel()
    {
        using var fixture = new Fixture();
        fixture.Projection.NavigateRight();
        fixture.Projection.Width = 640; fixture.Projection.Height = 400;
        fixture.Projection.Topmost = false; fixture.Projection.ShowInTaskbar = false;
        fixture.Projection.Show();
        fixture.LayoutProjection();
        var viewport = (ScrollViewer)fixture.Projection.FindName("ScrollViewport");
        Check(viewport.ScrollableHeight > 500, "The tall image fixture has no scrolling extent.");
        fixture.Projection.ScrollByWheel(-120);
        var frame = new DispatcherFrame();
        var clockTick = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(45) };
        clockTick.Tick += (_, _) => { clockTick.Stop(); frame.Continue = false; };
        clockTick.Start(); Dispatcher.PushFrame(frame); clockTick.Stop();
        Check(DependencyPropertyHelper.GetValueSource(fixture.Projection, ProjectionWindow.AnimatedScrollOffsetProperty).IsAnimated,
            "The original wheel behavior no longer starts its smooth scroll clock.");
        viewport.UpdateLayout();
        var displayed = viewport.VerticalOffset;
        var begin = fixture.Projection.BeginContentPan();
        Check(Math.Abs(begin.Y - displayed) < 1 && !DependencyPropertyHelper.GetValueSource(fixture.Projection, ProjectionWindow.AnimatedScrollOffsetProperty).IsAnimated,
            "Drag retained the wheel clock or began from the future wheel target.");
        fixture.Projection.PanContentTo(new Point(0, 250));
        fixture.LayoutProjection();
        Check(Math.Abs(viewport.VerticalOffset - 250) < 1 && !DependencyPropertyHelper.GetValueSource(fixture.Projection, ProjectionWindow.AnimatedScrollOffsetProperty).IsAnimated,
            "The old wheel animation can overwrite the drag offset.");
    }

    private static void PreparedPanIsolation()
    {
        using var fixture = new Fixture();
        fixture.LayoutProjection();
        fixture.Projection.PanContentTo(new Point(1000, 0));
        var viewport = (ScrollViewer)fixture.Projection.FindName("ScrollViewport");
        var before = new Point(viewport.HorizontalOffset, viewport.VerticalOffset);
        var liveId = fixture.Projection.LivePageId;
        var bytes = SHA256.HashData(fixture.Controller.CurrentPage.ImageData);
        Set(fixture.Controller, "_currentPage", fixture.Other);
        Invoke(fixture.Controller, "RefreshPassages");
        fixture.Controller.UpdateLayout();
        var updated = fixture.Controller.CurrentPlan.UpdatedAt;
        Invoke(fixture.Controller, "BeginPreviewPan");
        Invoke(fixture.Controller, "PanPreviewTo", new Point(0, 500));
        Check(viewport.HorizontalOffset == before.X && viewport.VerticalOffset == before.Y && fixture.Projection.LivePageId == liveId,
            "Prepared image panning moved the live surface.");
        Check(SHA256.HashData(LiveSource(fixture.Projection, liveId!.Value).ImageData).SequenceEqual(bytes) && fixture.Controller.CurrentPlan.UpdatedAt == updated,
            "Prepared pan mutated the live source or saved page metadata.");
        var preview = (ScrollViewer)fixture.Controller.FindName("PreviewScrollViewport");
        Check(preview.VerticalOffset > 0, "The prepared tall image did not pan independently.");
    }

    private static ScripturePage Page(byte[] data, ImageViewMode mode, double zoom) => ScripturePage.ForImage(data, mode, zoom, new Size(1920, 1080), 1920);
    private static byte[] Png(int width, int height)
    {
        var pixels = Enumerable.Repeat((byte)255, width * height * 4).ToArray();
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream(); encoder.Save(stream); return stream.ToArray();
    }
    private static ProjectionPage LiveSource(ProjectionWindow window, Guid id)
    {
        var pages = (System.Collections.IEnumerable)Field<object>(window, "_livePages");
        return pages.Cast<object>().Select(item => (ProjectionPage)item.GetType().GetProperty("Source")!.GetValue(item)!).Single(page => page.Id == id);
    }
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target)!;
    private static void Set(object target, string name, object value) => target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(target, value);
    private static object? Invoke(object target, string name, params object?[] values) => target.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(target, values);
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private sealed class Fixture : IDisposable
    {
        internal Fixture()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "ScriptureCompare.sln"))) directory = directory.Parent;
            if (directory is null) throw new DirectoryNotFoundException("Repository not found.");
            var profile = Path.Combine(directory.FullName, "tests/ScriptureCompare.App.Tests/obj/image-navigation", Guid.NewGuid().ToString("N"));
            Controller = new MainWindow(EmptyBible.Instance, new LocalDataStore(profile), new DisplaySettings(), new HymnLibraryService(Path.Combine(profile, "hymns")));
            Controller.CurrentPage.ContentType = PageContentType.HymnImage;
            Controller.CurrentPage.ImageData = Png(600, 100);
            Controller.CurrentPage.ImageMimeType = "image/png";
            Other = new ProjectionPage { ContentType = PageContentType.HymnImage, ImageData = Png(100, 1200), ImageMimeType = "image/png", ImageViewMode = ImageViewMode.FitWidth };
            Controller.CurrentPlan.Pages.Add(Other);
            Controller.ShowActivated = false;
            Controller.ShowInTaskbar = false;
            Controller.Show();
            Projection = new ProjectionWindow(Controller, false);
            Set(Controller, "_projectionWindow", Projection);
            Projection.LoadSnapshot(Controller.CurrentPage.Id, 0, 0);
        }
        internal MainWindow Controller { get; }
        internal ProjectionWindow Projection { get; }
        internal ProjectionPage Other { get; }
        internal void LayoutProjection()
        {
            var root = (FrameworkElement)Projection.Content;
            for (var i = 0; i < 4; i++) { root.Measure(new Size(1920, 1080)); root.Arrange(new Rect(0, 0, 1920, 1080)); root.UpdateLayout(); }
        }
        public void Dispose()
        {
            Projection.Close(); Set(Controller, "_allowClose", true); Controller.Close();
        }
    }
}
