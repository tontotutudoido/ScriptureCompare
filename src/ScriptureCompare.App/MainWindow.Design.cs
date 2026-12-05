using System.Windows;
using ScriptureCompare.Core;
using Forms = System.Windows.Forms;

namespace ScriptureCompare.App;

public partial class MainWindow
{
    private void UpdateProjectionAction()
    {
        var hasSecondDisplay = Forms.Screen.AllScreens.Length > 1;
        GoLiveButton.Content = UiText.T(hasSecondDisplay ? "一键投屏" : "单屏全屏");
        DisplayModeText.Text = UiText.T(hasSecondDisplay ? "多显示器" : "单显示器");
    }

    private void PrimaryProjection_Click(object sender, RoutedEventArgs e) =>
        OpenProjection(singleScreen: Forms.Screen.AllScreens.Length < 2);

    private void EditMeetingName_Click(object sender, RoutedEventArgs e)
    {
        SermonNameTextBox.Focus();
        SermonNameTextBox.SelectAll();
    }

    private void RefreshEmptyBiblePresentation()
    {
        EditorHeadingText.Text = UiText.T(_currentPage.ContentType switch
        {
            PageContentType.Lyrics => "歌词",
            PageContentType.HymnImage => "歌篇图片",
            _ => "经文"
        });
        var hasBible = _bible.Books.Count > 0;
        EmptyBibleTitle.Text = UiText.T(hasBible ? "还没有经文" : "尚未导入译本");
        EmptyBibleImportButton.Content = UiText.T("导入译本");
        EmptyBibleImportButton.Visibility = hasBible ? Visibility.Collapsed : Visibility.Visible;
        EmptyPassageHint.Visibility = hasBible ? Visibility.Visible : Visibility.Collapsed;
        EmptyPassageAddButton.Visibility = hasBible ? Visibility.Visible : Visibility.Collapsed;
        AddPassageButton.Visibility = hasBible && _currentPage.ContentType == PageContentType.Scripture &&
            _currentPage.Passages.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AppearanceTextColor_Click(object sender, RoutedEventArgs e) => TextColor_Click(sender, e);

    private void AppearanceBackgroundColor_Click(object sender, RoutedEventArgs e) => BackgroundColor_Click(sender, e);
}
