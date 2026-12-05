using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace ScriptureCompare.App;

public partial class MainWindow
{
    private const double ShellTitleBarHeight = 38;
    private const double ShellResizeBorder = 6;
    private const double ShellCornerRadius = 6;
    private WindowChrome? _shellChrome;
    private HwndSource? _shellChromeSource;
    private double _shellChromeScale = 0.95;

    private void InitializeShellChrome()
    {
        if (_shellChrome is not null) return;

        _shellChrome = new WindowChrome
        {
            GlassFrameThickness = new Thickness(0),
            UseAeroCaptionButtons = false,
            NonClientFrameEdges = NonClientFrameEdges.None
        };
        StateChanged += ShellChrome_StateChanged;
        DpiChanged += ShellChrome_DpiChanged;
        Closed += ShellChrome_Closed;
        UpdateShellChromeMetrics(_effectiveUiScale);
        WindowChrome.SetWindowChrome(this, _shellChrome);
        // Register after WindowChrome has registered its source-initialization
        // handler. Our native hook must be added last so its outer resize band
        // is checked before WindowChrome's interactive-content opt-out.
        SourceInitialized += ShellChrome_SourceInitialized;
    }

    private void UpdateShellChromeMetrics(double scale)
    {
        if (!double.IsFinite(scale) || scale <= 0) return;
        _shellChromeScale = scale;
        if (_shellChrome is null) return;

        var maximized = WindowState == WindowState.Maximized;
        var resizeBorder = maximized ? 0 : ShellResizeBorder;
        _shellChrome.ResizeBorderThickness = new Thickness(resizeBorder);
        // WindowChrome measures its caption below the top resize strip. Keep
        // the bottom of the draggable area aligned with the scaled blue bar.
        _shellChrome.CaptionHeight = Math.Max(0, ShellTitleBarHeight * scale - resizeBorder);
        // With no glass frame, WPF creates and owns the native rounded region
        // on Windows 10 as well as Windows 11. It updates it on native resize
        // and restore, and gives a maximized window a rectangular work region.
        _shellChrome.CornerRadius = new CornerRadius(maximized ? 0 : ShellCornerRadius);
    }

    private void ShellChrome_SourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        _shellChromeSource = HwndSource.FromHwnd(handle);
        _shellChromeSource?.AddHook(ShellChrome_WindowMessage);
    }

    private void ShellChrome_StateChanged(object? sender, EventArgs e) =>
        UpdateShellChromeMetrics(_shellChromeScale);

    private void ShellChrome_DpiChanged(object sender, DpiChangedEventArgs e)
    {
        if (_shellChrome is null) return;
        // Reapply the same description so the native region also refreshes
        // when monitor DPI changes without a change in the pixel dimensions.
        _shellChrome = (WindowChrome)_shellChrome.CloneCurrentValue();
        WindowChrome.SetWindowChrome(this, _shellChrome);
    }

    private void ShellChrome_Closed(object? sender, EventArgs e)
    {
        if (_shellChromeSource is { IsDisposed: false })
            _shellChromeSource.RemoveHook(ShellChrome_WindowMessage);
        _shellChromeSource = null;
        SourceInitialized -= ShellChrome_SourceInitialized;
        StateChanged -= ShellChrome_StateChanged;
        DpiChanged -= ShellChrome_DpiChanged;
        Closed -= ShellChrome_Closed;
    }

    private IntPtr ShellChrome_WindowMessage(
        IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmGetMinMaxInfo = 0x0024;
        const int WmNcHitTest = 0x0084;
        const uint MonitorDefaultToNearest = 2;
        if (message == WmNcHitTest)
        {
            if (WindowState == WindowState.Normal &&
                ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip &&
                GetWindowRect(handle, out var bounds))
            {
                // WM_NCHITTEST packs signed screen coordinates in two 16-bit
                // values. Unsigned LOWORD/HIWORD would break monitors to the
                // left of or above the primary monitor.
                var packed = lParam.ToInt64();
                var screenX = unchecked((short)(packed & 0xffff));
                var screenY = unchecked((short)((packed >> 16) & 0xffff));
                var dpi = VisualTreeHelper.GetDpi(this);
                var hit = CalculateShellResizeHitTest(screenX, screenY,
                    bounds.Left, bounds.Top, bounds.Right, bounds.Bottom,
                    dpi.DpiScaleX, dpi.DpiScaleY);
                if (hit != 0)
                {
                    handled = true;
                    return new IntPtr(hit);
                }
            }
            // Only the outside resize strip has priority. Caption buttons and
            // toolbar controls inside it retain WindowChrome's client hits.
            return IntPtr.Zero;
        }
        if (message != WmGetMinMaxInfo || lParam == IntPtr.Zero) return IntPtr.Zero;

        var monitor = ShellMonitorFromWindow(handle, MonitorDefaultToNearest);
        var information = new ShellMonitorInfo { Size = Marshal.SizeOf<ShellMonitorInfo>() };
        if (monitor == IntPtr.Zero || !ShellGetMonitorInfo(monitor, ref information)) return IntPtr.Zero;

        var work = information.WorkArea;
        if (work.Right <= work.Left || work.Bottom <= work.Top) return IntPtr.Zero;
        var limits = Marshal.PtrToStructure<ShellMinMaxInfo>(lParam);
        // Native maximum coordinates are relative to the selected monitor.
        // WorkArea includes a taskbar on any edge, including negative desktop
        // coordinates. Do not use the primary screen's work area here.
        limits.MaximumPosition.X = work.Left - information.MonitorArea.Left;
        limits.MaximumPosition.Y = work.Top - information.MonitorArea.Top;
        limits.MaximumSize.X = work.Right - work.Left;
        limits.MaximumSize.Y = work.Bottom - work.Top;
        Marshal.StructureToPtr(limits, lParam, false);

        // Continue to WPF: it caches these native bounds for layout and applies
        // the existing MinWidth/MinHeight/MaxWidth/MaxHeight tracking limits.
        // Handling this message here would bypass that bookkeeping.
        return IntPtr.Zero;
    }

    // Returns Win32 HTLEFT=10, HTRIGHT=11, HTTOP=12, HTTOPLEFT=13,
    // HTTOPRIGHT=14, HTBOTTOM=15, HTBOTTOMLEFT=16, HTBOTTOMRIGHT=17;
    // zero means no resize override. Right and bottom bounds are exclusive.
    internal static int CalculateShellResizeHitTest(
        int screenX, int screenY, int left, int top, int right, int bottom,
        double dpiScaleX, double dpiScaleY)
    {
        if (right <= left || bottom <= top ||
            !double.IsFinite(dpiScaleX) || !double.IsFinite(dpiScaleY) ||
            dpiScaleX <= 0 || dpiScaleY <= 0 ||
            screenX < left || screenX >= right || screenY < top || screenY >= bottom)
            return 0;

        // Use physical pixels from the window's current DPI, independently of
        // the application content scale. Round outwards to keep every edge
        // draggable at fractional DPI and avoid arithmetic overflow in bounds.
        var borderX = Math.Min(((long)right - left) / 2d, Math.Ceiling(ShellResizeBorder * dpiScaleX));
        var borderY = Math.Min(((long)bottom - top) / 2d, Math.Ceiling(ShellResizeBorder * dpiScaleY));
        var onLeft = (long)screenX - left < borderX;
        var onRight = (long)right - screenX <= borderX;
        var onTop = (long)screenY - top < borderY;
        var onBottom = (long)bottom - screenY <= borderY;
        if (onTop) return onLeft ? 13 : onRight ? 14 : 12;
        if (onBottom) return onLeft ? 16 : onRight ? 17 : 15;
        return onLeft ? 10 : onRight ? 11 : 0;
    }

    private void ShellMinimize_Click(object sender, RoutedEventArgs e) =>
        SystemCommands.MinimizeWindow(this);

    private void ShellMaximize_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void ShellClose_Click(object sender, RoutedEventArgs e) =>
        SystemCommands.CloseWindow(this);

    [StructLayout(LayoutKind.Sequential)]
    private struct ShellPoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShellRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShellMinMaxInfo
    {
        public ShellPoint Reserved;
        public ShellPoint MaximumSize;
        public ShellPoint MaximumPosition;
        public ShellPoint MinimumTrackSize;
        public ShellPoint MaximumTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShellMonitorInfo
    {
        public int Size;
        public ShellRect MonitorArea;
        public ShellRect WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll", EntryPoint = "MonitorFromWindow")]
    private static extern IntPtr ShellMonitorFromWindow(IntPtr handle, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellGetMonitorInfo(IntPtr monitor, ref ShellMonitorInfo information);
}
