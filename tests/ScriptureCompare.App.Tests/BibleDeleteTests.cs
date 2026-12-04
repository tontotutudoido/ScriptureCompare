using System.Collections;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ScriptureCompare.App;
using ScriptureCompare.Core;

// Resources-only TestApplication, detached windows and isolated profiles only.
// Confirmation/notification hooks keep every deletion free of native dialogs.
internal static class BibleDeleteTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Cancelling translation deletion preserves the catalog, managed files and selection", CancelKeepsEverything);
        yield return ("Deleting another translation removes only its stored copy and report without activating it", DeletesInactiveOnly);
        yield return ("Deleting the current translation keeps meeting, copied page, live layout, preview, positions and font", DeletesActiveWithoutRebuilding);
        yield return ("Deleting the final translation captures old references and leaves lyrics, images and meeting export usable", DeletesLastWithoutLosingContent);
        yield return ("A translation can be imported and selected again after the library becomes empty", ReimportRestoresSelection);
        yield return ("Translation deletion and all list actions remain reachable in eight languages and large UI sizes", DeleteActionsFitEightLanguages);
    }

    private static void CancelKeepsEverything()
    {
        using var fixture = new Fixture();
        var window = fixture.NewList();
        var calls = 0;
        window.DeleteConfirmation = entry => { calls++; Check(entry.Id == fixture.Alpha.Entry.Id, "Confirmation was for another translation."); return false; };
        var catalog = File.ReadAllBytes(fixture.CatalogPath);
        var files = fixture.ManagedFiles(fixture.Alpha.Entry).ToDictionary(path => path, File.ReadAllBytes);
        var selected = Field<ListBox>(window, "_entries").SelectedItem;
        try
        {
            Check(window.DeleteSelected() is null && calls == 1, "Cancellation did not stop deletion after one confirmation.");
            Check(File.ReadAllBytes(fixture.CatalogPath).SequenceEqual(catalog) &&
                files.All(pair => File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)), "Cancellation changed the catalog, stored copy or report.");
            Check(fixture.Library.GetEntries().Count == 2 && fixture.Library.GetActiveEntry()?.Id == fixture.Alpha.Entry.Id &&
                ReferenceEquals(selected, Field<ListBox>(window, "_entries").SelectedItem) &&
                Field<Button>(window, "_deleteButton").IsEnabled && window.Selection is null && fixture.Notices.Count == 0,
                "Cancellation changed active/list selection, disabled deletion or showed an error.");
            fixture.AssertOriginalsUnchanged();
        }
        finally { window.Close(); }
    }

    private static void DeletesInactiveOnly()
    {
        using var fixture = new Fixture();
        var window = fixture.NewList();
        fixture.Select(window, fixture.Beta.Entry.Id);
        var activeFiles = fixture.ManagedFiles(fixture.Alpha.Entry).ToDictionary(path => path, File.ReadAllBytes);
        var removedFiles = fixture.ManagedFiles(fixture.Beta.Entry);
        var header = ((TextBlock)fixture.Window.FindName("CurrentBibleText")).Text;
        try
        {
            var result = window.DeleteSelected();
            fixture.Window.SynchronizeActiveBibleAfterLibraryChange();
            Check(result is { WasActive: false, StoredFilesDeleted: true } && result.DeletedEntry.Id == fixture.Beta.Entry.Id,
                "Deleting an inactive entry reported the wrong result.");
            Check(removedFiles.All(path => !File.Exists(path)) && activeFiles.All(pair => File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)),
                "Deletion retained the selected copy/report or changed the active entry files.");
            Check(fixture.Library.GetActiveEntry()?.Id == fixture.Alpha.Entry.Id && fixture.Window.Bible.Title == fixture.Alpha.Entry.Name &&
                ((TextBlock)fixture.Window.FindName("CurrentBibleText")).Text == header, "Deleting another entry activated it or changed the active header.");
            var entries = Field<ListBox>(window, "_entries");
            Check(entries.Items.Count == 1 && ((BibleLibraryEntry)((ListBoxItem)entries.SelectedItem).Tag).Id == fixture.Alpha.Entry.Id &&
                Field<Button>(window, "_deleteButton").IsEnabled && Field<Button>(window, "_reportButton").IsEnabled && window.Selection is null,
                "The remaining translation lost selection or actions, or deletion selected a new Bible.");
            var reopened = new BibleLibrary(fixture.Store.RootDirectory);
            Check(reopened.GetEntries().Single().Id == fixture.Alpha.Entry.Id && reopened.Load(fixture.Alpha.Entry.Id).CanUse,
                "The remaining translation did not survive reopening the library.");
            Check(fixture.Notices.Count == 0, "Successful deletion showed an unexpected error.");
            fixture.AssertOriginalsUnchanged();
        }
        finally { window.Close(); }
    }

    private static void DeletesActiveWithoutRebuilding()
    {
        foreach (var mode in new[] { PageDisplayMode.Paginated, PageDisplayMode.Scroll })
        {
            using var fixture = new Fixture();
            var controller = fixture.Window;
            var page = controller.CurrentPage;
            page.DisplayMode = mode;
            page.FontAdjustment = 8;
            controller.InsertPassage(NewBlock(1, 31), 0);
            var copied = page.DuplicateForEditing();
            Set(controller, "_copiedPage", copied);
            var projection = fixture.NewProjection(page, mode == PageDisplayMode.Paginated ? 1 : 0, mode == PageDisplayMode.Scroll ? 120 : 0);
            projection.ToggleBlackout();
            Check(mode == PageDisplayMode.Scroll
                ? Field<Dictionary<Guid, double>>(projection, "_scrollPositions")[page.Id] > 0
                : Field<Dictionary<Guid, int>>(projection, "_smallPagePositions")[page.Id] > 0,
                "The fixture must have a nonzero live page or scroll position.");
            Field<Dictionary<Guid, int>>(controller, "_editSmallPagePositions")[page.Id] = 2;
            Field<Dictionary<Guid, double>>(controller, "_editScrollPositions")[page.Id] = 47;
            Set(controller, "_hasUnsavedSessionChanges", false);
            Set(controller, "_hasUnsynchronizedChanges", true);
            var plan = JsonSerializer.Serialize(controller.CurrentPlan);
            var copiedJson = JsonSerializer.Serialize(copied);
            var beforeSettings = JsonSerializer.Serialize(controller.Settings);
            var live = Field<IList>(projection, "_livePages").Cast<object>().ToArray();
            var sources = live.Select(item => JsonSerializer.Serialize(Property<object>(item, "Source"))).ToArray();
            var layouts = live.Select(item => Property<object>(item, "ScrollDocument")).ToArray();
            var paginated = live.Select(item => Property<object>(item, "Paginated")).ToArray();
            var previewState = Field<object?>(controller, "_livePreviewState");
            var preview = ((ContentControl)controller.FindName("PreviewContent")).Content;
            var previewScroll = ((ContentControl)controller.FindName("PreviewScrollContent")).Content;
            var projected = ((ContentControl)projection.FindName("PassageContent")).Content;
            var projectedScroll = ((ContentControl)projection.FindName("ScrollPassageContent")).Content;
            var liveSmall = DictionaryState(Field<Dictionary<Guid, int>>(projection, "_smallPagePositions"));
            var liveScroll = DictionaryState(Field<Dictionary<Guid, double>>(projection, "_scrollPositions"));
            var editSmall = DictionaryState(Field<Dictionary<Guid, int>>(controller, "_editSmallPagePositions"));
            var editScroll = DictionaryState(Field<Dictionary<Guid, double>>(controller, "_editScrollPositions"));
            var liveIndex = Field<int>(projection, "_bigPageIndex");
            var window = fixture.NewList();
            try
            {
                var result = window.DeleteSelected();
                controller.SynchronizeActiveBibleAfterLibraryChange();
                Check(result is { WasActive: true, StoredFilesDeleted: true } && fixture.Library.GetActiveEntry() is null &&
                    fixture.Library.GetEntries().Single().Id == fixture.Beta.Entry.Id, "Deleting the active translation activated another entry.");
                Check(controller.Bible.Books.Count == 0 && Field<Guid?>(controller, "_activeBibleId") is null &&
                    Field<BibleImportReport?>(controller, "_bibleImportReport") is null &&
                    !((TextBox)controller.FindName("QuickReferenceTextBox")).IsEnabled &&
                    ((TextBlock)controller.FindName("CurrentBibleText")).Text == UiText.T("尚未导入译本 · 点击“导入”添加"),
                    "The main window retained a deleted active source or enabled new quick references.");
                Check(JsonSerializer.Serialize(controller.CurrentPlan) == plan && ReferenceEquals(controller.CurrentPage, page) &&
                    ReferenceEquals(copied, Field<ProjectionPage>(controller, "_copiedPage")) && JsonSerializer.Serialize(copied) == copiedJson &&
                    JsonSerializer.Serialize(controller.Settings) == beforeSettings, "Deleting the active translation changed prepared/copied content or settings.");
                Check(!Field<bool>(controller, "_hasUnsavedSessionChanges") && Field<bool>(controller, "_hasUnsynchronizedChanges") &&
                    page.FontAdjustment == 8 && projection.IsBlackout && Field<bool>(controller, "_isBlackout") &&
                    Field<int>(projection, "_bigPageIndex") == liveIndex, "Deletion changed dirty, font, blackout or current live-page state.");
                Check(ReferenceEquals(previewState, Field<object?>(controller, "_livePreviewState")) &&
                    ReferenceEquals(preview, ((ContentControl)controller.FindName("PreviewContent")).Content) &&
                    ReferenceEquals(previewScroll, ((ContentControl)controller.FindName("PreviewScrollContent")).Content) &&
                    ReferenceEquals(projected, ((ContentControl)projection.FindName("PassageContent")).Content) &&
                    ReferenceEquals(projectedScroll, ((ContentControl)projection.FindName("ScrollPassageContent")).Content),
                    "Deleting a translation rebuilt a current preview or projection visual.");
                var afterLive = Field<IList>(projection, "_livePages").Cast<object>().ToArray();
                Check(afterLive.Length == live.Length && afterLive.Select((item, index) => ReferenceEquals(item, live[index]) &&
                    JsonSerializer.Serialize(Property<object>(item, "Source")) == sources[index] &&
                    ReferenceEquals(Property<object>(item, "ScrollDocument"), layouts[index]) &&
                    ReferenceEquals(Property<object>(item, "Paginated"), paginated[index])).All(value => value),
                    "Deletion replaced a live source or layout.");
                Check(DictionaryState(Field<Dictionary<Guid, int>>(projection, "_smallPagePositions")) == liveSmall &&
                    DictionaryState(Field<Dictionary<Guid, double>>(projection, "_scrollPositions")) == liveScroll &&
                    DictionaryState(Field<Dictionary<Guid, int>>(controller, "_editSmallPagePositions")) == editSmall &&
                    DictionaryState(Field<Dictionary<Guid, double>>(controller, "_editScrollPositions")) == editScroll,
                    "Deletion moved a live or editor page/scroll position.");
                Check(page.Passages[0].Resolve(controller.Bible).Verses.All(verse => verse.Text.StartsWith("Alpha source", StringComparison.Ordinal)),
                    "Prepared scripture depended on the deleted managed copy.");
                fixture.AssertOriginalsUnchanged();
            }
            finally { window.Close(); }
        }
    }

    private static void DeletesLastWithoutLosingContent()
    {
        using var fixture = new Fixture();
        fixture.Library.Delete(fixture.Beta.Entry.Id);
        var controller = fixture.Window;
        var block = NewBlock(1, 2); // Old unsnapshotted references must be captured before clearing the source.
        controller.CurrentPage.Passages.Add(block);
        var legacy = NewBlock(2, 2);
        controller.CurrentPlan.Passages.Add(legacy);
        var copied = new ProjectionPage { Passages = { NewBlock(1, 1) } };
        Set(controller, "_copiedPage", copied);
        var lyrics = new ProjectionPage { ContentType = PageContentType.Lyrics, Title = "原始歌名 删除译本", FontAdjustment = 9, LyricsSelectionEnabled = true };
        lyrics.Lyrics.AddRange(["原始歌词 删除译本", "original lyric العربية"]);
        lyrics.LyricsSelectedIndices.AddRange([0, 1]);
        var image = new ProjectionPage
        {
            ContentType = PageContentType.HymnImage, Title = "原始图片", ImageFileName = "原始图片.png", ImageMimeType = "image/png",
            ImageData = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=")
        };
        controller.CurrentPlan.Pages.AddRange([lyrics, image]);
        var originalLyrics = JsonSerializer.Serialize(lyrics);
        var originalImage = JsonSerializer.Serialize(image);
        var window = fixture.NewList();
        try
        {
            Check(window.DeleteSelected() is { WasActive: true, StoredFilesDeleted: true }, "The final entry was not deleted.");
            controller.SynchronizeActiveBibleAfterLibraryChange();
            var reopened = new BibleLibrary(fixture.Store.RootDirectory);
            Check(reopened.HasSavedCatalog && reopened.GetEntries().Count == 0 && reopened.GetActiveEntry() is null && controller.Bible.Books.Count == 0,
                "Deleting the final translation did not persist an empty library.");
            foreach (var passage in new[] { block, legacy, copied.Passages[0] })
                Check(passage.Snapshot?.BibleTitle == fixture.Alpha.Entry.Name && passage.Resolve(controller.Bible).Verses.Count > 0 &&
                    passage.Resolve(controller.Bible).Verses.All(verse => verse.Text.StartsWith("Alpha source", StringComparison.Ordinal)),
                    "An old page, plan reference or copied page was not captured before its Bible was cleared.");
            Check(Field<ListBox>(window, "_entries").Items.Count == 0 && Field<TextBlock>(window, "_emptyMessage").Visibility == Visibility.Visible &&
                !Field<Button>(window, "_deleteButton").IsEnabled && !Field<Button>(window, "_reportButton").IsEnabled &&
                !Field<Button>(window, "_useButton").IsEnabled && Field<Button>(window, "_importButton").IsEnabled && window.DeleteSelected() is null,
                "Empty-library actions did not disable entry operations and retain import.");
            var projection = fixture.NewProjection(lyrics, 0, 0);
            Check(projection.LivePageId == lyrics.Id, "Lyrics could not become the live page after deleting the last translation.");
            var lyricSource = Field<IList>(projection, "_livePages").Cast<object>().Select(item => Property<ProjectionPage>(item, "Source")).Single(page => page.Id == lyrics.Id);
            Check(lyricSource.Lyrics.SequenceEqual(lyrics.Lyrics), "Deleting the last translation changed live lyric content.");
            projection.NavigateDown();
            var imageVisual = ((ContentControl)projection.FindName("PassageContent")).Content
                ?? ((ContentControl)projection.FindName("ScrollPassageContent")).Content;
            Check(projection.LivePageId == image.Id && imageVisual is DependencyObject imageRoot &&
                Visual(imageRoot).OfType<Image>().Any(control => control.Source is not null),
                "The image page could not be displayed after deleting the last translation.");
            Check(JsonSerializer.Serialize(lyrics) == originalLyrics && JsonSerializer.Serialize(image) == originalImage,
                "Deleting the last translation rewrote lyrics or image data.");
            var path = Path.Combine(fixture.Directory, "after-delete.scsermon");
            var files = new SermonFileService();
            files.Export(path, controller.CurrentPlan);
            var restored = files.Import(path, controller.Bible);
            Check(restored.Pages.Count == 3 && restored.Pages[0].Passages[0].Resolve(controller.Bible).Verses.Count == 2 &&
                restored.Pages[1].Lyrics.SequenceEqual(lyrics.Lyrics) && restored.Pages[2].ImageData.SequenceEqual(image.ImageData),
                "Meeting export/reopen after deletion lost scripture, lyrics or images.");
            fixture.AssertOriginalsUnchanged();
        }
        finally { window.Close(); }
    }

    private static void ReimportRestoresSelection()
    {
        using var fixture = new Fixture();
        fixture.Library.Delete(fixture.Beta.Entry.Id);
        var window = fixture.NewList();
        try { Check(window.DeleteSelected() is { WasActive: true }, "Could not prepare an empty library."); }
        finally { window.Close(); }
        fixture.Window.SynchronizeActiveBibleAfterLibraryChange();
        var old = NewBlock(1, 1);
        // The result captured at import remains independent of the deleted stored copy.
        old.Capture(fixture.Alpha.Result.Bible!);
        fixture.Window.CurrentPage.Passages.Add(old);
        var oldJson = JsonSerializer.Serialize(old.Snapshot);
        var replacement = fixture.Import(fixture.AlphaSource);
        fixture.Library.SetActive(replacement.Entry.Id);
        fixture.Window.ApplyBibleSelection(replacement);
        Check(replacement.Entry.Id != fixture.Alpha.Entry.Id && fixture.Library.GetEntries().Count == 1 &&
            fixture.Library.GetActiveEntry()?.Id == replacement.Entry.Id && fixture.Window.Bible.Books.Count > 0 &&
            ((TextBox)fixture.Window.FindName("QuickReferenceTextBox")).IsEnabled, "Reimport did not restore an active source and new-reference input.");
        var fresh = NewBlock(2, 2);
        fixture.Window.InsertPassage(fresh, 1);
        Check(fresh.Snapshot?.BibleTitle == replacement.Entry.Name && fresh.Resolve(fixture.Window.Bible).Verses.Single().Text.StartsWith("Alpha source", StringComparison.Ordinal) &&
            JsonSerializer.Serialize(old.Snapshot) == oldJson, "Selecting after reimport changed old scripture or failed to capture new scripture.");
        var reopened = new BibleLibrary(fixture.Store.RootDirectory);
        Check(reopened.GetActiveEntry()?.Id == replacement.Entry.Id && reopened.Load(replacement.Entry.Id).CanUse &&
            reopened.GetReport(replacement.Entry.Id).VerseCount == 31, "Reimported translation/report did not persist.");
        fixture.AssertOriginalsUnchanged();
    }

    private static void DeleteActionsFitEightLanguages()
    {
        var previousLanguage = UiText.CurrentLanguage;
        var previousScale = UiScaleService.CurrentKey;
        try
        {
            using var fixture = new Fixture();
            fixture.Library.Rename(fixture.Alpha.Entry.Id, "删除译本 العربية 原始名称");
            foreach (var language in UiText.SupportedLanguages)
            foreach (var scale in new[] { UiScaleOptions.Medium, UiScaleOptions.ExtraLarge })
            {
                UiText.SetLanguage(language.Id);
                UiScaleService.CurrentKey = scale;
                var window = fixture.NewList();
                var content = (FrameworkElement)window.Content;
                content.FlowDirection = window.FlowDirection;
                window.Content = null;
                try
                {
                    Check(content.FlowDirection == (language.Id == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight), "The library direction did not match its UI language.");
                    var actions = Logical(content).OfType<Button>().ToArray();
                    Check(actions.Length == 6 && Field<Button>(window, "_deleteButton").Content?.ToString() == UiText.T("删除译本") &&
                        Field<Button>(window, "_deleteButton").IsEnabled, "The delete action is absent, untranslated or disabled for a selected entry.");
                    var rows = Field<ListBox>(window, "_entries").Items.OfType<ListBoxItem>().ToArray();
                    Check(rows.SelectMany(row => ((StackPanel)row.Content).Children.OfType<TextBlock>()).Any(text => text.Text.Contains("删除译本 العربية 原始名称", StringComparison.Ordinal)),
                        "A user translation name was translated or lost.");
                    foreach (var size in new[] { new Size(360, 300), new Size(640, 400) })
                    {
                        for (var i = 0; i < 3; i++) { content.Measure(size); content.Arrange(new Rect(size)); content.UpdateLayout(); }
                        foreach (var button in actions)
                        {
                            var bounds = button.TransformToAncestor(content).TransformBounds(new Rect(button.RenderSize));
                            Check(bounds.Left >= -1 && bounds.Top >= -1 && bounds.Right <= content.ActualWidth + 1 &&
                                bounds.Bottom <= content.ActualHeight + 1 && button.ActualWidth > 0 && button.ActualHeight > 0,
                                $"{language.Id} {scale}: action {button.Content} is unreachable at {size}: {bounds}.");
                        }
                    }
                }
                finally { window.Close(); }
            }
        }
        finally { UiScaleService.CurrentKey = previousScale; UiText.SetLanguage(previousLanguage); }
    }

    private static PassageBlock NewBlock(int start, int end) => new() { BookId = 1, Chapter = 1, StartVerse = start, EndVerse = end };
    private static string DictionaryState<T>(Dictionary<Guid, T> values) => JsonSerializer.Serialize(values.OrderBy(pair => pair.Key));
    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        yield return root;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var descendant in Logical(child)) yield return descendant;
    }
    private static IEnumerable<DependencyObject> Visual(DependencyObject root)
    {
        yield return root;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var descendant in Visual(VisualTreeHelper.GetChild(root, i))) yield return descendant;
    }
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
    private static T Property<T>(object target, string name) => (T)target.GetType().GetProperty(name)!.GetValue(target)!;
    private static void Set(object target, string name, object? value) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private sealed class Fixture : IDisposable
    {
        private ProjectionWindow? _projection;
        private readonly byte[] _alphaBytes;
        private readonly byte[] _betaBytes;
        public Fixture()
        {
            if (Application.Current is null) new TestApplication().InitializeComponent();
            var repository = new DirectoryInfo(AppContext.BaseDirectory);
            while (repository is not null && !File.Exists(Path.Combine(repository.FullName, "ScriptureCompare.sln"))) repository = repository.Parent;
            if (repository is null) throw new DirectoryNotFoundException("Repository not found.");
            Directory = Path.Combine(repository.FullName, "tests", "ScriptureCompare.App.Tests", "obj", "bible-delete", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(Directory);
            Store = new LocalDataStore(Path.Combine(Directory, "isolated-user-data"));
            Library = new BibleLibrary(Store.RootDirectory);
            AlphaSource = Path.Combine(Directory, "alpha-original.xml");
            BetaSource = Path.Combine(Directory, "beta-original.xml");
            File.WriteAllText(AlphaSource, "<verseFile>" + string.Concat(Enumerable.Range(1, 31).Select(number =>
                $"<v b=\"GEN\" c=\"1\" v=\"{number}\">Alpha source {number}. " + string.Concat(Enumerable.Repeat("Original scripture retained. ", 30)) + "</v>")) + "</verseFile>");
            File.WriteAllText(BetaSource, "<verseFile><v b=\"JHN\" c=\"1\" v=\"1\">Beta source one.</v></verseFile>");
            _alphaBytes = File.ReadAllBytes(AlphaSource);
            _betaBytes = File.ReadAllBytes(BetaSource);
            Alpha = Import(AlphaSource);
            Beta = Import(BetaSource);
            Library.SetActive(Alpha.Entry.Id);
            Window = new MainWindow(Alpha.Result.Bible!, Store, new DisplaySettings(), new HymnLibraryService(Path.Combine(Directory, "isolated-hymns")));
            Window.ConfigureBibleLibrary(Library, Alpha);
        }
        public string Directory { get; }
        public string AlphaSource { get; }
        public string BetaSource { get; }
        public LocalDataStore Store { get; }
        public BibleLibrary Library { get; }
        public BibleLibrarySelection Alpha { get; }
        public BibleLibrarySelection Beta { get; }
        public MainWindow Window { get; }
        public List<string> Notices { get; } = [];
        public string CatalogPath => Path.Combine(Library.RootDirectory, "catalog.json");
        public BibleLibrarySelection Import(string path)
        {
            using var prepared = Library.PrepareImport(path);
            Check(prepared.Result.CanUse, prepared.Result.Report.ToText());
            var result = prepared.Result;
            return new BibleLibrarySelection(Library.CommitImport(prepared, false), result);
        }
        public string[] ManagedFiles(BibleLibraryEntry entry) =>
            [Library.GetReport(entry.Id).SourcePath, Path.Combine(Library.RootDirectory, "entries", (entry.StorageId ?? entry.Id).ToString("N"), entry.ReportFileName)];
        public BibleLibraryWindow NewList() => new(Library, new BibleLibraryWorkflow(Library))
        {
            DeleteConfirmation = _ => true,
            DeleteNotification = text => Notices.Add(text)
        };
        public void Select(BibleLibraryWindow window, Guid id)
        {
            var entries = Field<ListBox>(window, "_entries");
            entries.SelectedItem = entries.Items.OfType<ListBoxItem>().Single(row => ((BibleLibraryEntry)row.Tag).Id == id);
        }
        public ProjectionWindow NewProjection(ProjectionPage page, int small, double scroll)
        {
            _projection = new ProjectionWindow(Window, true);
            Set(Window, "_projectionWindow", _projection);
            _projection.LoadSnapshot(page.Id, small, scroll);
            return _projection;
        }
        public void AssertOriginalsUnchanged() => Check(File.ReadAllBytes(AlphaSource).SequenceEqual(_alphaBytes) &&
            File.ReadAllBytes(BetaSource).SequenceEqual(_betaBytes), "Deletion changed or removed an original download file.");
        public void Dispose() { Set(Window, "_allowClose", true); _projection?.Close(); Window.Close(); }
    }
}
