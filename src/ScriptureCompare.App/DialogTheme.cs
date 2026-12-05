using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace ScriptureCompare.App;

/// <summary>Shares the main window's chrome without changing a dialog's content or actions.</summary>
public static class DialogTheme
{
    private static readonly DependencyProperty AppliedProperty = DependencyProperty.RegisterAttached(
        "Applied", typeof(bool), typeof(DialogTheme), new PropertyMetadata(false));

    public static void Apply(Window window)
    {
        if ((bool)window.GetValue(AppliedProperty)) return;
        window.SetValue(AppliedProperty, true);
        window.SetResourceReference(FrameworkElement.StyleProperty, "DialogWindowStyle");
        window.CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand,
            (_, e) => { SystemCommands.CloseWindow(window); e.Handled = true; }, (_, e) => e.CanExecute = true));
        _ = new ChromeState(window);
        window.Loaded += (_, _) =>
        {
            if (window.Template.FindName("DialogCloseButton", window) is Button close)
            {
                close.ToolTip = UiText.T("关闭");
                AutomationProperties.SetName(close, UiText.T("关闭"));
            }
        };
    }

    private sealed class ChromeState
    {
        private readonly Window _window;
        private readonly WindowChrome _chrome;
        private HwndSource? _source;

        public ChromeState(Window window)
        {
            _window = window;
            _chrome = new WindowChrome { GlassFrameThickness = new Thickness(0), UseAeroCaptionButtons = false,
                NonClientFrameEdges = NonClientFrameEdges.None };
            Refresh();
            WindowChrome.SetWindowChrome(window, _chrome);
            window.SourceInitialized += OnSourceInitialized;
            window.StateChanged += OnStateChanged;
            window.Closed += OnClosed;
        }

        private void Refresh()
        {
            var border = _window.WindowState == WindowState.Normal &&
                _window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip ? 6d : 0;
            _chrome.ResizeBorderThickness = new Thickness(border);
            _chrome.CaptionHeight = 38 - border;
            _chrome.CornerRadius = new CornerRadius(_window.WindowState == WindowState.Maximized ? 0 : 6);
        }

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            _source = HwndSource.FromHwnd(new WindowInteropHelper(_window).Handle);
            _source?.AddHook(WindowMessage);
        }
        private void OnStateChanged(object? sender, EventArgs e) => Refresh();
        private void OnClosed(object? sender, EventArgs e)
        {
            if (_source is { IsDisposed: false }) _source.RemoveHook(WindowMessage);
            _window.SourceInitialized -= OnSourceInitialized;
            _window.StateChanged -= OnStateChanged;
            _window.Closed -= OnClosed;
        }

        private IntPtr WindowMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == 0x0084 && _window.WindowState == WindowState.Normal &&
                _window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip && GetWindowRect(handle, out var bounds))
            {
                var packed = lParam.ToInt64();
                var dpi = VisualTreeHelper.GetDpi(_window);
                var hit = MainWindow.CalculateShellResizeHitTest(unchecked((short)(packed & 0xffff)),
                    unchecked((short)((packed >> 16) & 0xffff)), bounds.Left, bounds.Top, bounds.Right, bounds.Bottom,
                    dpi.DpiScaleX, dpi.DpiScaleY);
                if (hit != 0) { handled = true; return new IntPtr(hit); }
            }
            else if (message == 0x0024 && lParam != IntPtr.Zero)
            {
                var monitor = MonitorFromWindow(handle, 2);
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
                {
                    var limits = Marshal.PtrToStructure<MinMaxInfo>(lParam);
                    limits.MaximumPosition.X = info.WorkArea.Left - info.MonitorArea.Left;
                    limits.MaximumPosition.Y = info.WorkArea.Top - info.MonitorArea.Top;
                    limits.MaximumSize.X = info.WorkArea.Right - info.WorkArea.Left;
                    limits.MaximumSize.Y = info.WorkArea.Bottom - info.WorkArea.Top;
                    Marshal.StructureToPtr(limits, lParam, false);
                }
                // WPF still applies tracking limits and caches native maximize bounds.
            }
            return IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MinMaxInfo
    { public Point Reserved, MaximumSize, MaximumPosition, MinimumTrackSize, MaximumTrackSize; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo
    { public int Size; public Rect MonitorArea, WorkArea; public uint Flags; }
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr handle, out Rect bounds);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr handle, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo information);
}
