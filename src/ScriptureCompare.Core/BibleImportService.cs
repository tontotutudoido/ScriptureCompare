using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace ScriptureCompare.Core;

public static class BibleImportService
{
    public const string ReaderVersion = "multiformat-2";
    private const int MaxEntryBytes = 64 * 1024 * 1024;
    private const long MaxArchiveBytes = 256 * 1024 * 1024;
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".zip", ".xml", ".usx", ".osis", ".vpl", ".txt", ".usfm", ".sfm" };

    public static bool IsCandidate(string path) => Extensions.Contains(Path.GetExtension(path));

    public static BibleImportResult Load(string path)
    {
        var report = new BibleImportReport { SourcePath = Path.GetFullPath(path), Format = "未识别" };
        var issues = new List<BibleImportIssue>();
        try
        {
            // Keep a read lock while parsing, so the report and its content hash
            // cannot refer to different versions of a file being copied or replaced.
            using var source = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (source.Length > MaxArchiveBytes) throw new InvalidDataException("译本文件超过目前支持的大小限制。");
            report.Fingerprint = ReaderVersion + ":" + Convert.ToHexString(SHA256.HashData(source));
            var title = Path.GetFileNameWithoutExtension(path);
            IBible bible;
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension == ".zip") bible = ReadArchive(path, title, report, issues);
            else if (extension is ".usfm" or ".sfm")
            {
                report.Format = "USFM";
                bible = UsfmBible.LoadText(ReadText(ReadFile(path)), Path.GetFileName(path));
                issues.AddRange(((UsfmBible)bible).ImportIssues);
            }
            else if (extension is ".vpl" or ".txt")
            {
                report.Format = "VPL 逐节文本";
                bible = VplBibleReader.ReadText(ReadText(ReadFile(path)), title, issues);
            }
            else if (extension is ".xml" or ".usx" or ".osis")
            {
                var doc = ReadXml(ReadFile(path));
                bible = ReadXmlDocument(doc, title, report, issues);
            }
            else throw new InvalidDataException("暂不支持这个文件类型，请选择圣经 ZIP、XML、USX、OSIS、USFM 或 VPL 文件。");
            bible = BibleMetadataReader.Apply(path, bible, report.Format);
            bible = ApplySourceBookMetadata(path, bible);
            BibleImportAnalyzer.Analyze(bible, report, issues);
            report.Issues = issues.ToArray();
            return new BibleImportResult(bible, report);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            issues.Add(new(BibleImportSeverity.Error, "IMPORT_FAILED", exception.Message));
            report.Issues = issues.ToArray();
            return new BibleImportResult(null, report);
        }
    }

    private static IBible ReadArchive(string path, string title, BibleImportReport report, List<BibleImportIssue> issues)
    {
        using var archive = ZipFile.OpenRead(path);
        if (archive.Entries.Count > 4096 || archive.Entries.Sum(e => e.Length) > MaxArchiveBytes)
            throw new InvalidDataException("压缩包内的文件数量或总大小超过支持范围。");
        var entries = archive.Entries.Where(e => e.Name.Length > 0).ToArray();
        var isSword = entries.Any(e => e.FullName.EndsWith(".conf", StringComparison.OrdinalIgnoreCase)) &&
            entries.Any(e => e.FullName.Replace('\\', '/').Contains("modules/", StringComparison.OrdinalIgnoreCase));
        var hasUsfm = entries.Any(e => e.Name.EndsWith(".usfm", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".sfm", StringComparison.OrdinalIgnoreCase));
        var text = entries.Where(e => e.Name.EndsWith("_vpl.txt", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".vpl", StringComparison.OrdinalIgnoreCase)).ToArray();
        var scriptureXml = new List<XDocument>();
        foreach (var entry in entries.Where(e => Path.GetExtension(e.Name).ToLowerInvariant() is ".xml" or ".usx" or ".osis"))
        {
            XDocument doc;
            try { doc = ReadXml(ReadEntry(entry)); }
            catch (Exception exception) when (BibleMetadataReader.IsOptionalMetadataFileName(entry.Name) &&
                                               exception is InvalidDataException or XmlException)
            {
                // A damaged optional name/book-list sidecar must not reject
                // otherwise valid scripture. Actual scripture still fails.
                continue;
            }
            if (doc.Root?.Name.LocalName == "usx" && doc.Root.Elements().FirstOrDefault(e => e.Name.LocalName == "book")?.Attribute("code") is { } bookCode && BibleBookCatalog.IsSupplementary(bookCode.Value))
            {
                issues.Add(new(BibleImportSeverity.Info, "FRONT_MATTER", "独立前言或目录不是经文书卷，未加入选经。", entry.Name));
                continue;
            }
            if (VplBibleReader.IsVplXml(doc) || XmlBibleReader.CanRead(doc)) scriptureXml.Add(doc);
            else if (entry.Name.EndsWith("_vpl.xml", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"{entry.Name} 不是可识别的 VPL XML，已停止导入，避免改读不同正文。");
        }
        var xmlFormats = scriptureXml.Select(FormatName).Distinct().ToArray();
        if (xmlFormats.Length > 1 || (isSword && (hasUsfm || scriptureXml.Count > 0 || text.Length > 0)) ||
            (hasUsfm && (scriptureXml.Count > 0 || text.Length > 0)))
            throw new InvalidDataException("压缩包混有多种经文格式，无法确定本次应使用哪份正文。请将不同下载包分别导入。");

        if (isSword)
        {
            report.Format = "SWORD 模块";
            return SwordBibleReader.Read(path, issues);
        }
        if (hasUsfm)
        {
            report.Format = "USFM";
            var bible = UsfmBible.Load(path);
            issues.AddRange(bible.ImportIssues);
            return bible;
        }
        var bibles = new List<IBible>();
        var format = string.Empty;
        foreach (var doc in scriptureXml)
        {
            var current = FormatName(doc);
            if (format.Length > 0 && format != current) throw new InvalidDataException("压缩包中混有不同格式的经文，请保留一种格式后分别导入。");
            format = current;
            bibles.Add(ReadXmlDocument(doc, title, report, issues));
        }
        if (bibles.Count == 1) return bibles[0];
        if (bibles.Count > 1)
        {
            var builder = new BibleDocumentBuilder(title, format);
            var seen = new HashSet<int>();
            foreach (var bible in bibles)
            foreach (var book in bible.Books)
            {
                if (!seen.Add(book.Id)) throw new InvalidDataException($"压缩包中存在重复书卷：{book.Name}，请确认没有混合多个译本。");
                var code = book.Code.Length > 0 ? book.Code : BibleBookCatalog.GetCode(book.Id);
                builder.AddBook(code, book.Name);
                foreach (var chapter in bible.GetChapterNumbers(book.Id))
                foreach (var verse in bible.GetChapter(book.Id, chapter)) builder.AddVerse(code, chapter, verse.Label, verse.Text);
            }
            var merged = builder.Build();
            issues.AddRange(builder.Issues);
            return merged;
        }
        if (text.Length != 1) throw new InvalidDataException("压缩包内没有可识别的圣经经文，或包含多个译本。请使用 USFM、VPL、USFX、USX、OSIS 或 SWORD 下载包。");
        report.Format = "VPL 逐节文本";
        return VplBibleReader.ReadText(ReadText(ReadEntry(text[0])), title, issues);
    }

    private static IBible ReadXmlDocument(XDocument doc, string title, BibleImportReport report, List<BibleImportIssue> issues)
    {
        report.Format = FormatName(doc);
        return VplBibleReader.IsVplXml(doc) ? VplBibleReader.ReadXml(doc, title, issues) : XmlBibleReader.Read(doc, title, issues);
    }

    private static IBible ApplySourceBookMetadata(string path, IBible bible)
    {
        if (!Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase)) return bible;
        // A ZIP's entry order is not necessarily its publication order (USX
        // archives often alphabetize filenames). Reuse explicit publisher book
        // lists; never choose an order from a fixed canon or infer missing books.
        var names = new Dictionary<int, HashSet<string>>();
        var orders = new List<(int Priority, int[] Books)>();
        var existing = bible.Books.Select(b => b.Id).ToHashSet();
        try
        {
            using var archive = ZipFile.OpenRead(path);
            foreach (var entry in archive.Entries.Where(e => e.Name.Equals("BookNames.xml", StringComparison.OrdinalIgnoreCase) ||
                         e.Name.EndsWith("metadata.xml", StringComparison.OrdinalIgnoreCase)))
            {
                if (entry.Length > 2 * 1024 * 1024) continue;
                XDocument doc;
                try { doc = ReadXml(ReadEntry(entry)); }
                catch (Exception exception) when (exception is InvalidDataException or XmlException) { continue; }
                var root = doc.Root;
                if (root is null) continue;
                XElement[] bookNames;
                if (root.Name.LocalName == "BookNames")
                {
                    bookNames = Children(root, "book").ToArray();
                    AddOrder(1, bookNames);
                }
                else if (root.Name.LocalName == "DBLMetadata")
                {
                    bookNames = Children(root, "bookNames").SelectMany(e => Children(e, "book")).ToArray();
                    var lists = Children(root, "contents").SelectMany(e => Children(e, "bookList")).ToArray();
                    var defaults = lists.Where(e => (string?)e.Attribute("default") == "true").ToArray();
                    var list = defaults.Length == 1 ? defaults[0] : lists.Length == 1 ? lists[0] : null;
                    if (list is not null) AddOrder(0, Children(list, "books").SelectMany(e => Children(e, "book")));
                }
                else continue;
                foreach (var element in bookNames)
                {
                    if (!TryBookId(element, out var id) || !existing.Contains(id)) continue;
                    var rawName = (string?)element.Attribute("short") ?? Children(element, "short").SingleOrDefault()?.Value
                        ?? (string?)element.Attribute("long") ?? Children(element, "long").SingleOrDefault()?.Value;
                    if (string.IsNullOrWhiteSpace(rawName) || rawName.Length > 1024) continue;
                    var name = string.Join(' ', rawName.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                    if (name.Length is 0 or > 256 || name.Any(char.IsControl)) continue;
                    if (!names.TryGetValue(id, out var choices)) names[id] = choices = new(StringComparer.Ordinal);
                    choices.Add(name);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or XmlException or InvalidOperationException)
        {
            return bible; // Optional publisher metadata cannot invalidate scripture.
        }
        var sequence = bible.Books.Select(b => b.Id).ToArray();
        if (orders.Count > 0)
        {
            var best = orders.Where(o => o.Priority == orders.Min(x => x.Priority)).Select(o => o.Books).ToArray();
            if (best.All(order => order.SequenceEqual(best[0]))) sequence = best[0];
        }
        var books = sequence.Select(id =>
        {
            var book = bible.GetBook(id);
            return names.TryGetValue(id, out var choices) && choices.Count == 1 ? book with { Name = choices.Single() } : book;
        }).ToArray();
        return new SourceBookMetadataBible(bible, books);

        void AddOrder(int priority, IEnumerable<XElement> elements)
        {
            var found = new HashSet<int>();
            var order = new List<int>();
            foreach (var element in elements)
            {
                if (!TryBookId(element, out var id)) continue;
                if (!existing.Contains(id)) continue;
                if (!found.Add(id)) return; // Ambiguous lists do not override source order.
                order.Add(id);
            }
            if (found.SetEquals(existing)) orders.Add((priority, order.ToArray()));
        }
    }

    private static IEnumerable<XElement> Children(XElement parent, string localName) => parent.Elements().Where(e => e.Name.LocalName == localName);
    private static bool TryBookId(XElement element, out int id)
    {
        id = 0;
        var code = (string?)element.Attribute("code");
        if (string.IsNullOrWhiteSpace(code) || BibleBookCatalog.IsSupplementary(code)) return false;
        try { id = BibleBookCatalog.GetId(BibleBookCatalog.NormalizeCode(code)); return true; }
        catch (InvalidDataException) { return false; }
    }

    private sealed class SourceBookMetadataBible(IBible source, IReadOnlyList<BookInfo> books) : IBible
    {
        public string Title => source.Title;
        public string Abbreviation => source.Abbreviation;
        public IReadOnlyList<BookInfo> Books => books;
        public IReadOnlyList<BookInfo> GetBooks(Testament testament) => books.Where(b => b.Testament == testament).ToArray();
        public BookInfo GetBook(int bookId) => books.FirstOrDefault(b => b.Id == bookId) ?? source.GetBook(bookId);
        public IReadOnlyList<int> GetChapterNumbers(int bookId) => source.GetChapterNumbers(bookId);
        public IReadOnlyList<BibleVerse> GetChapter(int bookId, int chapter) => source.GetChapter(bookId, chapter);
        public PassageSelection Select(int bookId, int chapter, int startVerse, int? endVerse = null) =>
            source.Select(bookId, chapter, startVerse, endVerse) with { Book = GetBook(bookId) };
        public PassageSelection Resolve(PassageBlock block) => Select(block.BookId, block.Chapter, block.StartVerse, block.EndVerse);
    }

    private static string FormatName(XDocument doc) => doc.Root?.Name.LocalName.ToLowerInvariant() switch
    {
        "versefile" => "VPL XML", "usfx" => "USFX", "usx" => "USX", "osis" => "OSIS", _ => "未识别 XML"
    };

    internal static XDocument ReadXml(byte[] bytes)
    {
        using var input = new MemoryStream(bytes, false);
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxEntryBytes,
            IgnoreWhitespace = false
        });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
    }
    private static string ReadText(byte[] bytes) => new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
    private static byte[] ReadEntry(ZipArchiveEntry entry)
    {
        if (entry.Length > MaxEntryBytes) throw new InvalidDataException($"{entry.Name} 文件过大。");
        using var input = entry.Open();
        return ReadBounded(input);
    }
    private static byte[] ReadFile(string path)
    {
        using var input = File.OpenRead(path);
        return ReadBounded(input);
    }
    private static byte[] ReadBounded(Stream input)
    {
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = input.Read(buffer)) > 0)
        {
            if (output.Length + read > MaxEntryBytes) throw new InvalidDataException("经文文件过大，已停止读取。");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }
}
