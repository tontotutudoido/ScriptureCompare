using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using ScriptureCompare.App;
using ScriptureCompare.Core;

internal static class ExtendedBookPickerTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Stepped picker lists Catholic Old Testament books in source order and retains sparse chapters and bridges", SteppedPickerUsesSource);
        yield return ("Pinned picker exposes unknown books as Other and retains their original references", PinnedPickerUsesOtherBooks);
        yield return ("Ordinary Bibles retain Old/New groups without an empty Other group", OmitsEmptyGroups);
        yield return ("Duplicate source book names are distinguished by code in both pickers", DistinguishesDuplicateNames);
        yield return ("Extended-book quick input, live snapshot and meeting export preserve source identity", ExtendedBooksReachProjectionAndExport);
    }

    private static void SteppedPickerUsesSource()
    {
        using var fixture = new Fixture();
        var bible = fixture.Bible;
        var picker = new PassagePickerWindow(bible);
        var choices = (Panel)picker.FindName("ChoicesPanel");
        Check(Labels(choices).Any(text => text.StartsWith("旧约", StringComparison.Ordinal)) &&
            Labels(choices).Any(text => text.StartsWith("新约", StringComparison.Ordinal)) &&
            Labels(choices).Any(text => text.StartsWith("其他书卷", StringComparison.Ordinal)), "Nonempty groups are missing.");
        Click(choices, text => text.StartsWith("旧约", StringComparison.Ordinal));
        Check(Labels(choices).SequenceEqual(["多俾亚传", "友弟德传", "玛加伯上", "创世记"]), "Catholic Old Testament books were omitted or reordered by legacy numeric IDs.");
        Click(choices, text => text == "多俾亚传");
        Check(Labels(choices).SequenceEqual(["第1章", "第3章"]), "The picker invented a missing chapter.");
        Click(choices, text => text == "第1章");
        Check(Labels(choices).SequenceEqual(["第1节", "第2-3节"]), "The picker split or renumbered a bridge.");
        Click(choices, text => text == "第2-3节");
        // The single-verse action stays outside the scrolling context list.
        ((Button)picker.FindName("SingleVerseButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var summary = choices.Children.OfType<StackPanel>().Single();
        Check(summary.Children.OfType<TextBlock>().Any(block => block.Text.Contains("2-3", StringComparison.Ordinal)) &&
            summary.Children.OfType<TextBlock>().Any(block => block.Text.Contains("Tobit bridge.", StringComparison.Ordinal)), "Bridge confirmation lost its source reference or body.");
        var tob = bible.Books.Single(book => book.Code == "TOB");
        var seeded = new PassagePickerWindow(bible, new PassageBlock { BookId = tob.Id, Chapter = 3, StartVerse = 7, EndVerse = 7 });
        Check(Field<BookInfo>(seeded, "_book").Code == "TOB", "An existing extended-book passage cannot seed the picker.");
        picker.Close();
        seeded.Close();
    }

    private static void PinnedPickerUsesOtherBooks()
    {
        using var fixture = new Fixture();
        var picker = new SingleScreenPassagePickerWindow(fixture.Bible);
        var groups = (Panel)picker.FindName("TestamentPanel");
        Click(groups, text => text == "其他书卷");
        var books = (Panel)picker.FindName("BookPanel");
        Check(Labels(books).SequenceEqual(["未知外卷"]), "Unknown books were hidden or mixed with New Testament books.");
        Click(books, text => text == "未知外卷");
        var chapters = (Panel)picker.FindName("ChapterPanel");
        Check(Labels(chapters).SequenceEqual(["1", "3"]), "Pinned picker did not use the source chapter numbers.");
        Click(chapters, text => text == "3");
        var verses = (Panel)picker.FindName("StartVersePanel");
        Check(Labels(verses).SequenceEqual(["2-3"]), "Unknown-book bridge was split or omitted.");
        Click(verses, text => text == "2-3");
        Check(((Button)picker.FindName("SingleVerseButton")).Visibility == Visibility.Visible &&
            ((TextBlock)picker.FindName("SelectionPathText")).Text.Contains("其他书卷", StringComparison.Ordinal), "Unknown-book selection has the wrong group or cannot complete a single bridge.");
        var xzz = fixture.Bible.Books.Single(book => book.Code == "XZZ");
        var seeded = new SingleScreenPassagePickerWindow(fixture.Bible,
            new PassageBlock { BookId = xzz.Id, Chapter = 3, StartVerse = 2, EndVerse = 2 });
        Check(Field<BookInfo>(seeded, "_book").Code == "XZZ" && Field<Testament?>(seeded, "_testament") == Testament.Other,
            "A large unknown-book ID could not seed the pinned picker.");
        picker.Close();
        seeded.Close();
    }

    private static void OmitsEmptyGroups()
    {
        using var fixture = new Fixture(["GEN", "JHN"]);
        var stepped = new PassagePickerWindow(fixture.Bible);
        var pinned = new SingleScreenPassagePickerWindow(fixture.Bible);
        Check(Labels((Panel)stepped.FindName("ChoicesPanel")).SequenceEqual(["旧约（1卷）", "新约（1卷）"]), "Ordinary Bibles should keep their familiar two groups.");
        Check(Labels((Panel)pinned.FindName("TestamentPanel")).SequenceEqual(["旧约", "新约"]), "Pinned picker displayed an empty Other group.");
        stepped.Close();
        pinned.Close();
    }

    private static void DistinguishesDuplicateNames()
    {
        using var fixture = new Fixture(["TOB", "JDT"], duplicateNames: true);
        var stepped = new PassagePickerWindow(fixture.Bible);
        var pinned = new SingleScreenPassagePickerWindow(fixture.Bible);
        Click((Panel)stepped.FindName("ChoicesPanel"), text => text.StartsWith("旧约", StringComparison.Ordinal));
        Click((Panel)pinned.FindName("TestamentPanel"), text => text == "旧约");
        var expected = new[] { "同名书卷（TOB）", "同名书卷（JDT）" };
        Check(Labels((Panel)stepped.FindName("ChoicesPanel")).SequenceEqual(expected) &&
            Labels((Panel)pinned.FindName("BookPanel")).SequenceEqual(expected), "Identical source names need distinct code labels.");
        var parser = new PassageReferenceParser(fixture.Bible);
        Check(!parser.TryParseMany("同名书卷1:1", out _, out var error) && error.Contains("歧义", StringComparison.Ordinal), "Quick input silently chose one of two identical names.");
        Check(parser.TryParseMany("TOB1:1 JDT1:1", out var explicitBooks, out error) && explicitBooks.Count == 2, error);
        stepped.Close();
        pinned.Close();
    }

    private static void ExtendedBooksReachProjectionAndExport()
    {
        using var fixture = new Fixture();
        var controller = fixture.Controller;
        ((TextBox)controller.FindName("QuickReferenceTextBox")).Text = "TOB1:2 XZZ3:2";
        Invoke(controller, "AddQuickReferences");
        Check(controller.CurrentPage.Passages.Select(block => block.Snapshot!.Selection.Book.Code).SequenceEqual(["TOB", "XZZ"]), "Quick input did not capture extended source book identities.");
        Check(controller.CurrentPage.Passages[0].Snapshot!.Selection.Book.Testament == Testament.Old &&
            controller.CurrentPage.Passages[1].Snapshot!.Selection.Book.Testament == Testament.Other, "Captured groups differ from the source.");
        var projection = fixture.NewProjection();
        projection.ApplyFontAdjustment(controller.CurrentPage.Id, 4);
        var path = Path.Combine(fixture.Directory, "extended.scsermon");
        var files = new SermonFileService();
        files.Export(path, controller.CurrentPlan);
        var restored = files.Import(path, EmptyBible.Instance).Pages.Single().Passages;
        Check(restored.Select(block => block.Snapshot!.Selection.Book.Code).SequenceEqual(["TOB", "XZZ"]) &&
            restored.All(block => block.Snapshot!.Selection.Verses.Single().EndNumber == 3), "Meeting export lost extra-book identities or bridges.");
    }

    private static string[] Labels(Panel panel) => panel.Children.OfType<Button>().Select(button => button.Content.ToString()!).ToArray();
    private static void Click(Panel panel, Func<string, bool> match) =>
        panel.Children.OfType<Button>().Single(button => match(button.Content.ToString()!)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
    private static void Set(object target, string name, object? value) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    private static void Invoke(object target, string name, params object[] arguments) => target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, arguments);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Fixture : IDisposable
    {
        private ProjectionWindow? _projection;
        public Fixture(string[]? included = null, bool duplicateNames = false)
        {
            if (Application.Current is null)
            {
                var app = new TestApplication();
                app.InitializeComponent();
            }
            DirectoryInfo? root = new(AppContext.BaseDirectory);
            while (root is not null && !File.Exists(Path.Combine(root.FullName, "ScriptureCompare.sln"))) root = root.Parent;
            if (root is null) throw new DirectoryNotFoundException("Repository not found.");
            Directory = Path.Combine(root.FullName, "tests", "ScriptureCompare.App.Tests", "obj", "extended-books", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(Directory);
            var path = Path.Combine(Directory, "extended.zip");
            var books = new[]
            {
                (Code: "TOB", Name: "多俾亚传", Body: "\\c 1\n\\p\n\\v 1 Tobit first.\n\\v 2-3 Tobit bridge.\n\\c 3\n\\p\n\\v 7 Tobit third chapter.\n"),
                (Code: "JDT", Name: "友弟德传", Body: "\\c 1\n\\p\n\\v 1 Judith body.\n"),
                (Code: "1MA", Name: "玛加伯上", Body: "\\c 1\n\\p\n\\v 1 Maccabees body.\n"),
                (Code: "GEN", Name: "创世记", Body: "\\c 1\n\\p\n\\v 1 Genesis body.\n"),
                (Code: "JHN", Name: "约翰福音", Body: "\\c 1\n\\p\n\\v 1 John body.\n"),
                (Code: "XZZ", Name: "未知外卷", Body: "\\c 1\n\\p\n\\v 1 Unknown first.\n\\c 3\n\\p\n\\v 2-3 Unknown bridge.\n")
            };
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                var ordinal = 0;
                foreach (var book in books.Where(book => included is null || included.Contains(book.Code)))
                {
                    using var writer = new StreamWriter(archive.CreateEntry($"{++ordinal:D2}-{book.Code}.usfm").Open());
                    writer.Write($"\\id {book.Code}\n\\h {(duplicateNames ? "同名书卷" : book.Name)}\n" + book.Body);
                }
            }
            var result = BibleImportService.Load(path);
            Check(result.CanUse, result.Report.ToText());
            Bible = result.Bible!;
            Controller = new MainWindow(Bible, new LocalDataStore(Path.Combine(Directory, "isolated-user-data")), new DisplaySettings());
        }
        public string Directory { get; }
        public IBible Bible { get; }
        public MainWindow Controller { get; }
        public ProjectionWindow NewProjection()
        {
            _projection = new ProjectionWindow(Controller, true);
            Set(Controller, "_projectionWindow", _projection);
            _projection.LoadSnapshot(Controller.CurrentPage.Id, 0, 0);
            return _projection;
        }
        public void Dispose()
        {
            Set(Controller, "_allowClose", true);
            _projection?.Close();
            Controller.Close();
        }
    }
}
