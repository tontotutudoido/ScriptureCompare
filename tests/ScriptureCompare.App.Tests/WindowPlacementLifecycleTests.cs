using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using ScriptureCompare.App;
using ScriptureCompare.Core;

// Two real HWNDs are shown and normally closed in an explicitly isolated
// profile. App.Run/OnStartup and the user's normal stores are never invoked.
internal static class WindowPlacementLifecycleTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Real window loading and normal exit save and restore the adjusted window placement", SavesAndRestoresAcrossRealWindows);
    }

    private static void SavesAndRestoresAcrossRealWindows()
    {
        var app = EnsureApplication();
        var previousShutdownMode = app.ShutdownMode;
        var previousLanguage = UiText.CurrentLanguage;
        var profile = Path.Combine(FindRoot(), "tests", "ScriptureCompare.App.Tests", "obj", "window-placement-lifecycle", Guid.NewGuid().ToString("N"));
        var store = new LocalDataStore(profile);
        store.SaveSettings(new DisplaySettings { UiLanguage = "en" });
        var stages = new List<object>();
        MainWindow? first = null;
        MainWindow? second = null;
        try
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            UiText.SetLanguage("en");
            first = NewWindow(store, profile);
            first.Show();
            PumpIdle();
            Check(Field<bool>(first, "_trackWindowPlacement") && Field<object?>(first, "_normalWindowBounds") is not null,
                "A real loaded window missed placement initialization.");
            var handle = new WindowInteropHelper(first).Handle;
            var workArea = WorkArea(handle);
            var width = Math.Min(workArea.Width, Math.Max(400, (int)(workArea.Width * 0.58)));
            var height = Math.Min(workArea.Height, Math.Max(300, (int)(workArea.Height * 0.61)));
            var left = workArea.Left + Math.Max(0, (workArea.Width - width) / 3);
            var top = workArea.Top + Math.Max(0, (workArea.Height - height) / 4);
            Check(SetWindowPos(handle, IntPtr.Zero, left, top, width, height, 0x0004 | 0x0010), "Could not adjust the owned test window.");
            PumpIdle();
            var firstBounds = Bounds(handle);
            stages.Add(new { stage = "first-adjusted", bounds = firstBounds });
            var firstPlanId = first.CurrentPlan.Id;
            first.Close();
            PumpIdle();
            var saved = store.LoadSettings();
            Check(saved.MainWindowPlacement is not null && saved.LastPlanId == firstPlanId && saved.UiLanguage == "en",
                "Normal closing did not save window settings and the current plan identifier.");
            EqualPlacement(firstBounds, saved.MainWindowPlacement!);
            stages.Add(new { stage = "first-saved", settings = saved });

            second = NewWindow(store, profile);
            second.Show();
            PumpIdle();
            Check(Field<bool>(second, "_trackWindowPlacement"), "The second loaded window did not enable placement tracking.");
            var secondHandle = new WindowInteropHelper(second).Handle;
            var restored = Bounds(secondHandle);
            EqualBounds(firstBounds, restored, "The next window did not restore the saved position and size.");
            stages.Add(new { stage = "second-restored", bounds = restored });

            // A repeated lifecycle notification must not undo a user's later move.
            var movedLeft = Math.Min(workArea.Right - restored.Width, restored.Left + 17);
            var movedTop = Math.Min(workArea.Bottom - restored.Height, restored.Top + 11);
            Check(SetWindowPos(secondHandle, IntPtr.Zero, movedLeft, movedTop, restored.Width, restored.Height, 0x0004 | 0x0010), "Could not move the second owned window.");
            PumpIdle();
            var changed = Bounds(secondHandle);
            typeof(MainWindow).GetMethod("MainWindow_Loaded", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(second, [second, new RoutedEventArgs()]);
            PumpIdle();
            EqualBounds(changed, Bounds(secondHandle), "Repeated Loaded initialization undid the user's move.");
            var secondPlanId = second.CurrentPlan.Id;
            second.Close();
            PumpIdle();
            var savedAgain = store.LoadSettings();
            Check(savedAgain.MainWindowPlacement is not null && savedAgain.LastPlanId == secondPlanId, "The second normal exit did not save its own state.");
            EqualPlacement(changed, savedAgain.MainWindowPlacement!);
            stages.Add(new { stage = "second-saved", settings = savedAgain });
            File.WriteAllText(Path.Combine(profile, "result.json"), JsonSerializer.Serialize(new { profile, stages, appRunInvoked = false, normalStoresUsed = false }, new JsonSerializerOptions { WriteIndented = true, IncludeFields = true }));
        }
        finally
        {
            CloseOwnedWindow(first);
            CloseOwnedWindow(second);
            app.ShutdownMode = previousShutdownMode;
            UiText.SetLanguage(previousLanguage);
        }
    }

    private static MainWindow NewWindow(LocalDataStore store, string profile) =>
        new(new NamedBible(EmptyBible.Instance, "Window placement QA"), store, store.LoadSettings(), new HymnLibraryService(Path.Combine(profile, "hymns")));

    private static void CloseOwnedWindow(MainWindow? window)
    {
        if (window is not { IsVisible: true }) return;
        typeof(MainWindow).GetField("_allowClose", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true);
        window.Close();
    }

    private static void PumpIdle()
    {
        var frame = new DispatcherFrame();
        var timedOut = 0;
        using var timeout = new System.Threading.Timer(_ => { System.Threading.Interlocked.Exchange(ref timedOut, 1); frame.Continue = false; }, null, 5000, System.Threading.Timeout.Infinite);
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
        Check(System.Threading.Volatile.Read(ref timedOut) == 0, "The owned window dispatcher did not reach idle within five seconds.");
    }

    private static void EqualPlacement(NativeRect actual, WindowPlacementSettings saved) =>
        Check(Math.Abs(actual.Left - saved.Left) <= 1 && Math.Abs(actual.Top - saved.Top) <= 1 &&
              Math.Abs(actual.Width - saved.Width) <= 1 && Math.Abs(actual.Height - saved.Height) <= 1,
            "The saved placement differs from the adjusted native window bounds.");

    private static void EqualBounds(NativeRect expected, NativeRect actual, string message) =>
        Check(Math.Abs(actual.Left - expected.Left) <= 1 && Math.Abs(actual.Top - expected.Top) <= 1 &&
              Math.Abs(actual.Width - expected.Width) <= 1 && Math.Abs(actual.Height - expected.Height) <= 1, message);

    private static NativeRect Bounds(IntPtr handle)
    {
        Check(handle != IntPtr.Zero, "The owned window has no native handle.");
        Check(GetWindowRect(handle, out var bounds), "Could not read the owned window rectangle.");
        return bounds;
    }

    private static NativeRect WorkArea(IntPtr handle)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        Check(GetMonitorInfo(MonitorFromWindow(handle, 2), ref info), "Could not read the owned window's monitor work area.");
        return info.Work;
    }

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
        public NativeRect Monitor;
        public NativeRect Work;
        public int Flags;
    }
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr handle, out NativeRect rectangle);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr handle, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    private static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(value)!;
    private static Application EnsureApplication()
    {
        if (Application.Current is not null) return Application.Current;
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
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
