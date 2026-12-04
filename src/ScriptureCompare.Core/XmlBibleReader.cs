using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ScriptureCompare.Core;

/// <summary>
/// Reads scripture XML in document order. Chapter and verse milestones must not
/// be flattened with XElement.Value: notes and overlapping paragraph boundaries
/// otherwise become indistinguishable from scripture.
/// </summary>
internal static class XmlBibleReader
{
    private static readonly HashSet<string> InlineUsfm = new(StringComparer.Ordinal)
    {
        "add", "bd", "bdit", "bk", "dc", "em", "it", "k", "lit", "nd", "ndx", "no", "ord", "pn", "png", "pro", "qac", "qs", "qt", "rb", "ref", "sc", "sig", "sls", "sup", "tl", "w", "wa", "wg", "wh", "wj", "wr", "wtp", "cs", "jmp"
    };
    private static readonly HashSet<string> OsisInline = new(StringComparer.Ordinal)
    {
        "w", "hi", "divineName", "transChange", "seg", "foreign", "name", "reference", "abbr", "inscription", "catchWord", "mentioned", "date", "signed", "salute", "closer", "speaker", "speech"
    };
    private static readonly Regex BodyStyle = new(@"^(?:b|p|m|po|pr|cls|pmo|pm|pmc|pmr|pi[1-9]?|mi[1-9]?|nb|pc|ph[1-9]?|q[1-9]?|qr|qc|qm[1-9]?|qd|lh|li[1-9]?|lim[1-9]?|lf|litl|tr|th[rc]?[1-9][0-9]*|tc[r]?[1-9][0-9]*)$", RegexOptions.CultureInvariant);
    private static readonly Regex HeaderStyle = new(@"^(?:h[1-9]?|toc[1-3]|toca[1-3]|mt[1-9]?|mte[1-9]?|imt[1-9]?|is[1-9]?|ip|ipi|im|imi|ipq|imq|ipr|iq[1-9]?|ib|ili[1-9]?|iot|io[1-9]?|iex|ie|s[1-9]?|ms[1-9]?|mr|sr|r|cl|cd|rem|sts|usfm|ide|id)$", RegexOptions.CultureInvariant);

    internal static bool CanRead(XDocument doc) => doc.Root?.Name.LocalName is "usfx" or "usx" or "osis";

    internal static IBible Read(XDocument doc, string title, List<BibleImportIssue> issues)
    {
        if (doc.DocumentType is not null) throw new InvalidDataException("圣经 XML 不支持 DTD 或外部实体。");
        var root = doc.Root ?? throw new InvalidDataException("圣经 XML 没有根元素。");
        var format = root.Name.LocalName switch
        {
            "usfx" => "USFX", "usx" => "USX", "osis" => "OSIS",
            _ => throw new InvalidDataException($"无法识别圣经 XML 根元素：{root.Name.LocalName}。")
        };
        var expectedNamespace = format == "OSIS" ? "http://www.bibletechnologies.net/2003/OSIS/namespace" : "";
        if ((root.Name.NamespaceName.Length > 0 && root.Name.NamespaceName != expectedNamespace) ||
            root.Descendants().Any(e => e.Name.Namespace != root.Name.Namespace))
            throw new InvalidDataException("圣经 XML 使用了暂不支持的元素命名空间，已停止读取以免误认正文。");
        var builder = new BibleDocumentBuilder(title, format);
        var books = new HashSet<string>(StringComparer.Ordinal);
        if (format == "USFX") ReadUsfx(root, builder, books);
        else if (format == "USX") ReadUsx(root, builder, books);
        else ReadOsis(root, builder, books);
        var bible = builder.Build();
        issues.AddRange(builder.Issues);
        return bible;
    }

    private static void ReadUsfx(XElement root, BibleDocumentBuilder builder, HashSet<string> books)
    {
        foreach (var element in root.Elements())
        {
            if (element.Name.LocalName == "languageCode") continue;
            if (element.Name.LocalName != "book") throw Unsupported(element);
            var rawCode = Required(element, "id");
            if (BibleBookCatalog.IsSupplementary(rawCode)) continue;
            var code = BibleBookCatalog.NormalizeCode(rawCode);
            AddBook(builder, books, code, element.Elements().FirstOrDefault(e => Is(e, "toc") && Attr(e, "level") == "2")?.Value
                ?? element.Elements().FirstOrDefault(e => Is(e, "h"))?.Value);
            var state = new VerseState(builder, code);
            foreach (var node in element.Nodes()) WalkUsfx(node, state, TextMode.Body, 0);
            state.FinishBook();
        }
    }

    private static void WalkUsfx(XNode node, VerseState state, TextMode mode, int depth)
    {
        CheckDepth(depth);
        if (node is XText text) { state.Text(text.Value, mode); return; }
        if (node is not XElement e) return;
        var name = e.Name.LocalName;
        switch (name)
        {
            case "id":
                if (Attr(e, "id") is { } declaredCode && BibleBookCatalog.NormalizeCode(declaredCode) != state.Code)
                    throw new InvalidDataException("USFX 的内外书卷编号不一致。");
                EnsureNoScripture(e); return;
            case "ide": case "usfm": case "h": case "toc": case "toca": case "cl": case "rem": case "periph": case "generated":
                EnsureNoScripture(e); return;
            case "c":
                EnsureMilestone(e);
                state.StartChapter(Number(Required(e, "id"), "章号")); return;
            case "v":
                EnsureMilestone(e);
                var number = Required(e, "id");
                if (Attr(e, "bcv") is { } bcv) CheckUsfxReference(bcv, state.Code, state.Chapter, number);
                RejectPublishedNumber(e, number, "vp");
                state.StartVerse(number); return;
            case "ve": EnsureMilestone(e); state.EndVerse(); return;
            case "f": case "ef": case "x": case "ex": state.Note(); return;
            case "fig": return;
            case "ca": case "cp": case "va": case "vp":
                throw new InvalidDataException($"XML 中的 {name} 另行指定了章节目号，暂不能安全映射，请使用明确的数字章节目号。");
            case "p": case "q": case "d": case "s": case "qd": case "sp": case "qa": case "para":
                WalkParagraph(e, Attr(e, "sfm") ?? Attr(e, "style") ?? name, state, depth,
                    (child, nextMode) => WalkUsfx(child, state, nextMode, depth + 1)); return;
            case "b": case "optionalLineBreak": EnsureMilestone(e); state.Break(mode); return;
            case "table": case "tr": case "th": case "tc":
                state.Break(mode);
                foreach (var child in e.Nodes()) WalkUsfx(child, state, TextMode.Body, depth + 1);
                state.Break(mode); return;
            case "char":
                var style = Required(e, "style");
                if (!InlineUsfm.Contains(style)) throw new InvalidDataException($"USFX 中有暂不支持的文字样式：{style}。");
                break;
            default:
                if (!InlineUsfm.Contains(name)) throw Unsupported(e);
                break;
        }
        foreach (var child in e.Nodes()) WalkUsfx(child, state, mode, depth + 1);
    }

    private static void ReadUsx(XElement root, BibleDocumentBuilder builder, HashSet<string> books)
    {
        var bookNodes = root.Elements().Where(e => Is(e, "book")).ToArray();
        if (bookNodes.Length != 1) throw new InvalidDataException("每个 USX 文件必须包含一个书卷标识。");
        var rawCode = Required(bookNodes[0], "code");
        if (BibleBookCatalog.IsSupplementary(rawCode)) return;
        var code = BibleBookCatalog.NormalizeCode(rawCode);
        var name = root.Elements().FirstOrDefault(e => Is(e, "para") && Attr(e, "style") == "toc2")?.Value
            ?? root.Elements().FirstOrDefault(e => Is(e, "para") && Attr(e, "style") == "h")?.Value;
        AddBook(builder, books, code, name);
        var version = Attr(root, "version") ?? "2.0";
        if (!decimal.TryParse(version, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsedVersion) || parsedVersion is < 1 or >= 4)
            throw new InvalidDataException($"暂不支持 USX 版本：{version}。");
        var state = new VerseState(builder, code);
        foreach (var node in root.Nodes()) WalkUsx(node, state, TextMode.Body, parsedVersion >= 3, 0);
        state.FinishBook();
    }

    private static void WalkUsx(XNode node, VerseState state, TextMode mode, bool strictEnds, int depth)
    {
        CheckDepth(depth);
        if (node is XText text) { state.Text(text.Value, mode); return; }
        if (node is not XElement e) return;
        switch (e.Name.LocalName)
        {
            case "book": return;
            case "chapter":
                EnsureMilestone(e);
                if (Attr(e, "eid") is { } chapterEnd) { state.EndChapter(chapterEnd); return; }
                var chapter = Number(Required(e, "number"), "章号");
                RejectPublishedNumber(e, chapter.ToString(CultureInfo.InvariantCulture), "pubnumber");
                var chapterSid = Attr(e, "sid");
                if (strictEnds && chapterSid is null) throw new InvalidDataException("USX 3 的章起点缺少 sid。");
                if (chapterSid is not null && chapterSid != $"{state.Code} {chapter}") throw new InvalidDataException("USX 的章 sid 与书卷、章号不一致。");
                state.StartChapter(chapter, chapterSid, strictEnds); return;
            case "verse":
                EnsureMilestone(e);
                if (Attr(e, "eid") is { } verseEnd) { state.EndVerse(verseEnd); return; }
                var number = Required(e, "number");
                RejectPublishedNumber(e, number, "pubnumber");
                var sid = Attr(e, "sid");
                if (strictEnds && sid is null) throw new InvalidDataException("USX 3 的经节起点缺少 sid。");
                if (sid is not null && sid != $"{state.Code} {state.Chapter}:{number}") throw new InvalidDataException("USX 的经节 sid 与书卷、章号和节号不一致。");
                state.StartVerse(number, sid, strictEnds); return;
            case "para":
                if (Attr(e, "vid") is { } vid) state.CheckVerseIdentity(vid);
                WalkParagraph(e, Required(e, "style"), state, depth,
                    (child, nextMode) => WalkUsx(child, state, nextMode, strictEnds, depth + 1)); return;
            case "note": state.Note(); return;
            case "figure": case "sidebar": case "periph": EnsureNoScripture(e); return;
            case "char":
                var style = Required(e, "style");
                if (!InlineUsfm.Contains(style)) throw new InvalidDataException($"USX 中有暂不支持的文字样式：{style}。");
                break;
            case "table":
                if (Attr(e, "vid") is { } tableVid) state.CheckVerseIdentity(tableVid);
                goto case "row";
            case "row": case "cell":
                state.Break(mode);
                foreach (var child in e.Nodes()) WalkUsx(child, state, TextMode.Body, strictEnds, depth + 1);
                state.Break(mode); return;
            case "optbreak": EnsureMilestone(e); state.Break(mode); return;
            case "ref": break;
            default: throw Unsupported(e);
        }
        foreach (var child in e.Nodes()) WalkUsx(child, state, mode, strictEnds, depth + 1);
    }

    private static void ReadOsis(XElement root, BibleDocumentBuilder builder, HashSet<string> books)
    {
        var works = root.Elements().Where(e => Is(e, "osisText")).ToArray();
        if (works.Length != 1) throw new InvalidDataException("OSIS 文件必须只包含一个 osisText 经文版本。");
        if (root.Elements().Any(e => !Is(e, "osisText"))) throw new InvalidDataException("OSIS 根元素含有暂不支持的其他内容。");
        void ReadDivision(XElement e, int depth)
        {
            CheckDepth(depth);
            if (Is(e, "header")) { EnsureNoScripture(e); return; }
            if (!Is(e, "div")) throw Unsupported(e);
            var type = Attr(e, "type");
            if (type is "bookGroup" or "testament")
            {
                foreach (var child in e.Elements())
                {
                    if (Is(child, "title")) { EnsureNoScripture(child); continue; }
                    ReadDivision(child, depth + 1);
                }
                return;
            }
            if (type is "front" or "back" or "introduction" or "preface") { EnsureNoScripture(e); return; }
            if (type != "book") throw new InvalidDataException($"OSIS 经文外层分区暂不支持：{type}。");
            var code = BibleBookCatalog.NormalizeCode(Required(e, "osisID"));
            var bookTitle = e.Elements().FirstOrDefault(x => Is(x, "title") && Attr(x, "type") == "main");
            AddBook(builder, books, code, Attr(bookTitle, "short") ?? bookTitle?.Value);
            var state = new VerseState(builder, code);
            // OSIS permits chapter/verse milestones directly under a book div;
            // following sibling words are scripture even without a p wrapper.
            foreach (var child in e.Nodes()) WalkOsis(child, state, TextMode.Body, depth + 1);
            state.FinishBook();
        }
        foreach (var e in works[0].Elements()) ReadDivision(e, 0);
    }

    private static void WalkOsis(XNode node, VerseState state, TextMode mode, int depth)
    {
        CheckDepth(depth);
        if (node is XText text) { state.Text(text.Value, mode); return; }
        if (node is not XElement e) return;
        var name = e.Name.LocalName;
        switch (name)
        {
            case "chapter":
                if (Attr(e, "eID") is { } chapterEnd) { EnsureMilestone(e); state.EndChapter(chapterEnd); return; }
                var chapterId = Required(e, "osisID");
                var split = chapterId.Split('.');
                if (split.Length != 2 || BibleBookCatalog.NormalizeCode(split[0]) != state.Code) throw new InvalidDataException($"OSIS 章号与书卷不一致：{chapterId}。");
                var chapter = Number(split[1], "章号");
                var chapterSid = Attr(e, "sID");
                state.StartChapter(chapter, chapterSid, chapterSid is not null);
                if (chapterSid is not null) EnsureMilestone(e);
                else
                {
                    foreach (var child in e.Nodes()) WalkOsis(child, state, TextMode.Body, depth + 1);
                    state.EndChapter();
                }
                return;
            case "verse":
                if (Attr(e, "eID") is { } end) { EnsureMilestone(e); state.EndVerse(end); return; }
                var reference = ReadOsisVerseIds(Required(e, "osisID"));
                if (reference.Code != state.Code || reference.Chapter != state.Chapter) throw new InvalidDataException("OSIS 经节标识与当前书卷、章节不一致。");
                var sid = Attr(e, "sID");
                state.StartVerse(reference.Number, sid, sid is not null);
                if (sid is not null) EnsureMilestone(e);
                else
                {
                    foreach (var child in e.Nodes()) WalkOsis(child, state, TextMode.Body, depth + 1);
                    state.EndVerse();
                }
                return;
            case "note": state.Note(); return;
            case "figure": case "index": case "header": return;
            case "title":
                if (Attr(e, "canonical") == "true" || Attr(e, "type") is "psalm" or "acrostic")
                {
                    foreach (var child in e.Nodes()) WalkOsis(child, state, TextMode.Heading, depth + 1);
                }
                else EnsureNoScripture(e);
                return;
            case "div":
                var type = Attr(e, "type");
                if (type == "colophon" && Attr(e, "canonical") != "true") { EnsureNoScripture(e); return; }
                if (type is not ("section" or "subSection" or "majorSection" or "colophon" or "paragraph" or "x-p"))
                    throw new InvalidDataException($"OSIS 书卷内有暂不支持的分区：{type}。");
                if (Attr(e, "sID") is not null || Attr(e, "eID") is not null) throw new InvalidDataException("OSIS 分区里程碑暂不支持，请使用完整分区元素。");
                state.Break(mode);
                foreach (var child in e.Nodes()) WalkOsis(child, state, type == "colophon" ? TextMode.Heading : TextMode.Body, depth + 1);
                return;
            case "p": case "lg": case "l": case "list": case "item": case "table": case "row": case "cell":
                if (Attr(e, "sID") is not null || Attr(e, "eID") is not null) throw new InvalidDataException($"OSIS {name} 段落里程碑暂不支持。");
                state.Break(mode);
                foreach (var child in e.Nodes()) WalkOsis(child, state, mode == TextMode.Heading ? mode : TextMode.Body, depth + 1);
                state.Break(mode); return;
            case "lb": EnsureMilestone(e); state.Break(mode); return;
            case "milestone":
                EnsureMilestone(e);
                var milestone = Attr(e, "type");
                if (milestone == "x-strongsMarkup") return;
                if (milestone is "x-p" or "x-extra-p")
                {
                    state.Break(mode);
                    if (Attr(e, "marker") is { Length: > 0 } paragraphMarker) { state.Text(paragraphMarker + " ", TextMode.Body); }
                    return;
                }
                if (milestone == "cQuote") { state.Text(Attr(e, "marker") ?? "\"", TextMode.Body); return; }
                throw new InvalidDataException($"OSIS 中有暂不支持的里程碑：{milestone}。");
            case "q":
                if (Attr(e, "sID") is not null || Attr(e, "eID") is not null || Attr(e, "marker") != "")
                    throw new InvalidDataException("OSIS 的自动引号或引文里程碑暂不能安全还原，请使用包含明确引号正文、marker=空字符串的引文。");
                break;
            default:
                if (!OsisInline.Contains(name)) throw Unsupported(e);
                break;
        }
        foreach (var child in e.Nodes()) WalkOsis(child, state, mode, depth + 1);
    }

    private static void WalkParagraph(XElement e, string style, VerseState state, int depth, Action<XNode, TextMode> walk)
    {
        var mode = style is "d" or "sp" or "qa" ? TextMode.Heading : BodyStyle.IsMatch(style) ? TextMode.Body : TextMode.None;
        if (mode == TextMode.None)
        {
            if (!HeaderStyle.IsMatch(style)) throw new InvalidDataException($"XML 中有暂不支持的段落样式：{style}。");
            EnsureNoScripture(e); return;
        }
        state.Break(mode);
        foreach (var child in e.Nodes()) walk(child, mode);
    }

    private static (string Code, int Chapter, string Number) ReadOsisVerseIds(string raw)
    {
        string? code = null;
        var chapter = 0;
        var first = 0;
        var last = 0;
        foreach (var token in raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var match = Regex.Match(token, @"^(?<book>[A-Za-z0-9]+)\.(?<chapter>[0-9]+)\.(?<start>[1-9][0-9]*)(?:-(?:(?<endbook>[A-Za-z0-9]+)\.(?<endchapter>[0-9]+)\.)?(?<end>[1-9][0-9]*))?$", RegexOptions.CultureInvariant);
            if (!match.Success) throw new InvalidDataException($"暂不支持 OSIS 经节标识：{raw}。");
            var nextCode = BibleBookCatalog.NormalizeCode(match.Groups["book"].Value);
            var nextChapter = Number(match.Groups["chapter"].Value, "章号");
            var start = Number(match.Groups["start"].Value, "节号");
            var end = match.Groups["end"].Success ? Number(match.Groups["end"].Value, "节号") : start;
            if (end < start || (match.Groups["endbook"].Success && (BibleBookCatalog.NormalizeCode(match.Groups["endbook"].Value) != nextCode || Number(match.Groups["endchapter"].Value, "章号") != nextChapter)))
                throw new InvalidDataException($"暂不支持 OSIS 跨章或倒序合节：{raw}。");
            if (code is null) { code = nextCode; chapter = nextChapter; first = start; }
            else if (code != nextCode || chapter != nextChapter || start != last + 1) throw new InvalidDataException($"OSIS 合节必须是同一章内的连续经节：{raw}。");
            last = end;
        }
        if (code is null) throw new InvalidDataException("OSIS 经节标识为空。");
        return (code, chapter, first == last ? first.ToString(CultureInfo.InvariantCulture) : $"{first}-{last}");
    }

    private static void CheckUsfxReference(string raw, string code, int chapter, string number)
    {
        var reference = ReadOsisVerseIds(raw);
        // eBible USFX gives a bridge one v id (29-30), with bcv naming its
        // first verse (GEN.24.29). bcv is a cross-reference, not a second range.
        if (reference.Code != code || reference.Chapter != chapter ||
            (reference.Number != number && reference.Number != number.Split('-')[0]))
            throw new InvalidDataException($"USFX 的 bcv 与书卷、章号和节号不一致：{raw}。");
    }
    private static void EnsureMilestone(XElement e)
    {
        if (e.Nodes().Any(n => n is XElement || (n is XText text && !string.IsNullOrWhiteSpace(text.Value))))
            throw new InvalidDataException($"XML 的 {e.Name.LocalName} 结构标记内含正文，不能作为空里程碑安全读取。");
    }
    private static void AddBook(BibleDocumentBuilder builder, HashSet<string> books, string code, string? name)
    {
        if (!books.Add(code)) throw new InvalidDataException($"XML 中包含重复书卷：{code}。");
        builder.AddBook(code, name is null ? null : Clean(name));
    }
    private static void EnsureNoScripture(XElement e)
    {
        if (e.Descendants().Any(x => x.Name.LocalName is "v" or "verse" or "chapter" or "c"))
            throw new InvalidDataException($"{e.Name.LocalName} 元数据中含有经节结构，不能安全忽略。");
    }
    private static void RejectPublishedNumber(XElement e, string number, string attribute)
    {
        if (Attr(e, attribute) is { } published && published != number)
            throw new InvalidDataException($"XML 的刊印编号 {published} 与内部编号 {number} 不同，暂不能安全映射。");
    }
    private static int Number(string text, string type) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 ? number : throw new InvalidDataException($"XML 的{type}无效：{text}。");
    private static string Required(XElement e, string attribute) => Attr(e, attribute) ?? throw new InvalidDataException($"XML 的 {e.Name.LocalName} 缺少 {attribute}。");
    private static string? Attr(XElement? e, string name) => (string?)e?.Attribute(name);
    private static bool Is(XElement e, string name) => e.Name.LocalName == name;
    private static string Clean(string text) => Regex.Replace(text, @"[\r\n\t ]+", " ").Trim();
    private static InvalidDataException Unsupported(XElement e) => new($"暂不支持 XML 经文元素：{e.Name.LocalName}，已停止读取以免漏掉正文。");
    private static void CheckDepth(int depth) { if (depth > 128) throw new InvalidDataException("圣经 XML 嵌套层数过深。"); }
    private enum TextMode { None, Body, Heading }

    private sealed class VerseState(BibleDocumentBuilder builder, string code)
    {
        private readonly StringBuilder _body = new();
        private readonly StringBuilder _heading = new();
        private readonly HashSet<int> _chapters = [];
        private string? _verse;
        private string? _verseIdentity;
        private string? _chapterIdentity;
        private bool _verseOpen;
        private bool _verseNeedsEnd;
        private bool _chapterOpen;
        private bool _chapterNeedsEnd;
        private bool _hasNote;
        internal string Code => code;
        internal int Chapter { get; private set; }
        internal void StartChapter(int chapter, string? identity = null, bool requiresEnd = false)
        {
            if (_chapterOpen && _chapterNeedsEnd) throw new InvalidDataException($"{code} {Chapter} 缺少章节结束标记。");
            if (!_chapters.Add(chapter)) throw new InvalidDataException($"{code} 含有重复的第 {chapter} 章。");
            FlushChapter();
            Chapter = chapter;
            _chapterIdentity = identity;
            _chapterOpen = true;
            _chapterNeedsEnd = requiresEnd;
            builder.AddChapter(code, chapter);
        }
        internal void EndChapter(string? identity = null)
        {
            if (!_chapterOpen || (identity is not null && identity != _chapterIdentity)) throw new InvalidDataException($"{code} 章节结束标记与起点不匹配。");
            FlushChapter();
            _chapterOpen = false;
        }
        internal void StartVerse(string number, string? identity = null, bool requiresEnd = false)
        {
            if (!_chapterOpen) throw new InvalidDataException($"{code} 的经节没有有效的章起点。");
            if (_verseOpen && _verseNeedsEnd) throw new InvalidDataException($"{code} {Chapter}:{_verse} 缺少经节结束标记。");
            FlushVerse();
            _verse = number;
            _verseIdentity = identity;
            _verseOpen = true;
            _verseNeedsEnd = requiresEnd;
            _hasNote = false;
            AppendHeading();
        }
        internal void EndVerse(string? identity = null)
        {
            if (_verse is null || !_verseOpen || (identity is not null && identity != _verseIdentity)) throw new InvalidDataException($"{code} {Chapter} 的经节结束标记与起点不匹配。");
            _verseOpen = false;
        }
        internal void CheckVerseIdentity(string identity)
        {
            if (!_verseOpen || identity != _verseIdentity) throw new InvalidDataException($"{code} 的段落 vid 与当前经节不一致：{identity}。");
        }
        internal void Text(string text, TextMode mode)
        {
            if (mode == TextMode.None) return;
            if (mode == TextMode.Heading)
            {
                if (Chapter > 0) _heading.Append(text);
                return;
            }
            if (_verseOpen)
            {
                AppendHeading();
                _body.Append(text);
            }
            else if (_verse is null && _chapterOpen) _heading.Append(text);
            else if (!string.IsNullOrWhiteSpace(text)) throw new InvalidDataException($"{code} {Chapter} 有正文位于经节结束标记之外，无法安全归属。");
        }
        internal void Break(TextMode mode)
        {
            if (mode == TextMode.Heading) _heading.Append(' ');
            else if (mode == TextMode.Body && _verseOpen) _body.Append(' ');
        }
        internal void Note() { if (_verse is not null) _hasNote = true; }
        internal void FinishBook()
        {
            if (_chapterOpen && _chapterNeedsEnd) throw new InvalidDataException($"{code} {Chapter} 缺少章节结束标记。");
            FlushChapter();
        }
        private void AppendHeading()
        {
            if (_verse is null || _heading.Length == 0) return;
            _body.Append(' ').Append(_heading).Append(' ');
            _heading.Clear();
        }
        private void FlushVerse()
        {
            if (_verse is null) return;
            if (_verseOpen && _verseNeedsEnd) throw new InvalidDataException($"{code} {Chapter}:{_verse} 缺少经节结束标记。");
            builder.AddVerse(code, Chapter, _verse, _body.ToString(), _hasNote);
            _verse = null;
            _verseIdentity = null;
            _verseOpen = false;
            _verseNeedsEnd = false;
            _body.Clear();
        }
        private void FlushChapter()
        {
            AppendHeading();
            FlushVerse();
            if (!string.IsNullOrWhiteSpace(_heading.ToString())) throw new InvalidDataException($"{code} {Chapter} 有未能归属到经节的正文或诗题。");
            _heading.Clear();
        }
    }
}
