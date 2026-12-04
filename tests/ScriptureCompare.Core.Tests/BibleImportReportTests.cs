using System.IO.Compression;
using System.Text;
using ScriptureCompare.Core;

static class BibleImportReportTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("译本报告发现疑似末尾缺章和缺文，保持源正文不变", ReportsTruncation);
        yield return ("译本报告区分空节与脚注专用节，不把省略判为解析失败", ReportsEmptyAndNoteOnly);
        yield return ("译本缺章保留可选的真实章号，不虚构空章", KeepsSparseChapters);
        yield return ("译本损坏与无法安全读取时返回错误报告，不交出部分正文", ReportsFatalFailures);
        yield return ("译本XML禁用DTD和外部实体", RejectsEntities);
        yield return ("译本首次检查按内容变化重新提示，不把查看当认证", ReviewsByContent);
        yield return ("译本读取报告将参考编号提示放在普通读取说明之前", PrioritizesWarnings);
        yield return ("译本ZIP混有不同格式正文时拒绝，不静默择一", RejectsMixedFormats);
        yield return ("译本USX ZIP可以附独立前言但不把前言作正文", SkipsArchiveFrontMatter);
    }

    private static void ReportsTruncation() => WithDirectory(directory =>
    {
        var path = Path.Combine(directory, "source_vpl.xml");
        File.WriteAllText(path, """
            <verseFile>
              <v b="1PE" c="1" v="1">Original first chapter.</v>
              <v b="1PE" c="2" v="1">Original second chapter.</v>
              <v b="1PE" c="3" v="19">Original third ending.</v>
              <v b="1PE" c="4" v="14">Original fourth ending.</v>
            </verseFile>
            """);
        var result = BibleImportService.Load(path);
        Require(result.CanUse, result.Report.ToText());
        Require(result.Report.Issues.Any(i => i.Code == "SUSPECT_MISSING_CHAPTERS" && i.Severity == BibleImportSeverity.Warning), "应提醒疑似缺少第5章");
        Require(result.Report.Issues.Any(i => i.Code == "SUSPECT_CHAPTER_END" && i.Reference!.EndsWith(" 4")), "应提醒第4章末尾疑点");
        Require(result.Bible!.GetChapterNumbers(60).SequenceEqual(new[] { 1, 2, 3, 4 }), "不可增造第5章");
        Require(result.Bible.Select(60, 4, 14).Verses.Single().Text == "Original fourth ending.", "不可修改源文");
    });

    private static void ReportsEmptyAndNoteOnly() => WithDirectory(directory =>
    {
        var path = Path.Combine(directory, "GEN.usfm");
        File.WriteAllText(path, "\\id GEN\n\\h Genesis\n\\c 1\n\\p\n\\v 1 Text.\n\\v 2\n\\v 3 \\f + \\ft A note only.\\f*\n\\v 4 More text.\n");
        var result = BibleImportService.Load(path);
        Require(result.CanUse, result.Report.ToText());
        Require(result.Report.Issues.Any(i => i.Code == "EMPTY_VERSE" && i.Reference == "GEN 1:2"), "空节应有位置");
        Require(result.Report.Issues.Any(i => i.Code == "NOTE_ONLY" && i.Reference == "GEN 1:3"), "只有脚注应单独说明");
        Require(!result.Report.HasErrors && result.Report.VerseCount == 2, "不能把空节作为正文或解析错误");
    });

    private static void KeepsSparseChapters() => WithDirectory(directory =>
    {
        var path = Path.Combine(directory, "sparse.xml");
        File.WriteAllText(path, "<verseFile><v b=\"GEN\" c=\"1\" v=\"1\">One.</v><v b=\"GEN\" c=\"3\" v=\"1\">Three.</v></verseFile>");
        var result = BibleImportService.Load(path);
        Require(result.CanUse, result.Report.ToText());
        Require(result.Bible!.GetChapterNumbers(1).SequenceEqual(new[] { 1, 3 }), "只列真实可用章号");
        Require(result.Report.Issues.Any(i => i.Code == "CHAPTER_GAP"), "缺章疑点不能静默");
        var usfm = Path.Combine(directory, "sparse.usfm");
        File.WriteAllText(usfm, "\\id GEN\n\\h Genesis\n\\c 1\n\\p\n\\v 1 One.\n\\c 3\n\\p\n\\v 1 Three.\n");
        var usfmResult = BibleImportService.Load(usfm);
        Require(usfmResult.CanUse && usfmResult.Bible!.GetChapterNumbers(1).SequenceEqual(new[] { 1, 3 }), "USFM也应按源实际章号选择");
        Require(usfmResult.Report.Issues.Any(i => i.Code == "CHAPTER_GAP"), "USFM缺章也必须报告");
    });

    private static void ReportsFatalFailures() => WithDirectory(directory =>
    {
        foreach (var (name, text) in new[]
        {
            ("broken.zip", "Not a ZIP"),
            ("duplicate.xml", "<verseFile><v b=\"GEN\" c=\"1\" v=\"1\">One.</v><v b=\"GEN\" c=\"1\" v=\"1\">Different.</v></verseFile>"),
            ("truncated.xml", "<verseFile><v b=\"GEN\" c=\"1\" v=\"1\">Unclosed")
        })
        {
            var path = Path.Combine(directory, name);
            File.WriteAllText(path, text);
            var result = BibleImportService.Load(path);
            Require(!result.CanUse && result.Bible is null && result.Report.HasErrors, "失败时不得交出部分经文");
            Require(File.ReadAllText(path) == text, "导入不可修改原文件");
        }
    });

    private static void RejectsEntities() => WithDirectory(directory =>
    {
        var path = Path.Combine(directory, "entity.xml");
        File.WriteAllText(path, "<!DOCTYPE verseFile [<!ENTITY source SYSTEM 'file:///nonexistent'>]><verseFile><v b=\"GEN\" c=\"1\" v=\"1\">&source;</v></verseFile>");
        var result = BibleImportService.Load(path);
        Require(!result.CanUse && result.Report.HasErrors, "DTD不可执行");
    });

    private static void ReviewsByContent() => WithDirectory(directory =>
    {
        var path = Path.Combine(directory, "source.xml");
        File.WriteAllText(path, "<verseFile><v b=\"GEN\" c=\"1\" v=\"1\">First.</v></verseFile>");
        var first = BibleImportService.Load(path);
        var history = new BibleImportReviewHistory(Path.Combine(directory, "isolated-review-history"));
        Require(!history.IsReviewed(first.Report), "新文件必须提示");
        history.MarkReviewed(first.Report);
        Require(history.IsReviewed(BibleImportService.Load(path).Report), "同内容无需反复提示");
        File.WriteAllText(path, "<verseFile><v b=\"GEN\" c=\"1\" v=\"1\">Changed.</v></verseFile>");
        Require(!history.IsReviewed(BibleImportService.Load(path).Report), "同文件名经文改变必须重提示");
        File.WriteAllText(path, "broken");
        var broken = BibleImportService.Load(path);
        history.MarkReviewed(broken.Report);
        Require(!history.IsReviewed(broken.Report), "不能把错误报告记为已可用");
    });

    private static void PrioritizesWarnings() => WithDirectory(directory =>
    {
        var path = Path.Combine(directory, "source.xml");
        File.WriteAllText(path, "<verseFile><v b=\"1PE\" c=\"4\" v=\"14\">Body.</v><v b=\"1PE\" c=\"4\" v=\"15\"/></verseFile>");
        var report = BibleImportService.Load(path).Report;
        var text = report.ToText();
        var referenceIndex = text.IndexOf("参考编号提示", StringComparison.Ordinal);
        var readingIndex = text.IndexOf("读取说明", StringComparison.Ordinal);
        Require(referenceIndex >= 0 && readingIndex > referenceIndex, "参考编号提示应在普通读取说明之前显示");
    });

    private static void RejectsMixedFormats() => WithDirectory(directory =>
    {
        var usx = "<usx version=\"2.5\"><book code=\"GEN\" style=\"id\">Genesis</book><chapter number=\"1\" style=\"c\"/><para style=\"p\"><verse number=\"1\" style=\"v\"/>Source B.</para></usx>";
        foreach (var first in new[]
        {
            (Name: "GEN.usfm", Body: "\\id GEN\n\\c 1\n\\p\n\\v 1 Source A.\n"),
            (Name: "source_vpl.xml", Body: "<verseFile><v b=\"GEN\" c=\"1\" v=\"1\">Source A.</v></verseFile>")
        })
        {
            var path = Path.Combine(directory, first.Name + ".zip");
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(zip.CreateEntry(first.Name).Open())) writer.Write(first.Body);
                using (var writer = new StreamWriter(zip.CreateEntry("GEN.usx").Open())) writer.Write(usx);
            }
            var result = BibleImportService.Load(path);
            Require(!result.CanUse && result.Report.HasErrors && result.Bible is null, "不能静默选择混合译本中的一份正文");
        }
    });

    private static void SkipsArchiveFrontMatter() => WithDirectory(directory =>
    {
        var path = Path.Combine(directory, "with-front.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("FRT.usx").Open())) writer.Write("<usx version=\"2.5\"><book code=\"FRT\" style=\"id\">Front</book><para style=\"ip\">Preface.</para></usx>");
            using (var writer = new StreamWriter(zip.CreateEntry("GEN.usx").Open())) writer.Write("<usx version=\"2.5\"><book code=\"GEN\" style=\"id\">Genesis</book><chapter number=\"1\" style=\"c\"/><para style=\"p\"><verse number=\"1\" style=\"v\"/>Actual body.</para></usx>");
        }
        var result = BibleImportService.Load(path);
        Require(result.CanUse && result.Bible!.Books.Count == 1, result.Report.ToText());
        Require(result.Bible!.Select(1, 1, 1).Verses.Single().Text == "Actual body.", "前言不可混进经文");
        Require(result.Report.Issues.Any(i => i.Code == "FRONT_MATTER"), "应说明前言处理");
    });

    private static void WithDirectory(Action<string> run)
    {
        var directory = Path.Combine(Path.GetTempPath(), "ScriptureCompareImportReportTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try { run(directory); }
        finally { Directory.Delete(directory, true); }
    }
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
