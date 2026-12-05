using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace ScriptureCompare.App;

/// <summary>Constrain themed menu popups to their actual display, including scaled menus.</summary>
public static class MenuTheme
{
    public static readonly DependencyProperty IsThemedProperty = DependencyProperty.RegisterAttached(
        "IsThemed", typeof(bool), typeof(MenuTheme), new PropertyMetadata(false, OnThemedChanged));
    public static readonly DependencyProperty PopupMaxHeightProperty = DependencyProperty.RegisterAttached(
        "PopupMaxHeight", typeof(double), typeof(MenuTheme), new FrameworkPropertyMetadata(520d, FrameworkPropertyMetadataOptions.Inherits));
    public static readonly DependencyProperty PopupMaxWidthProperty = DependencyProperty.RegisterAttached(
        "PopupMaxWidth", typeof(double), typeof(MenuTheme), new FrameworkPropertyMetadata(460d, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetIsThemed(DependencyObject element) => (bool)element.GetValue(IsThemedProperty);
    public static void SetIsThemed(DependencyObject element, bool value) => element.SetValue(IsThemedProperty, value);
    public static double GetPopupMaxHeight(DependencyObject element) => (double)element.GetValue(PopupMaxHeightProperty);
    public static void SetPopupMaxHeight(DependencyObject element, double value) => element.SetValue(PopupMaxHeightProperty, value);
    public static double GetPopupMaxWidth(DependencyObject element) => (double)element.GetValue(PopupMaxWidthProperty);
    public static void SetPopupMaxWidth(DependencyObject element, double value) => element.SetValue(PopupMaxWidthProperty, value);

    private static void OnThemedChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not ContextMenu menu) return;
        if ((bool)e.OldValue) menu.Opened -= OnOpened;
        if ((bool)e.NewValue) menu.Opened += OnOpened;
    }

    private static void OnOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        var anchor = menu.PlacementTarget;
        var handle = anchor is null ? IntPtr.Zero : (PresentationSource.FromVisual(anchor) as HwndSource)?.Handle ?? IntPtr.Zero;
        var area = Forms.Screen.FromHandle(handle).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(anchor ?? menu);
        var matrix = menu.LayoutTransform.Value;
        var width = Math.Max(120, area.Width / dpi.DpiScaleX / Math.Max(0.1, Math.Abs(matrix.M11)) - 24);
        var height = Math.Max(80, area.Height / dpi.DpiScaleY / Math.Max(0.1, Math.Abs(matrix.M22)) - 24);
        var maximumWidth = Math.Min(460, width);
        var maximumHeight = Math.Min(620, height);
        SetPopupMaxWidth(menu, maximumWidth);
        SetPopupMaxHeight(menu, maximumHeight);
        menu.SetCurrentValue(FrameworkElement.MaxWidthProperty, maximumWidth);
        menu.SetCurrentValue(FrameworkElement.MaxHeightProperty, maximumHeight);
        menu.SetCurrentValue(FrameworkElement.MinWidthProperty, Math.Min(210, maximumWidth));
    }
}
