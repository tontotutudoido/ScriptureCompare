using System.Collections;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using ScriptureCompare.App;
using ScriptureCompare.Core;

internal static class BibleLibrarySwitchTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Switching Bible retains existing editor, copied page and live positions", KeepsPreparedAndLiveContent);
        yield return ("Live scripture stays in its source Bible after font rebuild and navigation", KeepsLiveRebuilds);
        yield return ("New quick references and inserted passages use the newly active Bible", NewSelectionsUseActiveBible);
        yield return ("Mixed Bible meeting export retains source text when reopened under another Bible", ExportsMixedTranslations);
        yield return ("Both passage pickers safely reset an old reference absent from the active Bible", PickersResetMissingReference);
        yield return ("Bible import menu and persistent list expose both Bibles and their reports", ListsBiblesAndReports);
    }

    private static void KeepsPreparedAndLiveContent()
    {
        using var fixture = new Fixture();
        var controller = fixture.Controller;
        var page = AddAlphaPage(controller);
        var legacy = new PassageBlock { BookId = 1, Chapter = 1, StartVerse = 2, EndVerse = 3 };
        controller.CurrentPlan.Passages.Add(legacy);
        var copy = page.DuplicateForEditing();
        Set(controller, "_copiedPage", copy);
        var projection = fixture.NewProjection(page, 1, 77);
        var beforeLive = LivePages(projection)[0];
        var beforeSmall = SmallPositions(projection)[page.Id];
        var beforeScroll = ScrollPositions(projection)[page.Id];
        var beforePreview = Field<object?>(controller, "_livePreviewState");
        var beforeUpdated = controller.CurrentPlan.UpdatedAt;
        Set(controller, "_hasUnsavedSessionChanges", false);
        Set(controller, "_hasUnsynchronizedChanges", false);
        Field<Dictionary<Guid, int>>(controller, "_editSmallPagePositions")[page.Id] = 2;
        Field<Dictionary<Guid, double>>(controller, "_editScrollPositions")[page.Id] = 45;

        fixture.SelectBeta();

        Check(controller.Bible.Title == fixture.Beta.Entry.Name, "Active Bible did not change.");
        Check(page.Passages[0].Snapshot?.BibleTitle == fixture.Alpha.Entry.Name && AlphaText(page.Passages[0], controller.Bible), "Prepared scripture was replaced by the active Bible.");
        Check(legacy.Snapshot?.BibleTitle == fixture.Alpha.Entry.Name && legacy.Resolve(controller.Bible).Verses.Single().EndNumber == 3,
            "A legacy plan reference lost its source Bible or bridge.");
        Check(copy.Passages[0].Snapshot?.BibleTitle == fixture.Alpha.Entry.Name && AlphaText(copy.Passages[0], controller.Bible), "A copied but unpasted page lost its original Bible.");
        Check(ReferenceEquals(beforeLive, LivePages(projection)[0]) && ReferenceEquals(beforePreview, Field<object?>(controller, "_livePreviewState")), "Switching rebuilt or replaced the current live snapshot.");
        Check(SmallPositions(projection)[page.Id] == beforeSmall && ScrollPositions(projection)[page.Id] == beforeScroll, "Switching moved the live page or scroll position.");
        Check(Field<Dictionary<Guid, int>>(controller, "_editSmallPagePositions")[page.Id] == 2 &&
            Field<Dictionary<Guid, double>>(controller, "_editScrollPositions")[page.Id] == 45, "Switching reset editor positions.");
        Check(!Field<bool>(controller, "_hasUnsavedSessionChanges") && !Field<bool>(controller, "_hasUnsynchronizedChanges") &&
            controller.CurrentPlan.UpdatedAt == beforeUpdated, "Switching marked or changed the meeting.");
        Invoke(controller, "RefreshPassages");
        var rows = ((ItemsControl)controller.FindName("PassagesList")).Items.Cast<PassageRow>().ToArray();
        Check(rows.Length == 1 && rows[0].Body.Contains("Alpha source", StringComparison.Ordinal), "Refreshing the editor changed source scripture.");
        Invoke(controller, "PastePage", page, false);
        Check(controller.CurrentPlan.Pages.Count == 2 && AlphaText(controller.CurrentPage.Passages[0], controller.Bible), "Pasting after a switch changed the copied scripture.");
    }

    private static void KeepsLiveRebuilds()
    {
        using var fixture = new Fixture();
        var controller = fixture.Controller;
        var page = AddAlphaPage(controller);
        var scrollPage = page.DuplicateForEditing();
        scrollPage.DisplayMode = PageDisplayMode.Scroll;
        controller.CurrentPlan.Pages.Add(scrollPage);
        var projection = fixture.NewProjection(page, 1, 0);
        Check(Property<IList>(LivePages(projection)[0], "Paginated").Count > 1, "Fixture must span several small pages.");
        fixture.SelectBeta();
        projection.ApplyFontAdjustment(page.Id, 4);
        projection.NavigateRight();
        projection.NavigateLeft();
        AssertAlphaLiveLayouts(projection, controller.Bible);

        projection.NavigateDown();
        Check(projection.LivePageId == scrollPage.Id && projection.CurrentMode == PageDisplayMode.Scroll, "Did not reach the scrolling scripture page.");
        Invoke(projection, "SetScrollPosition", 120d, false);
        Check(ScrollPositions(projection)[scrollPage.Id] > 0, "Fixture must have a usable scroll range.");
        fixture.SelectAlpha();
        var beforeScroll = ScrollPositions(projection)[scrollPage.Id];
        var beforeLive = LivePages(projection)[1];
        fixture.SelectBeta();
        Check(ScrollPositions(projection)[scrollPage.Id] == beforeScroll && ReferenceEquals(beforeLive, LivePages(projection)[1]), "Switching changed live scrolling state.");
        projection.ApplyFontAdjustment(scrollPage.Id, 8);
        Invoke(projection, "RebuildLayouts");
        AssertAlphaLiveLayouts(projection, controller.Bible);
    }

    private static void NewSelectionsUseActiveBible()
    {
        using var fixture = new Fixture();
        var controller = fixture.Controller;
        var page = AddAlphaPage(controller);
        fixture.SelectBeta();
        ((TextBox)controller.FindName("QuickReferenceTextBox")).Text = "约1:1";
        Invoke(controller, "AddQuickReferences");
        var quick = page.Passages[^1];
        Check(quick.BookId == 43 && quick.Snapshot?.BibleTitle == fixture.Beta.Entry.Name && quick.Resolve(controller.Bible).Verses[0].Text == "Beta verse one.", "Quick input used the old Bible or lost its snapshot.");
        var inserted = new PassageBlock { BookId = 43, Chapter = 1, StartVerse = 2, EndVerse = 2 };
        controller.InsertPassage(inserted, page.Passages.Count);
        Check(inserted.Snapshot?.BibleTitle == fixture.Beta.Entry.Name && inserted.Resolve(controller.Bible).Verses[0].Text == "Beta verse two.", "A newly picked passage did not capture the active Bible.");
        Check(AlphaText(page.Passages[0], controller.Bible), "Adding new-Bible scripture changed an earlier passage.");
        var previousId = quick.Id;
        controller.ReplacePassage(previousId, new PassageBlock { BookId = 43, Chapter = 1, StartVerse = 2, EndVerse = 2 });
        var replaced = page.Passages.Single(block => block.Id == previousId);
        Check(replaced.Snapshot?.BibleTitle == fixture.Beta.Entry.Name && replaced.Resolve(controller.Bible).Verses[0].Text == "Beta verse two.", "Explicit re-selection did not capture its new text.");
    }

    private static void ExportsMixedTranslations()
    {
        using var fixture = new Fixture();
        var controller = fixture.Controller;
        var page = AddAlphaPage(controller);
        fixture.SelectBeta();
        controller.InsertPassage(new PassageBlock { BookId = 43, Chapter = 1, StartVerse = 1, EndVerse = 2 }, page.Passages.Count);
        var path = Path.Combine(fixture.Directory, "mixed.scsermon");
        var files = new SermonFileService();
        files.Export(path, controller.CurrentPlan);
        foreach (var active in new IBible[] { controller.Bible, new EmptyBible() })
        {
            var imported = files.Import(path, active).Pages.Single().Passages;
            Check(AlphaText(imported[0], active) && imported[0].Snapshot?.BibleTitle == fixture.Alpha.Entry.Name, "Exported A scripture was replaced by the active Bible.");
            Check(imported[1].Snapshot?.BibleTitle == fixture.Beta.Entry.Name &&
                imported[1].Resolve(active).Verses.Select(verse => verse.Text).SequenceEqual(["Beta verse one.", "Beta verse two."]), "Exported B scripture was lost or changed.");
        }
    }

    private static void PickersResetMissingReference()
    {
        using var fixture = new Fixture();
        var old = new PassageBlock { BookId = 1, Chapter = 1, StartVerse = 2, EndVerse = 3 };
        old.Capture(fixture.Alpha.Result.Bible!);
        fixture.SelectBeta();
        var current = fixture.Controller.Bible;
        var picker = new PassagePickerWindow(current, old);
        var pinned = new SingleScreenPassagePickerWindow(current, old);
        Check(Field<BookInfo?>(picker, "_book") is null && Field<BookInfo?>(pinned, "_book") is null, "An unavailable old reference must restart selection safely.");
        Check(picker.Title.Contains(current.Title, StringComparison.Ordinal) && pinned.Title.Contains(current.Title, StringComparison.Ordinal), "Pickers do not identify their active Bible.");
        var beta = new PassageBlock { BookId = 43, Chapter = 1, StartVerse = 1, EndVerse = 1 };
        var seeded = new PassagePickerWindow(current, beta);
        var seededPinned = new SingleScreenPassagePickerWindow(current, beta);
        Check(Field<BookInfo?>(seeded, "_book")?.Id == 43 && Field<BookInfo?>(seededPinned, "_book")?.Id == 43, "A valid active-Bible reference should remain selectable.");
        picker.Close();
        pinned.Close();
        seeded.Close();
        seededPinned.Close();
    }

    private static void ListsBiblesAndReports()
    {
        using var fixture = new Fixture();
        fixture.SelectBeta();
        var controller = fixture.Controller;
        var import = (Button)controller.FindName("ImportButton");
        var headers = import.ContextMenu.Items.OfType<MenuItem>().Select(item => item.Header?.ToString() ?? "").ToArray();
        Check(headers.Any(header => header.Contains("圣经译本", StringComparison.Ordinal)) &&
            headers.Any(header => header.Contains("歌词", StringComparison.Ordinal)), "Import menu lost Bible or existing file import.");
        Check(((TextBlock)controller.FindName("CurrentBibleText")).Text.Contains(fixture.Beta.Entry.Name, StringComparison.Ordinal) &&
            ((Button)controller.FindName("BibleImportReportButton")).Content.ToString()!.Contains("圣经译本", StringComparison.Ordinal), "The active Bible or switch menu is missing.");
        var originalAlphaReport = fixture.Library.GetReport(fixture.Alpha.Entry.Id).ToText();
        var originalBetaReport = fixture.Library.GetReport(fixture.Beta.Entry.Id).ToText();
        File.Delete(fixture.AlphaSource);
        File.Delete(fixture.BetaSource);
        var reopened = new BibleLibrary(fixture.Store.RootDirectory);
        Check(reopened.GetEntries().Count == 2 && reopened.GetReport(fixture.Alpha.Entry.Id).ToText() == originalAlphaReport &&
            reopened.GetReport(fixture.Beta.Entry.Id).ToText() == originalBetaReport, "Reports depended on original download files or were replaced by a switch.");
        var window = new BibleLibraryWindow(reopened, new BibleLibraryWorkflow(reopened));
        var entries = Field<ListBox>(window, "_entries");
        Check(entries.Items.Count == 2, "Both persisted Bibles should appear in the switch list.");
        foreach (var entry in entries.Items.OfType<ListBoxItem>())
        {
            entries.SelectedItem = entry;
            Check(Field<Button>(window, "_reportButton").IsEnabled && Field<Button>(window, "_useButton").IsEnabled,
                "Each Bible must expose its own report and switch action.");
        }
        window.Close();
    }

    private static ProjectionPage AddAlphaPage(MainWindow controller)
    {
        var page = controller.CurrentPage;
        page.Passages.Add(new PassageBlock { BookId = 1, Chapter = 1, StartVerse = 1, EndVerse = 12 });
        return page;
    }

    private static void AssertAlphaLiveLayouts(ProjectionWindow projection, IBible fallback)
    {
        foreach (var live in LivePages(projection))
        {
            var source = Property<ProjectionPage>(live, "Source");
            Check(source.Passages.All(block => AlphaText(block, fallback)), "Live source changed to the active Bible after a rebuild.");
            var document = Property<ScripturePage>(live, "ScrollDocument");
            var text = string.Join(" ", document.Passages.SelectMany(passage => passage.Verses).Select(verse => verse.Text));
            Check(text.Contains("Alpha source", StringComparison.Ordinal) && text.Contains("Alpha bridge", StringComparison.Ordinal) &&
                !text.Contains("Beta", StringComparison.Ordinal), "Rebuilt live layout used the active Bible instead of its source text.");
        }
    }

    private static bool AlphaText(PassageBlock block, IBible fallback) =>
        block.Resolve(fallback).Verses.All(verse => verse.Text.StartsWith("Alpha ", StringComparison.Ordinal));
    private static object[] LivePages(ProjectionWindow projection) => Field<IList>(projection, "_livePages").Cast<object>().ToArray();
    private static Dictionary<Guid, int> SmallPositions(ProjectionWindow projection) => Field<Dictionary<Guid, int>>(projection, "_smallPagePositions");
    private static Dictionary<Guid, double> ScrollPositions(ProjectionWindow projection) => Field<Dictionary<Guid, double>>(projection, "_scrollPositions");
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
    private static T Property<T>(object target, string name) => (T)target.GetType().GetProperty(name)!.GetValue(target)!;
    private static void Set(object target, string name, object? value) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    private static void Invoke(object target, string name, params object[] arguments) => target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, arguments);
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly List<ProjectionWindow> _projections = [];
        public Fixture()
        {
            if (Application.Current is null)
            {
                var app = new TestApplication();
                app.InitializeComponent();
            }
            DirectoryInfo? root = new(AppContext.BaseDirectory);
            while (root is not null && !File.Exists(Path.Combine(root.FullName, "ScriptureCompare.sln"))) root = root.Parent;
            if (root is null) throw new DirectoryNotFoundException("Repository not found.");
            Directory = Path.Combine(root.FullName, "tests", "ScriptureCompare.App.Tests", "obj", "bible-library-switch", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(Directory);
            Store = new LocalDataStore(Path.Combine(Directory, "isolated-user-data"));
            Library = new BibleLibrary(Store.RootDirectory);
            AlphaSource = Path.Combine(Directory, "Translation-A.usfm");
            BetaSource = Path.Combine(Directory, "Translation-B.usx");
            var lines = new List<string> { "\\id GEN", "\\h Genesis", "\\c 1", "\\p" };
            for (var verse = 1; verse <= 12; verse++)
            {
                if (verse == 3) continue;
                lines.Add($"\\v {(verse == 2 ? "2-3" : verse.ToString())} Alpha {(verse == 2 ? "bridge" : "source")} {verse}. " +
                    string.Concat(Enumerable.Repeat("Original scripture text is retained. ", 12)));
            }
            File.WriteAllLines(AlphaSource, lines);
            File.WriteAllText(BetaSource, """
                <usx version="2.5"><book code="JHN" style="id">John</book>
                <chapter number="1" style="c"/><para style="p"><verse number="1" style="v"/>Beta verse one.
                <verse number="2" style="v"/>Beta verse two.</para></usx>
                """);
            Alpha = Import(AlphaSource);
            Beta = Import(BetaSource);
            Library.SetActive(Alpha.Entry.Id);
            Controller = new MainWindow(Alpha.Result.Bible!, Store, new DisplaySettings());
            Controller.ConfigureBibleLibrary(Library, Alpha);
        }
        public string Directory { get; }
        public string AlphaSource { get; }
        public string BetaSource { get; }
        public LocalDataStore Store { get; }
        public BibleLibrary Library { get; }
        public BibleLibrarySelection Alpha { get; }
        public BibleLibrarySelection Beta { get; }
        public MainWindow Controller { get; }
        private BibleLibrarySelection Import(string path)
        {
            using var prepared = Library.PrepareImport(path);
            Check(prepared.Result.CanUse, prepared.Result.Report.ToText());
            var result = prepared.Result;
            var entry = Library.CommitImport(prepared, false);
            return new BibleLibrarySelection(entry, result);
        }
        public void SelectBeta()
        {
            Library.SetActive(Beta.Entry.Id);
            Invoke(Controller, "ApplyBibleSelection", Beta);
        }
        public void SelectAlpha()
        {
            Library.SetActive(Alpha.Entry.Id);
            Invoke(Controller, "ApplyBibleSelection", Alpha);
        }
        public ProjectionWindow NewProjection(ProjectionPage page, int small, double scroll)
        {
            var projection = new ProjectionWindow(Controller, true);
            _projections.Add(projection);
            Set(Controller, "_projectionWindow", projection);
            projection.LoadSnapshot(page.Id, small, scroll);
            return projection;
        }
        public void Dispose()
        {
            Set(Controller, "_allowClose", true);
            foreach (var projection in _projections) projection.Close();
            Controller.Close();
        }
    }

    private sealed class EmptyBible : IBible
    {
        public string Title => "Unavailable Bible";
        public string Abbreviation => "Empty";
        public IReadOnlyList<BookInfo> Books => [];
        public IReadOnlyList<BookInfo> GetBooks(Testament testament) => [];
        public BookInfo GetBook(int bookId) => throw new InvalidOperationException("Snapshot must not consult the active Bible.");
        public IReadOnlyList<BibleVerse> GetChapter(int bookId, int chapter) => throw new InvalidOperationException("Snapshot must not consult the active Bible.");
        public PassageSelection Select(int bookId, int chapter, int startVerse, int? endVerse = null) => throw new InvalidOperationException("Snapshot must not consult the active Bible.");
        public PassageSelection Resolve(PassageBlock block) => throw new InvalidOperationException("Snapshot must not consult the active Bible.");
    }
}
