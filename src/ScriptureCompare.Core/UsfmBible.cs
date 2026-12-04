using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace ScriptureCompare.Core;

/// <summary>Reads the USFM book files in a ZIP without extracting or altering it.</summary>
public sealed class UsfmBible : IBible
{
    private static readonly Regex BookIdPattern = new(@"(?m)^\s*\\id\s+(\S+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex VersePattern = new(@"\\v[ \t]+([^\s\\]+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex PlainVerseNumber = new(@"^[1-9]\d*(?:-[1-9]\d*)?$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private const long MaxBookBytes = 16 * 1024 * 1024;
    private const long MaxArchiveBytes = 128 * 1024 * 1024;

    private readonly Dictionary<int, BookInfo> _booksById = [];
    private readonly List<int> _bookOrder = [];
    private readonly Dictionary<(int Book, int Chapter), IReadOnlyList<BibleVerse>> _chapters = [];
    private readonly List<BibleImportIssue> _importIssues = [];
    private BibleQueryIndex _queryIndex = BibleQueryIndex.Empty;
    internal IReadOnlyList<BibleImportIssue> ImportIssues => _importIssues;

    public string Title { get; private set; } = string.Empty;
    public string Abbreviation { get; private set; } = string.Empty;
    public IReadOnlyList<BookInfo> Books => _queryIndex.Books;

    public static UsfmBible Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"找不到圣经文件：{path}", path);
        }

        var bible = new UsfmBible { Title = Path.GetFileNameWithoutExtension(path), Abbreviation = Path.GetFileNameWithoutExtension(path) };
        using var archive = ZipFile.OpenRead(path);
        long totalLength = 0;
        foreach (var entry in archive.Entries.Where(IsBookFile))
        {
            totalLength += entry.Length;
            if (entry.Length > MaxBookBytes || totalLength > MaxArchiveBytes)
            {
                throw new InvalidDataException("USFM 压缩包内的经文文件过大。");
            }

            try
            {
                using var input = entry.Open();
                using var reader = new StreamReader(input, new UTF8Encoding(false, true), false);
                bible.ReadBook(reader.ReadToEnd().TrimStart('\uFEFF'), entry.FullName);
            }
            catch (DecoderFallbackException exception)
            {
                throw new InvalidDataException($"{entry.FullName} 不是有效的 UTF-8 文件。", exception);
            }
        }

        if (bible._booksById.Count == 0)
        {
            throw new InvalidDataException("压缩包内没有可读取的 USFM 书卷（.usfm 或 .sfm）。");
        }

        bible.BuildQueryIndex();
        return bible;
    }

    public IReadOnlyList<BookInfo> GetBooks(Testament testament) => _queryIndex.GetBooks(testament);

    public IReadOnlyList<int> GetChapterNumbers(int bookId) => _queryIndex.GetChapterNumbers(bookId);

    internal static UsfmBible LoadText(string text, string fileName)
    {
        var bible = new UsfmBible { Title = Path.GetFileNameWithoutExtension(fileName), Abbreviation = Path.GetFileNameWithoutExtension(fileName) };
        bible.ReadBook(text.TrimStart('\uFEFF'), fileName);
        if (bible._booksById.Count == 0) throw new InvalidDataException("文件没有可读取的经文书卷。");
        bible.BuildQueryIndex();
        return bible;
    }

    public BookInfo GetBook(int bookId) => _queryIndex.GetBook(bookId);

    private void BuildQueryIndex() => _queryIndex = new BibleQueryIndex(
        _bookOrder.Select(id => _booksById[id]), _chapters.Keys);

    public IReadOnlyList<BibleVerse> GetChapter(int bookId, int chapter)
    {
        var book = GetBook(bookId);
        if (!_chapters.TryGetValue((bookId, chapter), out var verses))
        {
            throw new ArgumentOutOfRangeException(nameof(chapter), $"当前圣经没有{book.Name}第{chapter}章。");
        }
        return verses;
    }

    public PassageSelection Select(int bookId, int chapter, int startVerse, int? endVerse = null)
    {
        var book = GetBook(bookId);
        var verses = GetChapter(bookId, chapter);
        var end = endVerse ?? startVerse;
        if (startVerse < 1 || end < startVerse)
        {
            throw new ArgumentOutOfRangeException(nameof(startVerse), "经节范围不正确。");
        }

        var selected = verses.Where(v => v.Number <= end && v.EndNumber >= startVerse).ToArray();
        // Some translations omit individual verse numbers; do not turn notes into
        // scripture, but permit a range spanning those gaps when its endpoints exist.
        if (selected.Length == 0 || selected[0].Number > startVerse || selected[^1].EndNumber < end)
        {
            throw new ArgumentOutOfRangeException(nameof(endVerse), $"{book.Name} {chapter}:{startVerse}-{end} 中包含此版本没有的经节。");
        }
        return new PassageSelection(book, chapter, selected[0].Number, selected[^1].EndNumber, selected);
    }

    public PassageSelection Resolve(PassageBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Select(block.BookId, block.Chapter, block.StartVerse, block.EndVerse);
    }

    private void ReadBook(string text, string fileName)
    {
        var ids = BookIdPattern.Matches(text);
        if (ids.Count != 1)
            throw new InvalidDataException($"{fileName} 必须只包含一个 USFM 书卷编号（\\id）。");
        var idMatch = ids[0];
        var code = BibleBookCatalog.NormalizeCode(idMatch.Groups[1].Value);
        // Front matter and introductions are not books of scripture.
        if (BibleBookCatalog.IsSupplementary(code)) return;
        var bookId = BibleBookCatalog.GetId(code);
        if (_booksById.ContainsKey(bookId))
        {
            throw new InvalidDataException($"USFM 压缩包包含重复书卷：{code}。");
        }
        if (_booksById.Count >= 512) throw new InvalidDataException("译本超过目前支持的 512 个书卷文件容量限制。");

        // Cross-check the parser's verse count so malformed input does not silently
        // drop a verse. SIL handles text styles, notes and paragraph structure.
        var rawVerses = VersePattern.Matches(text).Select(m => m.Groups[1].Value).ToArray();
        if (rawVerses.Any(number => !PlainVerseNumber.IsMatch(number)))
            throw new InvalidDataException($"{fileName} 包含暂不支持的经节编号（如分节或非数字编号）。");
        try
        {
            var parsed = SilUsfmReader.Read(text, fileName);
            _importIssues.AddRange(parsed.Issues.Select(issue => issue with { Reference = code + " " + issue.Reference }));
            if (parsed.Chapters.Count == 0 || parsed.VerseCount != rawVerses.Length)
                throw new InvalidDataException($"{fileName} 经文结构未能完整读取（原文件 {rawVerses.Length} 节，读取 {parsed.VerseCount} 节）。");
            var maxChapter = parsed.Chapters.Keys.Max();
            foreach (var chapter in parsed.Chapters)
                _chapters.Add((bookId, chapter.Key), chapter.Value);
            var name = ReadHeader(text, "toc2") ?? ReadHeader(text, "h") ?? ReadHeader(text, "toc1") ?? code;
            _booksById.Add(bookId, new BookInfo(bookId, name, maxChapter)
            {
                Code = code,
                Testament = BibleBookCatalog.GetTestament(code)
            });
            _bookOrder.Add(bookId);
        }
        catch (InvalidDataException) { throw; }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw new InvalidDataException($"无法读取 USFM 书卷 {fileName}：{exception.Message}", exception);
        }
    }

    private static string? ReadHeader(string text, string marker)
    {
        var match = Regex.Match(text, $@"(?m)^\s*\\{marker}[ \t]+([^\r\n]+)", RegexOptions.CultureInvariant);
        return match.Success && !string.IsNullOrWhiteSpace(match.Groups[1].Value) ? match.Groups[1].Value.Trim() : null;
    }

    private static bool IsBookFile(ZipArchiveEntry entry) =>
        entry.Name.EndsWith(".usfm", StringComparison.OrdinalIgnoreCase) || entry.Name.EndsWith(".sfm", StringComparison.OrdinalIgnoreCase);

}
