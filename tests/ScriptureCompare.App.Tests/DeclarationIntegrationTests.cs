using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ScriptureCompare.App;
using ScriptureCompare.Core;

internal static class DeclarationIntegrationTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Main first declaration appears once and the caption icon reopens without changing acknowledgement or content", MainNoticeLifecycle);
        yield return ("Main free footer remains readable at minimum size and outside the operator controls in LTR and RTL", MainFooter);
        yield return ("Owned caption icon is client content while title text retains native drag and double-click maximize behavior", CaptionBehavior);
        yield return ("Application profile defaults isolate acceptance builds while explicit and regular profiles keep their intended scope", ApplicationProfileDefaults);
    }

    private static void MainNoticeLifecycle()
    {
        using var fixture = new Fixture();
        var window = fixture.Window;
        var originalPlan = window.CurrentPlan.Id;
        var originalPage = window.CurrentPage.Id;
        var updated = window.CurrentPlan.UpdatedAt;
        var observations = 0;
        void CompleteModal(bool acknowledge)
        {
            Exception? failure = null;
            var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(20) };
            var deadline = DateTime.UtcNow.AddSeconds(5);
            timer.Tick += (_, _) =>
            {
                try
                {
                    var notice = Application.Current.Windows.OfType<DeclarationWindow>().SingleOrDefault(n => n.Owner == window && n.IsVisible);
                    if (notice is null)
                    {
                        if (DateTime.UtcNow > deadline) throw new TimeoutException("The main declaration entry did not open its modal window.");
                        return;
                    }
                    timer.Stop(); observations++;
                    Check(new WindowInteropHelper(notice).Handle != IntPtr.Zero, "The declaration entry has no native window.");
                    if (acknowledge) ((Button)notice.FindName("AcknowledgeButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    else notice.Close();
                }
                catch (Exception error) { failure = error; timer.Stop(); foreach (var n in Application.Current.Windows.OfType<DeclarationWindow>().ToArray()) n.Close(); }
            };
            timer.Start();
            try
            {
                if (acknowledge) window.ShowInitialDeclarationIfNeeded();
                else ((Button)window.FindName("DeclarationIconButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            finally { timer.Stop(); }
            Check(failure is null, failure?.ToString() ?? "Declaration entry failed.");
        }
        Check(!fixture.Store.LoadSettings().HasAcknowledgedDeclaration, "The isolated first-run fixture was pre-confirmed.");
        CompleteModal(true);
        Check(observations == 1 && fixture.Store.LoadSettings().HasAcknowledgedDeclaration, "Main confirmation did not persist.");
        window.ShowInitialDeclarationIfNeeded();
        Check(observations == 1 && !Application.Current.Windows.OfType<DeclarationWindow>().Any(n => n.IsVisible), "An acknowledged startup opened another notice.");
        CompleteModal(false);
        Check(observations == 2 && fixture.Store.LoadSettings().HasAcknowledgedDeclaration, "Reopening and closing the caption notice reset acknowledgement.");
        Check(window.CurrentPlan.Id == originalPlan && window.CurrentPage.Id == originalPage && window.CurrentPlan.UpdatedAt == updated,
            "Viewing the notice changed the prepared meeting.");
    }

    private static void MainFooter()
    {
        using var fixture = new Fixture();
        var window = fixture.Window;
        var previous = UiText.CurrentLanguage;
        try
        {
            foreach (var language in new[] { "zh", "ar" })
            foreach (var size in new[] { new Size(1200, 760), new Size(400, 300) })
            {
                UiText.SetLanguage(language); UiText.ApplyDirection(window);
                window.Width = size.Width; window.Height = size.Height; Pump(window);
                var footer = (FreeNoticeFooter)window.FindName("MainFreeNoticeFooter");
                var bounds = Bounds(footer, window);
                var scale = footer.TransformToAncestor(window).Transform(new Point(1, 0)) - footer.TransformToAncestor(window).Transform(new Point());
                Check(footer.Text == FreeNoticeFooter.NoticeText && footer.FontSize * scale.Length >= 10.5 && bounds.Left >= 12 && bounds.Left <= 16 && bounds.Bottom <= window.ActualHeight - 3,
                    "The main free notice was scaled, mirrored or clipped.");
                foreach (var name in new[] { "GoLiveButton", "CloseProjectionButton", "PreviousPrimaryButton", "NextPrimaryButton" })
                    Check(!Bounds((FrameworkElement)window.FindName(name), window).IntersectsWith(bounds), "The main footer overlaps " + name);
            }
        }
        finally { UiText.SetLanguage(previous); }
    }

    private static void CaptionBehavior()
    {
        using var fixture = new Fixture();
        var window = fixture.Window;
        var handle = new WindowInteropHelper(window).Handle;
        var icon = (Button)window.FindName("DeclarationIconButton");
        var title = (TextBlock)window.FindName("ShellTitleText");
        IntPtr Position(FrameworkElement element)
        {
            var p = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
            return new IntPtr(unchecked((int)(((uint)(ushort)(int)p.Y << 16) | (ushort)(int)p.X)));
        }
        Check(SendMessage(handle, 0x0084, IntPtr.Zero, Position(icon)).ToInt32() == 1, "The declaration icon is still a non-client system-menu target.");
        Check(SendMessage(handle, 0x0084, IntPtr.Zero, Position(title)).ToInt32() == 2, "The title no longer maps to the native draggable caption.");
        var before = window.RestoreBounds;
        SendMessage(handle, 0x00A3, new IntPtr(2), Position(title)); Pump(window);
        Check(window.WindowState == WindowState.Maximized, "Native title double-click no longer maximizes.");
        SendMessage(handle, 0x00A3, new IntPtr(2), Position(title)); Pump(window);
        Check(window.WindowState == WindowState.Normal && window.RestoreBounds == before, "Native title double-click failed to restore its original bounds.");
        Check(!Application.Current.Windows.OfType<DeclarationWindow>().Any(n => n.IsVisible), "Double-clicking title text opened the declaration.");
    }

    private static void ApplicationProfileDefaults()
    {
        var empty = StartupOptions.ForApplication([]);
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), StartupOptions.AcceptanceProfileName);
        Check(StartupOptions.IsAcceptanceBuild ? empty.ProfileDirectory == expected : empty.ProfileDirectory is null,
            "The application chose the wrong default profile for its build channel.");
        var explicitPath = Path.GetFullPath(Path.Combine(Root(), "tests/ScriptureCompare.App.Tests/obj/declaration-profile", Guid.NewGuid().ToString("N")));
        Check(StartupOptions.ForApplication(["--profile-directory", explicitPath]).ProfileDirectory == explicitPath && !Directory.Exists(explicitPath),
            "The acceptance default replaced an explicit independent profile or wrote data while parsing.");
    }

    private sealed class Fixture : IDisposable
    {
        internal LocalDataStore Store { get; }
        internal MainWindow Window { get; }
        internal Fixture()
        {
            var path = Path.Combine(Root(), "tests/ScriptureCompare.App.Tests/obj/declaration-integration", Guid.NewGuid().ToString("N"));
            Store = new LocalDataStore(path);
            Window = new MainWindow(EmptyBible.Instance, Store, new DisplaySettings(), new HymnLibraryService(Path.Combine(path, "hymns")))
                { Width = 1200, Height = 760, ShowActivated = false, ShowInTaskbar = false };
            Window.Show(); Pump(Window);
        }
        public void Dispose() { typeof(MainWindow).GetField("_allowClose", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Window, true); Window.Close(); }
    }
    private static void Pump(Window window) { for (var i = 0; i < 3; i++) { window.UpdateLayout(); Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle); } }
    private static Rect Bounds(FrameworkElement element, Window window) => element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static string Root() { for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent) if (File.Exists(Path.Combine(d.FullName, "ScriptureCompare.sln"))) return d.FullName; throw new DirectoryNotFoundException(); }
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);
}
