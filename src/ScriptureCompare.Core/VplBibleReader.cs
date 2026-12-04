using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ScriptureCompare.Core;

/// <summary>Reads eBible's reference-bearing verse-per-line XML or text; SQL is never executed.</summary>
internal static class VplBibleReader
{
    private static readonly Regex TextVerse = new(
        @"^(?<book>[A-Za-z0-9]+(?:[ \t]+[A-Za-z0-9]+)*)[ \t]+(?<chapter>[0-9]+):(?<verse>[0-9]+(?:-[0-9]+)?)(?:[ \t]+(?<body>.*))?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static bool IsVplXml(XDocument document) => document.Root?.Name.LocalName == "verseFile";

    internal static IBible ReadXml(XDocument document, string title, List<BibleImportIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(issues);
        if (!IsVplXml(document)) throw new InvalidDataException("不是受支持的 VPL XML（缺少 verseFile 根元素）。");

        var builder = new BibleDocumentBuilder(title, "VPL XML");
        var books = new HashSet<string>(StringComparer.Ordinal);
        var chapters = new HashSet<(string Book, int Chapter)>();
        try
        {
            foreach (var node in document.Root!.Nodes())
            {
                if (node is XComment or XProcessingInstruction) continue;
                if (node is XText rootText && string.IsNullOrWhiteSpace(rootText.Value)) continue;
                if (node is not XElement verse || verse.Name.LocalName != "v")
                    throw new InvalidDataException("VPL XML 含有无法归属到经节的内容；只支持 verseFile 下的 v 经文节点。");
                if (verse.HasElements)
                    throw new InvalidDataException("VPL XML 经文节点包含额外标签，无法安全判定正文与注释。");
                var code = BibleBookCatalog.NormalizeCode(RequiredAttribute(verse, "b"));
                var chapterText = RequiredAttribute(verse, "c");
                var number = RequiredAttribute(verse, "v");
                if (!int.TryParse(chapterText, NumberStyles.None, CultureInfo.InvariantCulture, out var chapter) || chapter < 1)
                    throw new InvalidDataException($"VPL XML 的章号无效：{code} {chapterText}:{number}。");
                AddVerse(builder, books, chapters, code, chapter, number, verse.Value);
            }
            return builder.Build();
        }
        finally { issues.AddRange(builder.Issues); }
    }

    internal static IBible ReadText(string text, string title, List<BibleImportIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(issues);
        var builder = new BibleDocumentBuilder(title, "VPL TXT");
        builder.AddIssue(BibleImportSeverity.Warning, "VPL_TEXT_METADATA",
            "当前使用 VPL 纯文本。只保留原文件明确记载的节号；部分下载的纯文本未记载合节范围和书卷名称，程序不会猜测补齐。优先使用同译本的 VPL XML、USFX 或 USFM 文件。");
        var books = new HashSet<string>(StringComparer.Ordinal);
        var chapters = new HashSet<(string Book, int Chapter)>();
        try
        {
            using var reader = new StringReader(text.TrimStart('\uFEFF'));
            var lineNumber = 0;
            while (reader.ReadLine() is { } line)
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line)) continue;
                var match = TextVerse.Match(line);
                if (!match.Success)
                    throw new InvalidDataException($"VPL 纯文本第 {lineNumber} 行缺少明确的书卷、章号和节号（例如 GEN 1:1 正文）。");
                var code = BibleBookCatalog.NormalizeCode(match.Groups["book"].Value);
                var chapterText = match.Groups["chapter"].Value;
                var number = match.Groups["verse"].Value;
                if (!int.TryParse(chapterText, NumberStyles.None, CultureInfo.InvariantCulture, out var chapter) || chapter < 1)
                    throw new InvalidDataException($"VPL 纯文本第 {lineNumber} 行的章号无效：{chapterText}。");
                AddVerse(builder, books, chapters, code, chapter, number, match.Groups["body"].Value);
            }
            return builder.Build();
        }
        finally { issues.AddRange(builder.Issues); }
    }

    private static string RequiredAttribute(XElement element, string name)
    {
        var value = (string?)element.Attribute(name);
        if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException($"VPL XML 经文节点缺少 {name} 属性。");
        return value.Trim();
    }

    private static void AddVerse(BibleDocumentBuilder builder, HashSet<string> books,
        HashSet<(string Book, int Chapter)> chapters, string code, int chapter, string number, string text)
    {
        if (books.Add(code)) builder.AddBook(code);
        if (chapters.Add((code, chapter))) builder.AddChapter(code, chapter);
        // Collapse source formatting whitespace; preserve full-width spaces and word boundaries.
        var body = Regex.Replace(text, @"[\r\n\t ]+", " ").Trim();
        builder.AddVerse(code, chapter, number, body);
    }

}
