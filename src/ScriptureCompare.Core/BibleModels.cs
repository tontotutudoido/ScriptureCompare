namespace ScriptureCompare.Core;

public enum Testament
{
    Old,
    New
}

public enum PageDisplayMode
{
    Paginated,
    Scroll
}

public enum PageContentType
{
    Scripture,
    Lyrics,
    HymnImage
}

public enum LyricsPresentation
{
    Normal,
    Subtitle
}

public enum ImageViewMode
{
    FitHeight,
    FitWidth
}

public sealed record BookInfo(int Id, string Name, int ChapterCount)
{
    public Testament Testament => Id <= 39 ? Testament.Old : Testament.New;
}

public sealed record BibleVerse(int Number, string Text);

public sealed record PassageSelection(
    BookInfo Book,
    int Chapter,
    int StartVerse,
    int EndVerse,
    IReadOnlyList<BibleVerse> Verses)
{
    public bool IsSingleVerse => StartVerse == EndVerse;

    public string Reference => IsSingleVerse
        ? $"{Book.Name} {Chapter}:{StartVerse}"
        : $"{Book.Name} {Chapter}:{StartVerse}-{EndVerse}";
}

public sealed class PassageBlock
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public int BookId { get; set; }

    public int Chapter { get; set; }

    public int StartVerse { get; set; }

    public int EndVerse { get; set; }

    public PassageBlock Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Chapter = Chapter,
        StartVerse = StartVerse,
        EndVerse = EndVerse
    };
}

public sealed class ComparisonPlan
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Name { get; set; } = "未命名方案";

    public List<PassageBlock> Passages { get; init; } = [];

    public List<ProjectionPage> Pages { get; init; } = [];

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
}

public sealed class ProjectionPage
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public List<PassageBlock> Passages { get; init; } = [];

    public PageContentType ContentType { get; set; } = PageContentType.Scripture;

    public string Title { get; set; } = string.Empty;

    public List<string> Lyrics { get; init; } = [];

    // Older meeting files have no selection state and retain their original paging behavior.
    public bool LyricsSelectionEnabled { get; set; }

    public List<int> LyricsSelectedIndices { get; init; } = [];

    // The intended number of lines per page stays unchanged on a short end page.
    // Zero is the backwards-compatible fallback to the current selection count.
    public int LyricsPageSize { get; set; }

    public bool LyricsIncludeBlankLines { get; set; }

    public LyricsPresentation LyricsPresentation { get; set; }

    public string ImageFileName { get; set; } = string.Empty;

    public string ImageMimeType { get; set; } = string.Empty;

    public byte[] ImageData { get; set; } = [];

    public ImageViewMode ImageViewMode { get; set; } = ImageViewMode.FitHeight;

    public double ImageZoom { get; set; } = 1d;

    public PageDisplayMode DisplayMode { get; set; } = PageDisplayMode.Paginated;

    public double FontAdjustment { get; set; }

    public ProjectionPage Clone() => new()
    {
        Id = Id,
        ContentType = ContentType,
        Title = Title,
        DisplayMode = DisplayMode,
        FontAdjustment = FontAdjustment,
        Passages = Passages.Select(block => block.Clone()).ToList(),
        Lyrics = Lyrics.ToList(),
        LyricsSelectionEnabled = LyricsSelectionEnabled,
        LyricsSelectedIndices = LyricsSelectedIndices.ToList(),
        LyricsPageSize = LyricsPageSize,
        LyricsIncludeBlankLines = LyricsIncludeBlankLines,
        LyricsPresentation = LyricsPresentation,
        ImageFileName = ImageFileName,
        ImageMimeType = ImageMimeType,
        ImageData = ImageData.ToArray(),
        ImageViewMode = ImageViewMode,
        ImageZoom = ImageZoom
    };

    /// <summary>
    /// Creates an independent editable copy with fresh page and passage IDs.
    /// Live projection snapshots use <see cref="Clone"/> instead.
    /// </summary>
    public ProjectionPage DuplicateForEditing() => new()
    {
        ContentType = ContentType,
        Title = Title,
        DisplayMode = DisplayMode,
        FontAdjustment = FontAdjustment,
        Passages = Passages.Select(block => new PassageBlock
        {
            BookId = block.BookId,
            Chapter = block.Chapter,
            StartVerse = block.StartVerse,
            EndVerse = block.EndVerse
        }).ToList(),
        Lyrics = Lyrics.ToList(),
        LyricsSelectionEnabled = LyricsSelectionEnabled,
        LyricsSelectedIndices = LyricsSelectedIndices.ToList(),
        LyricsPageSize = LyricsPageSize,
        LyricsIncludeBlankLines = LyricsIncludeBlankLines,
        LyricsPresentation = LyricsPresentation,
        ImageFileName = ImageFileName,
        ImageMimeType = ImageMimeType,
        ImageData = ImageData.ToArray(),
        ImageViewMode = ImageViewMode,
        ImageZoom = ImageZoom
    };
}
