using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

/// <summary>A decoded image is reused while its zoom changes; only dimensions animate.</summary>
internal sealed class SmoothImagePresenter : Grid
{
    internal const int ZoomDurationMilliseconds = 120;
    private static readonly ConditionalWeakTable<byte[], PixelSize> Dimensions = new();
    internal static readonly DependencyProperty AnimatedZoomProperty = DependencyProperty.Register(
        nameof(CurrentZoom), typeof(double), typeof(SmoothImagePresenter),
        new PropertyMetadata(1d, (element, _) => ((SmoothImagePresenter)element).UpdateDimensions()));
    private readonly Image _image = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Top, SnapsToDevicePixels = true, UseLayoutRounding = true };
    private byte[]? _data;
    private ImageViewMode _mode;
    private Size _logicalSize;
    private Size _baseSize;
    private long _animationGeneration;
    private readonly Stopwatch _zoomClock = new();
    private readonly DispatcherTimer _zoomTimer;
    private double _fromZoom;

    internal SmoothImagePresenter()
    {
        FlowDirection = FlowDirection.LeftToRight;
        VerticalAlignment = VerticalAlignment.Top;
        Children.Add(_image);
        _zoomTimer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher)
            { Interval = TimeSpan.FromMilliseconds(16) };
        _zoomTimer.Tick += (_, _) => AdvanceZoom();
    }

    internal double CurrentZoom => (double)GetValue(AnimatedZoomProperty);
    internal double TargetZoom { get; private set; } = 1;
    internal bool IsAnimating { get; private set; }
    internal Image ImageElement => _image;
    internal double TargetHeight => _baseSize.Height * TargetZoom;
    internal double TargetWidth => _baseSize.Width * TargetZoom;
    internal long AnimationGeneration => _animationGeneration;

    private sealed record PixelSize(int Width, int Height);

    private static BitmapSource Bitmap(byte[] data)
    {
        using var stream = new MemoryStream(data, writable: false);
        var bitmap = new BitmapImage();
        bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad; bitmap.StreamSource = stream; bitmap.EndInit();
        bitmap.Freeze(); return bitmap;
    }

    internal static Size TargetSize(ScripturePage page)
    {
        // Read metadata for non-current pages without retaining decoded pixels
        // for an entire meeting full of large song-sheet images.
        var size = Dimensions.GetValue(page.ImageData, data =>
        {
            using var stream = new MemoryStream(data, writable: false);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var frame = decoder.Frames[0];
            return new PixelSize(frame.PixelWidth, frame.PixelHeight);
        });
        return page.ImageViewMode == ImageViewMode.FitHeight
            ? new Size(size.Width * page.LogicalSize.Height * page.ImageZoom / size.Height,
                       page.LogicalSize.Height * page.ImageZoom)
            : new Size(page.LogicalSize.Width * page.ImageZoom,
                       size.Height * page.LogicalSize.Width * page.ImageZoom / size.Width);
    }

    internal void Show(ScripturePage page, bool animate)
    {
        var sameSource = ReferenceEquals(_data, page.ImageData) && _mode == page.ImageViewMode && _logicalSize == page.LogicalSize;
        if (sameSource && Math.Abs(TargetZoom - page.ImageZoom) < 0.00001) return;
        var previous = CurrentZoom;
        var bitmap = ReferenceEquals(_data, page.ImageData) && _image.Source is BitmapSource existing ? existing : Bitmap(page.ImageData);
        _data = page.ImageData;
        _mode = page.ImageViewMode;
        _logicalSize = page.LogicalSize;
        _image.Source = bitmap;
        _baseSize = _mode == ImageViewMode.FitHeight
            ? new Size(bitmap.PixelWidth * _logicalSize.Height / bitmap.PixelHeight, _logicalSize.Height)
            : new Size(_logicalSize.Width, bitmap.PixelHeight * _logicalSize.Width / bitmap.PixelWidth);
        MinWidth = _logicalSize.Width;
        TargetZoom = page.ImageZoom;
        StopAnimation();
        if (!animate || !sameSource || Math.Abs(previous - TargetZoom) < 0.00001)
        {
            SetValue(AnimatedZoomProperty, TargetZoom);
            UpdateDimensions();
            return;
        }
        ++_animationGeneration;
        _fromZoom = previous;
        SetValue(AnimatedZoomProperty, previous);
        IsAnimating = true;
        _zoomClock.Restart();
        _zoomTimer.Start();
    }

    internal void StopAnimation()
    {
        ++_animationGeneration;
        _zoomTimer.Stop();
        _zoomClock.Stop();
        IsAnimating = false;
        SetValue(AnimatedZoomProperty, TargetZoom);
    }

    private void AdvanceZoom()
    {
        // Use elapsed time rather than replaying missed frames after a busy
        // dispatcher. A repeated key restarts from the displayed size only.
        var progress = Math.Clamp(_zoomClock.Elapsed.TotalMilliseconds / ZoomDurationMilliseconds, 0, 1);
        var eased = 1 - Math.Pow(1 - progress, 3);
        SetValue(AnimatedZoomProperty, _fromZoom + (TargetZoom - _fromZoom) * eased);
        if (progress >= 1) StopAnimation();
    }

    private void UpdateDimensions()
    {
        if (_baseSize.Width <= 0 || _baseSize.Height <= 0) return;
        _image.Width = _baseSize.Width * CurrentZoom;
        _image.Height = _baseSize.Height * CurrentZoom;
    }
}

internal static class NavigationInput
{
    internal static bool IsTextEntry(object? source) => AncestorMatches(source as DependencyObject,
        element => element is TextBoxBase or PasswordBox || element is ComboBox { IsEditable: true });

    internal static bool IsEditing(object? source) => IsTextEntry(source) || IsTextEntry(Keyboard.FocusedElement);

    internal static bool ExcludesPan(object? source) => AncestorMatches(source as DependencyObject,
        element => element is TextBoxBase or PasswordBox or ButtonBase or ScrollBar or MenuItem or ComboBox or Hyperlink);

    private static bool AncestorMatches(DependencyObject? current, Func<DependencyObject, bool> predicate)
    {
        while (current is not null)
        {
            if (predicate(current)) return true;
            current = current is FrameworkContentElement content ? content.Parent
                : current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return false;
    }
}

/// <summary>Pure gesture state: releasing either required input ends the drag.</summary>
internal sealed class PanGestureState
{
    private Point _pointer;
    private Point _offset;
    internal bool IsDragging { get; private set; }
    internal bool Begin(bool space, bool left, bool enabled, bool textEntry, Point pointer, Point offset)
    {
        if (!space || !left || !enabled || textEntry) { End(); return false; }
        _pointer = pointer; _offset = offset; IsDragging = true; return true;
    }
    internal Point? Move(bool space, bool left, Point pointer)
    {
        if (!IsDragging || !space || !left) { End(); return null; }
        return new Point(_offset.X + _pointer.X - pointer.X, _offset.Y + _pointer.Y - pointer.Y);
    }
    internal void End() => IsDragging = false;
}

/// <summary>Scoped input/capture adapter; never installs global keyboard or mouse hooks.</summary>
internal sealed class SpacePanGesture
{
    private readonly Window _window;
    private readonly FrameworkElement _surface;
    private readonly FrameworkElement _coordinates;
    private readonly Func<bool> _enabled;
    private readonly Func<Point> _begin;
    private readonly Action<Point> _move;
    private readonly PanGestureState _state = new();
    private Cursor? _previousCursor;
    private bool _cursorSaved;
    private bool _space;
    private bool _releasing;

    internal SpacePanGesture(Window window, FrameworkElement surface, FrameworkElement coordinates,
        Func<bool> enabled, Func<Point> begin, Action<Point> move)
    {
        _window = window; _surface = surface; _coordinates = coordinates;
        _enabled = enabled; _begin = begin; _move = move;
        window.PreviewKeyDown += OnKeyDown; window.PreviewKeyUp += OnKeyUp;
        window.Deactivated += OnDeactivated; window.PreviewLostKeyboardFocus += OnLostKeyboardFocus;
        window.Closed += OnClosed;
        surface.PreviewMouseLeftButtonDown += OnMouseDown;
        surface.PreviewMouseLeftButtonUp += OnMouseUp;
        surface.PreviewMouseMove += OnMouseMove;
        surface.LostMouseCapture += OnLostCapture;
        UiLanguageBindingSource.Instance.PropertyChanged += OnLanguageChanged;
    }

    internal bool IsDragging => _state.IsDragging;
    internal bool IsSpaceHeld => _space;

    internal void Cancel()
    {
        _space = false;
        EndDrag();
        RestoreCursor();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || NavigationInput.IsEditing(e.OriginalSource) || !_enabled() ||
            (!_surface.IsMouseOver && !IsDragging) || NavigationInput.ExcludesPan(Mouse.DirectlyOver)) return;
        if (!_space) { SaveCursor(); _surface.Cursor = Cursors.ScrollAll; }
        _space = true; e.Handled = true;
    }
    private void OnKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space) return;
        var used = _space || IsDragging;
        Cancel();
        if (used) e.Handled = true;
    }
    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        var held = _space || Keyboard.IsKeyDown(Key.Space);
        if (!held || !_enabled() || NavigationInput.IsTextEntry(e.OriginalSource) || NavigationInput.ExcludesPan(e.OriginalSource)) return;
        // A text field may still have keyboard focus after the pointer moves
        // to the preview. An explicit chord-click on content leaves that field;
        // typing the Space key in the field itself was never intercepted.
        if (NavigationInput.IsTextEntry(Keyboard.FocusedElement)) _window.Focus();
        _space = true;
        var origin = _begin();
        if (!_state.Begin(true, e.ChangedButton == MouseButton.Left, true, false, e.GetPosition(_coordinates), origin)) return;
        SaveCursor();
        _surface.Cursor = Cursors.ScrollAll;
        if (!_surface.CaptureMouse()) { Cancel(); return; }
        e.Handled = true;
    }
    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!IsDragging) return;
        var offset = _state.Move(_space, e.LeftButton == MouseButtonState.Pressed, e.GetPosition(_coordinates));
        if (offset is Point position) { _move(position); e.Handled = true; }
        else EndDrag();
    }
    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!IsDragging || e.ChangedButton != MouseButton.Left) return;
        EndDrag(); e.Handled = true;
    }
    private void EndDrag()
    {
        _state.End();
        if (_releasing) return;
        _releasing = true;
        try { if (_surface.IsMouseCaptured) _surface.ReleaseMouseCapture(); }
        finally { _releasing = false; }
        if (!_space) RestoreCursor();
    }
    private void SaveCursor() { if (_cursorSaved) return; _previousCursor = _surface.Cursor; _cursorSaved = true; }
    private void RestoreCursor() { if (!_cursorSaved) return; _surface.Cursor = _previousCursor; _previousCursor = null; _cursorSaved = false; }
    private void OnLostCapture(object sender, MouseEventArgs e) { if (!_releasing) Cancel(); }
    private void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => Cancel();
    private void OnDeactivated(object? sender, EventArgs e) => Cancel();
    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e) => Cancel();
    private void OnClosed(object? sender, EventArgs e)
    {
        Cancel();
        _window.PreviewKeyDown -= OnKeyDown; _window.PreviewKeyUp -= OnKeyUp;
        _window.Deactivated -= OnDeactivated; _window.PreviewLostKeyboardFocus -= OnLostKeyboardFocus;
        _window.Closed -= OnClosed;
        _surface.PreviewMouseLeftButtonDown -= OnMouseDown; _surface.PreviewMouseLeftButtonUp -= OnMouseUp;
        _surface.PreviewMouseMove -= OnMouseMove; _surface.LostMouseCapture -= OnLostCapture;
        UiLanguageBindingSource.Instance.PropertyChanged -= OnLanguageChanged;
    }
}
