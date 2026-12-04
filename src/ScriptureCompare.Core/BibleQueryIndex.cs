namespace ScriptureCompare.Core;

/// <summary>
/// An in-memory view built after reading a source. Source order and real chapter
/// numbers are copied once; callers only receive read-only lists, so reuse never
/// lets a picker (or another consumer) alter subsequent query results.
/// </summary>
internal sealed class BibleQueryIndex
{
    private static readonly IReadOnlyList<BookInfo> NoBooks = Array.AsReadOnly(Array.Empty<BookInfo>());
    private static readonly IReadOnlyList<int> NoChapters = Array.AsReadOnly(Array.Empty<int>());
    internal static readonly BibleQueryIndex Empty = new([], []);
    private readonly IReadOnlyDictionary<int, BookInfo> _booksById;
    private readonly IReadOnlyDictionary<Testament, IReadOnlyList<BookInfo>> _booksByTestament;
    private readonly IReadOnlyDictionary<int, IReadOnlyList<int>> _chaptersByBook;

    internal BibleQueryIndex(IEnumerable<BookInfo> sourceBooks, IEnumerable<(int Book, int Chapter)> chapterKeys)
    {
        Books = Array.AsReadOnly(sourceBooks.ToArray());
        _booksById = Books.ToDictionary(book => book.Id);
        _booksByTestament = Books.GroupBy(book => book.Testament).ToDictionary(group => group.Key,
            group => (IReadOnlyList<BookInfo>)Array.AsReadOnly(group.ToArray()));
        _chaptersByBook = chapterKeys.GroupBy(key => key.Book).ToDictionary(group => group.Key,
            group => (IReadOnlyList<int>)Array.AsReadOnly(group.Select(key => key.Chapter).Order().ToArray()));
    }

    internal IReadOnlyList<BookInfo> Books { get; }
    internal IReadOnlyList<BookInfo> GetBooks(Testament testament) => _booksByTestament.TryGetValue(testament, out var books) ? books : NoBooks;
    internal BookInfo GetBook(int bookId) => _booksById.TryGetValue(bookId, out var book) ? book :
        throw new ArgumentOutOfRangeException(nameof(bookId), "当前圣经没有此书卷。");
    internal IReadOnlyList<int> GetChapterNumbers(int bookId) => _chaptersByBook.TryGetValue(bookId, out var chapters) ? chapters : NoChapters;
}
