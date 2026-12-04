namespace ScriptureCompare.Core;

/// <summary>Changes a Bible's display name without changing scripture or selection behaviour.</summary>
public sealed class NamedBible : IBible
{
    private readonly IBible _inner;

    public NamedBible(IBible inner, string title, string? abbreviation = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        _inner = inner;
        Title = title.Trim();
        Abbreviation = abbreviation?.Trim() ?? inner.Abbreviation;
    }

    public string Title { get; }
    public string Abbreviation { get; }
    public IReadOnlyList<BookInfo> Books => _inner.Books;
    public IReadOnlyList<BookInfo> GetBooks(Testament testament) => _inner.GetBooks(testament);
    public BookInfo GetBook(int bookId) => _inner.GetBook(bookId);
    public IReadOnlyList<int> GetChapterNumbers(int bookId) => _inner.GetChapterNumbers(bookId);
    public IReadOnlyList<BibleVerse> GetChapter(int bookId, int chapter) => _inner.GetChapter(bookId, chapter);
    public PassageSelection Select(int bookId, int chapter, int startVerse, int? endVerse = null) =>
        _inner.Select(bookId, chapter, startVerse, endVerse);
    public PassageSelection Resolve(PassageBlock block) => _inner.Resolve(block);
}
