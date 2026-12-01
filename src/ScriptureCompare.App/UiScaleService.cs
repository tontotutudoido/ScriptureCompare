using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using ScriptureCompare.Core;
using FormsScreen = System.Windows.Forms.Screen;

namespace ScriptureCompare.App;

/// <summary>Applies control-interface scaling, independently of projection content.</summary>
internal static class UiScaleService
{
    private static readonly ConditionalWeakTable<FrameworkElement, ScaleTransform> AppliedScales = new();

    public static string CurrentKey { get; set; } = UiScaleOptions.Medium;

    public static double GetScale(string? key) => UiScaleOptions.GetScale(key);

    public static string Recommend(Window window)
    {
        var workArea = GetWorkArea(window);
        return UiScaleOptions.Recommend(workArea.Width, workArea.Height);
    }

    public static void Apply(FrameworkElement root, string? key) => Apply(root, GetScale(key));

    public static void Apply(FrameworkElement root, double factor)
    {
        if (!AppliedScales.TryGetValue(root, out var scale))
        {
            scale = new ScaleTransform();
            var transforms = new TransformGroup();
            if (root.LayoutTransform is { } original && !original.Value.IsIdentity)
                transforms.Children.Add(original.CloneCurrentValue());
            transforms.Children.Add(scale);
            root.LayoutTransform = transforms;
            AppliedScales.Add(root, scale);
        }

        if (Math.Abs(scale.ScaleX - factor) > 0.0001 || Math.Abs(scale.ScaleY - factor) > 0.0001)
            scale.ScaleX = scale.ScaleY = factor;
    }

    public static void FitToWorkArea(Window window, double preferredWidth, double preferredHeight,
        double desiredMinWidth, double desiredMinHeight)
    {
        var workArea = GetWorkArea(window);
        var maxWidth = Math.Max(1, workArea.Width);
        var maxHeight = Math.Max(1, workArea.Height);
        window.MinWidth = Math.Min(PositiveOr(desiredMinWidth, 1), maxWidth);
        window.MinHeight = Math.Min(PositiveOr(desiredMinHeight, 1), maxHeight);
        window.Width = Math.Clamp(PositiveOr(preferredWidth, maxWidth), window.MinWidth, maxWidth);
        window.Height = Math.Clamp(PositiveOr(preferredHeight, maxHeight), window.MinHeight, maxHeight);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        // Screen origins cannot safely be divided by one monitor's DPI on a
        // mixed-DPI desktop. Position in native screen coordinates after WPF
        // has measured the actual window instead.
        window.Loaded += (_, _) => CenterInWorkArea(window);
    }

    public static Rect GetWorkArea(Window window)
    {
        var screen = GetTargetScreen(window);
        if (screen == null)
            return SystemParameters.WorkArea;

        // WPF lays out in device-independent units; Screen reports physical
        // working-area pixels. The WPF DPI of this window provides the conversion.
        var dpi = VisualTreeHelper.GetDpi(window.Owner is { IsVisible: true } owner ? owner : window);
        var width = screen.WorkingArea.Width / PositiveOr(dpi.DpiScaleX, 1);
        var height = screen.WorkingArea.Height / PositiveOr(dpi.DpiScaleY, 1);
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
            return SystemParameters.WorkArea;
        return new Rect(0, 0, width, height);
    }

    private static FormsScreen? GetTargetScreen(Window window)
    {
        var ownerHandle = window.Owner is { IsVisible: true } owner
            ? new WindowInteropHelper(owner).Handle : IntPtr.Zero;
        var handle = ownerHandle != IntPtr.Zero ? ownerHandle : new WindowInteropHelper(window).Handle;
        return handle != IntPtr.Zero ? FormsScreen.FromHandle(handle) : FormsScreen.PrimaryScreen;
    }

    private static double PositiveOr(double value, double fallback) =>
        double.IsFinite(value) && value > 0 ? value : fallback;

    private static void CenterInWorkArea(Window window)
    {
        var screen = GetTargetScreen(window);
        var handle = new WindowInteropHelper(window).Handle;
        if (screen == null || handle == IntPtr.Zero || !GetWindowRect(handle, out var rect))
            return;

        var area = screen.WorkingArea;
        var width = Math.Max(1, rect.Right - rect.Left);
        var height = Math.Max(1, rect.Bottom - rect.Top);
        var x = area.Left + Math.Max(0, (area.Width - width) / 2);
        var y = area.Top + Math.Max(0, (area.Height - height) / 2);
        _ = SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr handle, IntPtr insertAfter, int x, int y,
        int width, int height, uint flags);
}

/// <summary>Converts the visible viewport to the unscaled layout size.</summary>
public sealed class ViewportToLayoutConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not double dimension || !double.IsFinite(dimension))
            return 0d;
        var margin = double.TryParse(parameter?.ToString(), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var parsed) ? parsed : 0d;
        return Math.Max(0, dimension / UiScaleService.GetScale(UiScaleService.CurrentKey) - margin);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
