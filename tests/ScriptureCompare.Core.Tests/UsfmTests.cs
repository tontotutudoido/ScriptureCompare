using System.IO.Compression;
using System.Text;
using ScriptureCompare.Core;

// These fixtures are synthetic; no translation is redistributed with the tests.
static class UsfmTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("USFM 读取 66 卷并保留源文件书卷顺序", ReadsAllBooks);
        yield return ("USFM 读取外语正文、文字标记及嵌套标记，排除脚注", ReadsInlineText);
        yield return ("USFM 保留诗歌标题、说话人和章末说明", KeepsPoetryContext);
        yield return ("USFM 字母诗小标题属于下一节而非前一节", KeepsAcrosticHeadingWithNextVerse);
        yield return ("USFM 保留章首居中诗行及节内居中续行", KeepsCenteredPoetryInSourceOrder);
        yield return ("USFM 移除脚注时保留原有文字衔接与词间空格", KeepsTextAroundNotes);
        yield return ("USFM 拒绝未闭合及交错关闭的脚注", RejectsMalformedNotes);
        yield return ("USFM 合节保留原文和范围，不重复输出", ReadsBridge);
        yield return ("USFM 缺节不编造经文", RejectsMissingVerse);
        yield return ("USFM 兼容源文件的空节占位，保留原编号与相邻正文", SkipsEmptySourceVerses);
        yield return ("USFM 有原始文字却无法提取正文时仍拒绝读取", RejectsUnextractedSourceText);
        yield return ("USFM 支持使用当前译本的英文书名快速输入", ReadsEnglishReferences);
        yield return ("USFM 拒绝损坏或含重复经文的压缩包", RejectsInvalidArchives);
    }

    private static void ReadsAllBooks()
    {
        string[] ids =
        [
            "GEN", "EXO", "LEV", "NUM", "DEU", "JOS", "JDG", "RUT", "1SA", "2SA", "1KI", "2KI", "1CH", "2CH", "EZR", "NEH", "EST", "JOB", "PSA", "PRO", "ECC", "SNG", "ISA", "JER", "LAM", "EZK", "DAN", "HOS", "JOL", "AMO", "OBA", "JON", "MIC", "NAM", "HAB", "ZEP", "HAG", "ZEC", "MAL",
            "MAT", "MRK", "LUK", "JHN", "ACT", "ROM", "1CO", "2CO", "GAL", "EPH", "PHP", "COL", "1TH", "2TH", "1TI", "2TI", "TIT", "PHM", "HEB", "JAS", "1PE", "2PE", "1JN", "2JN", "3JN", "JUD", "REV"
        ];
        var entries = ids.Reverse().Select(id => ($"nested/{id}.usfm", Book(id, id, "\\v 1 Sample text.")))
            .Append(("FRT.usfm", "\\id FRT\n\\h Front Matter\n\\ip Introductory material.\n"))
            .Append(("INT.usfm", "\\id INT\n\\h Introduction\n\\ip Introductory material.\n")).ToArray();
        WithZip(entries, path =>
        {
            var bible = UsfmBible.Load(path);
            Equal(66, bible.Books.Count);
            Equal(39, bible.GetBooks(Testament.Old).Count);
            Equal(27, bible.GetBooks(Testament.New).Count);
            Equal(66, bible.Books[0].Id);
            Equal(1, bible.Books[^1].Id);
            Equal(true, bible.Books.Select(book => book.Code).SequenceEqual(ids.Reverse()));
            Equal("Sample text.", bible.Select(43, 1, 1).Verses.Single().Text);
        });
    }

    private static void ReadsInlineText()
    {
        var text = Book("GEN", "Genesis", """
            \v 1 In the \add beginning\add* God created the heavens and the earth.\f + \fr 1:1 \ft This is a footnote.\f*
            \v 2 And \pn Adam\pn* named \add \+pn Eve\+pn*\add*.
            \v 3 First line
            \q1 second line.
            \v 4 \w In|strong="H8064"\w* \w the|strong="H1254"\w* beginning.
            \v 5 His son \pn Eli\pn*\f - \fr 1:5 \ft Another name: \+pn Aaron\+pn*\f* continued.
            \v 6 The people listened.\f - \fr 1:6 \ft Some manuscripts add \fv 7\fv* \ft \+pn A person\+pn* left.\f*
            """);
        WithZip([("01-GEN.usfm", text)], path =>
        {
            var bible = UsfmBible.Load(path);
            Equal("Genesis", bible.GetBook(1).Name);
            Equal("In the beginning God created the heavens and the earth.", bible.Select(1, 1, 1).Verses.Single().Text);
            Equal("And Adam named Eve.", bible.Select(1, 1, 2).Verses.Single().Text);
            Equal("First line second line.", bible.Select(1, 1, 3).Verses.Single().Text);
            Equal("In the beginning.", bible.Select(1, 1, 4).Verses.Single().Text);
            Equal("His son Eli continued.", bible.Select(1, 1, 5).Verses.Single().Text);
            Equal("The people listened.", bible.Select(1, 1, 6).Verses.Single().Text);
        });
    }

    private static void ReadsBridge()
    {
        WithZip([("GEN.usfm", Book("GEN", "Genesis", """
            \v 6-8 These verses share one text.
            \v 9 The next verse.
            """))], path =>
        {
            var bible = UsfmBible.Load(path);
            var verses = bible.GetChapter(1, 1);
            Equal(2, verses.Count);
            Equal(6, verses[0].Number);
            Equal(8, verses[0].EndNumber);
            Equal("These verses share one text.", verses[0].Text);
            var middle = bible.Select(1, 1, 7);
            Equal(1, middle.Verses.Count);
            Equal(6, middle.Verses[0].Number);
            Equal(8, middle.Verses[0].EndNumber);
            var full = bible.Select(1, 1, 6, 9);
            Equal(2, full.Verses.Count);
            Equal("These verses share one text.", full.Verses[0].Text);
        });
    }

    private static void KeepsTextAroundNotes()
    {
        WithZip([("GEN.usfm", Book("GEN", "Genesis", """
            \v 1 First\f + \fr 1:1 \ft Omitted note.\f*second.
            \v 2 First \f + \fr 1:2 \ft Omitted note.\f*second.
            \v 3 他\f + \fr 1:3 \ft 注释文字。\f*好。
            \v 4 A word\x + \xo 1:4 \xt GEN 1:1\x*, then the next.
            """))], path =>
        {
            var bible = UsfmBible.Load(path);
            Equal("Firstsecond.", bible.Select(1, 1, 1).Verses.Single().Text);
            Equal("First second.", bible.Select(1, 1, 2).Verses.Single().Text);
            Equal("他好。", bible.Select(1, 1, 3).Verses.Single().Text);
            Equal("A word, then the next.", bible.Select(1, 1, 4).Verses.Single().Text);
        });
    }

    private static void KeepsAcrosticHeadingWithNextVerse()
    {
        WithZip([("PSA.usfm", """
            \id PSA
            \h Psalms
            \c 1
            \qa א ALEPH.
            \q1
            \v 1 The first line.
            \v 2 The second line.
            \qa ב BETH.
            \q1
            \v 3 The next stanza.
            """)], path =>
        {
            var bible = UsfmBible.Load(path);
            Equal("א ALEPH. The first line.", bible.Select(19, 1, 1).Verses.Single().Text);
            Equal("The second line.", bible.Select(19, 1, 2).Verses.Single().Text);
            Equal("ב BETH. The next stanza.", bible.Select(19, 1, 3).Verses.Single().Text);
        });
    }

    private static void RejectsMalformedNotes()
    {
        foreach (var marker in new[] { "f", "fe", "ef", "x", "ex" })
        {
            WithZip([("GEN.usfm", Book("GEN", "Genesis", $"\\v 1 Text.\\{marker} + \\ft Unclosed note.\n\\v 2 More verse text."))],
                path => Throws<InvalidDataException>(() => UsfmBible.Load(path)));
        }
        WithZip([("GEN.usfm", Book("GEN", "Genesis", "\\v 1 Text.\\f + \\ft Note.\\x* More text."))],
            path => Throws<InvalidDataException>(() => UsfmBible.Load(path)));
    }

    private static void KeepsCenteredPoetryInSourceOrder()
    {
        WithZip([("PSA.usfm", """
            \id PSA
            \h Psalms
            \c 1
            \qc Opening centered poem.
            \q1
            \v 1 First verse.
            \qc Centered continuation.
            \q1 More of the first verse.
            \v 2 The second verse.
            """)], path =>
        {
            var bible = UsfmBible.Load(path);
            Equal("Opening centered poem. First verse. Centered continuation. More of the first verse.", bible.Select(19, 1, 1).Verses.Single().Text);
            Equal("The second verse.", bible.Select(19, 1, 2).Verses.Single().Text);
        });
    }

    private static void KeepsPoetryContext()
    {
        var text = """
            \id PSA
            \h Psalms
            \c 1
            \d A psalm of a singer.
            \q1
            \v 1 The first line.
            \sp [First speaker]
            \q1 A response.
            \sp [Second speaker]
            \q1
            \v 2 The next line.
            \d For the musicians.
            """;
        WithZip([("PSA.usfm", text)], path =>
        {
            var bible = UsfmBible.Load(path);
            Equal("A psalm of a singer. The first line. [First speaker] A response.", bible.Select(19, 1, 1).Verses.Single().Text);
            Equal("[Second speaker] The next line. For the musicians.", bible.Select(19, 1, 2).Verses.Single().Text);
        });
    }

    private static void RejectsMissingVerse()
    {
        WithZip([("GEN.usfm", Book("GEN", "Genesis", """
            \v 3 Real third verse.\f + \ft A note mentioning verse 4, not verse text.\f*
            \v 5 Real fifth verse.
            """))], path =>
        {
            var bible = UsfmBible.Load(path);
            Equal(2, bible.GetChapter(1, 1).Count);
            Throws<ArgumentOutOfRangeException>(() => bible.Select(1, 1, 4));
            var range = bible.Select(1, 1, 3, 5);
            Equal(2, range.Verses.Count);
            Equal(3, range.Verses[0].Number);
            Equal(5, range.Verses[1].Number);
        });
    }

    private static void SkipsEmptySourceVerses()
    {
        WithZip([("GEN.usfm", """
            \id GEN
            \h Genesis
            \c 1
            \p
            \v 1 First verse.
            \v 2
            \m
            \v 3
            \m Third verse continues after a paragraph marker.
            \v 4 \f + \ft A note, not scripture.\f*
            \v 5
            \c 2
            \p
            \v 1
            \m
            \v 2 \w Next|strong="H1"\w* chapter.
            """)], path =>
        {
            var bible = UsfmBible.Load(path);
            Equal(2, bible.GetBook(1).ChapterCount);
            Equal(2, bible.GetChapter(1, 1).Count);
            Equal("First verse.", bible.Select(1, 1, 1).Verses.Single().Text);
            Equal("Third verse continues after a paragraph marker.", bible.Select(1, 1, 3).Verses.Single().Text);
            foreach (var empty in new[] { 2, 4, 5 })
                Throws<ArgumentOutOfRangeException>(() => bible.Select(1, 1, empty));
            var range = bible.Select(1, 1, 1, 3);
            Equal(2, range.Verses.Count);
            Equal(3, range.Verses[1].Number);
            Equal(1, bible.GetChapter(1, 2).Count);
            Equal(2, bible.GetChapter(1, 2)[0].Number);
            Equal("Next chapter.", bible.Select(1, 2, 2).Verses.Single().Text);
            Throws<ArgumentOutOfRangeException>(() => bible.Select(1, 2, 1));
            var parser = new PassageReferenceParser(bible);
            Equal(false, parser.TryParseMany("Genesis 1:2", out _, out _));
        });
    }

    private static void RejectsUnextractedSourceText()
    {
        // A complete note is not permission to ignore other source text that
        // the parser cannot include in the requested scripture segment.
        WithZip([("GEN.usfm", Book("GEN", "Genesis", """
            \v 1 \f + \ft A note.\f*
            \s1 Source text outside a scripture paragraph.
            \p
            \v 2 Second verse.
            """))], path => Throws<InvalidDataException>(() => UsfmBible.Load(path)));
        WithZip([("GEN.usfm", Book("GEN", "Genesis", "\\v 1\n\\v 2\n"))],
            path => Throws<InvalidDataException>(() => UsfmBible.Load(path)));
    }

    private static void ReadsEnglishReferences()
    {
        // Supply earlier chapters too: books are validated for consecutive chapters.
        var book = "\\id 1CO\n\\h 1 Corinthians\n\\toc2 1 Corinthians\n" +
            string.Concat(Enumerable.Range(1, 13).Select(i => $"\\c {i}\n\\v {(i == 13 ? 4 : 1)} Love is patient.\n"));
        WithZip([("1CO.usfm", book)], path =>
        {
            var bible = UsfmBible.Load(path);
            var parser = new PassageReferenceParser(bible);
            if (!parser.TryParseMany("1 Corinthians 13:4", out var passages, out var error))
                throw new InvalidOperationException(error);
            Equal(1, passages.Count);
            Equal(46, passages[0].BookId);
            Equal("Love is patient.", bible.Resolve(passages[0]).Verses.Single().Text);
        });
    }

    private static void RejectsInvalidArchives()
    {
        WithZip([], path => Throws<InvalidDataException>(() => UsfmBible.Load(path)));
        WithZip([("a.usfm", Book("GEN", "Genesis", "\\v 1 One.")), ("b.usfm", Book("GEN", "Genesis", "\\v 1 Duplicate."))],
            path => Throws<InvalidDataException>(() => UsfmBible.Load(path)));
        WithZip([("GEN.usfm", Book("GEN", "Genesis", "\\v 1-3 One.\n\\v 3 Two."))],
            path => Throws<InvalidDataException>(() => UsfmBible.Load(path)));
        WithZip([("GEN.usfm", Book("GEN", "Genesis", "\\v 1 Text.\\f + \\ft Missing closing marker."))],
            path => Throws<InvalidDataException>(() => UsfmBible.Load(path)));
        // Some exports concatenate books into one file. The loader must reject
        // that structure instead of assigning both books' verses to Genesis.
        WithZip([("GEN-EXO.usfm", Book("GEN", "Genesis", "\\v 1 First book.") + Book("EXO", "Exodus", "\\v 1 Second book."))],
            path => Throws<InvalidDataException>(() => UsfmBible.Load(path)));

        var directory = Path.Combine(Path.GetTempPath(), "ScriptureCompareUsfmTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var badZip = Path.Combine(directory, "bad.zip");
            File.WriteAllText(badZip, "not a zip");
            Throws<InvalidDataException>(() => UsfmBible.Load(badZip));
            var badUtf8 = Path.Combine(directory, "bad-utf8.zip");
            using (var archive = ZipFile.Open(badUtf8, ZipArchiveMode.Create))
            using (var stream = archive.CreateEntry("GEN.usfm").Open())
            {
                var prefix = Encoding.ASCII.GetBytes("\\id GEN\n\\h Genesis\n\\c 1\n\\v 1 ");
                stream.Write(prefix);
                stream.WriteByte(0xff);
            }
            Throws<InvalidDataException>(() => UsfmBible.Load(badUtf8));
        }
        finally { Directory.Delete(directory, true); }
    }

    private static string Book(string id, string title, string verses) =>
        $"\\id {id}\n\\h {title}\n\\toc1 {title}\n\\c 1\n\\p\n{verses}\n";

    private static void WithZip((string Name, string Text)[] entries, Action<string> test)
    {
        var directory = Path.Combine(Path.GetTempPath(), "ScriptureCompareUsfmTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "bible.zip");
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                foreach (var (name, content) in entries)
                {
                    using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
                    writer.Write(content);
                }
            }
            test(path);
        }
        finally { Directory.Delete(directory, true); }
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"预期“{expected}”，实际“{actual}”");
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"预期抛出 {typeof(T).Name}");
    }
}
