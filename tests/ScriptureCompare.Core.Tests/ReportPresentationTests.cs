using System.Text.Json;
using ScriptureCompare.Core;

static class ReportPresentationTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("读取报告先说明可以使用，参考编号提示不等同译本错误", PresentsReferencesNeutrally);
        yield return ("读取报告区分源范围、空节合节与参考编号，保留每条位置", GroupsReadingObservations);
        yield return ("读取报告旧记录中性展示但持久事实与警告数完全不变", PreservesOriginalRecords);
        yield return ("读取报告真正错误始终阻止使用并完整展示原原因", KeepsErrorsProminent);
        yield return ("读取报告未知提示不丢失、不自动归为正常处理", KeepsUnknownWarnings);
        yield return ("读取报告合并类型概要但不截断逐条记录", KeepsEveryObservation);
        yield return ("未完成报告不能宣称读取成功或经文完整", DoesNotCertifyIncompleteReports);
    }

    private static void PresentsReferencesNeutrally()
    {
        var report = Report([
            new(BibleImportSeverity.Warning, "SUSPECT_MISSING_CHAPTERS", "只读取到第 4 章；常见编号体系通常至少有 5 章，疑似末尾缺章，请核对来源。", "1 Peter"),
            new(BibleImportSeverity.Warning, "SUSPECT_CHAPTER_END", "正文末节为 14，常见编号通常至少至 19 节；可能是编号差异或末尾缺文，请核对。", "1 Peter 4"),
            new(BibleImportSeverity.Info, "CHAPTER_NUMBERING", "共读取至第 151 章，与参考编号体系不同，请按此译本原编号使用。", "Psalms")
        ]);
        var view = report.CreatePresentation();
        Equal("译本读取报告", view.Title);
        Equal("读取完成，可以使用", view.StatusTitle);
        Equal(3, view.ReferenceNotes.Count);
        Equal(0, view.Blocking.Count);
        Equal(0, view.ReadingNotes.Count);
        var text = report.ToText();
        Require(text.IndexOf(view.StatusTitle, StringComparison.Ordinal) < text.IndexOf("【参考编号提示】", StringComparison.Ordinal), "先显示读取状态");
        Require(text.Contains("第 4 章") && text.Contains("第 5 章") && text.Contains("末节为 14") && text.Contains("第 19 节") && text.Contains("第 151 章"), "源编号和参考编号必须保留");
        Require(text.Contains("1 Peter 4") && text.Contains("不等于此译本缺少经文"), "参考位置和对照含义必须明确");
        Require(!text.Contains("疑似") && !text.Contains("请核对") && !text.Contains("SUSPECT_"), "用户报告不能继续用旧错误式措辞或内部代码");
        Require(!text.Contains("译本完整") && !text.Contains("所有差异均正常"), "不能保证完整或把全部差异判正常");
    }

    private static void GroupsReadingObservations()
    {
        var report = Report([
            new(BibleImportSeverity.Warning, "CHAPTER_GAP", "源文件没有以下章的可投影正文：2、4。请核对是否为节选或缺文。", "TOB"),
            new(BibleImportSeverity.Warning, "EMPTY_CHAPTER", "这一章没有可投影正文，未加入选经列表，请核对来源。", "JDT 3"),
            new(BibleImportSeverity.Info, "EMPTY_VERSE", "源文件这一节没有正文，保留编号空缺，不从相邻经节补文。", "GEN 1:2"),
            new(BibleImportSeverity.Info, "NOTE_ONLY", "源文件这一节只有注释，不作为投影正文，也不从相邻经节补文。", "GEN 1:3"),
            new(BibleImportSeverity.Info, "VERSE_GAP", "没有第 5-6 节正文；可能为留空、省略或编号差异，软件未补文。", "GEN 1"),
            new(BibleImportSeverity.Info, "VERSE_BRIDGES", "保留 2 组合节，选择其中一个节号时会显示完整合节，不重复拆分正文。"),
            new(BibleImportSeverity.Info, "BOOK_SCOPE", "按源文件读取到 73 卷，保留来源的书卷顺序、名称和编号；卷数不用于判断译本是否完整，请确认下载范围。"),
            new(BibleImportSeverity.Warning, "VERSE_ORDER", "源文件的经节顺序不是递增排列，选经时按原编号排序。", "GEN 2:1"),
            new(BibleImportSeverity.Warning, "VPL_TEXT_METADATA", "逐节文本未提供完整合节范围；建议优先使用同包 XML。")
        ]);
        var view = report.CreatePresentation();
        Equal(9, view.ReadingNotes.Count);
        Equal(0, view.ReferenceNotes.Count);
        Equal(4, report.WarningCount);
        Equal("本文件的读取范围", view.ReadingNotes[0].Title);
        Require(view.ReadingNotes[0].Message.Contains("2、4") && view.ReadingNotes[1].Message.Contains("选经菜单未列出"), "范围事实和不可选状态不能隐藏");
        var text = report.ToText();
        foreach (var reference in new[] { "TOB", "JDT 3", "GEN 1:2", "GEN 1:3", "GEN 1", "GEN 2:1" })
            Require(text.Contains(reference, StringComparison.Ordinal), "不可丢失位置：" + reference);
        Require(text.Contains("本文件的读取范围（2 项）") && text.Contains("本文件读取到 73 卷"), "按类型合并说明，保留源范围");
        Require(!text.Contains("缺文"), "范围记录只陈述本文件观察，不判定译本缺文");
    }

    private static void PreservesOriginalRecords()
    {
        var original = new BibleImportIssue(BibleImportSeverity.Warning, "SUSPECT_MISSING_CHAPTERS",
            "只读取到第 4 章；常见编号体系通常至少有 5 章，疑似末尾缺章，请核对来源。", "1PE");
        var report = Report([original]);
        var before = JsonSerializer.Serialize(report);
        var view = report.CreatePresentation();
        _ = report.ToText();
        Equal(before, JsonSerializer.Serialize(report));
        Equal(1, report.WarningCount);
        Require(ReferenceEquals(report.Issues.Single(), view.ReferenceNotes.Single().OriginalIssue), "原记录原样保留");
        Equal(original.Code, view.ReferenceNotes.Single().RawCode);
        Require(view.ReferenceNotes.Single().OriginalIssue.Message.Contains("疑似末尾缺章"), "原诊断不可被展示文案覆盖");
        var reloaded = JsonSerializer.Deserialize<BibleImportReport>(before)!;
        Equal(view.ReferenceNotes.Single().Message, reloaded.CreatePresentation().ReferenceNotes.Single().Message);
        Equal(original, reloaded.Issues.Single());
    }

    private static void KeepsErrorsProminent()
    {
        const string reason = "GEN 1:2 的节号重复或与其他经文重叠。\n文件位置：source.xml 第 7 行。";
        var report = Report([
            new(BibleImportSeverity.Info, "BOOK_SCOPE", "按源文件读取到 1 卷。"),
            // Even a normally harmless observation code must not override Error.
            new(BibleImportSeverity.Error, "EMPTY_VERSE", reason, "GEN 1:2"),
            new(BibleImportSeverity.Warning, "SUSPECT_CHAPTER_END", "正文末节为 2，常见编号通常至少至 31 节；可能是编号差异或末尾缺文，请核对。", "GEN 1")
        ]);
        var view = report.CreatePresentation();
        Equal("本软件暂时无法读取这个文件", view.StatusTitle);
        Equal(1, view.Blocking.Count);
        Equal(reason, view.Blocking.Single().Message);
        var text = report.ToText();
        Require(!text.Contains("读取完成，可以使用") && text.Contains(reason, StringComparison.Ordinal), "失败不可淡化或丢掉原原因");
        Require(text.IndexOf("【本次未能读取的原因】", StringComparison.Ordinal) < text.IndexOf("【参考编号提示】", StringComparison.Ordinal), "真正错误优先");
        Require(text.IndexOf("【参考编号提示】", StringComparison.Ordinal) < text.IndexOf("【读取说明】", StringComparison.Ordinal), "参考提示先于普通说明");
    }

    private static void KeepsUnknownWarnings()
    {
        var warning = new BibleImportIssue(BibleImportSeverity.Warning, "FUTURE_NUMBERING_RULE", "Publisher-specific observation 27 versus 29.", "ZZZ 9");
        var info = new BibleImportIssue(BibleImportSeverity.Info, "FUTURE_INFO", "Unknown reading details.");
        var report = Report([warning, info]);
        var view = report.CreatePresentation();
        Equal(warning, view.ReferenceNotes.Single().OriginalIssue);
        Equal(warning.Message, view.ReferenceNotes.Single().Message);
        Equal(info, view.ReadingNotes.Single().OriginalIssue);
        Require(report.ToText().Contains(warning.Reference!) && report.ToText().Contains(warning.Message), "未知提示不可丢失");
    }

    private static void KeepsEveryObservation()
    {
        var issues = Enumerable.Range(1, 75).Select(i => new BibleImportIssue(BibleImportSeverity.Info,
            "EMPTY_VERSE", $"源文件这一节没有正文（记录 {i}）。", $"GEN 1:{i}")).ToArray();
        var report = Report(issues);
        var text = report.ToText();
        Require(text.Contains("源文件中的空节 75 项") && text.Contains("源文件中的空节（75 项）"), "先显示类型概要");
        foreach (var issue in issues)
            Require(text.Contains(issue.Reference + "：" + issue.Message, StringComparison.Ordinal), "每条位置和事实都应完整保留");
        Equal(75, report.CreatePresentation().ReadingNotes.Count);
    }

    private static void DoesNotCertifyIncompleteReports()
    {
        var view = new BibleImportReport().CreatePresentation();
        Equal("读取记录尚未完成", view.StatusTitle);
        Require(!view.HasReadableContent && !view.ToText().Contains("读取完成，可以使用"), "尚无经文统计不能视作读取成功");
        var complete = Report([]).CreatePresentation();
        Require(complete.HasReadableContent && !complete.ToText().Contains("译本完整"), "读取成功仍不能认证内容完整");
        var readableReport = Report([]);
        Equal("读取记录尚未完成", readableReport.CreatePresentation(false).StatusTitle);
        Require(!readableReport.ToText(false).Contains("读取完成，可以使用"), "实际不可用时窗口和复制导出状态应一致");
    }

    private static BibleImportReport Report(IReadOnlyList<BibleImportIssue> issues)
    {
        return JsonSerializer.Deserialize<BibleImportReport>(JsonSerializer.Serialize(new
        {
            SourcePath = @"C:\isolated\example.zip", Fingerprint = "original-fingerprint", Format = "USFM",
            BookCount = 73, ChapterCount = 1334, VerseCount = 35811, BridgeCount = 2, Issues = issues
        }))!;
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"预期“{expected}”，实际“{actual}”");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
