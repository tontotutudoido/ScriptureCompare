using System.Globalization;
using System.Text.RegularExpressions;

namespace ScriptureCompare.Core;

internal sealed class BibleDocumentBuilder(string title, string format)
{
    private readonly Dictionary<int, string> _names = [];
    private readonly List<int> _bookOrder = [];
    private readonly Dictionary<(int Book, int Chapter), List<BibleVerse>> _chapters = [];
    private readonly Dictionary<(int Book, int Chapter), List<(int Start, int End)>> _ranges = [];
    private readonly List<BibleImportIssue> _issues = [];
    internal IReadOnlyList<BibleImportIssue> Issues => _issues;

    internal void AddBook(string code, string? name = null)
    {
        var id = BibleBookCatalog.GetId(BibleBookCatalog.NormalizeCode(code));
        if (!_names.ContainsKey(id))
        {
            if (_bookOrder.Count >= 512) throw new InvalidDataException("译本超过目前支持的 512 个书卷文件容量限制。");
            _bookOrder.Add(id);
        }
        if (!_names.ContainsKey(id) || !string.IsNullOrWhiteSpace(name))
            _names[id] = string.IsNullOrWhiteSpace(name) ? BibleBookCatalog.GetName(id) : name.Trim();
    }

    internal void AddChapter(string code, int chapter)
    {
        if (chapter is < 1 or > 1000) throw new InvalidDataException($"{code} 的章号不正确：{chapter}。");
        var id = BibleBookCatalog.GetId(BibleBookCatalog.NormalizeCode(code));
        if (!_names.ContainsKey(id)) AddBook(code);
        _chapters.TryAdd((id, chapter), []);
        _ranges.TryAdd((id, chapter), []);
    }

    internal void AddVerse(string code, int chapter, string verseNumber, string text, bool noteOnly = false)
    {
        AddChapter(code, chapter);
        if (!Regex.IsMatch(verseNumber, @"^[1-9][0-9]*(?:-[1-9][0-9]*)?$", RegexOptions.CultureInvariant))
            throw new InvalidDataException($"{code} {chapter}:{verseNumber} 含暂不支持的分节号或非数字编号。");
        var parts = verseNumber.Split('-');
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var start) ||
            !int.TryParse(parts[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var end) || start > end || end > 10000)
            throw new InvalidDataException($"{code} {chapter}:{verseNumber} 的经节范围不正确。");
        var id = BibleBookCatalog.GetId(code);
        var key = (id, chapter);
        if (_ranges[key].Any(range => range.Start <= end && range.End >= start))
            throw new InvalidDataException($"{code} {chapter}:{verseNumber} 的节号重复或与其他经文重叠。");
        if (_ranges[key].Count > 0 && start < _ranges[key][^1].End)
            AddIssue(BibleImportSeverity.Warning, "VERSE_ORDER", "源文件的经节顺序不是递增排列，选经时按原编号排序。", $"{code} {chapter}:{verseNumber}");
        _ranges[key].Add((start, end));
        var body = Regex.Replace(text, @"[\r\n\t ]+", " ").Trim();
        if (body.Length == 0)
        {
            AddIssue(BibleImportSeverity.Info, noteOnly ? "NOTE_ONLY" : "EMPTY_VERSE",
                noteOnly ? "源文件这一节只有注释，不作为投影正文，也不从相邻经节补文。" : "源文件这一节没有正文，保留编号空缺，不从相邻经节补文。", $"{code} {chapter}:{verseNumber}");
            return;
        }
        _chapters[key].Add(new BibleVerse(start, body, end));
    }

    internal void AddIssue(BibleImportSeverity severity, string code, string message, string? reference = null) =>
        _issues.Add(new BibleImportIssue(severity, code, message, reference));

    internal IBible Build()
    {
        foreach (var pair in _chapters.Where(p => p.Value.Count == 0))
            AddIssue(BibleImportSeverity.Warning, "EMPTY_CHAPTER", "这一章没有可投影正文，未加入选经列表，请核对来源。", $"{BibleBookCatalog.GetCode(pair.Key.Book)} {pair.Key.Chapter}");
        var usable = _chapters.Where(p => p.Value.Count > 0).ToDictionary(p => p.Key,
            p => (IReadOnlyList<BibleVerse>)p.Value.OrderBy(v => v.Number).ToArray());
        if (usable.Count == 0) throw new InvalidDataException($"{format} 文件没有可投影的经文正文。");
        var lastChapterByBook = usable.Keys.GroupBy(key => key.Book).ToDictionary(group => group.Key, group => group.Max(key => key.Chapter));
        var books = _bookOrder.Where(lastChapterByBook.ContainsKey)
            .Select(id => new BookInfo(id, _names[id], lastChapterByBook[id])
            {
                Code = BibleBookCatalog.GetCode(id),
                Testament = BibleBookCatalog.GetTestament(id)
            }).ToArray();
        return new ImportedBible(title, books, usable);
    }
}

internal sealed class ImportedBible(string title, IReadOnlyList<BookInfo> books,
    IReadOnlyDictionary<(int Book, int Chapter), IReadOnlyList<BibleVerse>> chapters) : IBible
{
    private readonly BibleQueryIndex _queryIndex = new(books, chapters.Keys);
    public string Title => title;
    public string Abbreviation => title;
    public IReadOnlyList<BookInfo> Books => _queryIndex.Books;
    public IReadOnlyList<BookInfo> GetBooks(Testament testament) => _queryIndex.GetBooks(testament);
    public BookInfo GetBook(int bookId) => _queryIndex.GetBook(bookId);
    public IReadOnlyList<int> GetChapterNumbers(int bookId) => _queryIndex.GetChapterNumbers(bookId);
    public IReadOnlyList<BibleVerse> GetChapter(int bookId, int chapter) => chapters.TryGetValue((bookId, chapter), out var verses) ? verses :
        throw new ArgumentOutOfRangeException(nameof(chapter), $"当前译本没有{GetBook(bookId).Name}第{chapter}章正文。");
    public PassageSelection Select(int bookId, int chapter, int startVerse, int? endVerse = null)
    {
        var end = endVerse ?? startVerse;
        if (startVerse < 1 || end < startVerse) throw new ArgumentOutOfRangeException(nameof(startVerse), "经节范围不正确。");
        var selected = GetChapter(bookId, chapter).Where(v => v.Number <= end && v.EndNumber >= startVerse).ToArray();
        if (selected.Length == 0 || selected[0].Number > startVerse || selected[^1].EndNumber < end)
            throw new ArgumentOutOfRangeException(nameof(endVerse), $"当前译本没有 {GetBook(bookId).Name} {chapter}:{startVerse}-{end} 的对应正文。");
        return new PassageSelection(GetBook(bookId), chapter, selected[0].Number, selected[^1].EndNumber, selected);
    }
    public PassageSelection Resolve(PassageBlock block) => Select(block.BookId, block.Chapter, block.StartVerse, block.EndVerse);
}
