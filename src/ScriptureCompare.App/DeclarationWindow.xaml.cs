using System;
using System.Windows;
using System.Windows.Input;

namespace ScriptureCompare.App;

public partial class DeclarationWindow : Window
{
    private readonly DeclarationNotice _notice;

    public DeclarationWindow(DeclarationNotice notice)
    {
        _notice = notice ?? throw new ArgumentNullException(nameof(notice));
        InitializeComponent();
        DialogTheme.Apply(this);
        UiText.ApplyDirection(this);
        SourceInitialized += (_, _) =>
        {
            var resize = DialogResizeScaling.FitAndAttach(this, ContentScroll, ContentRoot, 660, 530);
            resize.KeepDefaultScale = true;
        };
    }

    private void GitHub_Click(object sender, RoutedEventArgs e) => OpenLink(_notice.OpenGitHub);
    private void BibleList_Click(object sender, RoutedEventArgs e) => OpenLink(_notice.OpenBibleList);

    private void OpenLink(Action action)
    {
        try { action(); }
        catch (Exception)
        {
            NoticeErrorText.Text = UiText.T("无法打开链接，请在浏览器中打开上面的地址。");
            NoticeErrorText.Visibility = Visibility.Visible;
        }
    }

    private void Acknowledge_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _notice.Acknowledge();
            DialogResult = true;
        }
        catch (Exception)
        {
            NoticeErrorText.Text = UiText.T("暂时无法保存确认，请稍后重试。");
            NoticeErrorText.Visibility = Visibility.Visible;
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        Close();
        e.Handled = true;
    }
}
