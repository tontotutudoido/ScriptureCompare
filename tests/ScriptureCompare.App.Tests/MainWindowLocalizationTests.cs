using System.Collections;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScriptureCompare.App;
using ScriptureCompare.Core;

// Detached WPF integration only. No native window, popup, real projection or
// user settings are opened; every persisted choice is under this test's obj.
internal static class MainWindowLocalizationTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Eight interface languages keep main actions, source scripture and lyric text visible at supported shapes", EightLanguagesKeepContentAndControls);
        yield return ("The actual language menu applies all eight languages immediately without rebuilding prepared or live content", LanguageMenuSavesWithoutRebuildingLiveContent);
    }

    private static void EightLanguagesKeepContentAndControls()
    {
        EnsureApplication();
        var previous = UiText.CurrentLanguage;
        var failures = new List<string>();
        try
        {
            foreach (var language in UiText.SupportedLanguages)
            {
                UiText.SetLanguage(language.Id);
                using var fixture = new Fixture();
                var window = fixture.Window;
                var scripture = window.CurrentPage;
                var block = new PassageBlock { BookId = 1, Chapter = 1, StartVerse = 1, EndVerse = 2 };
                window.InsertPassage(block, 0);
                var snapshot = JsonSerializer.Serialize(block.Snapshot);
                var expectedBody = block.Resolve(fixture.Bible).Verses.Select(verse => verse.Text).ToArray();
                var sourceName = block.Snapshot!.Selection.Book.Name;
                var content = (FrameworkElement)window.Content;
                content.FlowDirection = window.FlowDirection; // Preserve inherited direction after detach.
                if (content is Panel panel) panel.Background = window.Background;
                content.Resources.MergedDictionaries.Add(window.Resources);
                window.Content = null;
                var expectedDirection = language.Id == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                Check(window.FlowDirection == expectedDirection && content.FlowDirection == expectedDirection,
                    language.Id + ": interface direction is wrong.");
                Check(((FrameworkElement)window.FindName("PreviewSurface")).FlowDirection == FlowDirection.LeftToRight &&
                    ((FrameworkElement)window.FindName("SermonNameTextBox")).FlowDirection == FlowDirection.LeftToRight,
                    language.Id + ": content coordinates inherited interface mirroring.");

                foreach (var (width, height) in new[] { (1200, 760), (660, 900), (400, 300) })
                {
                    Layout(content, width, height);
                    var label = language.Id + " scripture " + width + "x" + height;
                    if ((language.Id == "ar" || language.Id == "en") && width == 1200)
                        Screenshot(content, language.Id + "-main-1200x760.png", width, height);
                    CaptureFailure(failures, () => CheckMainLayout(window, content, label, false));
                    var rows = ((ItemsControl)window.FindName("PassagesList")).ItemsSource.Cast<PassageRow>().ToArray();
                    Check(rows.Length == 1 && rows[0].Selection.Book.Name == sourceName &&
                        rows[0].Selection.Verses.Select(verse => verse.Text).SequenceEqual(expectedBody) &&
                        JsonSerializer.Serialize(block.Snapshot) == snapshot,
                        label + ": interface localization rewrote source names or scripture.");
                    var scriptureText = Visual(content).OfType<TextBlock>().Where(text => text.DataContext is PassageRow &&
                        BindingOperations.GetBindingExpression(text, TextBlock.TextProperty)?.ParentBinding.Path.Path is "Body" or "Reference").ToArray();
                    CaptureFailure(failures, () =>
                    {
                        Check(scriptureText.Length >= 2, label + ": source reference/body controls were not rendered.");
                        foreach (var text in scriptureText)
                        {
                            Check(text.ActualWidth >= 80, label + ": source reference/body was squeezed to " + text.ActualWidth + " DIP.");
                            Check(text.FlowDirection == FlowDirection.LeftToRight, label + ": source " +
                                BindingOperations.GetBindingExpression(text, TextBlock.TextProperty)?.ParentBinding.Path.Path + " direction changed.");
                        }
                    });
                }

                var lyrics = new ProjectionPage { ContentType = PageContentType.Lyrics, Title = "原始歌名 导入", LyricsSelectionEnabled = true };
                lyrics.Lyrics.AddRange(["导入", "取消", "关闭", "原始歌词 不翻译"]);
                lyrics.LyricsSelectedIndices.AddRange([0, 1, 2, 3]);
                window.CurrentPlan.Pages.Add(lyrics);
                Set(window, "_currentPage", lyrics);
                Invoke(window, "RefreshPages", false);
                foreach (var (width, height) in new[] { (1200, 760), (660, 900), (400, 300) })
                {
                    Layout(content, width, height);
                    var label = language.Id + " lyrics " + width + "x" + height;
                    CaptureFailure(failures, () => CheckMainLayout(window, content, label, true));
                    var list = (ListBox)window.FindName("LyricsLinesList");
                    var lines = list.Items.Cast<object>().Select(item => item.GetType().GetProperty("Text")!.GetValue(item)?.ToString()).ToArray();
                    Check(lines.SequenceEqual(lyrics.Lyrics) && ((TextBlock)window.FindName("LyricsTitleText")).Text == lyrics.Title &&
                        JsonSerializer.Serialize(block.Snapshot) == snapshot,
                        label + ": user lyrics matching interface words were translated.");
                }
                Check(window.Bible.Title == "原始译本名称 导入", language.Id + ": user translation name changed.");
            }
        }
        finally { UiText.SetLanguage(previous); }
        Check(failures.Count == 0, string.Join("\n", failures));
    }

    private static void LanguageMenuSavesWithoutRebuildingLiveContent()
    {
        EnsureApplication();
        var previous = UiText.CurrentLanguage;
        try
        {
            foreach (var context in new[] { "live-scroll", "prepared-lyrics", "prepared-image" })
            {
                Console.WriteLine("CHECK live language context: " + context);
                UiText.SetLanguage("en");
                using var fixture = new Fixture();
                var window = fixture.Window;
                var scripture = window.CurrentPage;
                scripture.DisplayMode = PageDisplayMode.Scroll;
                scripture.FontAdjustment = 12;
                var block = new PassageBlock { BookId = 1, Chapter = 1, StartVerse = 1, EndVerse = 31 };
                window.InsertPassage(block, 0);
                window.CurrentPlan.Name = "原始聚会名 导入";
                var lyrics = new ProjectionPage
                {
                    ContentType = PageContentType.Lyrics, Title = "原始歌名 取消", FontAdjustment = 9,
                    LyricsSelectionEnabled = true, LyricsIncludeBlankLines = true,
                    LyricsPresentation = LyricsPresentation.Subtitle, LyricsPageSize = 3
                };
                // A real line equal to the blank-row UI label must not be translated.
                lyrics.Lyrics.AddRange(["导入", "", "（空行）", "取消", "original lyric العربية", "原始尾句"]);
                lyrics.LyricsSelectedIndices.AddRange([0, 1, 3]);
                var image = new ProjectionPage
                {
                    ContentType = PageContentType.HymnImage, Title = "原始图片名 导入", ImageFileName = "取消.png",
                    ImageMimeType = "image/png", ImageViewMode = ImageViewMode.FitWidth, ImageZoom = 1.25,
                    ImageData = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=")
                };
                window.CurrentPlan.Pages.AddRange([lyrics, image]);
                var projection = new ProjectionWindow(window, true);
                fixture.Projection = projection;
                Set(window, "_projectionWindow", projection);
                Console.WriteLine("CHECK " + context + ": before LoadSnapshot");
                projection.LoadSnapshot(scripture.Id, 0, 120);
                Console.WriteLine("CHECK " + context + ": after LoadSnapshot");
                projection.ToggleBlackout();
                Set(window, "_currentPage", context == "prepared-lyrics" ? lyrics : context == "prepared-image" ? image : scripture);
                Invoke(window, "RefreshPages", false);
                Set(window, "_copiedPage", image.DuplicateForEditing());
                Set(window, "_hasUnsavedSessionChanges", false);
                Set(window, "_hasUnsynchronizedChanges", true);
                Field<Dictionary<Guid, int>>(window, "_editSmallPagePositions")[lyrics.Id] = 2;
                Field<Dictionary<Guid, double>>(window, "_editScrollPositions")[lyrics.Id] = 47;
                var titleInput = (TextBox)window.FindName("SermonNameTextBox");
                var quickInput = (TextBox)window.FindName("QuickReferenceTextBox");
                titleInput.Text = "未提交的聚会名 导入";
                titleInput.Select(2, 3);
                quickInput.Text = "太1:1";
                quickInput.Select(1, 2);

                var content = (FrameworkElement)window.Content;
                // Detached layout remains offscreen. Copy the direction that the
                // real attached root would inherit after each window update.
                content.FlowDirection = window.FlowDirection;
                content.Resources.MergedDictionaries.Add(window.Resources);
                window.Content = null;
                Console.WriteLine("CHECK " + context + ": before initial binding drain");
                DrainBindings();
                Console.WriteLine("CHECK " + context + ": before initial 400x300 layout");
                Layout(content, 400, 300);
                var planReference = window.CurrentPlan;
                var pageReference = window.CurrentPage;
                var plan = JsonSerializer.Serialize(window.CurrentPlan);
                var copied = Field<object>(window, "_copiedPage");
                var copiedJson = JsonSerializer.Serialize(copied);
                var beforeSettings = SettingsExceptLanguage(window.Settings);
                var livePages = Field<IList>(projection, "_livePages").Cast<object>().ToArray();
                var liveSources = livePages.Select(page => JsonSerializer.Serialize(Property<object>(page, "Source"))).ToArray();
                var liveLayouts = livePages.Select(page => Property<object>(page, "ScrollDocument")).ToArray();
                var livePaginated = livePages.Select(page => Property<object>(page, "Paginated")).ToArray();
                var liveSmall = DictionaryState(Field<Dictionary<Guid, int>>(projection, "_smallPagePositions"));
                var liveScroll = DictionaryState(Field<Dictionary<Guid, double>>(projection, "_scrollPositions"));
                var editSmall = DictionaryState(Field<Dictionary<Guid, int>>(window, "_editSmallPagePositions"));
                var editScroll = DictionaryState(Field<Dictionary<Guid, double>>(window, "_editScrollPositions"));
                var liveIndex = Field<int>(projection, "_bigPageIndex");
                var previewState = Field<object>(window, "_livePreviewState");
                var previewContent = ((ContentControl)window.FindName("PreviewContent")).Content;
                var previewScroll = ((ContentControl)window.FindName("PreviewScrollContent")).Content;
                var projectionContent = ((ContentControl)projection.FindName("PassageContent")).Content;
                var projectionScroll = ((ContentControl)projection.FindName("ScrollPassageContent")).Content;
                var pagesList = (ListBox)window.FindName("PagesList");
                var passagesList = (ItemsControl)window.FindName("PassagesList");
                var lyricList = (ListBox)window.FindName("LyricsLinesList");
                var pageItems = pagesList.ItemsSource;
                var passageItems = passagesList.ItemsSource;
                var lyricItems = lyricList.ItemsSource;
                var selectedPage = pagesList.SelectedItem;
                var selectedLyrics = lyricList.SelectedItems.Cast<object>().ToArray();
                var beforeScrollOffsets = ScrollOffsets(content);
                Check(projection.IsBlackout && Field<bool>(window, "_isBlackout"), "Fixture must retain a blacked-out live view.");
                Check(Field<Dictionary<Guid, double>>(projection, "_scrollPositions")[scripture.Id] > 0,
                    "Fixture must contain a genuine nonzero live scroll position.");

                foreach (var option in UiText.SupportedLanguages)
                {
                    var label = context + " -> " + option.Id;
                    Console.WriteLine("CHECK live language menu: " + label);
                    var button = (Button)window.FindName("LanguageButton");
                    var menu = (ContextMenu)Invoke(window, "CreateLanguageMenu", button)!;
                    Check(!menu.IsOpen && menu.Items.Count == 8, label + ": building the menu opened a native popup or lost choices.");
                    var items = menu.Items.Cast<MenuItem>().ToArray();
                    Check(items.Select(item => item.Header?.ToString()).SequenceEqual(UiText.SupportedLanguages.Select(language => language.NativeName)),
                        label + ": native language names changed.");
                    var choice = items.Single(item => Equals(item.Header, option.NativeName));
                    choice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, choice));
                    Console.WriteLine("CHECK " + label + ": before binding drain");
                    DrainBindings();
                    var direction = option.Id == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                    Check(fixture.Store.LoadSettings().UiLanguage == option.Id && UiText.CurrentLanguage == option.Id && window.FlowDirection == direction,
                        label + ": the choice was not applied and saved immediately.");
                    Check(Equals(button.Content, UiText.T("界面语言 ▾")) && Equals(button.ToolTip, UiText.T("选择界面语言，立即生效")) &&
                        Equals(((Button)window.FindName("ImportButton")).Content, UiText.T("导入 ▾")),
                        label + ": existing XAML captions did not update.");
                    Check(window.Title == UiText.F("圣经投影 — {0}", fixture.Bible.Title) &&
                        ((TextBlock)window.FindName("CurrentBibleText")).Text.Contains(fixture.Bible.Title, StringComparison.Ordinal),
                        label + ": programmatic title did not update or the user Bible name was translated.");
                    Check(((TextBlock)window.FindName("StatusText")).Text == UiText.T("界面语言已切换；经文和歌词保持原样。"),
                        label + ": change feedback stayed in the previous language.");
                    Check(ReferenceEquals(planReference, window.CurrentPlan) && ReferenceEquals(pageReference, window.CurrentPage) &&
                        JsonSerializer.Serialize(window.CurrentPlan) == plan && ReferenceEquals(copied, Field<object>(window, "_copiedPage")) &&
                        JsonSerializer.Serialize(copied) == copiedJson && SettingsExceptLanguage(window.Settings) == beforeSettings,
                        label + ": language selection changed model content or unrelated settings.");
                    Check(!Field<bool>(window, "_hasUnsavedSessionChanges") && Field<bool>(window, "_hasUnsynchronizedChanges") &&
                        projection.IsBlackout && Field<bool>(window, "_isBlackout") && Field<int>(projection, "_bigPageIndex") == liveIndex,
                        label + ": dirty, synchronization, page or blackout state changed.");
                    Check(ReferenceEquals(previewState, Field<object>(window, "_livePreviewState")) &&
                        ReferenceEquals(previewContent, ((ContentControl)window.FindName("PreviewContent")).Content) &&
                        ReferenceEquals(previewScroll, ((ContentControl)window.FindName("PreviewScrollContent")).Content) &&
                        ReferenceEquals(projectionContent, ((ContentControl)projection.FindName("PassageContent")).Content) &&
                        ReferenceEquals(projectionScroll, ((ContentControl)projection.FindName("ScrollPassageContent")).Content),
                        label + ": existing preview or projection visuals were rebuilt.");
                    var currentLive = Field<IList>(projection, "_livePages").Cast<object>().ToArray();
                    Check(currentLive.Length == livePages.Length && currentLive.Select((page, index) =>
                        ReferenceEquals(page, livePages[index]) && JsonSerializer.Serialize(Property<object>(page, "Source")) == liveSources[index] &&
                        ReferenceEquals(Property<object>(page, "ScrollDocument"), liveLayouts[index]) &&
                        ReferenceEquals(Property<object>(page, "Paginated"), livePaginated[index])).All(value => value),
                        label + ": live source or layout identity changed.");
                    Check(DictionaryState(Field<Dictionary<Guid, int>>(projection, "_smallPagePositions")) == liveSmall &&
                        DictionaryState(Field<Dictionary<Guid, double>>(projection, "_scrollPositions")) == liveScroll &&
                        DictionaryState(Field<Dictionary<Guid, int>>(window, "_editSmallPagePositions")) == editSmall &&
                        DictionaryState(Field<Dictionary<Guid, double>>(window, "_editScrollPositions")) == editScroll,
                        label + ": a page or scroll position was changed.");
                    Check(ReferenceEquals(pageItems, pagesList.ItemsSource) && ReferenceEquals(passageItems, passagesList.ItemsSource) &&
                        ReferenceEquals(lyricItems, lyricList.ItemsSource) && ReferenceEquals(selectedPage, pagesList.SelectedItem) &&
                        lyricList.SelectedItems.Cast<object>().SequenceEqual(selectedLyrics), label + ": source rows or selection were replaced.");
                    Check(titleInput.Text == "未提交的聚会名 导入" && titleInput.SelectionStart == 2 && titleInput.SelectionLength == 3 &&
                        quickInput.Text == "太1:1" && quickInput.SelectionStart == 1 && quickInput.SelectionLength == 2,
                        label + ": unfinished text input or selection was changed.");
                    Check(((FrameworkElement)projection.FindName("RootGrid")).FlowDirection == FlowDirection.LeftToRight &&
                        ((FrameworkElement)projection.FindName("ProjectionSurface")).FlowDirection == FlowDirection.LeftToRight &&
                        ((FrameworkElement)window.FindName("PreviewSurface")).FlowDirection == FlowDirection.LeftToRight &&
                        projection.FlowDirection == direction && Equals(((Button)projection.FindName("ReturnButton")).Content, UiText.T("返回控制台")),
                        label + ": operator language or protected content direction is wrong.");
                    if (context == "live-scroll")
                    {
                        var maximum = Property<double>(previewState, "MaximumScroll");
                        var position = Property<double>(previewState, "ScrollPosition");
                        var percent = maximum <= 0 ? 100 : (int)Math.Round(position / maximum * 100);
                        Check(((TextBlock)window.FindName("PreviewPageIndicator")).Text == UiText.F("滚动 {0}%", percent),
                            label + ": existing scroll indicator stayed in the old language.");
                    }
                    if (context == "prepared-lyrics")
                    {
                        var displayed = lyricList.Items.Cast<object>().Select(row => Property<string>(row, "Text")).ToArray();
                        Check(displayed.SequenceEqual(["导入", UiText.T("（空行）"), "（空行）", "取消", "original lyric العربية", "原始尾句"]),
                            label + ": blank-row UI or actual lyric text was mistranslated.");
                        Check(((TextBlock)window.FindName("LyricsCountText")).Text == UiText.F("共 {0} 行 · 已选 {1} 行", 6, 3),
                            label + ": selected lyric count did not update.");
                    }
                    var renderedPageRows = pagesList.Items.Cast<ProjectionPageRow>().ToArray();
                    Check(renderedPageRows.All(row => row.Title == UiText.F("第 {0} 页", row.Number)) &&
                        renderedPageRows.Single(row => row.Page.Id == image.Id).Summary.Contains(UiText.T("适合宽度"), StringComparison.Ordinal),
                        label + ": cached page summaries did not refresh.");
                    content.FlowDirection = window.FlowDirection;
                    Console.WriteLine("CHECK " + label + ": before 400x300 layout");
                    Layout(content, 400, 300);
                    CheckMainLayout(window, content, label + " 400x300", context == "prepared-lyrics");
                    var boundLabels = Visual(content).OfType<TextBlock>().Where(text => text.DataContext is ProjectionPageRow &&
                        BindingOperations.GetBindingExpression(text, TextBlock.TextProperty)?.ParentBinding.Path.Path is "Title" or "Summary").ToArray();
                    Check(boundLabels.Length > 0 && boundLabels.All(text => text.Text ==
                        (BindingOperations.GetBindingExpression(text, TextBlock.TextProperty)!.ParentBinding.Path.Path == "Title"
                            ? ((ProjectionPageRow)text.DataContext).Title : ((ProjectionPageRow)text.DataContext).Summary)),
                        label + ": existing page row bindings did not receive change notifications.");
                    Check(ScrollOffsets(content) == beforeScrollOffsets, label + ": a list or preview was scrolled by the language refresh.");
                    var reopenedMenu = (ContextMenu)Invoke(window, "CreateLanguageMenu", button)!;
                    Check(reopenedMenu.Items.Cast<MenuItem>().Single(item => item.IsChecked).Header?.ToString() == option.NativeName &&
                        reopenedMenu.FlowDirection == direction, label + ": the next menu lost the current check mark or direction.");
                    var futurePicker = new PassagePickerWindow(fixture.Bible);
                    Check(futurePicker.FlowDirection == direction && futurePicker.Title == UiText.F("选择经文 — {0}", fixture.Bible.Title),
                        label + ": a newly opened auxiliary window used the previous language.");
                    futurePicker.Close();
                    Console.WriteLine("CHECK live language complete: " + label);
                }
                UiText.Initialize(fixture.Store.LoadSettings().UiLanguage, "zh-CN");
                Check(UiText.CurrentLanguage == UiText.SupportedLanguages[^1].Id, "The applied choice was not retained for the next start.");
            }
        }
        finally { UiText.SetLanguage(previous); }
    }

    private static void DrainBindings() => TestApplication.DrainBindings();
    private static string SettingsExceptLanguage(DisplaySettings settings)
    {
        var node = JsonSerializer.SerializeToNode(settings)!.AsObject();
        node.Remove(nameof(DisplaySettings.UiLanguage));
        return node.ToJsonString();
    }
    private static string DictionaryState<T>(Dictionary<Guid, T> values) => JsonSerializer.Serialize(values.OrderBy(pair => pair.Key));
    private static string ScrollOffsets(DependencyObject root) => JsonSerializer.Serialize(Visual(root).OfType<ScrollViewer>()
        .Select(scroll => new { scroll.Name, scroll.VerticalOffset, scroll.HorizontalOffset }));
    private static T Property<T>(object target, string name) => (T)target.GetType().GetProperty(name)!.GetValue(target)!;

    private static void CheckMainLayout(MainWindow window, FrameworkElement root, string label, bool lyrics)
    {
        var viewport = (ScrollViewer)window.FindName("UiViewport");
        Check(viewport.ScrollableWidth < 0.75 && viewport.ScrollableHeight < 0.75, label + ": outer viewport needs scrolling.");
        foreach (var name in new[] { "LanguageButton", "BibleImportReportButton", "SermonNameTextBox", "PagesList", "PreviewBorder", "GoLiveButton", "PreviousPrimaryButton", "NextPrimaryButton" })
            Inside((FrameworkElement)window.FindName(name), root, label + ": " + name);
        if (lyrics)
            foreach (var name in new[] { "LyricsLinesList", "LyricsIncludeBlankCheck", "LyricsClearSelectionButton", "LyricsSubtitleRadio" })
                Inside((FrameworkElement)window.FindName(name), root, label + ": " + name);
        else Inside((FrameworkElement)window.FindName("QuickReferenceTextBox"), root, label + ": quick reference");
        foreach (var button in Visual(root).OfType<Button>().Where(EffectivelyVisible))
        {
            Inside(button, root, label + ": button " + button.Content);
            if (button.Content is not string text || string.IsNullOrWhiteSpace(text)) continue;
            var available = button.ActualWidth - button.Padding.Left - button.Padding.Right - button.BorderThickness.Left - button.BorderThickness.Right;
            var rendered = Visual(button).OfType<TextBlock>().FirstOrDefault(block => block.Text == text);
            if (rendered is not null && rendered.TextWrapping != TextWrapping.NoWrap)
            {
                Check(rendered.ActualWidth <= available + 1.5 && rendered.DesiredSize.Height <= rendered.ActualHeight + 1.5,
                    label + ": wrapped button label clipped: " + text + " (desired " + rendered.DesiredSize + ", actual " + rendered.RenderSize + ")");
                Inside(rendered, button, label + ": wrapped label " + text);
            }
            else
            {
                var measure = MeasureText(text, button.FontSize, button.FontFamily, button.FontWeight, button.FontStyle, button.FlowDirection);
                Check(measure.Width <= available + 1.5, label + ": button label clipped: " + text +
                    " (needs " + measure.Width.ToString("F1") + ", has " + available.ToString("F1") + ")");
            }
        }
        var previewTitle = Visual(root).OfType<TextBlock>().FirstOrDefault(text => text.Text == UiText.T("投影预览"));
        Check(previewTitle is not null && previewTitle.ActualWidth >= 70, label + ": projection preview title was squeezed away.");
        if (previewTitle!.TextWrapping == TextWrapping.NoWrap)
            Check(MeasureText(previewTitle.Text, previewTitle.FontSize, previewTitle.FontFamily, previewTitle.FontWeight,
                previewTitle.FontStyle, previewTitle.FlowDirection).Width <= previewTitle.ActualWidth + 1.5,
                label + ": projection preview title was clipped.");
    }

    private static Size MeasureText(string text, double fontSize, FontFamily fontFamily, FontWeight weight, FontStyle style, FlowDirection direction)
    {
        var measure = new TextBlock { Text = text, FontSize = fontSize, FontFamily = fontFamily, FontWeight = weight,
            FontStyle = style, FlowDirection = direction };
        measure.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return measure.DesiredSize;
    }

    private static bool EffectivelyVisible(FrameworkElement element)
    {
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
            if (current is FrameworkElement framework && framework.Visibility != Visibility.Visible) return false;
        return true;
    }
    private static void CaptureFailure(List<string> failures, Action check)
    {
        try { check(); } catch (InvalidOperationException exception) { failures.Add(exception.Message); }
    }
    private static void Layout(FrameworkElement root, int width, int height)
    {
        for (var i = 0; i < 5; i++) { root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout(); }
    }
    private static void Inside(FrameworkElement element, FrameworkElement root, string label)
    {
        var rect = element.TransformToAncestor(root).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        Check(element.ActualWidth > 0 && element.ActualHeight > 0 && rect.Left >= -0.75 && rect.Top >= -0.75 &&
            rect.Right <= root.ActualWidth + 0.75 && rect.Bottom <= root.ActualHeight + 0.75, label + " outside viewport: " + rect);
    }
    private static IEnumerable<DependencyObject> Visual(DependencyObject root)
    {
        yield return root;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Visual(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
    private static void Screenshot(FrameworkElement root, string name, int width, int height)
    {
        var directory = Path.Combine(FindRoot(), "tests", "ScriptureCompare.App.Tests", "obj", "localization-main-screenshots");
        Directory.CreateDirectory(directory);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(directory, name)); encoder.Save(stream);
    }
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
    private static void Set(object target, string name, object value) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    private static object? Invoke(object target, string name, params object[] values) => target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(target, values);
    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "ScriptureCompare.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository not found.");
    }
    private static void EnsureApplication() { if (Application.Current is null) { var app = new TestApplication(); app.InitializeComponent(); } }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private sealed class Fixture : IDisposable
    {
        public Fixture()
        {
            var directory = Path.Combine(FindRoot(), "tests", "ScriptureCompare.App.Tests", "obj", "main-localization", Guid.NewGuid().ToString("N"));
            Store = new LocalDataStore(directory);
            Bible = new NamedBible(SpbBible.Load(Path.Combine(FindRoot(), "data", "CHI_US_corrected.spb")), "原始译本名称 导入");
            Window = new MainWindow(Bible, Store, new DisplaySettings(), new HymnLibraryService(Path.Combine(directory, "hymns")));
        }
        public LocalDataStore Store { get; }
        public IBible Bible { get; }
        public MainWindow Window { get; }
        public ProjectionWindow? Projection { get; set; }
        public void Dispose() { Set(Window, "_allowClose", true); Projection?.Close(); Window.Close(); }
    }
}
