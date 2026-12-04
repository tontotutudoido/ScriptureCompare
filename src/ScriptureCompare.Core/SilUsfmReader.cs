using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SIL.Machine.Corpora;

namespace ScriptureCompare.Core;

/// <summary>Converts SIL's USFM events into ordered, projection-ready verse segments.</summary>
internal sealed class SilUsfmReader : UsfmParserHandlerBase
{
    private readonly string _fileName;
    private readonly IReadOnlyList<bool> _sourceVerseHasText;
    private readonly List<BibleImportIssue> _issues = [];
    private readonly Dictionary<int, IReadOnlyList<BibleVerse>> _chapters = [];
    private readonly StringBuilder _heading = new();
    private List<BibleVerse>? _verses;
    private StringBuilder? _body;
    private int _chapter;
    private int _start;
    private int _end;
    private int _lastEnd;
    private bool _hasNote;

    private SilUsfmReader(string fileName, IReadOnlyList<bool> sourceVerseHasText)
    {
        _fileName = fileName;
        _sourceVerseHasText = sourceVerseHasText;
    }
    internal int ParsedVerses { get; private set; }

    internal static (IReadOnlyDictionary<int, IReadOnlyList<BibleVerse>> Chapters, int VerseCount, IReadOnlyList<BibleImportIssue> Issues) Read(string text, string fileName)
    {
        ValidateNotes(text, fileName);
        var stylesheet = new UsfmStylesheet("usfm.sty");
        var tokens = new UsfmTokenizer(stylesheet).Tokenize(text);
        var handler = new SilUsfmReader(fileName, FindSourceVerseText(tokens));
        // SIL emits the same chapter/verse/style events for additional and
        // unknown valid book codes, even when its own VerseRef book is empty.
        // Keep our source book identity in UsfmBible, and consume the event's
        // literal number rather than SIL's canon/versification index.
        UsfmParser.Parse(tokens, handler, stylesheet);
        return (handler._chapters, handler.ParsedVerses, handler._issues);
    }

    public override void Chapter(UsfmParserState state, string number, string marker, string altNumber, string pubNumber)
    {
        FinishChapter();
        if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out _chapter) || _chapter is < 1 or > 1000)
            throw new InvalidDataException($"{_fileName} 中有不支持的章号：{number}。");
        _verses = [];
        _lastEnd = 0;
    }

    public override void Verse(UsfmParserState state, string number, string marker, string altNumber, string pubNumber)
    {
        FinishVerse();
        if (_verses is null) throw new InvalidDataException($"{_fileName} 的经节没有章号。");
        var parts = number.Split('-');
        if (parts.Length is < 1 or > 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out _start) ||
            (parts.Length == 2 && !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out _end)))
            throw new InvalidDataException($"{_fileName} 包含暂不支持的经节编号：{number}。");
        if (parts.Length == 1) _end = _start;
        if (_start < 1 || _end < _start || _end > 10000 || _start <= _lastEnd)
            throw new InvalidDataException($"{_fileName} 第{_chapter}章有无效、重复或重叠的经节：{number}。");
        _lastEnd = _end;
        _body = new StringBuilder();
        _hasNote = false;
        AppendHeading();
    }

    public override void StartPara(UsfmParserState state, string marker, bool unknown, IReadOnlyList<UsfmAttribute> attributes)
    {
        if (unknown) throw new InvalidDataException($"{_fileName} 含不支持的段落标记：\\{marker}。");
        if (_body is not null && marker is not "d" and not "sp" and not "qa") _body.Append(' ');
    }

    public override void StartChar(UsfmParserState state, string marker, bool unknown, IReadOnlyList<UsfmAttribute> attributes)
    {
        if (unknown) throw new InvalidDataException($"{_fileName} 含不支持的字符标记：\\{marker}。");
    }

    public override void Unmatched(UsfmParserState state, string marker) =>
        throw new InvalidDataException($"{_fileName} 含未匹配的结束标记：\\{marker}。");

    public override void StartNote(UsfmParserState state, string marker, string caller, string category)
    {
        if (_body is not null) _hasNote = true;
    }

    public override void Text(UsfmParserState state, string text)
    {
        if (state.NoteTag is not null) return;
        if (state.ParaTag?.Marker is "d" or "sp" or "qa")
        {
            if (_chapter != 0) _heading.Append(text);
        }
        else if (state.IsVerseText && _body is not null)
        {
            AppendHeading();
            _body.Append(text);
        }
        else if ((state.IsVerseText || state.ParaTag?.Marker == "qc") && _chapter != 0 && _body is null)
        {
            // Some translations use an unnumbered poetry line before verse 1
            // (e.g. an acrostic label). Keep it with the next numbered verse.
            _heading.Append(text);
        }
    }

    public override void EndUsfm(UsfmParserState state) => FinishChapter();

    private void AppendHeading()
    {
        if (_body is null || _heading.Length == 0) return;
        _body.Append(' ').Append(_heading).Append(' ');
        _heading.Clear();
    }

    private void FinishVerse()
    {
        if (_body is null || _verses is null) return;
        var scripture = Regex.Replace(_body.ToString(), @"[\r\n\t ]+", " ").Trim();
        if (string.IsNullOrWhiteSpace(scripture))
        {
            // Some downloads retain empty verse placeholders for their source's
            // numbering scheme. Only skip a verse when the original tokens also
            // have no text outside notes; never mistake lost text for an empty source.
            if (ParsedVerses >= _sourceVerseHasText.Count || _sourceVerseHasText[ParsedVerses])
                throw new InvalidDataException($"{_fileName} 第{_chapter}章第{_start}节原文件含有文字，但未能读取为正文。");
            _issues.Add(new(BibleImportSeverity.Info, _hasNote ? "NOTE_ONLY" : "EMPTY_VERSE",
                _hasNote ? "源文件这一节只有注释，不作为投影正文，不从前后补文。" : "源文件这一节没有正文，保留编号空缺，不从前后补文。", $"{_chapter}:{_start}"));
        }
        else _verses.Add(new BibleVerse(_start, scripture, _end));
        ParsedVerses++;
        _body = null;
    }

    private void FinishChapter()
    {
        AppendHeading();
        FinishVerse();
        if (_chapter == 0) return;
        if (_verses is null || _verses.Count == 0) throw new InvalidDataException($"{_fileName} 第{_chapter}章没有可读取的经文。");
        if (!_chapters.TryAdd(_chapter, _verses.AsReadOnly())) throw new InvalidDataException($"{_fileName} 中有重复的章号：{_chapter}。");
    }

    private static IReadOnlyList<bool> FindSourceVerseText(IReadOnlyList<UsfmToken> tokens)
    {
        var hasText = new List<bool>();
        var inVerse = false;
        string? noteEnd = null;
        foreach (var token in tokens)
        {
            if (token.Type is UsfmTokenType.Book or UsfmTokenType.Chapter)
            {
                inVerse = false;
                continue;
            }
            if (token.Type == UsfmTokenType.Verse)
            {
                hasText.Add(false);
                inVerse = true;
                continue;
            }
            if (!inVerse) continue;
            if (token.Type == UsfmTokenType.Note)
            {
                noteEnd = token.EndMarker ?? token.Marker + "*";
                continue;
            }
            if (noteEnd is not null)
            {
                if (token.Type == UsfmTokenType.End && token.Marker == noteEnd) noteEnd = null;
                continue;
            }
            if (token.Type == UsfmTokenType.Text && !string.IsNullOrWhiteSpace(token.Text)) hasText[^1] = true;
        }
        return hasText;
    }

    private static void ValidateNotes(string text, string fileName)
    {
        // SIL intentionally tolerates unfinished notes. Projection must instead
        // reject them so a missing terminator cannot hide the following scripture.
        string? open = null;
        foreach (Match match in Regex.Matches(text, @"\\(?<note>fe|ef|ex|f|x)(?![A-Za-z0-9])(?<end>\*)?", RegexOptions.CultureInvariant))
        {
            var marker = match.Groups["note"].Value;
            if (match.Groups["end"].Success)
            {
                if (open != marker) throw new InvalidDataException($"{fileName} 含未匹配的脚注或交叉引用结束标记：\\{marker}*。");
                open = null;
            }
            else
            {
                if (open is not null) throw new InvalidDataException($"{fileName} 的脚注或交叉引用没有正确结束：\\{open}。");
                open = marker;
            }
        }
        if (open is not null) throw new InvalidDataException($"{fileName} 的脚注或交叉引用缺少结束标记：\\{open}*。");
    }
}
