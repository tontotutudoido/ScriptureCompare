using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using ScriptureCompare.App;
using ScriptureCompare.Core;

internal static class ChromeVisualCorrectionTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Caption book outline fits its real content slot across window shapes without covering the title", BookOutlineFits);
        yield return ("Navigation and status notice share a continuous background while both status lines remain readable", IntegratedStatusArea);
    }

    private static void BookOutlineFits() => CheckWindows((window, folder, label) =>
    {
        var button = (Button)window.FindName("DeclarationIconButton");
        var icon = (System.Windows.Shapes.Path)window.FindName("DeclarationBookIcon");
        var glyph = icon.RenderedGeometry.GetRenderBounds(new Pen(icon.Stroke, icon.StrokeThickness));
        var bounds = icon.TransformToAncestor(button).TransformBounds(glyph);
        var insetX = button.Padding.Left + button.BorderThickness.Left;
        var insetY = button.Padding.Top + button.BorderThickness.Top;
        Check(bounds.Left >= insetX - .1 && bounds.Top >= insetY - .1 && bounds.Right <= button.ActualWidth - insetX + .1 && bounds.Bottom <= button.ActualHeight - insetY + .1,
            $"The book outline is cropped by its button content slot: {bounds} within {button.ActualWidth}x{button.ActualHeight}.");
        var title = (TextBlock)window.FindName("ShellTitleText");
        var iconWindow = Bounds(icon, window); var titleWindow = Bounds(title, window);
        Check(iconWindow.Right <= titleWindow.Left + .1, "The expanded icon covers the application title.");
        Screenshot(window, System.IO.Path.Combine(folder, label + ".png"));
    });

    private static void IntegratedStatusArea() => CheckWindows((window, _, _) =>
    {
        var navigation = (Border)window.FindName("NavigationBar");
        var status = (Border)window.FindName("MainStatusBar");
        var free = (FreeNoticeFooter)window.FindName("MainFreeNoticeFooter");
        var message = (TextBlock)window.FindName("StatusText");
        Check(navigation.Background is SolidColorBrush top && status.Background is SolidColorBrush bottom &&
              top.Color == bottom.Color && bottom.Color == Color.FromRgb(241, 244, 248), "The notice still has a differently colored strip.");
        var topBounds = Bounds(navigation, window); var bottomBounds = Bounds(status, window);
        Check(Math.Abs(topBounds.Bottom - bottomBounds.Top) < 1.5 && bottomBounds.Left <= 1 && bottomBounds.Right >= window.ActualWidth - 1,
            "A blank seam separates the status area from the navigation bar.");
        Check(!Bounds(message, window).IntersectsWith(Bounds(free, window)) && free.FontSize >= 11 && message.FontSize >= 10,
            "The integrated footer overlaps or shrinks the status messages.");
        foreach (var name in new[] { "PreviousPrimaryButton", "NextPrimaryButton", "CloseProjectionButton", "GoLiveButton" })
            Check(Bounds((FrameworkElement)window.FindName(name), window).Bottom <= bottomBounds.Top + 1,
                "The status area covers an operation: " + name);
    });

    private static void CheckWindows(Action<MainWindow, string, string> check)
    {
        var previous = UiText.CurrentLanguage;
        var folder = System.IO.Path.Combine(Root(), "tests/ScriptureCompare.App.Tests/obj/chrome-visual-correction", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            foreach (var language in new[] { "zh", "ar" })
            {
                UiText.SetLanguage(language);
                var profile = System.IO.Path.Combine(folder, language);
                var window = new MainWindow(EmptyBible.Instance, new LocalDataStore(profile), new DisplaySettings(), new HymnLibraryService(System.IO.Path.Combine(profile, "hymns")))
                    { ShowActivated = false, ShowInTaskbar = false };
                try
                {
                    window.Show();
                    foreach (var size in new[] { new Size(1200, 760), new Size(660, 900), new Size(400, 300) })
                    {
                        window.Width = size.Width; window.Height = size.Height;
                        for (var i = 0; i < 3; i++) { window.UpdateLayout(); Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle); }
                        check(window, folder, language + "-" + size.Width + "x" + size.Height);
                    }
                }
                finally { typeof(MainWindow).GetField("_allowClose", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true); window.Close(); }
            }
        }
        finally { UiText.SetLanguage(previous); }
        Console.WriteLine("CHROME VISUAL SCREENSHOTS: " + folder);
    }
    private static IEnumerable<DependencyObject> Visual(DependencyObject root)
    { yield return root; for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Visual(VisualTreeHelper.GetChild(root, i))) yield return child; }
    private static Rect Bounds(FrameworkElement element, Window window) => element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static string Root() { for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent) if (File.Exists(System.IO.Path.Combine(d.FullName, "ScriptureCompare.sln"))) return d.FullName; throw new DirectoryNotFoundException(); }
    private static void Screenshot(Window window, string path)
    { var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight), 96, 96, PixelFormats.Pbgra32); bitmap.Render(window); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var stream = File.Create(path); encoder.Save(stream); }
}
