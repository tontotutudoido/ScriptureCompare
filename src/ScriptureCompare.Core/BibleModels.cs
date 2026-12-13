namespace ScriptureCompare.Core;

public enum Testament
{
    Old,
    New,
    Other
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
    public string Code { get; init; } = string.Empty;

    public Testament Testament { get; init; } = Id is >= 1 and <= 39 ? Testament.Old
        : Id is >= 40 and <= 66 ? Testament.New : Testament.Other;
}

// A USFM verse bridge is one indivisible piece of text (for example 6-8).
public sealed record BibleVerse(int Number, string Text, int? LastNumber = null)
{
    public int EndNumber => LastNumber ?? Number;
    public string Label => EndNumber == Number ? Number.ToString() : $"{Number}-{EndNumber}";
}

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

/// <summary>The selected text remains independent of later active translation changes.</summary>
public sealed record PassageSnapshot(string BibleTitle, string BibleAbbreviation, PassageSelection Selection)
{
    public PassageSnapshot DeepClone() => new(BibleTitle, BibleAbbreviation,
        Selection with { Book = Selection.Book with { }, Verses = Selection.Verses.Select(verse => verse with { }).ToArray() });
}

public sealed class PassageBlock
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public int BookId { get; set; }

    public int Chapter { get; set; }

    public int StartVerse { get; set; }

    public int EndVerse { get; set; }

    public PassageSnapshot? Snapshot { get; set; }

    public PassageSelection Resolve(IBible fallback) => Snapshot?.Selection ?? fallback.Resolve(this);

    // Only new selections capture the active translation. Existing selections keep their source text.
    public void Capture(IBible bible)
    {
        ArgumentNullException.ThrowIfNull(bible);
        Snapshot ??= new PassageSnapshot(bible.Title, bible.Abbreviation, bible.Resolve(this)).DeepClone();
    }

    public PassageBlock Clone() => new()
    {
        Id = Id,
        BookId = BookId,
        Chapter = Chapter,
        StartVerse = StartVerse,
        EndVerse = EndVerse,
        Snapshot = Snapshot?.DeepClone()
    };

    public PassageBlock DuplicateForEditing() => new()
    {
        BookId = BookId,
        Chapter = Chapter,
        StartVerse = StartVerse,
        EndVerse = EndVerse,
        Snapshot = Snapshot?.DeepClone()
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
    public const double MinImageZoom = 0.5d;
    public const double MaxImageZoom = 8d;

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
        Passages = Passages.Select(block => block.DuplicateForEditing()).ToList(),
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
