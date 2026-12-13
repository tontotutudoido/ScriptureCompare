using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

public partial class MainWindow
{
    private readonly SmoothImagePresenter _previewImagePresenter = new();
    private readonly Dictionary<Guid, double> _editImageHorizontalPositions = [];
    private SpacePanGesture? _previewPan;
    private Guid? _previewNavigationPageId;
    private PageDisplayMode? _previewNavigationMode;
    private bool _previewNavigationImage;
    private byte[]? _previewNavigationImageData;

    private void InitializeImageNavigation()
    {
        _previewPan = new SpacePanGesture(this, PreviewBorder, PreviewSurface,
            () => !_isBlackout && (_currentPage.Id == _livePageId && _projectionWindow is { } live
                ? live.CurrentMode == PageDisplayMode.Scroll : EffectiveMode(_currentPage) == PageDisplayMode.Scroll),
            BeginPreviewPan, PanPreviewTo);
        PreviewScrollViewport.ScrollChanged += (_, e) =>
        {
            if (_previewNavigationImage && (e.ExtentWidthChange != 0 || e.ViewportWidthChange != 0))
                RestorePreviewHorizontalPosition();
        };
        Closed += (_, _) => _previewImagePresenter.StopAnimation();
    }

    private Point BeginPreviewPan()
    {
        if (_currentPage.Id == _livePageId && _projectionWindow is { } live) return live.BeginContentPan();
        PreviewScrollViewport.UpdateLayout();
        _editScrollPositions[_currentPage.Id] = PreviewScrollViewport.VerticalOffset;
        if (_previewNavigationImage) _editImageHorizontalPositions[_currentPage.Id] = PreviewScrollViewport.HorizontalOffset;
        return new Point(PreviewScrollViewport.HorizontalOffset, PreviewScrollViewport.VerticalOffset);
    }

    private void PanPreviewTo(Point position)
    {
        if (_currentPage.Id == _livePageId && _projectionWindow is { } live)
        {
            live.PanContentTo(position);
            return;
        }
        PreviewScrollViewport.ScrollToVerticalOffset(Math.Clamp(position.Y, 0, PreviewScrollViewport.ScrollableHeight));
        if (_previewNavigationImage)
            PreviewScrollViewport.ScrollToHorizontalOffset(Math.Clamp(position.X, 0, PreviewScrollViewport.ScrollableWidth));
        PreviewScrollViewport.UpdateLayout();
        var y = PreviewScrollViewport.VerticalOffset;
        _editScrollPositions[_currentPage.Id] = y;
        if (_previewNavigationImage) _editImageHorizontalPositions[_currentPage.Id] = PreviewScrollViewport.HorizontalOffset;
        var maximum = PreviewScrollViewport.ScrollableHeight;
        _previewScrollPercentage = maximum <= 0 ? 100 : (int)Math.Round(y / maximum * 100);
        PreviewPageIndicator.Text = UiText.F("滚动 {0}%", _previewScrollPercentage);
    }

    private void RestorePreviewHorizontalPosition()
    {
        double? saved;
        if (_currentPage.Id == _livePageId && _projectionWindow is { } live)
            saved = live.SavedImageHorizontalPosition;
        else
            saved = _editImageHorizontalPositions.TryGetValue(_currentPage.Id, out var value) ? value : null;
        var target = Math.Clamp(saved ?? PreviewScrollViewport.ScrollableWidth / 2, 0, PreviewScrollViewport.ScrollableWidth);
        if (Math.Abs(PreviewScrollViewport.HorizontalOffset - target) > 0.1)
            PreviewScrollViewport.ScrollToHorizontalOffset(target);
    }

    private void RefreshImagePageLabel(Guid pageId)
    {
        // Existing rows keep selection and avoid resolving every other page
        // while a held zoom key or drag emits repeated updates.
        foreach (var item in PagesList.Items)
            if (item is ProjectionPageRow row && row.Page.Id == pageId) { row.RefreshLanguage(); break; }
    }

    private bool PreparePreviewNavigation(ScripturePage page, PageDisplayMode mode)
    {
        var same = _previewNavigationPageId == _currentPage.Id && _previewNavigationMode == mode && _previewNavigationImage == page.IsImage &&
            (!page.IsImage || ReferenceEquals(_previewNavigationImageData, page.ImageData));
        if (!same) _previewPan?.Cancel();
        _previewNavigationPageId = _currentPage.Id;
        _previewNavigationMode = mode;
        _previewNavigationImage = page.IsImage;
        _previewNavigationImageData = page.IsImage ? page.ImageData : null;
        PreviewScrollViewport.HorizontalScrollBarVisibility = page.IsImage ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
        PreviewScrollContent.HorizontalAlignment = page.IsImage ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        PreviewScrollContent.HorizontalContentAlignment = page.IsImage ? HorizontalAlignment.Stretch : HorizontalAlignment.Center;
        return same;
    }
}
