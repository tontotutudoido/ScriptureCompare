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

internal static class ImageDialogViewportTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Image library fits full-resolution photos and maps into thumbnails without losing its actions", LibraryThumbnails);
        yield return ("Image crop editor fits large and non-square-DPI sources while retaining its pixel geometry", CropThumbnails);
        yield return ("Thumbnail crop confirmation uses original source pixels and cancellation preserves the source", CropPixels);
    }

    private static void LibraryThumbnails()
    {
        var directory = NewFolder();
        var library = new HymnLibraryService(Path.Combine(directory, "hymns"));
        var fixtures = Sources().Select(source => (source, entry: library.AddOrUpdate(source))).ToArray();
        foreach (var language in new[] { "zh", "ar" })
        {
            using var scope = new LanguageScope(language);
            var window = new HymnLibraryWindow(library) { ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show(); Pump(window);
                foreach (var (source, entry) in fixtures)
                {
                    var before = SHA256.HashData(source.ImageData);
                    var list = (ListBox)window.FindName("HymnList");
                    list.SelectedItem = list.Items.Cast<HymnLibraryEntry>().Single(item => item.Id == entry.Id);
                    foreach (var size in new[] { new Size(1180, 760), new Size(640, 460) })
                    {
                        window.Width = size.Width; window.Height = size.Height; Pump(window);
                        CheckDialog(window);
                        var image = (Image)window.FindName("PreviewImage");
                        var viewport = (Canvas)window.FindName("PreviewViewport");
                        CheckFitted(image, viewport, Decode(source.ImageData));
                        Check(SHA256.HashData(library.LoadPage(entry.Id).ImageData).SequenceEqual(before), "Thumbnail preview rewrote the stored image.");
                        if (source.Title == "photo" && size.Width == 640) Screenshot(window, Path.Combine(directory, language + "-library-640.png"));
                    }
                }
            }
            finally { window.Close(); }
        }
        // Exercise the actual modal selection completion with original bytes.
        var chosen = fixtures[0];
        Exception? selectionFailure = null;
        var selector = new HymnLibraryWindow(library) { ShowActivated = false, ShowInTaskbar = false };
        selector.Loaded += (_, _) => selector.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            try
            {
                var list = (ListBox)selector.FindName("HymnList");
                list.SelectedItem = list.Items.Cast<HymnLibraryEntry>().Single(item => item.Id == chosen.entry.Id);
                Invoke(selector, "AddSelected_Click", selector, new RoutedEventArgs());
            }
            catch (Exception error) { selectionFailure = error; selector.DialogResult = false; }
        }));
        Check(selector.ShowDialog() == true && selector.SelectedPage is not null && selector.SelectedPage.ImageData.SequenceEqual(chosen.source.ImageData),
            selectionFailure?.ToString() ?? "Choosing a thumbnail returned resized data instead of the original stored image.");
        Console.WriteLine("IMAGE DIALOG SCREENSHOTS: " + directory);
    }

    private static void CropThumbnails()
    {
        var directory = NewFolder();
        foreach (var language in new[] { "zh", "ar" })
        foreach (var source in Sources())
        {
            using var scope = new LanguageScope(language);
            var originalHash = SHA256.HashData(source.ImageData);
            var window = new CropImageWindow(source) { ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show(); Pump(window);
                foreach (var size in new[] { new Size(1120, 790), new Size(640, 460) })
                {
                    window.Width = size.Width; window.Height = size.Height; Pump(window);
                    CheckDialog(window);
                    var image = (Image)window.FindName("SourceImage");
                    var canvas = (Canvas)window.FindName("CropCanvas");
                    var bitmap = Decode(source.ImageData);
                    var rect = Get<Rect>(window, "_imageRect");
                    var bounds = image.TransformToAncestor((FrameworkElement)window.FindName("ImageStage")).TransformBounds(new Rect(image.RenderSize));
                    Check(rect.Width > 0 && rect.Height > 0 && Math.Abs(rect.Width / rect.Height - (double)bitmap.PixelWidth / bitmap.PixelHeight) < 0.001,
                        "Crop preview uses DPI proportions rather than source pixels.");
                    Check(Math.Abs(bounds.Left - rect.Left) < 1 && Math.Abs(bounds.Top - rect.Top) < 1 && Math.Abs(bounds.Width - rect.Width) < 1 && Math.Abs(bounds.Height - rect.Height) < 1,
                        "The thumbnail image and crop coordinates describe different rectangles.");
                    Check(rect.Left >= -1 && rect.Top >= -1 && rect.Right <= canvas.ActualWidth + 1 && rect.Bottom <= canvas.ActualHeight + 1,
                        "The crop thumbnail is not fully visible.");
                    Check(SHA256.HashData(source.ImageData).SequenceEqual(originalHash), "Viewing/resizing a crop changed the source bytes.");
                    if (source.Title == "photo" && size.Width == 640) Screenshot(window, Path.Combine(directory, language + "-crop-640.png"));
                }
            }
            finally { window.Close(); }
        }
        Console.WriteLine("IMAGE CROP SCREENSHOTS: " + directory);
    }

    private static void CropPixels()
    {
        using var scope = new LanguageScope("zh");
        var source = Source("pixel-mapping", 3600, 2400, 72, 144);
        var original = source.ImageData.ToArray();
        Exception? cropFailure = null;
        var crop = new CropImageWindow(source) { ShowActivated = false, ShowInTaskbar = false };
        crop.Loaded += (_, _) => crop.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            try
            {
                crop.Width = 640; crop.Height = 460; Pump(crop);
                Set(crop, "_normalizedCrop", new Rect(.25, .25, .5, .5));
                Invoke(crop, "RenderCrop");
                Invoke(crop, "Confirm_Click", crop, new RoutedEventArgs());
            }
            catch (Exception error) { cropFailure = error; crop.DialogResult = false; }
        }));
        Check(crop.ShowDialog() == true, cropFailure?.ToString() ?? "Thumbnail crop could not confirm.");
        var result = Decode(crop.ResultImageData);
        var bitmap = Decode(original);
        Check(result.PixelWidth == 1800 && result.PixelHeight == 1200, "Thumbnail pixels were used for the exported crop.");
        foreach (var point in new[] { new Int32Rect(0, 0, 1, 1), new Int32Rect(1799, 1199, 1, 1) })
        {
            var expected = new byte[4]; var actual = new byte[4];
            bitmap.CopyPixels(new Int32Rect(point.X + 900, point.Y + 600, 1, 1), expected, 4, 0);
            result.CopyPixels(point, actual, 4, 0);
            Check(actual.SequenceEqual(expected), "The cropped output does not match the selected original coordinates.");
        }
        var cancelled = new CropImageWindow(source) { ShowActivated = false, ShowInTaskbar = false };
        cancelled.Loaded += (_, _) => cancelled.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => Invoke(cancelled, "Cancel_Click", cancelled, new RoutedEventArgs())));
        Check(cancelled.ShowDialog() == false && cancelled.ResultImageData.Length == 0 && source.ImageData.SequenceEqual(original),
            "Cancelling or confirming a crop mutated the source page.");
    }

    private static void CheckDialog(Window window)
    {
        var root = (ScrollViewer)window.FindName("ContentScroll");
        Check(root.ScrollableWidth < 1 && root.ScrollableHeight < 1, "The entire image dialog still needs scrolling.");
        foreach (var button in Logical(root).OfType<Button>().Where(button => button.IsVisible))
        {
            var bounds = button.TransformToAncestor(window).TransformBounds(new Rect(button.RenderSize));
            Check(bounds.Width > 0 && bounds.Height > 0 && bounds.Left >= -1 && bounds.Top >= -1 && bounds.Right <= window.ActualWidth + 1 && bounds.Bottom <= window.ActualHeight + 1,
                "Image dialog action is outside the window: " + button.Content);
        }
    }
    private static void CheckFitted(Image image, Canvas viewport, BitmapSource source)
    {
        Check(viewport.ActualWidth > 0 && viewport.ActualHeight > 0 && image.ActualWidth > 0 && image.ActualHeight > 0, "The image thumbnail has no visible area.");
        var bounds = image.TransformToAncestor(viewport).TransformBounds(new Rect(image.RenderSize));
        Check(bounds.Left >= -1 && bounds.Top >= -1 && bounds.Right <= viewport.ActualWidth + 1 && bounds.Bottom <= viewport.ActualHeight + 1,
            "The thumbnail was clipped or pushed beyond its viewport.");
        Check(Math.Abs(image.Width / image.Height - (double)source.PixelWidth / source.PixelHeight) < .001, "The thumbnail changed source pixel proportions.");
    }
    private static IEnumerable<ProjectionPage> Sources()
    {
        yield return Source("photo", 3600, 2400, 72, 72);
        yield return Source("portrait", 1200, 5200, 300, 300);
        yield return Source("wide-map", 6000, 600, 72, 144);
    }
    private static ProjectionPage Source(string name, int width, int height, double dpiX, double dpiY)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++) for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            pixels[i] = (byte)(40 + (x / 200) * 7 % 160); pixels[i + 1] = (byte)(80 + (y / 200) * 9 % 150);
            pixels[i + 2] = (byte)(x < width / 2 ? 220 : 50); pixels[i + 3] = 255;
        }
        var bitmap = BitmapSource.Create(width, height, dpiX, dpiY, PixelFormats.Bgra32, null, pixels, width * 4);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream(); encoder.Save(stream);
        return new ProjectionPage { ContentType = PageContentType.HymnImage, Title = name, ImageFileName = name + ".png", ImageMimeType = "image/png", ImageData = stream.ToArray() };
    }
    private static BitmapSource Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, false); var image = new BitmapImage();
        image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = stream; image.EndInit(); image.Freeze(); return image;
    }
    private static void Pump(Window window)
    {
        for (var i = 0; i < 4; i++) { window.UpdateLayout(); Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle); }
    }
    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) foreach (var item in Logical(child)) yield return item;
    }
    private static void Screenshot(Window window, string path)
    {
        var image = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight), 96, 96, PixelFormats.Pbgra32); image.Render(window);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image)); using var stream = File.Create(path); encoder.Save(stream);
    }
    private static string NewFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "ScriptureCompare.sln")))
            { var path = Path.Combine(folder.FullName, "tests/ScriptureCompare.App.Tests/obj/image-dialog-viewports", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(path); return path; }
        throw new DirectoryNotFoundException();
    }
    private static object? Invoke(object target, string name, params object?[] args) => target.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(target, args);
    private static T Get<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target)!;
    private static void Set(object target, string name, object value) => target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(target, value);
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private sealed class LanguageScope : IDisposable
    {
        private readonly string _old = UiText.CurrentLanguage;
        public LanguageScope(string language) => UiText.SetLanguage(language);
        public void Dispose() => UiText.SetLanguage(_old);
    }
}
