using System.Text;
using System.Text.RegularExpressions;

namespace ScriptureCompare.Core;

/// <summary>
/// User-facing wording is separate from the persisted observations, so reports
/// saved by previous readers receive the same explanation without changing data.
/// </summary>
public sealed class BibleImportReportPresentation
{
    public string Title => "译本读取报告";
    public string StatusTitle { get; }
    public string Description { get; }
    public string Summary { get; }
    public string ScopeNote { get; }
    public string SourceFileName { get; }
    public string Format { get; }
    public bool HasReadableContent { get; }
    public string ReferenceNoteDescription => "这里保留了需要结合本译本目录理解的记录。章数、节数对照来自参考编号表，不等于此译本缺少经文；软件保留来源编号，不补写正文。请确认本次下载涵盖需要的范围。";
    public string ReadingNoteDescription => "这里说明本文件的读取范围及正文处理方式。空节、注释和合节分别记录；章节范围记录可帮助确认下载是否涵盖需要的内容。";
    public IReadOnlyList<BibleImportPresentedIssue> Blocking { get; }
    public IReadOnlyList<BibleImportPresentedIssue> ReferenceNotes { get; }
    public IReadOnlyList<BibleImportPresentedIssue> ReadingNotes { get; }

    private BibleImportReportPresentation(BibleImportReport report, bool? canUse)
    {
        SourceFileName = Path.GetFileName(report.SourcePath);
        Format = report.Format;
        HasReadableContent = report.BookCount > 0 && report.ChapterCount > 0 && report.VerseCount > 0;
        StatusTitle = report.HasErrors ? "本软件暂时无法读取这个文件"
            : HasReadableContent && canUse is not false ? "读取完成，可以使用" : "读取记录尚未完成";
        Description = report.HasErrors
            ? "本次没有导入经文。下面保留了软件读取时遇到的具体情况；这不代表译本内容有误。可查看文件是否属于目前支持的下载格式。"
            : HasReadableContent && canUse is not false ? "经文已按来源文件读取。下面的记录说明读取范围和编号处理方式，不是对译本质量的评价。"
            : "本报告尚未记录可使用的经文范围，请完成读取后再使用；当前记录不能说明译本是否可以导入。";
        Summary = $"本次读取：{report.BookCount} 卷，{report.ChapterCount} 章，{report.VerseCount} 段正文，{report.BridgeCount} 组合节";
        ScopeNote = "读取范围以本文件为准。是否包含需要的经文，请以本译本目录和发布说明为准；不同译本可能采用不同章节划分。";
        var blocking = new List<BibleImportPresentedIssue>();
        var references = new List<BibleImportPresentedIssue>();
        var reading = new List<BibleImportPresentedIssue>();
        foreach (var issue in report.Issues)
        {
            var presented = Present(issue);
            if (issue.Severity == BibleImportSeverity.Error) blocking.Add(presented);
            else if (IsReferenceNote(issue)) references.Add(presented);
            else reading.Add(presented);
        }
        Blocking = blocking.ToArray();
        ReferenceNotes = references.ToArray();
        ReadingNotes = reading.ToArray();
    }

    internal static BibleImportReportPresentation Create(BibleImportReport report, bool? canUse = null) => new(report, canUse);

    private static bool IsReferenceNote(BibleImportIssue issue) => issue.Code switch
    {
        "SUSPECT_MISSING_CHAPTERS" or "SUSPECT_CHAPTER_END" or "CHAPTER_NUMBERING" => true,
        "CHAPTER_GAP" or "EMPTY_CHAPTER" or "EMPTY_VERSE" or "NOTE_ONLY" or "VERSE_GAP" or
        "VERSE_BRIDGES" or "BRIDGES" or "BOOK_SCOPE" or "VERSE_ORDER" or "FRONT_MATTER" or
        "VPL_PLAIN_TEXT" or "VPL_TEXT_METADATA" or "SWORD_VERSIFICATION" or "SWORD_ENGINE" or "SWORD_METADATA" => false,
        // Keep unrecognized warnings prominent, rather than silently declaring
        // an observation from a newer/older reader to be ordinary handling.
        _ => issue.Severity == BibleImportSeverity.Warning
    };

    public string ToText()
    {
        var text = new StringBuilder();
        text.AppendLine(Title).AppendLine(StatusTitle).AppendLine()
            .AppendLine($"文件：{SourceFileName}").AppendLine($"格式：{Format}")
            .AppendLine(Summary).AppendLine(Description).AppendLine(ScopeNote).AppendLine();
        AppendSection(text, "本次未能读取的原因", "以下情况使本次读取未能完成，未导入部分正文。", Blocking);
        AppendSection(text, "参考编号提示", ReferenceNoteDescription, ReferenceNotes);
        AppendSection(text, "读取说明", ReadingNoteDescription, ReadingNotes);
        if (Blocking.Count + ReferenceNotes.Count + ReadingNotes.Count == 0)
            text.AppendLine("本次没有其他读取记录。");
        return text.ToString();
    }

    private static void AppendSection(StringBuilder text, string heading, string explanation, IReadOnlyList<BibleImportPresentedIssue> items)
    {
        if (items.Count == 0) return;
        text.AppendLine($"【{heading}】{items.Count} 项").AppendLine(explanation);
        // A short type summary comes first, while every location and observation
        // remains below it. Repeated numbering notes do not dominate the overview.
        text.AppendLine("记录概要：" + string.Join("；", items.GroupBy(i => i.Title).Select(g => $"{g.Key} {g.Count()} 项")));
        foreach (var group in items.GroupBy(i => i.Title))
        {
            text.AppendLine().AppendLine($"{group.Key}（{group.Count()} 项）");
            foreach (var item in group)
                text.AppendLine($"- {(string.IsNullOrWhiteSpace(item.Reference) ? "" : item.Reference + "：")}{item.Message}");
        }
        text.AppendLine();
    }

    private static BibleImportPresentedIssue Present(BibleImportIssue issue)
    {
        // An error always remains blocking, including a future/old observation
        // code that otherwise has a neutral display mapping.
        if (issue.Severity == BibleImportSeverity.Error)
            return new("读取未完成", issue.Message, issue.Reference, issue.Code, issue);

        var title = issue.Code switch
        {
            "SUSPECT_MISSING_CHAPTERS" => "参考章数对照",
            "SUSPECT_CHAPTER_END" => "参考节数对照",
            "CHAPTER_NUMBERING" => "章节编号差异",
            "CHAPTER_GAP" or "EMPTY_CHAPTER" => "本文件的读取范围",
            "EMPTY_VERSE" => "源文件中的空节",
            "NOTE_ONLY" => "仅含注释的节号",
            "VERSE_GAP" => "未提供正文的节号",
            "VERSE_BRIDGES" or "BRIDGES" => "合节处理",
            "BOOK_SCOPE" => "来源书卷范围",
            "VERSE_ORDER" => "节号排列方式",
            "FRONT_MATTER" => "前言与目录",
            "VPL_PLAIN_TEXT" or "VPL_TEXT_METADATA" => "逐节文本说明",
            "SWORD_VERSIFICATION" => "来源编号体系",
            "SWORD_ENGINE" => "经文读取方式",
            "SWORD_METADATA" => "标题与注释处理",
            _ => "其他读取记录"
        };
        var message = issue.Code switch
        {
            "SUSPECT_MISSING_CHAPTERS" => ReferenceChapters(issue.Message),
            "SUSPECT_CHAPTER_END" => ReferenceEnding(issue.Message),
            "CHAPTER_NUMBERING" => NeutralNumbering(issue.Message),
            "CHAPTER_GAP" => ChapterRange(issue.Message),
            "EMPTY_CHAPTER" => "本文件这一章没有可投影的正文，选经菜单未列出这一章。请按本译本目录确认此次下载范围；软件没有从其他章补入正文。",
            "BOOK_SCOPE" => $"{SourceBookObservation(issue.Message)}软件保留来源书卷顺序、名称和编号，卷数本身不用于判断完整性。",
            "SWORD_ENGINE" => "按此文件记录的正文与合节关系读取，不会因为相邻经文文字相同而自动合并。",
            "SWORD_METADATA" => "按源模块的正文标记区分标题与注释；标为正文的诗题保留，其他标题和注释不进入投影正文。不同下载格式的标题标记方式可能不同。",
            _ => issue.Message
        };
        return new(title, message, issue.Reference, issue.Code, issue);
    }

    private static string ReferenceChapters(string original)
    {
        var match = Regex.Match(original, @"(?:只读取到|读取至|读取到)第\s*(?<source>[0-9]+)\s*章.*?(?:至少有|至少至|至少)\s*(?<reference>[0-9]+)\s*章", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        if (match.Success)
            return $"本文件读取至第 {match.Groups["source"].Value} 章；参考编号表中此书通常至少至第 {match.Groups["reference"].Value} 章。参考表不代表此译本的编排，请按本译本目录确认本次下载范围。";
        return NeutralReferenceFallback(original);
    }

    private static string ReferenceEnding(string original)
    {
        var match = Regex.Match(original, @"正文末节为\s*(?<source>[0-9]+).*?至少至\s*(?<reference>[0-9]+)\s*节", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        if (match.Success)
            return $"本文件这一章的正文末节为 {match.Groups["source"].Value}；参考编号表通常至少至第 {match.Groups["reference"].Value} 节。请按本译本原编号和目录确认所需范围；软件不补写正文。";
        return NeutralReferenceFallback(original);
    }

    private static string NeutralNumbering(string original)
    {
        var match = Regex.Match(original, @"读取至第\s*(?<source>[0-9]+)\s*章", RegexOptions.CultureInvariant);
        return match.Success
            ? $"本文件读取至第 {match.Groups["source"].Value} 章，与参考编号表记录不同。请按此译本的原编号使用；软件不转换章节。"
            : NeutralReferenceFallback(original);
    }

    private static string ChapterRange(string original)
    {
        var match = Regex.Match(original, @"没有以下章的可投影正文[：:]\s*(?<chapters>[^。]+)", RegexOptions.CultureInvariant);
        return match.Success
            ? $"本文件没有以下章的可投影正文：{match.Groups["chapters"].Value}。选经菜单只列出实际读取到的章号；请按本译本目录确认下载范围。"
            : original.Replace("请核对是否为节选或缺文。", "选经菜单只列出实际读取到的章号，请按本译本目录确认下载范围。", StringComparison.Ordinal);
    }

    private static string SourceBookObservation(string original)
    {
        var match = Regex.Match(original, @"(?:读取到|读取了|读取)\s*(?<count>[0-9]+)\s*卷", RegexOptions.CultureInvariant);
        return match.Success ? $"本文件读取到 {match.Groups["count"].Value} 卷。" : original + " ";
    }

    private static string NeutralReferenceFallback(string original) => original
        .Replace("疑似末尾缺章", "与参考章数存在差异", StringComparison.Ordinal)
        .Replace("疑似缺章", "与参考章数存在差异", StringComparison.Ordinal)
        .Replace("疑似缺文", "与参考正文范围存在差异", StringComparison.Ordinal)
        .Replace("可能是编号差异或末尾缺文，请核对。", "请按本译本的原编号和目录确认下载范围。", StringComparison.Ordinal)
        .Replace("请核对来源。", "请按本译本的目录确认下载范围。", StringComparison.Ordinal);
}

public sealed record BibleImportPresentedIssue(
    string Title,
    string Message,
    string? Reference,
    string RawCode,
    BibleImportIssue OriginalIssue);
