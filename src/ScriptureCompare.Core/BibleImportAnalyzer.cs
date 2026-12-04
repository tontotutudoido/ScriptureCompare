using SIL.Scripture;

namespace ScriptureCompare.Core;

internal static class BibleImportAnalyzer
{
    private static readonly ScrVers[] ReferenceSchemes =
        [ScrVers.English, ScrVers.Original, ScrVers.Septuagint, ScrVers.Vulgate, ScrVers.RussianProtestant, ScrVers.RussianOrthodox];

    internal static void Analyze(IBible bible, BibleImportReport report, List<BibleImportIssue> issues)
    {
        report.BookCount = bible.Books.Count;
        var scope = $"按源文件读取到 {bible.Books.Count} 卷，保留来源的书卷顺序、名称和编号；卷数不用于判断译本是否完整，请确认下载范围。";
        issues.Add(new(BibleImportSeverity.Info, "BOOK_SCOPE", scope));
        foreach (var book in bible.Books)
        {
            var chapterNumbers = bible.GetChapterNumbers(book.Id);
            // References are only hints for legacy books. Extra source books
            // receive structural checks without applying another canon's data.
            var hasReference = book.Id is >= 1 and <= 66;
            var knownChapterCounts = hasReference
                ? ReferenceSchemes.Select(v => v.GetLastChapter(book.Id)).Where(n => n > 0).Distinct().ToArray()
                : [];
            var missing = Enumerable.Range(1, chapterNumbers.Max()).Except(chapterNumbers).ToArray();
            if (missing.Length > 0)
                issues.Add(new(BibleImportSeverity.Warning, "CHAPTER_GAP", $"源文件没有以下章的可投影正文：{string.Join("、", missing)}。请核对是否为节选或缺文。", book.Name));
            if (knownChapterCounts.Length > 0 && chapterNumbers.Max() < knownChapterCounts.Min())
                issues.Add(new(BibleImportSeverity.Warning, "SUSPECT_MISSING_CHAPTERS",
                    $"只读取到第 {chapterNumbers.Max()} 章；常见编号体系通常至少有 {knownChapterCounts.Min()} 章，疑似末尾缺章，请核对来源。", book.Name));
            else if (knownChapterCounts.Length > 0 && !knownChapterCounts.Contains(chapterNumbers.Max()))
                issues.Add(new(BibleImportSeverity.Info, "CHAPTER_NUMBERING", $"共读取至第 {chapterNumbers.Max()} 章，与参考编号体系不同，请按此译本原编号使用。", book.Name));

            foreach (var chapter in chapterNumbers)
            {
                var verses = bible.GetChapter(book.Id, chapter);
                report.ChapterCount++;
                report.VerseCount += verses.Count;
                report.BridgeCount += verses.Count(v => v.EndNumber > v.Number);
                var previousEnd = 0;
                foreach (var verse in verses)
                {
                    if (verse.Number > previousEnd + 1)
                    {
                        var gap = previousEnd + 1 == verse.Number - 1 ? $"{previousEnd + 1}" : $"{previousEnd + 1}-{verse.Number - 1}";
                        issues.Add(new(BibleImportSeverity.Info, "VERSE_GAP", $"没有第 {gap} 节正文；可能为留空、省略或编号差异，软件未补文。", $"{book.Name} {chapter}"));
                    }
                    previousEnd = verse.EndNumber;
                }
                var knownEndings = hasReference
                    ? ReferenceSchemes.Where(v => chapter <= v.GetLastChapter(book.Id))
                        .Select(v => v.GetLastVerse(book.Id, chapter)).Where(n => n > 0).Distinct().ToArray()
                    : [];
                if (knownEndings.Length > 0 && previousEnd < knownEndings.Min())
                    issues.Add(new(BibleImportSeverity.Warning, "SUSPECT_CHAPTER_END",
                        $"正文末节为 {previousEnd}，常见编号通常至少至 {knownEndings.Min()} 节；可能是编号差异或末尾缺文，请核对。", $"{book.Name} {chapter}"));
            }
        }
        if (report.BridgeCount > 0)
            issues.Add(new(BibleImportSeverity.Info, "VERSE_BRIDGES", $"保留 {report.BridgeCount} 组合节，选择其中一个节号时会显示完整合节，不重复拆分正文。"));
    }
}
