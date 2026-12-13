using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

public partial class ProjectionWindow
{
    private readonly SmoothImagePresenter _imagePresenter = new();
    private readonly Dictionary<Guid, double> _imageHorizontalPositions = [];
    private SpacePanGesture? _panGesture;
    private Guid? _navigationPageId;
    private PageDisplayMode? _navigationMode;
    private byte[]? _navigationImageData;

    private void InitializeImageNavigation()
    {
        _panGesture = new SpacePanGesture(this, RootGrid, ProjectionSurface,
            () => !_isBlackout && _livePages.Count > 0 && CurrentMode == PageDisplayMode.Scroll,
            BeginContentPan, PanContentTo);
        ScrollViewport.ScrollChanged += (_, e) =>
        {
            if (_livePages.Count > 0 && _livePages[_bigPageIndex].Source.ContentType == PageContentType.HymnImage &&
                (e.ExtentWidthChange != 0 || e.ViewportWidthChange != 0)) RestoreImageHorizontalPosition();
        };
        Closed += (_, _) => _imagePresenter.StopAnimation();
    }

    internal double? SavedImageHorizontalPosition => LivePageId is Guid id && _imageHorizontalPositions.TryGetValue(id, out var x) ? x : null;

    internal Point BeginContentPan()
    {
        if (_livePages.Count == 0 || CurrentMode != PageDisplayMode.Scroll) return new Point();
        ScrollViewport.UpdateLayout();
        // Read the displayed position before removing the wheel animation's
        // clock; its base value can be a future target rather than this frame.
        var position = new Point(ScrollViewport.HorizontalOffset, ScrollViewport.VerticalOffset);
        BeginAnimation(AnimatedScrollOffsetProperty, null);
        AnimatedScrollOffset = position.Y;
        ScrollViewport.ScrollToVerticalOffset(position.Y);
        _scrollPositions[_livePages[_bigPageIndex].Source.Id] = position.Y;
        if (_livePages[_bigPageIndex].Source.ContentType == PageContentType.HymnImage)
            _imageHorizontalPositions[_livePages[_bigPageIndex].Source.Id] = position.X;
        UpdatePageIndicator(_livePages[_bigPageIndex]);
        NotifyController(_livePages[_bigPageIndex]);
        return position;
    }

    internal void PanContentTo(Point position)
    {
        if (_livePages.Count == 0 || CurrentMode != PageDisplayMode.Scroll || _isBlackout) return;
        var page = _livePages[_bigPageIndex];
        BeginAnimation(AnimatedScrollOffsetProperty, null);
        var target = Math.Clamp(position.Y, 0, ScrollViewport.ScrollableHeight);
        AnimatedScrollOffset = target;
        ScrollViewport.ScrollToVerticalOffset(target);
        if (page.Source.ContentType == PageContentType.HymnImage)
            ScrollViewport.ScrollToHorizontalOffset(Math.Clamp(position.X, 0, ScrollViewport.ScrollableWidth));
        ScrollViewport.UpdateLayout();
        _scrollPositions[page.Source.Id] = ScrollViewport.VerticalOffset;
        if (page.Source.ContentType == PageContentType.HymnImage)
            _imageHorizontalPositions[page.Source.Id] = ScrollViewport.HorizontalOffset;
        UpdatePageIndicator(page);
        NotifyController(page);
    }

    private bool PrepareImageNavigation(LivePage page)
    {
        var image = page.Source.ContentType == PageContentType.HymnImage;
        var mode = EffectiveMode(page.Source);
        var same = _navigationPageId == page.Source.Id && _navigationMode == mode &&
            (!image || ReferenceEquals(_navigationImageData, page.Source.ImageData));
        if (!same) _panGesture?.Cancel();
        _navigationPageId = page.Source.Id;
        _navigationMode = mode;
        _navigationImageData = image ? page.Source.ImageData : null;
        ScrollViewport.HorizontalScrollBarVisibility = image ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
        ScrollPassageContent.HorizontalAlignment = image ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        ScrollPassageContent.HorizontalContentAlignment = image ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        return same;
    }

    private void RestoreImageHorizontalPosition()
    {
        var target = Math.Clamp(SavedImageHorizontalPosition ?? ScrollViewport.ScrollableWidth / 2, 0, ScrollViewport.ScrollableWidth);
        if (Math.Abs(ScrollViewport.HorizontalOffset - target) > 0.1) ScrollViewport.ScrollToHorizontalOffset(target);
    }
}
