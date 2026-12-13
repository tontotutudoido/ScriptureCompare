using System;
using System.Windows;
using System.Windows.Controls;

namespace ScriptureCompare.App;

/// <summary>Scales a dialog's controls together as either window dimension changes.</summary>
internal sealed class DialogResizeScaling
{
    private const double MinimumScale = 0.32;
    private readonly ScrollViewer _viewport;
    private readonly FrameworkElement _content;
    private readonly double _initialScale;
    private double _referenceWidth;
    private double _referenceHeight;
    private bool _updating;
    private bool _keepDefaultScale;

    internal bool KeepDefaultScale
    {
        get => _keepDefaultScale;
        set { if (_keepDefaultScale == value) return; _keepDefaultScale = value; Update(); }
    }

    private DialogResizeScaling(Window window, ScrollViewer viewport, FrameworkElement content, double initialScale)
    {
        _viewport = viewport;
        _content = content;
        _initialScale = initialScale;
        window.Loaded += OnLoaded;
        viewport.SizeChanged += OnSizeChanged;
        viewport.ScrollChanged += OnScrollChanged;
    }

    public static void Attach(Window window, ScrollViewer viewport, FrameworkElement content, double initialScale)
        => _ = new DialogResizeScaling(window, viewport, content, initialScale);

    public static DialogResizeScaling FitAndAttach(Window window, ScrollViewer viewport, FrameworkElement content,
        double preferredWidth, double preferredHeight)
    {
        UiScaleService.FitToWorkArea(window, preferredWidth, preferredHeight, 500, 320);
        // When the available screen is smaller than the design size, scale the
        // controls along with the window instead of opening a clipped dialog.
        var initialScale = Math.Min(1, Math.Min(window.Width / preferredWidth, window.Height / preferredHeight));
        return new DialogResizeScaling(window, viewport, content, Math.Max(MinimumScale, initialScale));
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _referenceWidth = _viewport.ActualWidth;
        _referenceHeight = _viewport.ActualHeight;
        Update();
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => Update();

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, _viewport) &&
            (e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0))
            Update();
    }

    private void Update()
    {
        if (_updating || _viewport.ActualWidth <= 0 || _viewport.ActualHeight <= 0)
            return;
        // A templated window can raise Loaded before its content presenter has
        // allocated the viewport. Initialize on the first real layout as well.
        if (_referenceWidth <= 0 || _referenceHeight <= 0)
        {
            _referenceWidth = _viewport.ActualWidth;
            _referenceHeight = _viewport.ActualHeight;
        }
        _updating = true;
        try
        {
            // Use the stable outer viewport size, not its scrollbar-dependent
            // inner size, to avoid a scale/scrollbar feedback loop.
            var ratio = Math.Sqrt((_viewport.ActualWidth / _referenceWidth) *
                                  (_viewport.ActualHeight / _referenceHeight));
            var margin = _content.Margin;
            // The window can be made much narrower or shorter independently.
            // A geometric-mean scale alone can then leave part of the dialog
            // outside the window, so also fit its minimum layout in both axes.
            // Reserve a small amount for layout rounding at fractional DPI.
            // If scrollbars are already present, first fit the smaller inner
            // viewport. Once they disappear, ScrollChanged grows this area.
            var viewportWidth = _viewport.ViewportWidth > 0 ? _viewport.ViewportWidth : _viewport.ActualWidth;
            var viewportHeight = _viewport.ViewportHeight > 0 ? _viewport.ViewportHeight : _viewport.ActualHeight;
            var availableWidth = Math.Max(0, viewportWidth - margin.Left - margin.Right - 1);
            var availableHeight = Math.Max(0, viewportHeight - margin.Top - margin.Bottom - 1);
            var maxFit = Math.Min(
                availableWidth / _content.MinWidth,
                availableHeight / _content.MinHeight);
            var desiredScale = KeepDefaultScale ? 1d : Math.Clamp(_initialScale * ratio, MinimumScale, 2.5);
            var scale = Math.Min(desiredScale, maxFit);
            scale = Math.Max(0.01, scale);
            UiScaleService.Apply(_content, scale);

            // A FrameworkElement's own margin sits outside its LayoutTransform.
            SetDimension(FrameworkElement.WidthProperty, availableWidth / scale);
            SetDimension(FrameworkElement.HeightProperty, availableHeight / scale);
        }
        finally { _updating = false; }
    }

    private void SetDimension(DependencyProperty property, double value)
    {
        if (_content.GetValue(property) is not double previous || !double.IsFinite(previous) || Math.Abs(previous - value) > 0.01)
            _content.SetValue(property, value);
    }
}
