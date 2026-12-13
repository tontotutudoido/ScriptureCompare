using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ScriptureCompare.Core;
using Forms = System.Windows.Forms;

namespace ScriptureCompare.App;

public partial class ProjectionWindow : Window
{
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private readonly MainWindow _controller;
    private readonly bool _singleScreen;
    private readonly List<LivePage> _livePages = [];
    private readonly Dictionary<Guid, int> _smallPagePositions = [];
    private readonly Dictionary<Guid, double> _scrollPositions = [];
    private int _bigPageIndex;
    private Guid? _selectedPassageId;
    private bool _isBlackout;
    private Size _logicalSize = new(1920, ScriptureLayoutEngine.LogicalHeight);
    private string _textColor = "#FFFFFF";
    private string _backgroundColor = "#000000";
    private int _wheelDeltaRemainder;

    public static readonly DependencyProperty AnimatedScrollOffsetProperty = DependencyProperty.Register(
        nameof(AnimatedScrollOffset),
        typeof(double),
        typeof(ProjectionWindow),
        new PropertyMetadata(0d, AnimatedScrollOffsetChanged));

    private double AnimatedScrollOffset
    {
        get => (double)GetValue(AnimatedScrollOffsetProperty);
        set => SetValue(AnimatedScrollOffsetProperty, value);
    }

    public ProjectionWindow(MainWindow controller, bool singleScreen)
    {
        InitializeComponent();
        _controller = controller;
        _singleScreen = singleScreen;
        InitializeImageNavigation();
        RefreshInterfaceLanguage();
        if (!singleScreen)
        {
            Owner = controller;
        }

        ShowActivated = singleScreen;
        ReturnButton.Visibility = singleScreen ? Visibility.Visible : Visibility.Collapsed;
        BlackoutHint.Visibility = singleScreen ? Visibility.Visible : Visibility.Collapsed;
        if (!singleScreen)
        {
            Cursor = Cursors.None;
        }
        else
        {
            Cursor = Cursors.Arrow;
        }
    }

    public bool IsSingleScreen => _singleScreen;

    public bool IsBlackout => _isBlackout;

    public Guid? LivePageId => _livePages.Count == 0 ? null : _livePages[_bigPageIndex].Source.Id;

    public PageDisplayMode CurrentMode => _livePages.Count == 0
        ? PageDisplayMode.Paginated
        : EffectiveMode(_livePages[_bigPageIndex].Source);

    internal void RefreshInterfaceLanguage()
    {
        _panGesture?.Cancel();
        UiText.ApplyDirection(this);
        // Refresh operator labels without rebuilding or mirroring the live
        // content, moving its scroll position, or notifying the controller.
        RootGrid.FlowDirection = FlowDirection.LeftToRight;
        ProjectionSurface.FlowDirection = FlowDirection.LeftToRight;
        Title = UiText.T("圣经投影");
        ReturnButton.Content = UiText.T("返回控制台");
        BlackoutHint.Text = UiText.T("已黑屏 · 右键可恢复");
        UiText.ApplyDirection(ReturnButton);
        UiText.ApplyDirection(BlackoutHint);
        UiText.ApplyDirection(PageIndicator);
        if (_bigPageIndex >= 0 && _bigPageIndex < _livePages.Count)
            UpdatePageIndicator(_livePages[_bigPageIndex]);
    }

    public void ShowOnTargetScreen()
    {
        var screens = Forms.Screen.AllScreens;
        var target = _singleScreen
            ? Forms.Screen.FromHandle(new WindowInteropHelper(_controller).Handle)
            : screens.FirstOrDefault(screen => !screen.Primary) ?? Forms.Screen.PrimaryScreen!;

        Show();
        var handle = new WindowInteropHelper(this).Handle;
        var bounds = target.Bounds;
        SetWindowPos(handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, SwpNoActivate | SwpShowWindow);
        _logicalSize = ScriptureLayoutEngine.LogicalSizeForPixels(bounds.Width, bounds.Height);
        ProjectionSurface.Width = _logicalSize.Width;
        ProjectionSurface.Height = _logicalSize.Height;
        RebuildLayouts();
        if (_singleScreen)
        {
            Activate();
            Focus();
        }
    }

    public void LoadSnapshot(Guid selectedPageId, int initialSmallPage, double initialScrollOffset)
    {
        _textColor = _controller.Settings.TextColor;
        _backgroundColor = _controller.Settings.BackgroundColor;
        ReplaceLivePages(_controller.CurrentPlan.Pages.Select(page => page.Clone()));
        var selectedIndex = _livePages.FindIndex(page => page.Source.Id == selectedPageId);
        _bigPageIndex = selectedIndex >= 0 ? selectedIndex : 0;
        if (_livePages.Count > 0)
        {
            var selected = _livePages[_bigPageIndex];
            _smallPagePositions[selected.Source.Id] = Math.Max(0, initialSmallPage);
            _scrollPositions[selected.Source.Id] = Math.Max(0, initialScrollOffset);
        }

        RootGrid.Background = BrushFromHex(_backgroundColor);
        RenderCurrentPage();
        _controller.MarkProjectionSynchronized(LivePageId);
    }

    public void RefreshSingleScreenFromEditor(Guid? anchorPassageId = null)
    {
        if (!_singleScreen)
        {
            return;
        }

        var livePageId = LivePageId ?? _controller.CurrentPage.Id;
        _textColor = _controller.Settings.TextColor;
        _backgroundColor = _controller.Settings.BackgroundColor;
        ReplaceLivePages(_controller.CurrentPlan.Pages.Select(page => page.Clone()));
        var index = _livePages.FindIndex(page => page.Source.Id == livePageId);
        _bigPageIndex = index >= 0 ? index : Math.Clamp(_bigPageIndex, 0, Math.Max(0, _livePages.Count - 1));
        RootGrid.Background = BrushFromHex(_backgroundColor);

        if (anchorPassageId is Guid passageId && _livePages.Count > 0 && CurrentMode == PageDisplayMode.Paginated)
        {
            var livePage = _livePages[_bigPageIndex];
            var smallPage = livePage.Paginated.FindIndex(page =>
                page.Passages.Any(passage => passage.SourceRow.Block.Id == passageId));
            if (smallPage >= 0)
            {
                _smallPagePositions[livePage.Source.Id] = smallPage;
            }
        }

        RenderCurrentPage();
    }

    public void ApplyFontAdjustment(Guid pageId, double fontAdjustment)
    {
        var pageIndex = _livePages.FindIndex(item => item.Source.Id == pageId);
        if (pageIndex < 0)
        {
            return;
        }
        var page = _livePages[pageIndex];
        var oldIndex = CurrentSmallPage(page);
        page.Source.FontAdjustment = fontAdjustment;
        var rebuilt = BuildLivePage(page.Source);
        _livePages[pageIndex] = rebuilt;
        if (page.SelectedLyrics is not null && rebuilt.SelectedLyrics is not null)
            _smallPagePositions[pageId] = LyricsPageNavigation.FindAnchor(page.SelectedLyrics, rebuilt.SelectedLyrics, oldIndex);
        RenderCurrentPage();
    }

    public void ApplyDisplayMode(Guid pageId, PageDisplayMode mode)
    {
        var page = _livePages.FirstOrDefault(item => item.Source.Id == pageId);
        if (page is null) return;
        page.Source.DisplayMode = mode;
        _smallPagePositions[pageId] = 0;
        _scrollPositions[pageId] = 0;
        RenderCurrentPage();
    }

    public void ApplyImageViewMode(Guid pageId, ImageViewMode mode)
    {
        var page = _livePages.FirstOrDefault(item => item.Source.Id == pageId);
        if (page?.Source.ContentType != PageContentType.HymnImage) return;
        _panGesture?.Cancel();
        _imageHorizontalPositions.Remove(pageId);
        page.Source.ImageViewMode = mode;
        _scrollPositions[pageId] = 0;
        RebuildLayouts();
    }

    public void ApplyImageZoom(Guid pageId, double zoom)
    {
        var page = _livePages.FirstOrDefault(item => item.Source.Id == pageId);
        if (page?.Source.ContentType != PageContentType.HymnImage) return;
        page.Source.ImageZoom = zoom;
        var index = _livePages.IndexOf(page);
        _livePages[index] = BuildLivePage(page.Source);
        RenderCurrentPage();
    }

    public bool TryApplyLyricsSelection(ProjectionPage editorPage)
    {
        if (_livePages.Count == 0 || LivePageId != editorPage.Id) return false;
        var source = _livePages[_bigPageIndex].Source;
        if (source.ContentType != PageContentType.Lyrics || editorPage.ContentType != PageContentType.Lyrics ||
            !source.Lyrics.SequenceEqual(editorPage.Lyrics)) return false;

        source.LyricsSelectionEnabled = editorPage.LyricsSelectionEnabled;
        source.LyricsIncludeBlankLines = editorPage.LyricsIncludeBlankLines;
        source.LyricsPresentation = editorPage.LyricsPresentation;
        source.LyricsPageSize = editorPage.LyricsPageSize;
        source.LyricsSelectedIndices.Clear();
        source.LyricsSelectedIndices.AddRange(editorPage.LyricsSelectedIndices);
        _smallPagePositions[source.Id] = 0;
        _scrollPositions[source.Id] = 0;
        RebuildCurrentLayout();
        return true;
    }

    private void ReplaceLivePages(IEnumerable<ProjectionPage> pages)
    {
        var pageArray = pages.ToArray();
        var existingIds = pageArray.Select(page => page.Id).ToHashSet();
        foreach (var id in _smallPagePositions.Keys.Where(id => !existingIds.Contains(id)).ToArray())
        {
            _smallPagePositions.Remove(id);
            _scrollPositions.Remove(id);
        }

        _livePages.Clear();
        foreach (var source in pageArray)
        {
            _livePages.Add(BuildLivePage(source));
        }

        if (_livePages.Count == 0)
        {
            _livePages.Add(BuildLivePage(new ProjectionPage()));
        }
    }

    private LivePage BuildLivePage(ProjectionPage source)
    {
        if (source.ContentType == PageContentType.HymnImage)
        {
            var image = ScriptureLayoutEngine.BuildImagePage(source, _logicalSize);
            var imageHeight = SmoothImagePresenter.TargetSize(image).Height;
            return new LivePage(source, [image], image,
                ScriptureLayoutEngine.MaximumScrollOffset(image, imageHeight));
        }
        if (source.ContentType == PageContentType.Lyrics)
        {
            if (source.LyricsSelectionEnabled)
            {
                var selected = ScriptureLayoutEngine.BuildSelectedLyricsPages(source, _logicalSize);
                return new LivePage(source, selected.Select(item => item.Page).ToList(), selected[0].Page, 0, selected);
            }
            var scrollLyrics = ScriptureLayoutEngine.BuildLyricsScrollPage(source.Lyrics, _logicalSize, source.FontAdjustment);
            var scrollLyricsHeight = ScriptureLayoutEngine.MeasureVisualHeight(scrollLyrics);
            return new LivePage(
                source,
                ScriptureLayoutEngine.BuildLyricsPages(source.Lyrics, _logicalSize, source.FontAdjustment).ToList(),
                scrollLyrics,
                ScriptureLayoutEngine.MaximumScrollOffset(scrollLyrics, scrollLyricsHeight));
        }

        foreach (var block in source.Passages) block.Capture(_controller.Bible);
        var rows = source.Passages
            .Select((block, index) => new PassageRow(block, block.Resolve(_controller.Bible), index + 1))
            .ToArray();
        var scrollDocument = ScriptureLayoutEngine.BuildScrollPage(rows, _logicalSize, source.FontAdjustment);
        var scrollContentHeight = ScriptureLayoutEngine.MeasureVisualHeight(scrollDocument);
        return new LivePage(
            source,
            ScriptureLayoutEngine.BuildPages(rows, _logicalSize, source.FontAdjustment).ToList(),
            scrollDocument,
            ScriptureLayoutEngine.MaximumScrollOffset(scrollDocument, scrollContentHeight));
    }

    private void RebuildLayouts()
    {
        _panGesture?.Cancel();
        if (_livePages.Count == 0)
        {
            return;
        }

        var sources = _livePages.Select(page => page.Source).ToArray();
        var pageId = LivePageId;
        _livePages.Clear();
        _livePages.AddRange(sources.Select(BuildLivePage));
        var index = pageId is null ? -1 : _livePages.FindIndex(page => page.Source.Id == pageId);
        _bigPageIndex = index >= 0 ? index : Math.Clamp(_bigPageIndex, 0, _livePages.Count - 1);
        RenderCurrentPage();
    }

    private void RebuildCurrentLayout()
    {
        if (_livePages.Count == 0) return;
        var source = _livePages[_bigPageIndex].Source;
        _livePages[_bigPageIndex] = BuildLivePage(source);
        RenderCurrentPage();
    }

    public void NavigateLeft()
    {
        if (CurrentMode == PageDisplayMode.Scroll)
        {
            MoveBigPage(-1);
            return;
        }

        MoveSmallPage(-1);
    }

    public void NavigateRight()
    {
        if (CurrentMode == PageDisplayMode.Scroll)
        {
            MoveBigPage(1);
            return;
        }

        MoveSmallPage(1);
    }

    public void NavigateUp()
    {
        if (CurrentMode == PageDisplayMode.Scroll)
        {
            ScrollBy(-CurrentScrollStep());
            return;
        }

        MoveBigPage(-1);
    }

    public void NavigateDown()
    {
        if (CurrentMode == PageDisplayMode.Scroll)
        {
            ScrollBy(CurrentScrollStep());
            return;
        }

        MoveBigPage(1);
    }

    public void PreviousPage() => NavigateLeft();

    public void NextPage() => NavigateRight();

    public void PreviousLogicalPage() => NavigateUp();

    public void NextLogicalPage() => NavigateDown();

    public void ScrollByWheel(int delta)
    {
        if (CurrentMode != PageDisplayMode.Scroll || delta == 0)
        {
            return;
        }

        _wheelDeltaRemainder += delta;
        var steps = _wheelDeltaRemainder / 120;
        _wheelDeltaRemainder %= 120;
        if (steps != 0)
        {
            ScrollBy(-steps * CurrentScrollStep());
        }
    }

    public void ResetScroll()
    {
        if (_livePages.Count == 0 || CurrentMode != PageDisplayMode.Scroll)
        {
            return;
        }

        SetScrollPosition(0, animate: true);
    }

    private void MoveSmallPage(int offset)
    {
        if (_livePages.Count == 0)
        {
            return;
        }

        var page = _livePages[_bigPageIndex];
        if (page.Source.ContentType == PageContentType.Lyrics && page.Source.LyricsSelectionEnabled)
        {
            var currentPage = CurrentSmallPage(page);
            var nextPage = currentPage + offset;
            if (nextPage >= 0 && nextPage < page.Paginated.Count)
            {
                _smallPagePositions[page.Source.Id] = nextPage;
                RenderCurrentPage();
                return;
            }
            if (page.Source.LyricsPageSize <= 0)
                page.Source.LyricsPageSize = page.Source.LyricsSelectedIndices.Count;
            var selected = LyricsSelection.Move(page.Source.Lyrics, page.Source.LyricsSelectedIndices,
                forward: offset > 0, includeBlank: page.Source.LyricsIncludeBlankLines, pageSize: page.Source.LyricsPageSize);
            if (!selected.SequenceEqual(page.Source.LyricsSelectedIndices))
            {
                page.Source.LyricsSelectedIndices.Clear();
                page.Source.LyricsSelectedIndices.AddRange(selected);
                _smallPagePositions[page.Source.Id] = offset < 0 ? int.MaxValue : 0;
                _controller.OnLiveLyricsSelectionChanged(page.Source.Id, page.Source.Lyrics.ToArray(), selected, page.Source.LyricsPageSize);
                RebuildCurrentLayout();
            }
            return;
        }
        var current = CurrentSmallPage(page);
        var destination = current + offset;
        if (destination >= 0 && destination < page.Paginated.Count)
        {
            _smallPagePositions[page.Source.Id] = destination;
            RenderCurrentPage();
            return;
        }

        MoveBigPage(offset < 0 ? -1 : 1);
    }

    private void MoveBigPage(int offset)
    {
        var destination = _bigPageIndex + offset;
        if (destination < 0 || destination >= _livePages.Count)
        {
            return;
        }

        _bigPageIndex = destination;
        _wheelDeltaRemainder = 0;
        RenderCurrentPage();
    }

    private int CurrentSmallPage(LivePage page)
    {
        var position = _smallPagePositions.GetValueOrDefault(page.Source.Id);
        position = Math.Clamp(position, 0, Math.Max(0, page.Paginated.Count - 1));
        _smallPagePositions[page.Source.Id] = position;
        return position;
    }

    private double CurrentScrollStep() => _livePages.Count == 0
        ? 180
        : ScriptureLayoutEngine.ScrollStep(_livePages[_bigPageIndex].ScrollDocument);

    private void ScrollBy(double amount)
    {
        if (_livePages.Count == 0 || CurrentMode != PageDisplayMode.Scroll)
        {
            return;
        }

        var page = _livePages[_bigPageIndex];
        var current = _scrollPositions.GetValueOrDefault(page.Source.Id);
        SetScrollPosition(current + amount, animate: true);
    }

    private void SetScrollPosition(double position, bool animate)
    {
        var page = _livePages[_bigPageIndex];
        var maximum = page.ScrollMaximum;
        var target = Math.Clamp(position, 0, maximum);
        _scrollPositions[page.Source.Id] = target;
        if (animate)
        {
            AnimateScroll(target);
        }
        else
        {
            BeginAnimation(AnimatedScrollOffsetProperty, null);
            AnimatedScrollOffset = target;
            ScrollViewport.ScrollToVerticalOffset(target);
        }

        UpdatePageIndicator(page);
        NotifyController(page);
    }

    private void AnimateScroll(double targetOffset)
    {
        var currentOffset = ScrollViewport.VerticalOffset;
        BeginAnimation(AnimatedScrollOffsetProperty, null);
        AnimatedScrollOffset = targetOffset;
        var animation = new DoubleAnimation
        {
            From = currentOffset,
            To = targetOffset,
            Duration = TimeSpan.FromMilliseconds(220),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        BeginAnimation(AnimatedScrollOffsetProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    private static void AnimatedScrollOffsetChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is ProjectionWindow window && args.NewValue is double offset)
        {
            window.ScrollViewport.ScrollToVerticalOffset(Math.Max(0, offset));
        }
    }

    public void ToggleBlackout()
    {
        _panGesture?.Cancel();
        _isBlackout = !_isBlackout;
        BlackoutOverlay.Visibility = _isBlackout ? Visibility.Visible : Visibility.Collapsed;
        _controller.OnBlackoutChanged(_isBlackout);
    }

    private void RenderCurrentPage()
    {
        if (!IsInitialized || _livePages.Count == 0)
        {
            return;
        }

        BeginAnimation(AnimatedScrollOffsetProperty, null);
        PassageContent.Content = null;
        var foreground = BrushFromHex(_textColor);
        var livePage = _livePages[_bigPageIndex];
        var samePresentation = PrepareImageNavigation(livePage);
        var image = livePage.Source.ContentType == PageContentType.HymnImage;
        if (!image) { _imagePresenter.StopAnimation(); ScrollPassageContent.Content = null; }
        ScripturePage layout;
        var effectiveMode = EffectiveMode(livePage.Source);
        if (effectiveMode == PageDisplayMode.Scroll)
        {
            layout = livePage.ScrollDocument;
            PassageContent.Visibility = Visibility.Collapsed;
            ScrollViewport.Visibility = Visibility.Visible;
            ScrollPassageContent.Height = double.NaN;
            if (image)
            {
                _imagePresenter.Show(layout, animate: samePresentation);
                if (!ReferenceEquals(ScrollPassageContent.Content, _imagePresenter)) ScrollPassageContent.Content = _imagePresenter;
            }
            else
                ScrollPassageContent.Content = ScriptureLayoutEngine.CreateScrollVisual(layout, foreground,
                    interactive: _singleScreen, selectedPassageId: _selectedPassageId,
                    initializeInteractiveBlock: _singleScreen ? InitializeInteractiveBlock : null);
            var position = Math.Clamp(
                _scrollPositions.GetValueOrDefault(livePage.Source.Id),
                0,
                livePage.ScrollMaximum);
            _scrollPositions[livePage.Source.Id] = position;
            ScrollViewport.UpdateLayout();
            AnimatedScrollOffset = position;
            ScrollViewport.ScrollToVerticalOffset(position);
            if (image) RestoreImageHorizontalPosition();
        }
        else
        {
            var smallPage = CurrentSmallPage(livePage);
            layout = livePage.Paginated[smallPage];
            ScrollViewport.Visibility = Visibility.Collapsed;
            PassageContent.Visibility = Visibility.Visible;
            AnimatedScrollOffset = 0;
            PassageContent.Content = ScriptureLayoutEngine.CreateVisual(
                layout,
                foreground,
                interactive: _singleScreen,
                selectedPassageId: _selectedPassageId,
                initializeInteractiveBlock: _singleScreen ? InitializeInteractiveBlock : null);
        }

        UpdatePageIndicator(livePage);
        NotifyController(livePage);
    }

    private void UpdatePageIndicator(LivePage page)
    {
        PageIndicator.Visibility = page.Source.Passages.Count == 0 && page.Source.Lyrics.Count == 0 && page.Source.ImageData.Length == 0
            ? Visibility.Collapsed
            : Visibility.Visible;
        var effectiveMode = EffectiveMode(page.Source);
        if (effectiveMode == PageDisplayMode.Scroll)
        {
            var maximum = page.ScrollMaximum;
            var position = _scrollPositions.GetValueOrDefault(page.Source.Id);
            var percent = maximum <= 0 ? 100 : (int)Math.Round(position / maximum * 100);
            if (page.Source.ContentType == PageContentType.HymnImage)
            {
                var mode = page.Source.ImageViewMode == ImageViewMode.FitHeight ? UiText.T("适合高度") : UiText.T("适合宽度");
                PageIndicator.Text = maximum <= 0
                    ? UiText.F("歌篇 · {0} {1:P0}", mode, page.Source.ImageZoom)
                    : UiText.F("歌篇 · {0} {1:P0} · 滚动 {2}%", mode, page.Source.ImageZoom, percent);
            }
            else
            {
                PageIndicator.Text = UiText.F("大页 {0}/{1} · 滚动 {2}%", _bigPageIndex + 1, _livePages.Count, percent);
            }
        }
        else
        {
            PageIndicator.Text = page.Source.ContentType == PageContentType.Lyrics && page.Source.LyricsSelectionEnabled
                ? UiText.F("大页 {0}/{1} · 已选 {2} 行 · 小页 {3}/{4}", _bigPageIndex + 1, _livePages.Count, page.Source.LyricsSelectedIndices.Count, CurrentSmallPage(page) + 1, page.Paginated.Count)
                : UiText.F("大页 {0}/{1} · 小页 {2}/{3}", _bigPageIndex + 1, _livePages.Count, CurrentSmallPage(page) + 1, page.Paginated.Count);
        }
    }

    private void NotifyController(LivePage page)
    {
        var smallPage = CurrentSmallPage(page);
        var effectiveMode = EffectiveMode(page.Source);
        var layout = effectiveMode == PageDisplayMode.Scroll
            ? page.ScrollDocument
            : page.Paginated[smallPage];
        var scrollPosition = _scrollPositions.GetValueOrDefault(page.Source.Id);
        var maximum = effectiveMode == PageDisplayMode.Scroll
            ? page.ScrollMaximum
            : 0;
        _controller.OnProjectionStateChanged(
            page.Source.Id,
            effectiveMode,
            layout,
            smallPage,
            page.Paginated.Count,
            scrollPosition,
            maximum,
            _textColor,
            _backgroundColor,
            page.Source.FontAdjustment);
    }

    private void InitializeInteractiveBlock(Border border, DisplayPassage passage)
    {
        border.Tag = passage;
        border.Cursor = Cursors.Hand;
        border.MouseEnter += Passage_MouseEnter;
        border.MouseLeave += Passage_MouseLeave;
        border.MouseRightButtonUp += Passage_MouseRightButtonUp;
    }

    private void Passage_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is not Border border)
        {
            return;
        }

        border.Background = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255));
        if (border.Tag is DisplayPassage passage && passage.SourceRow.Block.Id != _selectedPassageId)
        {
            border.BorderBrush = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255));
        }
    }

    private void Passage_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is not Border { Tag: DisplayPassage passage } border)
        {
            return;
        }

        border.Background = Brushes.Transparent;
        border.BorderBrush = passage.SourceRow.Block.Id == _selectedPassageId ? Brushes.Gold : Brushes.Transparent;
    }

    private void Passage_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_singleScreen || sender is not Border { Tag: DisplayPassage passage } border)
        {
            return;
        }

        e.Handled = true;
        _selectedPassageId = passage.SourceRow.Block.Id;
        border.BorderBrush = Brushes.Gold;
        var menu = BuildPassageMenu(passage.SourceRow);
        PrepareMenu(menu);
        border.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private ContextMenu BuildPassageMenu(PassageRow row)
    {
        var menu = new ContextMenu { FontSize = 17 };
        menu.Items.Add(new MenuItem { Header = UiText.F("当前经文：{0}", row.Reference), IsEnabled = false, FontWeight = FontWeights.Bold });
        menu.Items.Add(new Separator());
        menu.Items.Add(BuildReferencePickerMenu("修改这条经文", block => _controller.ReplacePassage(row.Block.Id, block), row.Block));
        menu.Items.Add(BuildReferencePickerMenu("在这条经文上方添加", block => AddRelative(row.Block, block, before: true)));
        menu.Items.Add(BuildReferencePickerMenu("在这条经文下方添加", block => AddRelative(row.Block, block, before: false)));
        menu.Items.Add(ActionMenuItem("删除这条经文", () => DeletePassage(row.Block)));
        menu.Items.Add(ActionMenuItem("上移一位", () => _controller.MovePassage(row.Block.Id, -1), row.Position > 1));
        var sourcePage = _controller.FindPageContaining(row.Block.Id);
        menu.Items.Add(ActionMenuItem("下移一位", () => _controller.MovePassage(row.Block.Id, 1), sourcePage is not null && row.Position < sourcePage.Passages.Count));
        menu.Items.Add(new Separator());
        AddGlobalItems(menu);
        return menu;
    }

    private ContextMenu BuildEmptyMenu()
    {
        var menu = new ContextMenu { FontSize = 17 };
        var sourcePage = CurrentSourcePage();
        if (sourcePage.ContentType == PageContentType.Scripture)
        {
            menu.Items.Add(BuildReferencePickerMenu("在本页最前面添加", block => _controller.InsertPassage(block, sourcePage.Id, 0)));
            menu.Items.Add(BuildReferencePickerMenu("在本页最后面添加", block => _controller.InsertPassage(block, sourcePage.Id, sourcePage.Passages.Count)));
            menu.Items.Add(new Separator());
        }
        AddGlobalItems(menu);
        return menu;
    }

    private MenuItem BuildReferencePickerMenu(string header, Action<PassageBlock> completed, PassageBlock? existing = null)
    {
        return ActionMenuItem(header, () => OpenPinnedPassagePicker(completed, existing));
    }

    private void OpenPinnedPassagePicker(Action<PassageBlock> completed, PassageBlock? existing)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            if (_controller.Bible.Books.Count == 0)
            {
                MessageBox.Show(this, UiText.T("请返回控制台，通过“导入 → 圣经译本”添加译本。"), UiText.T("尚未导入译本"),
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var picker = new SingleScreenPassagePickerWindow(_controller.Bible, existing) { Owner = this };
            if (picker.ShowDialog() == true && picker.Result is PassageBlock result)
            {
                completed(result);
            }
        }));
    }

    private static MenuItem MenuNode(string header) => new()
    {
        Header = UiText.T(header),
        MinHeight = 40,
        Padding = new Thickness(12, 6, 18, 6)
    };

    private static MenuItem ActionMenuItem(string header, Action action, bool enabled = true, bool isChecked = false)
    {
        var item = MenuNode(header);
        item.IsEnabled = enabled;
        item.IsCheckable = isChecked;
        item.IsChecked = isChecked;
        item.Click += (_, _) => action();
        return item;
    }

    private void AddRelative(PassageBlock target, PassageBlock addition, bool before)
    {
        var sourcePage = _controller.FindPageContaining(target.Id);
        var index = sourcePage?.Passages.FindIndex(block => block.Id == target.Id) ?? -1;
        if (sourcePage is null || index < 0) return;
        _controller.InsertPassage(addition, sourcePage.Id, before ? index : index + 1);
    }

    private void DeletePassage(PassageBlock target)
    {
        var reference = target.Resolve(_controller.Bible).Reference;
        if (MessageBox.Show(this, UiText.F("确定删除“{0}”吗？", reference), UiText.T("删除经文"), MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
        {
            _controller.RemovePassage(target.Id);
        }
    }

    private void AddGlobalItems(ItemsControl menu)
    {
        var sourcePage = CurrentSourcePage();
        menu.Items.Add(ActionMenuItem(CurrentMode == PageDisplayMode.Scroll ? "← 上一投影大页" : "← 上一小页", NavigateLeft));
        menu.Items.Add(ActionMenuItem(CurrentMode == PageDisplayMode.Scroll ? "→ 下一投影大页" : "→ 下一小页", NavigateRight));
        menu.Items.Add(ActionMenuItem(CurrentMode == PageDisplayMode.Scroll ? "↑ 向上滚动" : "↑ 上一投影大页", NavigateUp));
        menu.Items.Add(ActionMenuItem(CurrentMode == PageDisplayMode.Scroll ? "↓ 向下滚动" : "↓ 下一投影大页", NavigateDown));
        if (CurrentMode == PageDisplayMode.Scroll)
        {
            menu.Items.Add(ActionMenuItem("回到顶部", ResetScroll));
        }
        var liveSource = _livePages[_bigPageIndex].Source;
        if (liveSource.ContentType != PageContentType.Lyrics || !liveSource.LyricsSelectionEnabled)
        {
            menu.Items.Add(ActionMenuItem(
                sourcePage.ContentType == PageContentType.HymnImage
                    ? (sourcePage.ImageViewMode == ImageViewMode.FitHeight ? "切换到适合宽度" : "切换到适合高度")
                    : CurrentMode == PageDisplayMode.Scroll ? "切换到分页模式" : "切换到滚动模式",
                ToggleCurrentMode,
                enabled: true));
        }
        menu.Items.Add(ActionMenuItem(_isBlackout ? "恢复显示" : "黑屏", ToggleBlackout));
        if (sourcePage.ContentType == PageContentType.Scripture)
        {
            menu.Items.Add(ActionMenuItem("清空本页经文", ClearAllPassages, sourcePage.Passages.Count > 0));
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(ActionMenuItem("返回控制台", Close));
    }

    private void ToggleCurrentMode()
    {
        var sourcePage = CurrentSourcePage();
        if (sourcePage.ContentType == PageContentType.HymnImage)
        {
            _controller.ToggleImageViewMode(sourcePage.Id);
            return;
        }
        var mode = sourcePage.DisplayMode == PageDisplayMode.Scroll
            ? PageDisplayMode.Paginated
            : PageDisplayMode.Scroll;
        _controller.NotifyPageModeChanged(sourcePage.Id, mode);
    }

    private void ClearAllPassages()
    {
        var sourcePage = CurrentSourcePage();
        if (MessageBox.Show(this, UiText.T("确定清空当前大页中的全部经文吗？"), UiText.T("清空本页经文"), MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK)
        {
            _controller.ClearPagePassages(sourcePage.Id);
        }
    }

    private ProjectionPage CurrentSourcePage() =>
        _controller.FindPage(LivePageId ?? Guid.Empty) ?? _controller.CurrentPage;

    private void RootGrid_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_singleScreen || e.Handled)
        {
            return;
        }

        _selectedPassageId = null;
        RenderCurrentPage();
        var menu = BuildEmptyMenu();
        PrepareMenu(menu);
        RootGrid.ContextMenu = menu;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private static PageDisplayMode EffectiveMode(ProjectionPage page) =>
        page.ContentType == PageContentType.HymnImage
            ? PageDisplayMode.Scroll
            : page.ContentType == PageContentType.Lyrics && page.LyricsSelectionEnabled
                ? PageDisplayMode.Paginated
            : page.DisplayMode;

    private void RootGrid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_panGesture?.IsSpaceHeld == true || Keyboard.IsKeyDown(Key.Space)) return;
        if (!_singleScreen || e.ChangedButton != MouseButton.Left || e.ClickCount != 2 ||
            CurrentSourcePage().ContentType != PageContentType.HymnImage) return;
        _controller.ToggleImageViewMode(CurrentSourcePage().Id);
        e.Handled = true;
    }

    private void PrepareMenu(ContextMenu menu)
    {
        UiScaleService.Apply(menu, UiScaleService.CurrentKey);
        UiText.ApplyDirection(menu);
        Cursor = Cursors.Arrow;
    }

    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (CurrentMode == PageDisplayMode.Scroll)
        {
            ScrollByWheel(e.Delta);
            e.Handled = true;
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (NavigationInput.IsEditing(e.OriginalSource)) return;
        switch (e.Key)
        {
            case Key.Escape:
                Close();
                break;
            case Key.Left:
            case Key.PageUp:
                NavigateLeft();
                break;
            case Key.Right:
            case Key.PageDown:
                NavigateRight();
                break;
            case Key.Up:
                NavigateUp();
                break;
            case Key.Down:
                NavigateDown();
                break;
            case Key.Home when CurrentMode == PageDisplayMode.Scroll:
                ResetScroll();
                break;
            case Key.End when CurrentMode == PageDisplayMode.Scroll:
                SetScrollPosition(_livePages[_bigPageIndex].ScrollMaximum, animate: true);
                break;
            case Key.B:
                ToggleBlackout();
                break;
            case Key.OemPlus:
            case Key.Add:
                _controller.AdjustPageScale(CurrentSourcePage().Id, 1);
                break;
            case Key.OemMinus:
            case Key.Subtract:
                _controller.AdjustPageScale(CurrentSourcePage().Id, -1);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_singleScreen) return;
        Cursor = Cursors.Arrow;
    }

    private void ReturnButton_Click(object sender, RoutedEventArgs e) => Close();

    private void EdgeButton_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is Button button) button.Opacity = 1;
    }

    private void EdgeButton_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is Button button) button.Opacity = 0.2;
    }

    private void BlackoutOverlay_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        ToggleBlackout();
        e.Handled = true;
    }

    private static SolidColorBrush BrushFromHex(string value)
    {
        var color = (Color)ColorConverter.ConvertFromString(value);
        return new SolidColorBrush(color);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr window,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);

    private sealed record LivePage(
        ProjectionPage Source,
        List<ScripturePage> Paginated,
        ScripturePage ScrollDocument,
        double ScrollMaximum,
        IReadOnlyList<SelectedLyricsLayoutPage>? SelectedLyrics = null);
}
