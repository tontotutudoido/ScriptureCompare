namespace ScriptureCompare.Core;

/// <summary>Allows the application to open before a translation has been imported.</summary>
public sealed class EmptyBible : IBible
{
    public static EmptyBible Instance { get; } = new();
    public string Title => "尚未导入译本";
    public string Abbreviation => string.Empty;
    public IReadOnlyList<BookInfo> Books => [];
    public IReadOnlyList<BookInfo> GetBooks(Testament testament) => [];
    public IReadOnlyList<int> GetChapterNumbers(int bookId) => [];
    public BookInfo GetBook(int bookId) => throw Missing();
    public IReadOnlyList<BibleVerse> GetChapter(int bookId, int chapter) => throw Missing();
    public PassageSelection Select(int bookId, int chapter, int startVerse, int? endVerse = null) => throw Missing();
    public PassageSelection Resolve(PassageBlock block) => throw Missing();
    private static InvalidDataException Missing() => new("请先从“导入 → 圣经译本”添加译本。");
}
