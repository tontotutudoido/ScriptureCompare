using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ScriptureCompare.Core;

public sealed class PassageReferenceParser
{
    private static readonly string[] ShortNames =
    [
        "创", "出", "利", "民", "申", "书", "士", "得", "撒上", "撒下", "王上", "王下", "代上", "代下", "拉", "尼", "斯", "伯",
        "诗", "箴", "传", "歌", "赛", "耶", "哀", "结", "但", "何", "珥", "摩", "俄", "拿", "弥", "鸿", "哈", "番", "该", "亚", "玛",
        "太", "可", "路", "约", "徒", "罗", "林前", "林后", "加", "弗", "腓", "西", "帖前", "帖后", "提前", "提后", "多", "门",
        "来", "雅", "彼前", "彼后", "约一", "约二", "约三", "犹", "启"
    ];

    private readonly IBible _bible;
    private readonly Dictionary<string, BookInfo> _books;
    private readonly HashSet<string> _ambiguousBooks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Regex _referencePattern;

    public PassageReferenceParser(IBible bible)
    {
        _bible = bible;
        _books = new Dictionary<string, BookInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var book in bible.Books)
        {
            AddAlias(book.Name, book);
            AddAlias(book.Code, book);
            if (book.Id is >= 1 and <= 66)
            {
                AddAlias(ShortNames[book.Id - 1], book);
                AddAlias(BibleBookCatalog.GetCode(book.Id), book);
            }
        }

        AddCommonAliases();
        // Match the actual source's book names, including spaces, accents and
        // leading digits (e.g. "1 Corinthians 13:4"), plus Chinese aliases.
        var names = _books.Keys.OrderByDescending(name => name.Length).Select(Regex.Escape);
        _referencePattern = new Regex($@"(?<book>{(_books.Count == 0 ? "(?!)" : string.Join("|", names))})\s*(?<chapter>\d+):(?<start>\d+)(?:-(?<end>\d+))?",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    }

    public bool TryParseMany(string input, out IReadOnlyList<PassageBlock> passages, out string error)
    {
        passages = [];
        error = string.Empty;
        var normalized = Normalize(input);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            error = "请先输入经文，例如：太1:1 可1:2-3";
            return false;
        }

        var results = new List<PassageBlock>();
        var cursor = 0;
        foreach (Match match in _referencePattern.Matches(normalized))
        {
            if (!IsSeparator(normalized[cursor..match.Index]))
            {
                error = $"无法识别：{ReadableFragment(normalized, cursor)}";
                return false;
            }

            var bookText = match.Groups["book"].Value;
            if (_ambiguousBooks.Contains(bookText))
            {
                error = $"书卷名称“{bookText}”有歧义，当前译本中不止一卷使用此名称或简称。请改用唯一的书卷代码，或通过选经菜单选择。";
                return false;
            }
            if (!_books.TryGetValue(bookText, out var book))
            {
                error = $"无法识别书卷：{bookText}";
                return false;
            }

            if (!int.TryParse(match.Groups["chapter"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var chapter) ||
                !int.TryParse(match.Groups["start"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var start))
            {
                error = $"章节数字不正确：{match.Value}";
                return false;
            }

            var end = start;
            if (match.Groups["end"].Success &&
                !int.TryParse(match.Groups["end"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out end))
            {
                error = $"结束节数字不正确：{match.Value}";
                return false;
            }

            try
            {
                _bible.Select(book.Id, chapter, start, end);
            }
            catch (Exception exception) when (exception is ArgumentOutOfRangeException or InvalidDataException)
            {
                error = $"无法添加“{match.Value}”：{FriendlyMessage(exception.Message)}";
                return false;
            }

            results.Add(new PassageBlock
            {
                BookId = book.Id,
                Chapter = chapter,
                StartVerse = start,
                EndVerse = end
            });
            cursor = match.Index + match.Length;
        }

        if (results.Count == 0 || !IsSeparator(normalized[cursor..]))
        {
            error = $"无法识别：{ReadableFragment(normalized, cursor)}";
            return false;
        }

        passages = results;
        return true;
    }

    private void AddCommonAliases()
    {
        AddAlias("创世纪", 1);
        AddAlias("马太", 40);
        AddAlias("马可", 41);
        AddAlias("路加", 42);
        AddAlias("约翰", 43);
        AddAlias("使徒", 44);
        AddAlias("启示", 66);
        AddAlias("诗篇", 19);
    }

    private void AddAlias(string alias, int bookId)
    {
        var book = _bible.Books.FirstOrDefault(item => item.Id == bookId);
        if (book is not null)
        {
            AddAlias(alias, book);
        }
    }

    private void AddAlias(string? alias, BookInfo book)
    {
        if (string.IsNullOrWhiteSpace(alias)) return;
        var name = alias.Trim();
        if (_books.TryGetValue(name, out var existing) && existing.Id != book.Id)
            _ambiguousBooks.Add(name);
        else
            _books[name] = book;
    }

    private static string Normalize(string input)
    {
        var builder = new StringBuilder(input.Length);
        foreach (var character in input.Trim())
        {
            builder.Append(character switch
            {
                '：' => ':',
                '－' or '—' or '–' or '～' or '~' => '-',
                >= '０' and <= '９' => (char)('0' + character - '０'),
                _ => character
            });
        }

        return builder.ToString();
    }

    private static bool IsSeparator(string value) =>
        value.All(character => char.IsWhiteSpace(character) || character is ',' or '，' or ';' or '；' or '、');

    private static string ReadableFragment(string value, int start)
    {
        var fragment = value[Math.Clamp(start, 0, value.Length)..].Trim();
        return string.IsNullOrEmpty(fragment) ? value : fragment.Split(' ', '\r', '\n', ',', '，', ';', '；', '、')[0];
    }

    private static string FriendlyMessage(string message)
    {
        var newline = message.IndexOf('\n');
        return newline >= 0 ? message[..newline] : message;
    }
}
