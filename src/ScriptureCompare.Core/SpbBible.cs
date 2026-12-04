using System.Globalization;
using System.Text;

namespace ScriptureCompare.Core;

public sealed class SpbBible : IBible
{
    private readonly Dictionary<(int BookId, int Chapter), SortedDictionary<int, string>> _chapters = [];
    private readonly Dictionary<int, BookInfo> _booksById = [];

    public string Title { get; private set; } = string.Empty;

    public string Abbreviation { get; private set; } = string.Empty;

    public IReadOnlyList<BookInfo> Books { get; private set; } = [];

    public static SpbBible Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"找不到圣经文件：{path}", path);
        }

        using var reader = new StreamReader(path, new UTF8Encoding(false, true), true);
        return Parse(reader.ReadToEnd());
    }

    public static SpbBible Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bible = new SpbBible();
        bible.ParseText(text.TrimStart('\uFEFF'));
        bible.Validate();
        return bible;
    }

    public IReadOnlyList<BookInfo> GetBooks(Testament testament) =>
        Books.Where(book => book.Testament == testament).ToArray();

    public BookInfo GetBook(int bookId) => _booksById.TryGetValue(bookId, out var book)
        ? book
        : throw new ArgumentOutOfRangeException(nameof(bookId), "找不到指定书卷。");

    public IReadOnlyList<BibleVerse> GetChapter(int bookId, int chapter)
    {
        var book = GetBook(bookId);
        if (chapter < 1 || chapter > book.ChapterCount)
        {
            throw new ArgumentOutOfRangeException(nameof(chapter), $"{book.Name}没有第{chapter}章。");
        }

        if (!_chapters.TryGetValue((bookId, chapter), out var verses))
        {
            throw new InvalidDataException($"无法读取{book.Name}第{chapter}章。");
        }

        return verses.Select(pair => new BibleVerse(pair.Key, pair.Value)).ToArray();
    }

    public PassageSelection Select(int bookId, int chapter, int startVerse, int? endVerse = null)
    {
        var book = GetBook(bookId);
        var chapterVerses = GetChapter(bookId, chapter);
        var actualEnd = endVerse ?? startVerse;
        if (startVerse < 1 || actualEnd < startVerse)
        {
            throw new ArgumentOutOfRangeException(nameof(startVerse), "经节范围不正确。");
        }

        var selected = chapterVerses
            .Where(verse => verse.Number >= startVerse && verse.Number <= actualEnd)
            .ToArray();
        var expectedCount = actualEnd - startVerse + 1;
        if (selected.Length != expectedCount)
        {
            throw new ArgumentOutOfRangeException(nameof(endVerse), $"{book.Name} {chapter}:{startVerse}-{actualEnd} 中包含不存在的经节。");
        }

        return new PassageSelection(book, chapter, startVerse, actualEnd, selected);
    }

    public PassageSelection Resolve(PassageBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Select(block.BookId, block.Chapter, block.StartVerse, block.EndVerse);
    }

    private void ParseText(string text)
    {
        var books = new List<BookInfo>();
        var inVerses = false;
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        for (var index = 0; index < lines.Length; index++)
        {
            var lineNumber = index + 1;
            var line = lines[index].TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            if (line == "-----")
            {
                inVerses = true;
                continue;
            }

            if (!inVerses)
            {
                if (line.StartsWith("##Title:\t", StringComparison.Ordinal))
                {
                    Title = line["##Title:\t".Length..].Trim();
                    continue;
                }

                if (line.StartsWith("##Abbreviation:\t", StringComparison.Ordinal))
                {
                    Abbreviation = line["##Abbreviation:\t".Length..].Trim();
                    continue;
                }

                if (line.StartsWith("##", StringComparison.Ordinal))
                {
                    continue;
                }

                var fields = line.Split('\t');
                if (fields.Length != 3 ||
                    !TryPositiveInteger(fields[0], out var bookId) ||
                    string.IsNullOrWhiteSpace(fields[1]) ||
                    !TryPositiveInteger(fields[2], out var chapterCount))
                {
                    throw new InvalidDataException($"SPB 第{lineNumber}行的书卷目录格式不正确。");
                }

                books.Add(new BookInfo(bookId, fields[1].Trim(), chapterCount));
                continue;
            }

            var verseFields = line.Split('\t');
            if (verseFields.Length < 5 ||
                !TryPositiveInteger(verseFields[1], out var verseBookId) ||
                !TryPositiveInteger(verseFields[2], out var chapter) ||
                !TryPositiveInteger(verseFields[3], out var verse))
            {
                throw new InvalidDataException($"SPB 第{lineNumber}行的经节格式不正确。");
            }

            var verseText = string.Join('\t', verseFields.Skip(4)).Replace(" ", string.Empty, StringComparison.Ordinal).TrimEnd();
            if (string.IsNullOrEmpty(verseText))
            {
                throw new InvalidDataException($"SPB 第{lineNumber}行的经文为空。");
            }

            var key = (verseBookId, chapter);
            if (!_chapters.TryGetValue(key, out var chapterMap))
            {
                chapterMap = [];
                _chapters.Add(key, chapterMap);
            }

            if (!chapterMap.TryAdd(verse, verseText))
            {
                throw new InvalidDataException($"SPB 第{lineNumber}行出现重复经节：书卷{verseBookId} {chapter}:{verse}。");
            }
        }

        Books = books.OrderBy(book => book.Id).ToArray();
        foreach (var book in Books)
        {
            if (!_booksById.TryAdd(book.Id, book))
            {
                throw new InvalidDataException($"SPB 书卷编号 {book.Id} 重复。");
            }
        }
    }

    private void Validate()
    {
        if (Books.Count != 66)
        {
            throw new InvalidDataException($"SPB 应包含66卷书，实际读取到{Books.Count}卷。");
        }

        for (var expectedId = 1; expectedId <= 66; expectedId++)
        {
            if (!_booksById.TryGetValue(expectedId, out var book))
            {
                throw new InvalidDataException($"SPB 缺少编号为{expectedId}的书卷。");
            }

            for (var chapter = 1; chapter <= book.ChapterCount; chapter++)
            {
                if (!_chapters.TryGetValue((book.Id, chapter), out var verses) || verses.Count == 0)
                {
                    throw new InvalidDataException($"SPB 缺少{book.Name}第{chapter}章。");
                }
            }
        }

        foreach (var key in _chapters.Keys)
        {
            if (!_booksById.TryGetValue(key.BookId, out var book))
            {
                throw new InvalidDataException($"SPB 经文引用了不存在的书卷编号{key.BookId}。");
            }

            if (key.Chapter > book.ChapterCount)
            {
                throw new InvalidDataException($"SPB 经文引用了不存在的章节：{book.Name}第{key.Chapter}章。");
            }
        }
    }

    private static bool TryPositiveInteger(string value, out int result) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result) && result > 0;
}
