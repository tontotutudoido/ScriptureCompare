using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ScriptureCompare.Core;
using Forms = System.Windows.Forms;

namespace ScriptureCompare.App;

public partial class MainWindow
{
    private void LanguageMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        var menu = CreateLanguageMenu(button);
        button.ContextMenu = menu;
        menu.IsOpen = true;
    }

    internal ContextMenu CreateLanguageMenu(Button button)
    {
        var menu = new ContextMenu { PlacementTarget = button, FontSize = 16 };
        UiText.ApplyDirection(menu);
        foreach (var language in UiText.SupportedLanguages)
        {
            var item = new MenuItem
            {
                Header = language.NativeName,
                IsCheckable = true,
                IsChecked = UiText.CurrentLanguage == language.Id
            };
            item.Click += (_, _) =>
            {
                _settings.UiLanguage = language.Id;
                _store.SaveSettings(_settings);
                menu.IsOpen = false;
                UiText.SetLanguage(language.Id);
                RefreshInterfaceLanguage();
                UiText.ApplyDirection(menu);
                foreach (var choice in menu.Items.OfType<MenuItem>())
                    choice.IsChecked = Equals(choice.Header, language.NativeName);
                StatusText.Text = UiText.T("界面语言已切换；经文和歌词保持原样。");
            };
            menu.Items.Add(item);
        }
        return menu;
    }

    private void UpdateDisplayRecommendationText()
    {
        var screen = PreferredProjectionScreen();
        DisplayRecommendationText.Text = Forms.Screen.AllScreens.Length > 1
            ? UiText.F("检测到 {0} 个显示区域 · 二屏 {1}×{2}", Forms.Screen.AllScreens.Length, screen.Bounds.Width, screen.Bounds.Height)
            : UiText.F("检测到 1 个显示区域 · {0}×{1}，推荐单屏全屏", screen.Bounds.Width, screen.Bounds.Height);
    }

    private void RefreshInterfaceLanguage()
    {
        UiText.ApplyDirection(this);
        UpdateActiveBibleUi();
        RefreshEmptyBiblePresentation();
        UpdateDisplayRecommendationText();
        // Notify existing rows instead of reloading lists, moving selections or
        // rebuilding any editor preview / frozen projection snapshot.
        foreach (var row in PagesList.Items.OfType<ProjectionPageRow>()) row.RefreshLanguage();
        foreach (var row in LyricsLinesList.Items.OfType<LyricLineRow>()) row.RefreshLanguage();
        UpdateLyricsCount();
        UpdatePreviewControls();
        UpdateProjectionStatus();
        var previewMode = _currentPage.Id == _livePageId && _livePreviewState is not null
            ? _livePreviewState.Mode : EffectiveMode(_currentPage);
        if (previewMode == PageDisplayMode.Scroll)
            PreviewPageIndicator.Text = UiText.F("滚动 {0}%", _previewScrollPercentage);
        _projectionWindow?.RefreshInterfaceLanguage();
    }
}
