using System.ComponentModel;
using System.Linq;
using System.Windows.Media;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

public sealed class ProjectionPageRow : INotifyPropertyChanged
{
    private readonly string _scriptureReferences;

    public ProjectionPageRow(ProjectionPage page, int number, IBible bible, bool isLive)
    {
        Page = page;
        Number = number;
        _scriptureReferences = page.ContentType == PageContentType.Scripture
            ? string.Join("；", page.Passages.Take(2).Select(block => block.Resolve(bible).Reference))
            : string.Empty;
        Summary = CreateSummary();
        IsLive = isLive;
    }

    public ProjectionPage Page { get; }

    public int Number { get; }

    public string Title => UiText.F("第 {0} 页", Number);

    public string Summary { get; private set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void RefreshLanguage()
    {
        // Keep the row, source references and page objects in place so language
        // changes cannot disturb list selection or resolve a different Bible.
        Summary = CreateSummary();
        foreach (var property in new[] { nameof(Title), nameof(Summary), nameof(ContentLabel),
                     nameof(PaginatedLabel), nameof(ScrollLabel), nameof(LiveLabel),
                     nameof(IsPaginatedSelected), nameof(IsScrollSelected) })
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }

    private string CreateSummary() => Page.ContentType == PageContentType.Lyrics
        ? UiText.F("{0} · {1}句", Page.Title, Page.Lyrics.Count)
        : Page.ContentType == PageContentType.HymnImage
            ? $"{Page.Title} · {(Page.ImageViewMode == ImageViewMode.FitHeight ? UiText.T("适合高度") : UiText.T("适合宽度"))} · {Page.ImageZoom:P0}"
        : Page.Passages.Count == 0
            ? UiText.T("空白页")
            : _scriptureReferences + (Page.Passages.Count > 2 ? UiText.F(" 等{0}处", Page.Passages.Count) : string.Empty);

    public string ContentLabel => Page.ContentType == PageContentType.Lyrics ? UiText.T("歌词")
        : Page.ContentType == PageContentType.HymnImage ? UiText.T("歌篇") : string.Empty;

    public string PaginatedLabel => Page.ContentType == PageContentType.HymnImage ? UiText.T("适高") : UiText.T("分页");

    public string ScrollLabel => Page.ContentType == PageContentType.HymnImage ? UiText.T("适宽") : UiText.T("滚动");

    public System.Windows.Visibility ModeSwitchVisibility => Page.ContentType == PageContentType.HymnImage ||
        (Page.ContentType == PageContentType.Lyrics && Page.LyricsSelectionEnabled)
        ? System.Windows.Visibility.Collapsed
        : System.Windows.Visibility.Visible;

    private PageDisplayMode EffectiveMode => Page.ContentType == PageContentType.HymnImage
        ? PageDisplayMode.Scroll
        : Page.DisplayMode;

    public bool IsPaginatedSelected => EffectiveMode == PageDisplayMode.Paginated;

    public bool IsScrollSelected => EffectiveMode == PageDisplayMode.Scroll;

    public Brush PaginatedBackground => IsPaginatedSelected
        ? new SolidColorBrush(Color.FromRgb(238, 245, 255))
        : new SolidColorBrush(Color.FromRgb(250, 251, 253));

    public Brush PaginatedForeground => IsPaginatedSelected
        ? new SolidColorBrush(Color.FromRgb(0, 122, 255))
        : new SolidColorBrush(Color.FromRgb(75, 85, 99));

    public Brush ScrollBackground => IsScrollSelected
        ? new SolidColorBrush(Color.FromRgb(238, 245, 255))
        : new SolidColorBrush(Color.FromRgb(250, 251, 253));

    public Brush ScrollForeground => IsScrollSelected
        ? new SolidColorBrush(Color.FromRgb(0, 122, 255))
        : new SolidColorBrush(Color.FromRgb(75, 85, 99));

    public bool IsLive { get; }

    public string LiveLabel => IsLive ? UiText.T("● 二屏正在显示") : string.Empty;
}
