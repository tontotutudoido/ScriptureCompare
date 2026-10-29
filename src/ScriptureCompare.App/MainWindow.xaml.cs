using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using ScriptureCompare.Core;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace ScriptureCompare.App;

public partial class MainWindow : Window
{
    private readonly SpbBible _bible;
    private readonly PassageReferenceParser _referenceParser;
    private readonly LocalDataStore _store;
    private readonly SermonFileService _sermonFiles = new();
    private readonly LyricsTextFileService _lyricsFiles = new();
    private readonly HymnImageFileService _imageFiles = new();
    private readonly HymnLibraryService _hymnLibrary = new();
    private readonly DisplaySettings _settings;
    private ComparisonPlan _currentPlan;
    private ProjectionPage _currentPage;
    private ProjectionWindow? _projectionWindow;
    private readonly Dictionary<Guid, int> _editSmallPagePositions = [];
    private readonly Dictionary<Guid, double> _editScrollPositions = [];
    private bool _syncingPageSelection;
    private bool _hasUnsynchronizedChanges;
    private bool _hasUnsavedSessionChanges;
    private bool _allowClose;
    private ProjectionPage? _copiedPage;
    private Guid? _livePageId;
    private LivePreviewState? _livePreviewState;
    private bool _isBlackout;
    private int _previewWheelDeltaRemainder;

    public MainWindow(
        SpbBible bible,
        LocalDataStore store,
        DisplaySettings settings)
    {
        InitializeComponent();
        _bible = bible;
        _referenceParser = new PassageReferenceParser(bible);
        _store = store;
        _settings = settings;
        _settings.TextColor = "#253229";
        _settings.BackgroundColor = "#E7F0E7";
        _store.SaveSettings(_settings);
        _currentPlan = new ComparisonPlan { Name = "当前聚会" };
        _currentPlan.Pages.Add(new ProjectionPage());
        _currentPage = _currentPlan.Pages[0];
        _settings.LastPlanId = _currentPlan.Id;
        SermonNameTextBox.Text = _currentPlan.Name;

        var preferredScreen = PreferredProjectionScreen();
        DisplayRecommendationText.Text = Forms.Screen.AllScreens.Length > 1
            ? $"检测到 {Forms.Screen.AllScreens.Length} 个显示区域 · 二屏 {preferredScreen.Bounds.Width}×{preferredScreen.Bounds.Height}"
            : $"检测到 1 个显示区域 · {preferredScreen.Bounds.Width}×{preferredScreen.Bounds.Height}，推荐单屏全屏";

        ApplyColors();
        RefreshPages();
        UpdateProjectionStatus();
    }

    public SpbBible Bible => _bible;

    public ComparisonPlan CurrentPlan => _currentPlan;

    public ProjectionPage CurrentPage => _currentPage;

    public DisplaySettings Settings => _settings;

    public ProjectionPage? FindPageContaining(Guid passageId) =>
        _currentPlan.Pages.FirstOrDefault(page => page.Passages.Any(block => block.Id == passageId));

    public ProjectionPage? FindPage(Guid pageId) =>
        _currentPlan.Pages.FirstOrDefault(page => page.Id == pageId);

    public void ClearPagePassages(Guid pageId)
    {
        var page = FindPage(pageId);
        if (page is null || page.ContentType != PageContentType.Scripture || page.Passages.Count == 0)
        {
            return;
        }

        page.Passages.Clear();
        _currentPage = page;
        MarkChanged();
    }

    public void InsertPassage(PassageBlock block, int index) => InsertPassage(block, _currentPage.Id, index);

    public void InsertPassage(PassageBlock block, Guid pageId, int index)
    {
        var page = _currentPlan.Pages.FirstOrDefault(item => item.Id == pageId) ?? _currentPage;
        if (page.ContentType != PageContentType.Scripture) return;
        index = Math.Clamp(index, 0, page.Passages.Count);
        page.Passages.Insert(index, block);
        _currentPage = page;
        MarkChanged(block.Id);
    }

    public void ReplacePassage(Guid targetId, PassageBlock replacement)
    {
        var page = FindPageContaining(targetId);
        var index = page?.Passages.FindIndex(block => block.Id == targetId) ?? -1;
        if (page is null || index < 0)
        {
            return;
        }

        page.Passages[index] = new PassageBlock
        {
            Id = targetId,
            BookId = replacement.BookId,
            Chapter = replacement.Chapter,
            StartVerse = replacement.StartVerse,
            EndVerse = replacement.EndVerse
        };
        _currentPage = page;
        MarkChanged(targetId);
    }

    public void RemovePassage(Guid targetId)
    {
        var page = FindPageContaining(targetId);
        var block = page?.Passages.FirstOrDefault(item => item.Id == targetId);
        if (page is null || block is null)
        {
            return;
        }

        var index = page.Passages.IndexOf(block);
        page.Passages.Remove(block);
        _currentPage = page;
        var anchor = page.Passages.Count == 0
            ? (Guid?)null
            : page.Passages[Math.Min(index, page.Passages.Count - 1)].Id;
        MarkChanged(anchor);
    }

    public void MovePassage(Guid targetId, int offset)
    {
        var page = FindPageContaining(targetId);
        var index = page?.Passages.FindIndex(block => block.Id == targetId) ?? -1;
        var destination = index + offset;
        if (page is null || index < 0 || destination < 0 || destination >= page.Passages.Count)
        {
            return;
        }

        var block = page.Passages[index];
        page.Passages.RemoveAt(index);
        page.Passages.Insert(destination, block);
        _currentPage = page;
        MarkChanged(block.Id);
    }

    public PassageBlock? PickPassage(PassageBlock? existing = null)
    {
        var picker = new PassagePickerWindow(_bible, existing) { Owner = this };
        return picker.ShowDialog() == true ? picker.Result : null;
    }

    private void QuickAdd_Click(object sender, RoutedEventArgs e) => AddQuickReferences();

    private void SermonName_LostFocus(object sender, RoutedEventArgs e) => SaveSermonName();

    private void SermonNameTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        SaveSermonName();
        Keyboard.ClearFocus();
        e.Handled = true;
    }

    private void SaveSermonName()
    {
        var name = SermonNameTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            name = "当前聚会";
        }
        if (name.Length > 120)
        {
            name = name[..120];
        }

        SermonNameTextBox.Text = name;
        if (_currentPlan.Name == name)
        {
            return;
        }

        _currentPlan.Name = name;
        _currentPlan.UpdatedAt = DateTimeOffset.Now;
        _hasUnsavedSessionChanges = true;
        StatusText.Text = "名称已修改";
    }

    private void ExportSermon_Click(object sender, RoutedEventArgs e) => TryExportSermon();

    private bool TryExportSermon()
    {
        SaveSermonName();
        var dialog = new SaveFileDialog
        {
            Title = "导出",
            Filter = "圣经投影文件 (*.scsermon)|*.scsermon",
            DefaultExt = SermonFileService.FileExtension,
            AddExtension = true,
            FileName = SafeFileName(_currentPlan.Name) + SermonFileService.FileExtension
        };
        if (dialog.ShowDialog(this) != true)
        {
            return false;
        }

        try
        {
            _sermonFiles.Export(dialog.FileName, _currentPlan);
            _hasUnsavedSessionChanges = false;
            StatusText.Text = $"已导出：{System.IO.Path.GetFileName(dialog.FileName)}";
            MessageBox.Show(this, "投影文件已成功导出。\n\n它包含全部页面、经文、歌词、嵌入的歌篇图片、顺序、显示模式和字号补正。",
                "导出完成", MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, $"导出失败：\n{exception.Message}", "无法导出", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void ImportSermon_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "导入",
            Filter = "可导入的文件 (*.scsermon;*.txt;*.jpg;*.jpeg;*.png)|*.scsermon;*.txt;*.jpg;*.jpeg;*.png|歌词文本 (*.txt)|*.txt|歌篇图片 (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png|圣经投影文件 (*.scsermon)|*.scsermon",
            Multiselect = false,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var extension = System.IO.Path.GetExtension(dialog.FileName);
        if (extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var imagePage = _imageFiles.Import(dialog.FileName);
                ValidateImagePages([imagePage]);
                var cropWindow = new CropImageWindow(imagePage) { Owner = this };
                if (cropWindow.ShowDialog() != true) return;
                imagePage.Title = cropWindow.ResultTitle;
                imagePage.ImageData = cropWindow.ResultImageData;
                _hymnLibrary.AddOrUpdate(imagePage);
                InsertPages([imagePage]);
                StatusText.Text = $"已在当前页后插入歌篇“{_currentPage.Title}”";
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, $"歌篇图片未通过完整校验，当前内容没有被更改。\n\n{exception.Message}",
                    "无法导入", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            return;
        }

        if (string.Equals(System.IO.Path.GetExtension(dialog.FileName), ".txt", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                InsertPages([_lyricsFiles.Import(dialog.FileName)]);
                StatusText.Text = $"已在当前页后插入歌词“{_currentPage.Title}”";
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, $"歌词未通过完整校验，当前内容没有被更改。\n\n{exception.Message}",
                    "无法导入", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            return;
        }

        SermonImportResult imported;
        try
        {
            imported = _sermonFiles.Import(dialog.FileName, _bible);
            ValidateImagePages(imported.Pages);
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, $"该文件未通过完整校验，当前内容没有被更改。\n\n{exception.Message}",
                "无法导入", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        InsertPages(imported.Pages);
        StatusText.Text = $"已从“{imported.Title}”插入 {imported.Pages.Count} 个大页";
    }

    private void HymnLibrary_Click(object sender, RoutedEventArgs e)
    {
        var window = new HymnLibraryWindow(_hymnLibrary) { Owner = this };
        if (window.ShowDialog() == true && window.SelectedPage is { } page)
        {
            InsertPages([page]);
            StatusText.Text = $"已从歌篇库加入“{_currentPage.Title}”";
        }
    }

    private static void ValidateImagePages(IEnumerable<ProjectionPage> pages)
    {
        foreach (var page in pages.Where(page => page.ContentType == PageContentType.HymnImage))
        {
            try
            {
                using var stream = new MemoryStream(page.ImageData, writable: false);
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (decoder.Frames.Count == 0 || decoder.Frames[0].PixelWidth <= 0 || decoder.Frames[0].PixelHeight <= 0)
                    throw new InvalidDataException("图片没有有效画面。");
            }
            catch (Exception exception) when (exception is NotSupportedException or FileFormatException or InvalidDataException)
            {
                throw new InvalidDataException($"歌篇图片“{page.ImageFileName}”已损坏，无法读取。", exception);
            }
        }
    }

    private void InsertPages(IEnumerable<ProjectionPage> pages)
    {
        var incoming = pages.Select(page => page.DuplicateForEditing()).ToArray();
        if (incoming.Length == 0) throw new InvalidDataException("没有可插入的页面。");
        var index = _currentPlan.Pages.IndexOf(_currentPage) + 1;
        foreach (var page in incoming) _currentPlan.Pages.Insert(index++, page);
        _currentPage = incoming[0];
        MarkChanged();
    }

    private static string SafeFileName(string value)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var safe = new string(value.Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(safe) ? "当前聚会" : safe;
    }

    private void QuickReferenceTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            AddQuickReferences();
            e.Handled = true;
        }
    }

    private void AddQuickReferences()
    {
        if (_currentPage.ContentType != PageContentType.Scripture) return;
        if (!_referenceParser.TryParseMany(QuickReferenceTextBox.Text, out var passages, out var error))
        {
            MessageBox.Show(error, "快速输入有误", MessageBoxButton.OK, MessageBoxImage.Information);
            QuickReferenceTextBox.Focus();
            QuickReferenceTextBox.SelectAll();
            return;
        }

        _currentPage.Passages.AddRange(passages);
        QuickReferenceTextBox.Clear();
        MarkChanged();
        StatusText.Text = $"已向第 {_currentPlan.Pages.IndexOf(_currentPage) + 1} 页加入 {passages.Count} 处经文";
    }

    private void AddPassage_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPage.ContentType != PageContentType.Scripture) return;
        var block = PickPassage();
        if (block is not null)
        {
            InsertPassage(block, _currentPage.Passages.Count);
        }
    }

    private void EditPassage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: PassageBlock block })
        {
            return;
        }

        var replacement = PickPassage(block);
        if (replacement is not null)
        {
            ReplacePassage(block.Id, replacement);
        }
    }

    private void DeletePassage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: PassageBlock block })
        {
            return;
        }

        var reference = _bible.Resolve(block).Reference;
        if (MessageBox.Show($"确定删除“{reference}”吗？", "删除经文", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
        {
            RemovePassage(block.Id);
        }
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PassageBlock block })
        {
            MovePassage(block.Id, -1);
        }
    }

    private void MoveDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PassageBlock block })
        {
            MovePassage(block.Id, 1);
        }
    }

    private void NewPage_Click(object sender, RoutedEventArgs e)
    {
        var index = _currentPlan.Pages.IndexOf(_currentPage) + 1;
        var page = new ProjectionPage();
        _currentPlan.Pages.Insert(index, page);
        _currentPage = page;
        MarkChanged();
    }

    private void DeletePage_Click(object sender, RoutedEventArgs e)
        => DeletePage(_currentPage);

    private void DeletePage(ProjectionPage page)
    {
        var number = _currentPlan.Pages.IndexOf(page) + 1;
        if (number <= 0) return;
        if (MessageBox.Show($"确定删除第 {number} 页及其中全部内容吗？", "删除页面", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
        {
            return;
        }

        var index = _currentPlan.Pages.IndexOf(page);
        if (_currentPlan.Pages.Count == 1)
        {
            var blank = new ProjectionPage();
            _currentPlan.Pages[0] = blank;
            _currentPage = blank;
            MarkChanged();
            return;
        }
        _currentPlan.Pages.Remove(page);
        if (_currentPage.Id == page.Id)
            _currentPage = _currentPlan.Pages[Math.Min(index, _currentPlan.Pages.Count - 1)];
        MarkChanged();
    }

    private void PageCard_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ProjectionPage page } element) return;
        e.Handled = true;
        var menu = new ContextMenu { FontSize = 16 };
        var copy = new MenuItem { Header = "复制此页" };
        copy.Click += (_, _) => _copiedPage = page.DuplicateForEditing();
        var pasteBefore = new MenuItem { Header = "粘贴到此页前", IsEnabled = _copiedPage is not null };
        pasteBefore.Click += (_, _) => PastePage(page, before: true);
        var pasteAfter = new MenuItem { Header = "粘贴到此页后", IsEnabled = _copiedPage is not null };
        pasteAfter.Click += (_, _) => PastePage(page, before: false);
        var delete = new MenuItem { Header = "删除此页", Foreground = Brushes.Firebrick };
        delete.Click += (_, _) => DeletePage(page);
        menu.Items.Add(copy);
        menu.Items.Add(pasteBefore);
        menu.Items.Add(pasteAfter);
        menu.Items.Add(new Separator());
        menu.Items.Add(delete);
        element.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private void PastePage(ProjectionPage target, bool before)
    {
        if (_copiedPage is null) return;
        var targetIndex = _currentPlan.Pages.IndexOf(target);
        if (targetIndex < 0) return;
        var pasted = _copiedPage.DuplicateForEditing();
        _currentPlan.Pages.Insert(before ? targetIndex : targetIndex + 1, pasted);
        _currentPage = pasted;
        MarkChanged();
    }

    private void MovePageUp_Click(object sender, RoutedEventArgs e) => MoveCurrentPage(-1);

    private void MovePageDown_Click(object sender, RoutedEventArgs e) => MoveCurrentPage(1);

    private void MoveCurrentPage(int offset)
    {
        var index = _currentPlan.Pages.IndexOf(_currentPage);
        var destination = index + offset;
        if (destination < 0 || destination >= _currentPlan.Pages.Count)
        {
            return;
        }

        _currentPlan.Pages.RemoveAt(index);
        _currentPlan.Pages.Insert(destination, _currentPage);
        MarkChanged();
    }

    private void PagesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingPageSelection || PagesList.SelectedItem is not ProjectionPageRow row || row.Page.Id == _currentPage.Id)
        {
            return;
        }

        _currentPage = row.Page;
        _previewWheelDeltaRemainder = 0;
        if (_livePreviewState is LivePreviewState live && live.PageId == _currentPage.Id)
        {
            _editSmallPagePositions[_currentPage.Id] = live.SmallPageIndex;
            _editScrollPositions[_currentPage.Id] = live.ScrollPosition;
        }
        RefreshPassages();
        UpdatePreviewControls();
        UpdateProjectionStatus();
    }

    private void PagePaginated_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ProjectionPage page }) SetPageMode(page, PageDisplayMode.Paginated);
        e.Handled = true;
    }

    private void PageScroll_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ProjectionPage page }) SetPageMode(page, PageDisplayMode.Scroll);
        e.Handled = true;
    }

    private void SetPageMode(ProjectionPage page, PageDisplayMode mode)
    {
        if (page.ContentType == PageContentType.HymnImage || page.DisplayMode == mode) return;
        page.DisplayMode = mode;
        _previewWheelDeltaRemainder = 0;
        _editSmallPagePositions[page.Id] = 0;
        _editScrollPositions[page.Id] = 0;
        SavePageMetadata();

        if (_projectionWindow is not null && page.Id == _livePageId)
        {
            _projectionWindow.ApplyDisplayMode(page.Id, mode);
            StatusText.Text = "显示方式已即时应用到正在投影的大页";
        }
        else if (_projectionWindow is not null)
        {
            _hasUnsynchronizedChanges = true;
            StatusText.Text = "显示方式已保存，将在本页投放时生效";
        }
        RefreshPages();
    }

    public void NotifyPageModeChanged(Guid pageId, PageDisplayMode mode)
    {
        var page = FindPage(pageId);
        if (page is null) return;
        _currentPage = page;
        SetPageMode(page, mode);
    }

    public void ToggleImageViewMode(Guid pageId)
    {
        var page = FindPage(pageId);
        if (page?.ContentType != PageContentType.HymnImage) return;
        _currentPage = page;
        var mode = page.ImageViewMode == ImageViewMode.FitHeight
            ? ImageViewMode.FitWidth
            : ImageViewMode.FitHeight;
        SetImageViewMode(page, mode, resetZoom: true);
    }

    private void SetImageViewMode(ProjectionPage page, ImageViewMode mode, bool resetZoom)
    {
        if (page.ContentType != PageContentType.HymnImage) return;
        var zoom = resetZoom ? 1d : page.ImageZoom;
        if (page.ImageViewMode == mode && Math.Abs(page.ImageZoom - zoom) < 0.001) return;

        page.ImageViewMode = mode;
        page.ImageZoom = zoom;
        _previewWheelDeltaRemainder = 0;
        _editScrollPositions[page.Id] = 0;
        SavePlanWithoutChangingProjectionState();

        if (_projectionWindow is not null && page.Id == _livePageId)
        {
            _projectionWindow.ApplyImageViewMode(page.Id, mode);
            _projectionWindow.ApplyImageZoom(page.Id, zoom);
            StatusText.Text = $"图片已切换为{ImageViewModeLabel(mode)}并即时应用到二屏";
        }
        else
        {
            RefreshPassages();
            if (_projectionWindow is not null) _hasUnsynchronizedChanges = true;
            StatusText.Text = $"图片已切换为{ImageViewModeLabel(mode)}";
        }
        UpdatePreviewControls();
        UpdateProjectionStatus();
    }

    private static string ImageViewModeLabel(ImageViewMode mode) =>
        mode == ImageViewMode.FitHeight ? "适合高度" : "适合宽度";

    private void ResetScroll_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPage.Id == _livePageId && _projectionWindow is { CurrentMode: PageDisplayMode.Scroll } projection)
        {
            projection.ResetScroll();
            return;
        }

        if (EffectiveMode(_currentPage) != PageDisplayMode.Scroll)
        {
            return;
        }

        _editScrollPositions[_currentPage.Id] = 0;
        RefreshPassages();
    }

    private void PreviewBorder_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_currentPage.Id == _livePageId)
        {
            if (_projectionWindow is { CurrentMode: PageDisplayMode.Scroll } projection)
            {
                projection.ScrollByWheel(e.Delta);
                e.Handled = true;
            }
            return;
        }

        if (EffectiveMode(_currentPage) != PageDisplayMode.Scroll)
        {
            return;
        }

        _previewWheelDeltaRemainder += e.Delta;
        var steps = _previewWheelDeltaRemainder / 120;
        _previewWheelDeltaRemainder %= 120;
        if (steps == 0)
        {
            e.Handled = true;
            return;
        }
        var page = BuildEditScrollPage();
        var step = ScriptureLayoutEngine.ScrollStep(page);
        var current = _editScrollPositions.GetValueOrDefault(_currentPage.Id);
        _editScrollPositions[_currentPage.Id] = Math.Clamp(
            current - steps * step,
            0,
            ScriptureLayoutEngine.MaximumScrollOffset(page));
        RefreshPassages();

        e.Handled = true;
    }

    private void PreviewBorder_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ClickCount != 2 || _currentPage.ContentType != PageContentType.HymnImage) return;
        ToggleImageViewMode(_currentPage.Id);
        e.Handled = true;
    }

    private static PageDisplayMode EffectiveMode(ProjectionPage page) =>
        page.ContentType == PageContentType.HymnImage
            ? PageDisplayMode.Scroll
            : page.DisplayMode;

    private void TextColor_Click(object sender, RoutedEventArgs e)
    {
        if (ChooseColor(_settings.TextColor, out var color))
        {
            _settings.TextColor = color;
            SaveAndApplyColors();
        }
    }

    private void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button)
        {
            return;
        }

        menu.PlacementTarget = button;
        menu.IsOpen = true;
    }

    private void ThemePreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string themeId })
        {
            return;
        }

        var theme = themeId switch
        {
            "EyeCare" => new ProjectionTheme("#253229", "#E7F0E7"),
            "Night" => new ProjectionTheme("#E0E0E0", "#121212"),
            "Daylight" => new ProjectionTheme("#1C1B1F", "#FFFBFE"),
            "WarmPaper" => new ProjectionTheme("#332F26", "#F6EFD9"),
            "DeepBlue" => new ProjectionTheme("#DEE7F2", "#131C2B"),
            _ => null
        };
        if (theme is null)
        {
            return;
        }

        _settings.TextColor = theme.TextColor;
        _settings.BackgroundColor = theme.BackgroundColor;
        SaveAndApplyColors();
        StatusText.Text = _projectionWindow is { IsSingleScreen: false }
            ? "已选择主题 · 点击“一键投到二屏”后生效"
            : "已应用主题";
    }

    private void BackgroundColor_Click(object sender, RoutedEventArgs e)
    {
        if (ChooseColor(_settings.BackgroundColor, out var color))
        {
            _settings.BackgroundColor = color;
            SaveAndApplyColors();
        }
    }

    private void ProjectSecondScreen_Click(object sender, RoutedEventArgs e)
    {
        if (Forms.Screen.AllScreens.Length < 2)
        {
            var useSingle = MessageBox.Show(
                "当前没有检测到独立的第二显示区域。\n\n请按 Windows + P 选择“扩展”，或者改用单屏全屏模式。\n\n现在进入单屏全屏吗？",
                "没有检测到第二屏",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);
            if (useSingle == MessageBoxResult.Yes)
            {
                OpenProjection(singleScreen: true);
            }
            return;
        }

        OpenProjection(singleScreen: false);
    }

    private void SingleScreen_Click(object sender, RoutedEventArgs e) => OpenProjection(singleScreen: true);

    private void PreviousPage_Click(object sender, RoutedEventArgs e)
    {
        if (_projectionWindow is not null) _projectionWindow.NavigateLeft(); else SelectAdjacentEditingPage(-1);
    }

    private void NextPage_Click(object sender, RoutedEventArgs e)
    {
        if (_projectionWindow is not null) _projectionWindow.NavigateRight(); else SelectAdjacentEditingPage(1);
    }

    private void PreviousLargePage_Click(object sender, RoutedEventArgs e)
    {
        if (_projectionWindow is not null) _projectionWindow.NavigateUp(); else SelectAdjacentEditingPage(-1);
    }

    private void NextLargePage_Click(object sender, RoutedEventArgs e)
    {
        if (_projectionWindow is not null) _projectionWindow.NavigateDown(); else SelectAdjacentEditingPage(1);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox)
        {
            return;
        }

        if (e.Key is Key.OemPlus or Key.Add)
        {
            AdjustPageScale(_currentPage.Id, 1);
            e.Handled = true;
            return;
        }
        if (e.Key is Key.OemMinus or Key.Subtract)
        {
            AdjustPageScale(_currentPage.Id, -1);
            e.Handled = true;
            return;
        }
        if (_projectionWindow is null) return;

        switch (e.Key)
        {
            case Key.Left:
                _projectionWindow.NavigateLeft();
                break;
            case Key.Right:
                _projectionWindow.NavigateRight();
                break;
            case Key.Up:
                _projectionWindow.NavigateUp();
                break;
            case Key.Down:
                _projectionWindow.NavigateDown();
                break;
            case Key.Home when _projectionWindow.CurrentMode == PageDisplayMode.Scroll:
                _projectionWindow.ResetScroll();
                break;
            case Key.B:
                _projectionWindow.ToggleBlackout();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void SelectAdjacentEditingPage(int offset)
    {
        var destination = _currentPlan.Pages.IndexOf(_currentPage) + offset;
        if (destination < 0 || destination >= _currentPlan.Pages.Count)
        {
            return;
        }

        _currentPage = _currentPlan.Pages[destination];
        RefreshPages(selectionOnly: true);
        RefreshPassages();
    }

    private void Blackout_Click(object sender, RoutedEventArgs e) => _projectionWindow?.ToggleBlackout();

    private void CloseProjection_Click(object sender, RoutedEventArgs e) => _projectionWindow?.Close();

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;
        SaveSermonName();
        if (!_hasUnsavedSessionChanges)
        {
            _allowClose = true;
            return;
        }

        var choice = MessageBox.Show(this,
            "是否导出保存当前聚会？\n\n是：导出并退出\n否：不保存退出\n取消：返回软件",
            "退出圣经投影",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);
        if (choice == MessageBoxResult.Cancel)
        {
            e.Cancel = true;
            return;
        }
        if (choice == MessageBoxResult.Yes && !TryExportSermon())
        {
            e.Cancel = true;
            return;
        }
        _allowClose = true;
    }

    private void OpenProjection(bool singleScreen)
    {
        if (_projectionWindow is not null && _projectionWindow.IsSingleScreen != singleScreen)
        {
            _projectionWindow.Close();
        }

        if (_projectionWindow is null)
        {
            _projectionWindow = new ProjectionWindow(this, singleScreen);
            _projectionWindow.Closed += (_, _) =>
            {
                _projectionWindow = null;
                _livePageId = null;
                _livePreviewState = null;
                _hasUnsynchronizedChanges = false;
                _isBlackout = false;
                if (_allowClose) return;
                Show();
                Activate();
                RefreshPages();
                UpdateProjectionStatus();
            };
            _projectionWindow.ShowOnTargetScreen();
        }

        var smallPage = _editSmallPagePositions.GetValueOrDefault(_currentPage.Id);
        var scrollPosition = _editScrollPositions.GetValueOrDefault(_currentPage.Id);
        _projectionWindow.LoadSnapshot(_currentPage.Id, smallPage, scrollPosition);
        StatusText.Text = singleScreen ? "正在使用单屏全屏模式" : "正在投影到第二屏";
        if (singleScreen)
        {
            Hide();
        }
    }

    private void MarkChanged(Guid? anchorPassageId = null)
    {
        _currentPlan.UpdatedAt = DateTimeOffset.Now;
        _settings.LastPlanId = _currentPlan.Id;
        _store.SaveSettings(_settings);
        _hasUnsavedSessionChanges = true;
        RefreshPages();
        if (_projectionWindow is { IsSingleScreen: true } singleScreenProjection)
        {
            singleScreenProjection.RefreshSingleScreenFromEditor(anchorPassageId);
            _hasUnsynchronizedChanges = false;
        }
        else if (_projectionWindow is not null)
        {
            _hasUnsynchronizedChanges = true;
        }

        StatusText.Text = _hasUnsynchronizedChanges
            ? "当前内容已修改 · 有修改尚未投到二屏"
            : "当前内容已修改";
        UpdateProjectionStatus();
    }

    private void RefreshPages(bool selectionOnly = false)
    {
        var rows = _currentPlan.Pages
            .Select((page, index) => new ProjectionPageRow(page, index + 1, _bible, page.Id == _livePageId))
            .ToArray();

        _syncingPageSelection = true;
        try
        {
            PagesList.ItemsSource = rows;
            PagesList.SelectedItem = rows.FirstOrDefault(row => row.Page.Id == _currentPage.Id);
            PagesList.ScrollIntoView(PagesList.SelectedItem);
        }
        finally
        {
            _syncingPageSelection = false;
        }

        if (!selectionOnly)
        {
            RefreshPassages();
        }
    }

    private void RefreshPassages()
    {
        var lyrics = _currentPage.ContentType == PageContentType.Lyrics;
        var image = _currentPage.ContentType == PageContentType.HymnImage;
        LyricsEditorPanel.Visibility = lyrics ? Visibility.Visible : Visibility.Collapsed;
        ImageEditorPanel.Visibility = image ? Visibility.Visible : Visibility.Collapsed;
        if (image)
        {
            ImageTitleText.Text = _currentPage.Title;
            ImageModeText.Text = $"当前：{ImageViewModeLabel(_currentPage.ImageViewMode)} · {_currentPage.ImageZoom:P0}";
            PassagesList.ItemsSource = Array.Empty<PassageRow>();
            EmptyPassagesPanel.Visibility = Visibility.Collapsed;
            RefreshPreview([]);
            return;
        }
        if (lyrics)
        {
            LyricsTitleText.Text = _currentPage.Title;
            var smallPages = (_currentPage.Lyrics.Count + 1) / 2;
            LyricsCountText.Text = $"共 {_currentPage.Lyrics.Count} 句 · 分页模式 {smallPages} 个小页";
            LyricsLinesList.ItemsSource = _currentPage.Lyrics.Select((text, index) => new LyricLineRow(index + 1, text)).ToArray();
            PassagesList.ItemsSource = Array.Empty<PassageRow>();
            EmptyPassagesPanel.Visibility = Visibility.Collapsed;
            RefreshPreview([]);
            return;
        }

        var rows = _currentPage.Passages
            .Select((block, index) => new PassageRow(block, _bible.Resolve(block), index + 1))
            .ToArray();
        PassagesList.ItemsSource = rows;
        EmptyPassagesPanel.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshPreview(rows);
    }

    private void RefreshPreview(IEnumerable<PassageRow> rows)
    {
        if (_currentPage.Id == _livePageId && _livePreviewState is not null)
        {
            RenderLivePreview();
            return;
        }

        var screen = PreferredProjectionScreen();
        var logicalSize = ScriptureLayoutEngine.LogicalSizeForPixels(screen.Bounds.Width, screen.Bounds.Height);
        if (_currentPage.ContentType == PageContentType.HymnImage)
        {
            var imagePage = ScriptureLayoutEngine.BuildImagePage(_currentPage, logicalSize);
            var mode = EffectiveMode(_currentPage);
            var position = mode == PageDisplayMode.Scroll
                ? Math.Clamp(_editScrollPositions.GetValueOrDefault(_currentPage.Id), 0,
                    ScriptureLayoutEngine.MaximumScrollOffset(imagePage))
                : 0;
            _editScrollPositions[_currentPage.Id] = position;
            RenderPreviewPage(imagePage, mode, 0, 1, position, _settings.TextColor, _settings.BackgroundColor);
            UpdatePreviewControls();
            UpdateProjectionStatus();
            return;
        }
        if (_currentPage.ContentType == PageContentType.Lyrics)
        {
            if (_currentPage.DisplayMode == PageDisplayMode.Scroll)
            {
                var lyricPage = ScriptureLayoutEngine.BuildLyricsScrollPage(_currentPage.Lyrics, logicalSize, _currentPage.FontAdjustment);
                var position = Math.Clamp(_editScrollPositions.GetValueOrDefault(_currentPage.Id), 0,
                    ScriptureLayoutEngine.MaximumScrollOffset(lyricPage));
                _editScrollPositions[_currentPage.Id] = position;
                RenderPreviewPage(lyricPage, PageDisplayMode.Scroll, 0, 1, position, _settings.TextColor, _settings.BackgroundColor);
            }
            else
            {
                var lyricPages = ScriptureLayoutEngine.BuildLyricsPages(_currentPage.Lyrics, logicalSize, _currentPage.FontAdjustment);
                var index = Math.Clamp(_editSmallPagePositions.GetValueOrDefault(_currentPage.Id), 0, lyricPages.Count - 1);
                _editSmallPagePositions[_currentPage.Id] = index;
                RenderPreviewPage(lyricPages[index], PageDisplayMode.Paginated, index, lyricPages.Count, 0, _settings.TextColor, _settings.BackgroundColor);
            }
            UpdatePreviewControls();
            UpdateProjectionStatus();
            return;
        }
        if (_currentPage.DisplayMode == PageDisplayMode.Scroll)
        {
            var page = ScriptureLayoutEngine.BuildScrollPage(rows, logicalSize, _currentPage.FontAdjustment);
            var position = Math.Clamp(
                _editScrollPositions.GetValueOrDefault(_currentPage.Id),
                0,
                ScriptureLayoutEngine.MaximumScrollOffset(page));
            _editScrollPositions[_currentPage.Id] = position;
            RenderPreviewPage(page, PageDisplayMode.Scroll, 0, 1, position, _settings.TextColor, _settings.BackgroundColor);
        }
        else
        {
            var pages = ScriptureLayoutEngine.BuildPages(rows, logicalSize, _currentPage.FontAdjustment);
            var index = Math.Clamp(_editSmallPagePositions.GetValueOrDefault(_currentPage.Id), 0, pages.Count - 1);
            _editSmallPagePositions[_currentPage.Id] = index;
            RenderPreviewPage(pages[index], PageDisplayMode.Paginated, index, pages.Count, 0, _settings.TextColor, _settings.BackgroundColor);
        }

        UpdatePreviewControls();
        UpdateProjectionStatus();
    }

    private ScripturePage BuildEditScrollPage()
    {
        var screen = PreferredProjectionScreen();
        var logicalSize = ScriptureLayoutEngine.LogicalSizeForPixels(screen.Bounds.Width, screen.Bounds.Height);
        if (_currentPage.ContentType == PageContentType.HymnImage)
            return ScriptureLayoutEngine.BuildImagePage(_currentPage, logicalSize);
        if (_currentPage.ContentType == PageContentType.Lyrics)
            return ScriptureLayoutEngine.BuildLyricsScrollPage(_currentPage.Lyrics, logicalSize, _currentPage.FontAdjustment);
        var rows = _currentPage.Passages
            .Select((block, index) => new PassageRow(block, _bible.Resolve(block), index + 1));
        return ScriptureLayoutEngine.BuildScrollPage(
            rows,
            logicalSize,
            _currentPage.FontAdjustment);
    }

    private void DecreaseFont_Click(object sender, RoutedEventArgs e) => ChangeFontAdjustment(-4);

    private void IncreaseFont_Click(object sender, RoutedEventArgs e) => ChangeFontAdjustment(4);

    private void ResetFont_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPage.ContentType == PageContentType.HymnImage)
        {
            SetImageViewMode(_currentPage, ImageViewMode.FitHeight, resetZoom: true);
            return;
        }
        if (CurrentContextFontAdjustment() == 0)
        {
            return;
        }

        ApplyFontAdjustment(0);
    }

    private void ChangeFontAdjustment(double delta)
    {
        if (_currentPage.ContentType == PageContentType.HymnImage)
        {
            ApplyImageZoom(_currentPage, Math.Clamp(_currentPage.ImageZoom + delta / 80d, 0.5, 2d));
            return;
        }
        var current = CurrentContextFontAdjustment();
        var adjusted = Math.Clamp(current + delta, -48, 48);
        if (adjusted == current)
        {
            return;
        }

        ApplyFontAdjustment(adjusted);
    }

    private double CurrentContextFontAdjustment() =>
        _currentPage.Id == _livePageId && _livePreviewState is LivePreviewState live
            ? live.FontAdjustment
            : _currentPage.FontAdjustment;

    private void ApplyFontAdjustment(double fontAdjustment)
    {
        if (_currentPage.ContentType == PageContentType.HymnImage) return;
        if (_currentPage.Id == _livePageId &&
            _livePreviewState is LivePreviewState live &&
            _projectionWindow is { } projection)
        {
            var modelPage = FindPage(live.PageId);
            if (modelPage is not null)
            {
                modelPage.FontAdjustment = fontAdjustment;
                SavePlanWithoutChangingProjectionState();
            }
            projection.ApplyFontAdjustment(live.PageId, fontAdjustment);
            StatusText.Text = _hasUnsynchronizedChanges
                ? "字号已即时应用到二屏 · 其他编辑仍待投放"
                : "字号已即时应用到二屏";
        }
        else
        {
            _currentPage.FontAdjustment = fontAdjustment;
            SavePlanWithoutChangingProjectionState();
            RefreshPassages();
            if (_projectionWindow is not null)
            {
                _hasUnsynchronizedChanges = true;
                StatusText.Text = "本页字号已保存 · 点击“一键投到二屏”后生效";
            }
            else
            {
                StatusText.Text = "本页字号已保存";
            }
        }
        UpdateFontAdjustmentText();
        UpdateProjectionStatus();
    }

    public void AdjustPageScale(Guid pageId, int direction)
    {
        var page = FindPage(pageId);
        if (page is null || direction == 0) return;
        _currentPage = page;
        if (page.ContentType == PageContentType.HymnImage)
        {
            ApplyImageZoom(page, Math.Clamp(page.ImageZoom + Math.Sign(direction) * 0.05, 0.5, 2d));
        }
        else
        {
            ChangeFontAdjustment(Math.Sign(direction) * 4);
        }
    }

    private void ApplyImageZoom(ProjectionPage page, double zoom)
    {
        zoom = Math.Round(Math.Clamp(zoom, 0.5, 2d), 2);
        if (Math.Abs(page.ImageZoom - zoom) < 0.001) return;
        page.ImageZoom = zoom;
        SavePlanWithoutChangingProjectionState();
        if (page.Id == _livePageId && _projectionWindow is { } projection)
        {
            projection.ApplyImageZoom(page.Id, zoom);
            StatusText.Text = "图片缩放已即时应用到二屏";
        }
        else
        {
            RefreshPassages();
            if (_projectionWindow is not null)
            {
                _hasUnsynchronizedChanges = true;
                StatusText.Text = "图片缩放已保存 · 点击“一键投到二屏”后生效";
            }
            else
            {
                StatusText.Text = "本页图片缩放已保存";
            }
        }
        UpdatePreviewControls();
        UpdateProjectionStatus();
    }

    private void SavePlanWithoutChangingProjectionState()
    {
        _currentPlan.UpdatedAt = DateTimeOffset.Now;
        _settings.LastPlanId = _currentPlan.Id;
        _store.SaveSettings(_settings);
        _hasUnsavedSessionChanges = true;
        RefreshPages();
    }

    private void SavePageMetadata()
    {
        _currentPlan.UpdatedAt = DateTimeOffset.Now;
        _hasUnsavedSessionChanges = true;
        _store.SaveSettings(_settings);
    }

    private void RenderPreviewPage(
        ScripturePage page,
        PageDisplayMode mode,
        int pageIndex,
        int pageCount,
        double scrollPosition,
        string textColor,
        string backgroundColor)
    {
        PreviewSurface.Width = page.LogicalSize.Width;
        PreviewSurface.Height = page.LogicalSize.Height;
        PreviewBorder.Background = ColorBrush(backgroundColor);
        PreviewContent.Content = null;
        PreviewScrollContent.Content = null;
        if (mode == PageDisplayMode.Scroll)
        {
            var contentHeight = ScriptureLayoutEngine.MeasureVisualHeight(page);
            PreviewContent.Visibility = Visibility.Collapsed;
            PreviewScrollViewport.Visibility = Visibility.Visible;
            PreviewScrollContent.Height = double.NaN;
            PreviewScrollContent.Content = ScriptureLayoutEngine.CreateScrollVisual(
                page,
                ColorBrush(textColor),
                interactive: false);
            PreviewScrollViewport.UpdateLayout();
            PreviewScrollViewport.ScrollToVerticalOffset(scrollPosition);
            var maximum = ScriptureLayoutEngine.MaximumScrollOffset(page, contentHeight);
            var percent = maximum <= 0 ? 100 : (int)Math.Round(scrollPosition / maximum * 100);
            PreviewPageIndicator.Text = $"滚动 {percent}%";
        }
        else
        {
            PreviewScrollViewport.Visibility = Visibility.Collapsed;
            PreviewContent.Visibility = Visibility.Visible;
            PreviewContent.Content = ScriptureLayoutEngine.CreateVisual(page, ColorBrush(textColor), interactive: false);
            PreviewScrollViewport.ScrollToVerticalOffset(0);
            PreviewPageIndicator.Text = pageCount > 1 ? $"{pageIndex + 1} / {pageCount}" : string.Empty;
        }
    }

    public void OnProjectionStateChanged(
        Guid pageId,
        PageDisplayMode mode,
        ScripturePage layout,
        int smallPageIndex,
        int smallPageCount,
        double scrollPosition,
        double maximumScroll,
        string textColor,
        string backgroundColor,
        double fontAdjustment)
    {
        _livePageId = pageId;
        _livePreviewState = new LivePreviewState(
            pageId,
            mode,
            layout,
            smallPageIndex,
            smallPageCount,
            scrollPosition,
            maximumScroll,
            textColor,
            backgroundColor,
            fontAdjustment);
        if (_currentPage.Id == pageId)
        {
            _editSmallPagePositions[pageId] = smallPageIndex;
            _editScrollPositions[pageId] = scrollPosition;
            RenderPreviewPage(layout, mode, smallPageIndex, smallPageCount, scrollPosition, textColor, backgroundColor);
        }

        RefreshPages(selectionOnly: true);
        UpdatePreviewControls();
        UpdateNavigationLabels();
        UpdateProjectionStatus();
    }

    public void MarkProjectionSynchronized(Guid? pageId)
    {
        _livePageId = pageId;
        _hasUnsynchronizedChanges = false;
        RefreshPages(selectionOnly: true);
        UpdatePreviewControls();
        UpdateProjectionStatus();
    }

    public void OnBlackoutChanged(bool isBlackout)
    {
        _isBlackout = isBlackout;
        UpdateProjectionStatus();
    }

    private void RenderLivePreview()
    {
        if (_livePreviewState is not LivePreviewState state)
        {
            return;
        }

        RenderPreviewPage(
            state.Layout,
            state.Mode,
            state.SmallPageIndex,
            state.SmallPageCount,
            state.ScrollPosition,
            state.TextColor,
            state.BackgroundColor);
        UpdatePreviewControls();
    }

    private void UpdatePreviewControls()
    {
        var previewMode = _currentPage.Id == _livePageId && _livePreviewState is not null
            ? _livePreviewState.Mode
            : EffectiveMode(_currentPage);
        ResetScrollButton.Visibility = previewMode == PageDisplayMode.Scroll ? Visibility.Visible : Visibility.Collapsed;
        FontControls.IsEnabled = true;
        FontControls.Opacity = 1;
        UpdateFontAdjustmentText();
    }

    private void UpdateFontAdjustmentText()
    {
        if (_currentPage.ContentType == PageContentType.HymnImage)
        {
            var imagePageLabel = _currentPage.Id == _livePageId ? "正在投影图片" : "当前大页图片";
            FontAdjustmentText.Text = $"{imagePageLabel}：{_currentPage.ImageZoom:P0}";
            ImageModeText.Text = $"当前：{ImageViewModeLabel(_currentPage.ImageViewMode)} · {_currentPage.ImageZoom:P0}";
            return;
        }
        var adjustment = CurrentContextFontAdjustment();
        var pageLabel = _currentPage.Id == _livePageId ? "正在投影页" : "当前大页";
        FontAdjustmentText.Text = adjustment == 0
            ? $"{pageLabel}字号：自动"
            : $"{pageLabel}字号：{adjustment:+0;-0}";
    }

    private void UpdateProjectionStatus()
    {
        if (_projectionWindow is null)
        {
            PreviewStatusText.Text = "尚未开始投影";
            GoLiveButton.Content = "一键投到二屏";
            return;
        }

        var liveNumber = _livePageId is Guid id
            ? _currentPlan.Pages.FindIndex(page => page.Id == id) + 1
            : 0;
        var prefix = _isBlackout ? "二屏已黑屏 · " : string.Empty;
        if (_hasUnsynchronizedChanges)
        {
            PreviewStatusText.Text = $"{prefix}有修改尚未投到二屏";
        }
        else if (_currentPage.Id == _livePageId)
        {
            PreviewStatusText.Text = $"{prefix}编辑页与二屏一致";
        }
        else
        {
            var liveDescription = liveNumber > 0 ? $"第 {liveNumber} 页" : "已冻结的现场页面";
            PreviewStatusText.Text = $"{prefix}正在预备第 {_currentPlan.Pages.IndexOf(_currentPage) + 1} 页 · 二屏显示{liveDescription}";
        }
        GoLiveButton.Content = "一键投到二屏";
    }

    private void UpdateNavigationLabels()
    {
        var scroll = _projectionWindow?.CurrentMode == PageDisplayMode.Scroll;
        PreviousPrimaryButton.ToolTip = scroll ? "上一大页" : "上一小页";
        NextPrimaryButton.ToolTip = scroll ? "下一大页" : "下一小页";
        PreviousLargePageButton.ToolTip = scroll ? "向上滚动" : "上一大页";
        NextLargePageButton.ToolTip = scroll ? "向下滚动" : "下一大页";
    }

    private void SaveAndApplyColors()
    {
        _store.SaveSettings(_settings);
        ApplyColors();
        RefreshPassages();
        if (_projectionWindow is { IsSingleScreen: true } singleScreenProjection)
        {
            singleScreenProjection.RefreshSingleScreenFromEditor();
        }
        else if (_projectionWindow is not null)
        {
            _hasUnsynchronizedChanges = true;
        }
        UpdateProjectionStatus();
    }

    private void ApplyColors() => PreviewBorder.Background = ColorBrush(_settings.BackgroundColor);

    private static Forms.Screen PreferredProjectionScreen() =>
        Forms.Screen.AllScreens.FirstOrDefault(screen => !screen.Primary) ?? Forms.Screen.PrimaryScreen!;

    private static SolidColorBrush ColorBrush(string value)
    {
        var color = (Color)ColorConverter.ConvertFromString(value);
        return new SolidColorBrush(color);
    }

    private static bool ChooseColor(string current, out string selected)
    {
        var mediaColor = (Color)ColorConverter.ConvertFromString(current);
        using var dialog = new Forms.ColorDialog
        {
            Color = Drawing.Color.FromArgb(mediaColor.A, mediaColor.R, mediaColor.G, mediaColor.B),
            FullOpen = true
        };
        if (dialog.ShowDialog() != Forms.DialogResult.OK)
        {
            selected = current;
            return false;
        }

        selected = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
        return true;
    }

    private sealed record LivePreviewState(
        Guid PageId,
        PageDisplayMode Mode,
        ScripturePage Layout,
        int SmallPageIndex,
        int SmallPageCount,
        double ScrollPosition,
        double MaximumScroll,
        string TextColor,
        string BackgroundColor,
        double FontAdjustment);

    private sealed record LyricLineRow(int Position, string Text);

    private sealed record ProjectionTheme(string TextColor, string BackgroundColor);
}
