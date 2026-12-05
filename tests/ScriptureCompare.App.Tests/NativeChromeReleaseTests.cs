using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ScriptureCompare.App;
using ScriptureCompare.Core;

// These checks use only HWNDs owned by this test process. They do not invoke
// production App startup, UI Automation, physical input or another window.
internal static class NativeChromeReleaseTests
{
    private const int WmNcHitTest = 0x0084;
    private const int HtClient = 1;
    private const double ResizeBorderDip = 6;

    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Owned native window preserves all eight resize hits and client caption buttons", NativeResizeHits);
        yield return ("Owned native window maximizes within its monitor work area and restores its rectangle", NativeMaximizeAndRestore);
    }

    private static void NativeResizeHits() => WithOwnedWindow("resize-hits", (window, stages) =>
    {
        var handle = new WindowInteropHelper(window).Handle;
        Check(window.WindowState == WindowState.Normal, "The resize check requires a normal owned window.");
        var initial = Bounds(handle);
        CheckResizeHits(window, handle, "normal", stages);
        CheckCaptionButtons(window, handle, stages);

        // Exercise signed LPARAM coordinates against the actual hook even on
        // a single positive-coordinate monitor. This is an owned window move,
        // not a test of a negative-coordinate monitor or a DPI transition.
        Check(SetWindowPos(handle, IntPtr.Zero, -64, -48, initial.Width, initial.Height, 0x0004 | 0x0010),
            "Could not place the owned test window at negative coordinates.");
        PumpIdle();
        var negative = Bounds(handle);
        Check(negative.Left < 0 && negative.Top < 0, "The owned window did not reach the requested negative coordinates.");
        CheckResizeHits(window, handle, "owned-window-negative-coordinates", stages);

        Check(SetWindowPos(handle, IntPtr.Zero, initial.Left, initial.Top, initial.Width, initial.Height, 0x0004 | 0x0010),
            "Could not restore the owned test window after the signed-coordinate check.");
        PumpIdle();
    });

    private static void NativeMaximizeAndRestore() => WithOwnedWindow("maximize-restore", (window, stages) =>
    {
        var handle = new WindowInteropHelper(window).Handle;
        Check(window.WindowState == WindowState.Normal, "The maximize check requires a normal owned window.");
        var initial = Bounds(handle);
        var initialMonitor = Monitor(handle);
        stages.Add(new { stage = "normal-before-maximize", bounds = initial, monitor = initialMonitor });

        window.WindowState = WindowState.Maximized;
        PumpIdle();
        var maximized = Bounds(handle);
        var maximizedMonitor = Monitor(handle);
        stages.Add(new
        {
            stage = "maximized",
            bounds = maximized,
            monitor = maximizedMonitor,
            nativeMaximized = IsZoomed(handle),
            reservedWorkArea = !SameBounds(maximizedMonitor.MonitorArea, maximizedMonitor.WorkArea, 0)
        });
        Check(window.WindowState == WindowState.Maximized && IsZoomed(handle),
            "The owned HWND did not enter the native maximized state.");
        Check(SameBounds(maximizedMonitor.WorkArea, maximized, 1),
            "The maximized native rectangle does not match its monitor work area (taskbar exclusion).");

        window.WindowState = WindowState.Normal;
        PumpIdle();
        var restored = Bounds(handle);
        stages.Add(new { stage = "normal-restored", bounds = restored, monitor = Monitor(handle) });
        Check(window.WindowState == WindowState.Normal && !IsZoomed(handle),
            "The owned HWND did not leave the native maximized state.");
        Check(SameBounds(initial, restored, 1), "Restoring the owned native window changed its original rectangle.");
    });

    private static void CheckResizeHits(MainWindow window, IntPtr handle, string stage, List<object> stages)
    {
        var bounds = Bounds(handle);
        var dpi = VisualTreeHelper.GetDpi(window);
        var borderX = (int)Math.Ceiling(ResizeBorderDip * dpi.DpiScaleX);
        var borderY = (int)Math.Ceiling(ResizeBorderDip * dpi.DpiScaleY);
        Check(borderX > 0 && borderY > 0 && bounds.Width > borderX * 2 && bounds.Height > borderY * 2,
            "The native window is too small for the six-DIP resize-band check.");
        stages.Add(new
        {
            stage,
            bounds,
            dpiScaleX = dpi.DpiScaleX,
            dpiScaleY = dpi.DpiScaleY,
            resizeBorderDip = ResizeBorderDip,
            resizeBorderPixelsX = borderX,
            resizeBorderPixelsY = borderY
        });

        var middleX = bounds.Left + bounds.Width / 2;
        var middleY = bounds.Top + bounds.Height / 2;
        // Cover both the outermost and last included physical pixel of the
        // 6-DIP band, rather than only sampling the first edge pixel.
        for (var depth = 0; depth < 2; depth++)
        {
            var dx = depth == 0 ? 0 : borderX - 1;
            var dy = depth == 0 ? 0 : borderY - 1;
            var left = bounds.Left + dx;
            var right = bounds.Right - 1 - dx;
            var top = bounds.Top + dy;
            var bottom = bounds.Bottom - 1 - dy;
            var sample = stage + (depth == 0 ? "/outer-pixel" : "/last-band-pixel");
            Hit(handle, sample, "left", left, middleY, 10, stages);
            Hit(handle, sample, "right", right, middleY, 11, stages);
            Hit(handle, sample, "top", middleX, top, 12, stages);
            Hit(handle, sample, "top-left", left, top, 13, stages);
            Hit(handle, sample, "top-right", right, top, 14, stages);
            Hit(handle, sample, "bottom", middleX, bottom, 15, stages);
            Hit(handle, sample, "bottom-left", left, bottom, 16, stages);
            Hit(handle, sample, "bottom-right", right, bottom, 17, stages);
        }
    }

    private static void CheckCaptionButtons(MainWindow window, IntPtr handle, List<object> stages)
    {
        var bounds = Bounds(handle);
        var dpi = VisualTreeHelper.GetDpi(window);
        var borderX = (int)Math.Ceiling(ResizeBorderDip * dpi.DpiScaleX);
        var borderY = (int)Math.Ceiling(ResizeBorderDip * dpi.DpiScaleY);
        foreach (var name in new[] { "MinimizeShellButton", "MaximizeShellButton", "CloseShellButton" })
        {
            var button = window.FindName(name) as FrameworkElement;
            Check(button is { IsVisible: true } && button.ActualWidth > 0 && button.ActualHeight > 0,
                "The owned window caption button is not laid out: " + name);
            var topLeft = button!.PointToScreen(new Point(0, 0));
            var bottomRight = button.PointToScreen(new Point(button.ActualWidth, button.ActualHeight));
            var center = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
            var x = (int)Math.Floor(center.X);
            var y = (int)Math.Floor(center.Y);
            stages.Add(new { stage = "caption-button", name, left = topLeft.X, top = topLeft.Y, right = bottomRight.X, bottom = bottomRight.Y, x, y });
            Check(x >= bounds.Left + borderX && x < bounds.Right - borderX &&
                  y >= bounds.Top + borderY && y < bounds.Bottom - borderY,
                "The caption button center falls in the outer resize band: " + name);
            Hit(handle, "caption-button-center", name, x, y, HtClient, stages);
            // The top band must keep resizing even above chrome content that
            // explicitly opts into client hit testing.
            Hit(handle, "caption-button-top-resize-band", name, x, bounds.Top + borderY - 1, 12, stages);
        }
    }

    private static void Hit(IntPtr handle, string stage, string name, int x, int y, int expected, List<object> stages)
    {
        Check(x >= short.MinValue && x <= short.MaxValue && y >= short.MinValue && y <= short.MaxValue,
            "WM_NCHITTEST screen coordinates exceed its signed 16-bit LPARAM range.");
        // Preserve the signed low/high 16-bit words. In particular, do not
        // pack a negative Y by adding or sign-extending it into the X word.
        var packed = unchecked((int)(((uint)(ushort)y << 16) | (ushort)x));
        var actual = SendMessage(handle, WmNcHitTest, IntPtr.Zero, new IntPtr(packed)).ToInt32();
        stages.Add(new { stage, name, x, y, packedLParam = packed, expected, actual });
        Check(actual == expected, $"Native hit {stage}/{name} at ({x},{y}) returned {actual}; expected {expected}.");
    }

    private static void WithOwnedWindow(string scenario, Action<MainWindow, List<object>> check)
    {
        var app = EnsureApplication();
        var previousShutdownMode = app.ShutdownMode;
        var previousLanguage = UiText.CurrentLanguage;
        var profile = Path.Combine(FindRoot(), "tests", "ScriptureCompare.App.Tests", "obj", "native-chrome", Guid.NewGuid().ToString("N"));
        var hymnPath = Path.Combine(profile, "hymns");
        Directory.CreateDirectory(profile);
        var stages = new List<object>();
        MainWindow? window = null;
        Exception? failure = null;
        string? cleanupFailure = null;
        try
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            UiText.SetLanguage("en");
            var store = new LocalDataStore(profile);
            var settings = new DisplaySettings { UiLanguage = "en" };
            store.SaveSettings(settings);
            window = new MainWindow(new NamedBible(EmptyBible.Instance, "Native chrome QA"), store, settings, new HymnLibraryService(hymnPath))
            {
                ShowActivated = false,
                ShowInTaskbar = false
            };
            // This check never edits a plan or confirms an exit dialog.
            SetAllowClose(window);
            window.Show();
            PumpIdle();
            Check(window.IsLoaded && window.IsVisible, "The owned native test window did not load.");
            Check(new WindowInteropHelper(window).Handle != IntPtr.Zero, "The owned test window has no HWND.");
            check(window, stages);
        }
        catch (Exception exception)
        {
            failure = exception;
        }
        finally
        {
            try
            {
                if (window is { IsVisible: true })
                {
                    SetAllowClose(window);
                    window.Close();
                    PumpIdle();
                }
            }
            catch (Exception exception)
            {
                cleanupFailure = exception.ToString();
                failure ??= exception;
            }
            finally
            {
                app.ShutdownMode = previousShutdownMode;
                UiText.SetLanguage(previousLanguage);
                File.WriteAllText(Path.Combine(profile, "result.json"), JsonSerializer.Serialize(new
                {
                    scenario,
                    profile,
                    hymnPath,
                    passed = failure is null,
                    failure = failure?.ToString(),
                    cleanupFailure,
                    appRunInvoked = false,
                    productionStartupInvoked = false,
                    normalStoresUsed = false,
                    physicalMouseOrKeyboardUsed = false,
                    mixedDpiTransitionTested = false,
                    stages
                }, new JsonSerializerOptions { WriteIndented = true, IncludeFields = true }));
            }
        }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void PumpIdle()
    {
        var frame = new DispatcherFrame();
        var timedOut = 0;
        using var timeout = new System.Threading.Timer(_ =>
        {
            System.Threading.Interlocked.Exchange(ref timedOut, 1);
            frame.Continue = false;
        }, null, 5000, System.Threading.Timeout.Infinite);
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
        Check(System.Threading.Volatile.Read(ref timedOut) == 0, "The owned window dispatcher did not reach idle within five seconds.");
    }

    private static void SetAllowClose(MainWindow window) =>
        typeof(MainWindow).GetField("_allowClose", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true);

    private static NativeRect Bounds(IntPtr handle)
    {
        Check(handle != IntPtr.Zero, "The owned test window has no native handle.");
        Check(GetWindowRect(handle, out var bounds), "Could not read the owned native window rectangle.");
        return bounds;
    }

    private static MonitorSnapshot Monitor(IntPtr handle)
    {
        var monitor = MonitorFromWindow(handle, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        Check(monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info), "Could not read the owned window's monitor work area.");
        Check(info.WorkArea.Width > 0 && info.WorkArea.Height > 0, "The selected monitor has no usable work area.");
        return new MonitorSnapshot(monitor.ToInt64(), info.MonitorArea, info.WorkArea);
    }

    private static bool SameBounds(NativeRect expected, NativeRect actual, int tolerance) =>
        Math.Abs((long)expected.Left - actual.Left) <= tolerance && Math.Abs((long)expected.Top - actual.Top) <= tolerance &&
        Math.Abs((long)expected.Right - actual.Right) <= tolerance && Math.Abs((long)expected.Bottom - actual.Bottom) <= tolerance;

    private static Application EnsureApplication()
    {
        if (Application.Current is TestApplication existing) return existing;
        Check(Application.Current is null, "Native chrome checks require the resources-only TestApplication.");
        var app = new TestApplication();
        app.InitializeComponent();
        return app;
    }

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "ScriptureCompare.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed record MonitorSnapshot(long Handle, NativeRect MonitorArea, NativeRect WorkArea);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect MonitorArea;
        public NativeRect WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW", ExactSpelling = true)]
    private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr handle, out NativeRect rectangle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr handle, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr handle);
}
