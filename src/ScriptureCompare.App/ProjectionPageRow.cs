using System.Linq;
using System.Windows.Media;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

public sealed class ProjectionPageRow
{
    public ProjectionPageRow(ProjectionPage page, int number, SpbBible bible, bool isLive)
    {
        Page = page;
        Number = number;
        Summary = page.ContentType == PageContentType.Lyrics
            ? $"{page.Title} · {page.Lyrics.Count}句"
            : page.ContentType == PageContentType.HymnImage
                ? $"{page.Title} · {(page.ImageViewMode == ImageViewMode.FitHeight ? "适合高度" : "适合宽度")} · {page.ImageZoom:P0}"
            : page.Passages.Count == 0
                ? "空白页"
                : string.Join("；", page.Passages.Take(2).Select(block => bible.Resolve(block).Reference)) +
                  (page.Passages.Count > 2 ? $" 等{page.Passages.Count}处" : string.Empty);
        IsLive = isLive;
    }

    public ProjectionPage Page { get; }

    public int Number { get; }

    public string Title => $"第 {Number} 页";

    public string Summary { get; }

    public string ContentLabel => Page.ContentType == PageContentType.Lyrics ? "歌词"
        : Page.ContentType == PageContentType.HymnImage ? "歌篇" : string.Empty;

    public string PaginatedLabel => Page.ContentType == PageContentType.HymnImage ? "适高" : "分页";

    public string ScrollLabel => Page.ContentType == PageContentType.HymnImage ? "适宽" : "滚动";

    public System.Windows.Visibility ModeSwitchVisibility => Page.ContentType == PageContentType.HymnImage ||
        (Page.ContentType == PageContentType.Lyrics && Page.LyricsSelectionEnabled)
        ? System.Windows.Visibility.Collapsed
        : System.Windows.Visibility.Visible;

    private PageDisplayMode EffectiveMode => Page.ContentType == PageContentType.HymnImage
        ? PageDisplayMode.Scroll
        : Page.DisplayMode;

    public Brush PaginatedBackground => EffectiveMode == PageDisplayMode.Paginated
        ? new SolidColorBrush(Color.FromRgb(49, 94, 251))
        : new SolidColorBrush(Color.FromRgb(231, 234, 240));

    public Brush PaginatedForeground => EffectiveMode == PageDisplayMode.Paginated ? Brushes.White : Brushes.DimGray;

    public Brush ScrollBackground => EffectiveMode == PageDisplayMode.Scroll
        ? new SolidColorBrush(Color.FromRgb(49, 94, 251))
        : new SolidColorBrush(Color.FromRgb(231, 234, 240));

    public Brush ScrollForeground => EffectiveMode == PageDisplayMode.Scroll ? Brushes.White : Brushes.DimGray;

    public bool IsLive { get; }

    public string LiveLabel => IsLive ? "● 二屏正在显示" : string.Empty;
}
