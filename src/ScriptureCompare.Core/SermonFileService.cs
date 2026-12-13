using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScriptureCompare.Core;

/// <summary>
/// Reads and writes the page-oriented v0.8 projection document. Appearance is
/// intentionally device-local; a file contains only the ordered projection pages.
/// </summary>
public sealed class SermonFileService
{
    public const string FileExtension = ".scsermon";
    private const string FormatName = "ScriptureCompare.Sermon";
    // Version 6 preserves source book identifiers beyond the legacy 66-book IDs.
    private const int CurrentFormatVersion = 6;
    private const int SnapshotFormatVersion = 5;
    private const int LyricsFormatVersion = 4;
    private const int PreviousFormatVersion = 3;
    private const long MaximumFileBytes = 150 * 1024 * 1024;
    private const int MaximumPages = 1000;
    private const int MaximumPassages = 5000;
    private const int MaximumLyrics = 20000;
    private const long MaximumSnapshotTextCharacters = 20_000_000;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public void Export(string path, ComparisonPlan plan)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Pages.Count == 0) throw new InvalidDataException("投影文件至少需要保留一页。");

        var document = new SermonDocument
        {
            Format = FormatName,
            FormatVersion = plan.Pages.Any(page => page.Passages.Any(block => block.BookId is < 1 or > 66))
                ? CurrentFormatVersion
                : plan.Pages.Any(page => page.Passages.Any(block => block.Snapshot is not null))
                ? SnapshotFormatVersion
                : plan.Pages.Any(UsesNewLyricsFeatures) ? LyricsFormatVersion : PreviousFormatVersion,
            CreatedWith = "ScriptureCompare 1.0",
            Title = string.IsNullOrWhiteSpace(plan.Name) ? "当前聚会" : plan.Name.Trim(),
            ExportedAt = DateTimeOffset.Now,
            Pages = plan.Pages.Select(ToDocument).ToList()
        };

        long snapshotCharacters = 0;
        foreach (var passage in document.Pages.SelectMany(page => page.Passages))
        {
            if (passage.Snapshot is not null) ValidateSnapshot(passage, ref snapshotCharacters);
            else if (document.FormatVersion >= SnapshotFormatVersion)
                throw new InvalidDataException("新版投影文件的经文必须完整保留正文快照，请重新选择未捕获的经文后导出。");
        }
        foreach (var page in document.Pages.Where(page => page.ContentType == PageContentType.HymnImage))
            ValidateImageZoom(page.ImageZoom);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(document, JsonOptions);
        if (bytes.Length > MaximumFileBytes)
            throw new InvalidDataException("投影文件总量超过 150MB，无法导出。");

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException("无法确定投影文件目录。");
        Directory.CreateDirectory(directory);
        var temporaryPath = fullPath + ".tmp";
        File.WriteAllBytes(temporaryPath, bytes);
        File.Move(temporaryPath, fullPath, true);
    }

    private static bool UsesNewLyricsFeatures(ProjectionPage page) =>
        page.LyricsSelectionEnabled || page.LyricsSelectedIndices.Count > 0 || page.LyricsPageSize > 0 || page.LyricsIncludeBlankLines ||
        page.LyricsPresentation != LyricsPresentation.Normal ||
        page.Lyrics.Any(string.IsNullOrWhiteSpace);

    public SermonImportResult Import(string path, IBible bible)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(bible);
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("找不到所选投影文件。", path);
        if (info.Length <= 0 || info.Length > MaximumFileBytes)
            throw new InvalidDataException("投影文件为空或大小异常。");

        SermonDocument document;
        try
        {
            document = JsonSerializer.Deserialize<SermonDocument>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidDataException("投影文件内容为空。");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("投影文件格式损坏，无法读取。", exception);
        }

        ValidateDocument(document, bible);
        return new SermonImportResult(document.Title.Trim(), document.Pages.Select(page => FromDocument(page, bible)).ToArray());
    }

    private static ProjectionPage FromDocument(SermonPageDocument source, IBible bible)
    {
        var page = new ProjectionPage
        {
            ContentType = source.ContentType,
            Title = source.Title.Trim(),
            DisplayMode = source.DisplayMode,
            FontAdjustment = source.FontAdjustment,
            ImageFileName = source.ImageFileName,
            ImageMimeType = source.ImageMimeType,
            ImageData = source.ImageData.ToArray(),
            ImageViewMode = source.ImageViewMode,
            ImageZoom = source.ImageZoom,
            LyricsSelectionEnabled = source.LyricsSelectionEnabled,
            LyricsPageSize = source.LyricsPageSize,
            LyricsIncludeBlankLines = source.LyricsIncludeBlankLines,
            LyricsPresentation = source.LyricsPresentation
        };
        page.Lyrics.AddRange(source.Lyrics);
        page.LyricsSelectedIndices.AddRange(source.LyricsSelectedIndices);
        foreach (var passage in source.Passages)
        {
            var block = new PassageBlock
            {
                BookId = passage.BookId,
                Chapter = passage.Chapter,
                StartVerse = passage.StartVerse,
                EndVerse = passage.EndVerse,
                Snapshot = passage.Snapshot?.DeepClone()
            };
            block.Capture(bible);
            page.Passages.Add(block);
        }
        return page;
    }

    private static SermonPageDocument ToDocument(ProjectionPage page) => new()
    {
        ContentType = page.ContentType,
        Title = page.Title,
        DisplayMode = page.DisplayMode,
        FontAdjustment = page.FontAdjustment,
        Lyrics = page.Lyrics.ToList(),
        LyricsSelectionEnabled = page.LyricsSelectionEnabled,
        LyricsSelectedIndices = page.LyricsSelectedIndices.ToList(),
        LyricsPageSize = page.LyricsPageSize,
        LyricsIncludeBlankLines = page.LyricsIncludeBlankLines,
        LyricsPresentation = page.LyricsPresentation,
        ImageFileName = page.ImageFileName,
        ImageMimeType = page.ImageMimeType,
        ImageData = page.ImageData.ToArray(),
        ImageViewMode = page.ImageViewMode,
        ImageZoom = page.ImageZoom,
        Passages = page.Passages.Select(block => new SermonPassageDocument
        {
            BookId = block.BookId,
            Chapter = block.Chapter,
            StartVerse = block.StartVerse,
            EndVerse = block.EndVerse,
            Snapshot = block.Snapshot
        }).ToList()
    };

    private static void ValidateDocument(SermonDocument document, IBible bible)
    {
        if (!string.Equals(document.Format, FormatName, StringComparison.Ordinal) ||
            document.FormatVersion is not (PreviousFormatVersion or LyricsFormatVersion or SnapshotFormatVersion or CurrentFormatVersion))
            throw new InvalidDataException("这不是受支持的圣经投影文件版本。");
        if (string.IsNullOrWhiteSpace(document.Title) || document.Title.Length > 120)
            throw new InvalidDataException("名称为空或过长。");
        if (document.Pages is null || document.Pages.Count is < 1 or > MaximumPages)
            throw new InvalidDataException("投影页面数量异常。");

        var passageCount = 0;
        var lyricCount = 0;
        long imageBytes = 0;
        long snapshotCharacters = 0;
        foreach (var page in document.Pages)
        {
            if (page is null || page.Passages is null || page.Lyrics is null || page.LyricsSelectedIndices is null || page.ImageData is null)
                throw new InvalidDataException("投影页面结构不完整。");
            if (!Enum.IsDefined(page.ContentType) || !Enum.IsDefined(page.DisplayMode))
                throw new InvalidDataException("投影页面包含不支持的类型或显示模式。");
            ValidateFontAdjustment(page.FontAdjustment);

            if (page.ContentType == PageContentType.Scripture)
            {
                if (page.Lyrics.Count > 0 || !string.IsNullOrWhiteSpace(page.Title) || page.ImageData.Length > 0)
                    throw new InvalidDataException("经文页中混入了其他内容。");
                passageCount += page.Passages.Count;
                if (passageCount > MaximumPassages) throw new InvalidDataException("经文数量异常。");
                foreach (var passage in page.Passages)
                {
                    if (passage is null) throw new InvalidDataException("经文记录不完整。");
                    if (document.FormatVersion >= SnapshotFormatVersion && passage.Snapshot is null)
                        throw new InvalidDataException("新版投影文件缺少经文正文快照，不能用当前译本补写。");
                    if (passage.Snapshot is not null)
                    {
                        if (document.FormatVersion < SnapshotFormatVersion)
                            throw new InvalidDataException("旧版投影文件不能包含译本正文快照。");
                        if (document.FormatVersion == SnapshotFormatVersion && passage.BookId is < 1 or > 66)
                            throw new InvalidDataException("源书卷信息需要使用新版投影文件格式保存。");
                        ValidateSnapshot(passage, ref snapshotCharacters);
                        continue;
                    }
                    try { bible.Select(passage.BookId, passage.Chapter, passage.StartVerse, passage.EndVerse); }
                    catch (Exception exception) when (exception is ArgumentOutOfRangeException or InvalidDataException)
                    {
                        throw new InvalidDataException(
                            $"文件中包含不存在的经文：书卷{passage.BookId} {passage.Chapter}:{passage.StartVerse}-{passage.EndVerse}。",
                            exception);
                    }
                }
            }
            else if (page.ContentType == PageContentType.Lyrics)
            {
                if (page.Passages.Count > 0 || page.ImageData.Length > 0) throw new InvalidDataException("歌词页中混入了其他内容。");
                if (string.IsNullOrWhiteSpace(page.Title) || page.Title.Length > 160)
                    throw new InvalidDataException("歌词标题为空或过长。");
                if (page.Lyrics.Count is < 1 or > 5000) throw new InvalidDataException("歌词行数异常。");
                lyricCount += page.Lyrics.Count;
                if (lyricCount > MaximumLyrics) throw new InvalidDataException("歌词总行数异常。");
                if (page.Lyrics.Any(line => line is null || line.Length > 500) || !page.Lyrics.Any(line => !string.IsNullOrWhiteSpace(line)))
                    throw new InvalidDataException("歌词没有非空内容或包含过长的句子。");
                if (!Enum.IsDefined(page.LyricsPresentation) || page.LyricsPageSize < 0 || page.LyricsPageSize > page.Lyrics.Count ||
                    page.LyricsSelectedIndices.Count > page.Lyrics.Count ||
                    page.LyricsSelectedIndices.Any(index => index < 0 || index >= page.Lyrics.Count) ||
                    page.LyricsSelectedIndices.Distinct().Count() != page.LyricsSelectedIndices.Count)
                    throw new InvalidDataException("歌词选择或显示方式无效。");
            }
            else
            {
                if (page.Passages.Count > 0 || page.Lyrics.Count > 0)
                    throw new InvalidDataException("歌篇图片页中混入了文字内容。");
                if (string.IsNullOrWhiteSpace(page.Title) || page.Title.Length > 160 ||
                    string.IsNullOrWhiteSpace(page.ImageFileName) || page.ImageFileName.Length > 260)
                    throw new InvalidDataException("歌篇图片名称为空或过长。");
                if (page.ImageData.Length < 12 || page.ImageData.Length > HymnImageFileService.MaximumFileBytes)
                    throw new InvalidDataException("歌篇图片为空、损坏或超过 20MB。");
                if (page.ImageMimeType is not ("image/jpeg" or "image/png"))
                    throw new InvalidDataException("歌篇图片格式不受支持。");
                if (!Enum.IsDefined(page.ImageViewMode))
                    throw new InvalidDataException("歌篇图片显示方式无效。");
                ValidateImageZoom(page.ImageZoom);
                imageBytes += page.ImageData.Length;
                if (imageBytes > 100L * 1024 * 1024)
                    throw new InvalidDataException("聚会文件中的歌篇图片总量超过 100MB。");
            }
        }
    }

    private static void ValidateFontAdjustment(double value)
    {
        if (!double.IsFinite(value) || value is < -48 or > 48)
            throw new InvalidDataException("页面字号补正超出允许范围。");
    }

    private static void ValidateImageZoom(double value)
    {
        if (!double.IsFinite(value) || value < ProjectionPage.MinImageZoom || value > ProjectionPage.MaxImageZoom)
            throw new InvalidDataException("歌篇图片缩放比例超出允许范围。");
    }

    private static void ValidateSnapshot(SermonPassageDocument passage, ref long textCharacters)
    {
        var snapshot = passage.Snapshot!;
        var selection = snapshot.Selection;
        if (string.IsNullOrWhiteSpace(snapshot.BibleTitle) || snapshot.BibleTitle.Length > 512 ||
            snapshot.BibleAbbreviation is null || snapshot.BibleAbbreviation.Length > 512 ||
            selection is null || selection.Book is null || selection.Verses is null ||
            !IsValidSourceBook(selection.Book) || string.IsNullOrWhiteSpace(selection.Book.Name) || selection.Book.Name.Length > 512 ||
            selection.Book.ChapterCount is < 1 or > 1000 || selection.Chapter < 1 || selection.Chapter > selection.Book.ChapterCount ||
            passage.BookId != selection.Book.Id || passage.Chapter != selection.Chapter ||
            passage.StartVerse < 1 || passage.EndVerse < passage.StartVerse || passage.EndVerse > 10000 ||
            selection.StartVerse < 1 || selection.EndVerse < selection.StartVerse || selection.EndVerse > 10000 ||
            selection.Verses.Count is < 1 or > 10000)
            throw new InvalidDataException("经文正文快照的译本、书章或范围不完整。");

        var previousEnd = 0;
        foreach (var verse in selection.Verses)
        {
            if (verse is null || verse.Number < 1 || verse.EndNumber < verse.Number || verse.EndNumber > 10000 ||
                verse.Number <= previousEnd || string.IsNullOrWhiteSpace(verse.Text) || verse.Text.Length > 100000 ||
                verse.Text.Any(character => char.IsControl(character) && character is not ('\r' or '\n' or '\t')))
                throw new InvalidDataException("经文正文快照包含空白、重复、重叠或损坏的经节。");
            textCharacters += verse.Text.Length;
            if (textCharacters > MaximumSnapshotTextCharacters)
                throw new InvalidDataException("投影文件中的经文正文总量过大。");
            previousEnd = verse.EndNumber;
        }

        var first = selection.Verses[0];
        var last = selection.Verses[^1];
        if (selection.StartVerse != first.Number || selection.EndVerse != last.EndNumber ||
            first.Number > passage.StartVerse || first.EndNumber < passage.StartVerse ||
            last.Number > passage.EndVerse || last.EndNumber < passage.EndVerse)
            throw new InvalidDataException("经文正文快照与所选经节范围不一致。");
    }

    private static bool IsValidSourceBook(BookInfo book)
    {
        if (!Enum.IsDefined(book.Testament) || book.Code is null) return false;
        if (book.Code.Length == 0) return book.Id is >= 1 and <= 66; // Legacy v5 snapshots.
        try
        {
            return BibleBookCatalog.GetCode(book.Id) == book.Code && BibleBookCatalog.GetId(book.Code) == book.Id &&
                !BibleBookCatalog.IsSupplementary(book.Code);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or IndexOutOfRangeException)
        {
            return false;
        }
    }

    private sealed class SermonDocument
    {
        public string Format { get; set; } = string.Empty;
        public int FormatVersion { get; set; }
        public string CreatedWith { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public DateTimeOffset ExportedAt { get; set; }
        public List<SermonPageDocument> Pages { get; set; } = [];
    }

    private sealed class SermonPageDocument
    {
        public PageContentType ContentType { get; set; }
        public string Title { get; set; } = string.Empty;
        public PageDisplayMode DisplayMode { get; set; }
        public double FontAdjustment { get; set; }
        public List<string> Lyrics { get; set; } = [];
        public bool LyricsSelectionEnabled { get; set; }
        public List<int> LyricsSelectedIndices { get; set; } = [];
        public int LyricsPageSize { get; set; }
        public bool LyricsIncludeBlankLines { get; set; }
        public LyricsPresentation LyricsPresentation { get; set; }
        public string ImageFileName { get; set; } = string.Empty;
        public string ImageMimeType { get; set; } = string.Empty;
        public byte[] ImageData { get; set; } = [];
        public ImageViewMode ImageViewMode { get; set; }
        public double ImageZoom { get; set; } = 1d;
        public List<SermonPassageDocument> Passages { get; set; } = [];
    }

    private sealed class SermonPassageDocument
    {
        public int BookId { get; set; }
        public int Chapter { get; set; }
        public int StartVerse { get; set; }
        public int EndVerse { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public PassageSnapshot? Snapshot { get; set; }
    }
}

public sealed record SermonImportResult(string Title, IReadOnlyList<ProjectionPage> Pages);
