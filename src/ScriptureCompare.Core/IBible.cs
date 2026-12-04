namespace ScriptureCompare.Core;

/// <summary>A source-independent collection of scripture used by the application.</summary>
public interface IBible
{
    string Title { get; }
    string Abbreviation { get; }
    IReadOnlyList<BookInfo> Books { get; }
    IReadOnlyList<BookInfo> GetBooks(Testament testament);
    BookInfo GetBook(int bookId);
    IReadOnlyList<int> GetChapterNumbers(int bookId) => Enumerable.Range(1, GetBook(bookId).ChapterCount).ToArray();
    IReadOnlyList<BibleVerse> GetChapter(int bookId, int chapter);
    PassageSelection Select(int bookId, int chapter, int startVerse, int? endVerse = null);
    PassageSelection Resolve(PassageBlock block);
}
