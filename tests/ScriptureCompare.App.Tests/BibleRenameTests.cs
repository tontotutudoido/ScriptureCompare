using System.Collections;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using ScriptureCompare.App;
using ScriptureCompare.Core;

internal static class BibleRenameTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Renaming the active Bible refreshes the header and new selections without changing prepared or live text", RefreshesActiveNameOnly);
        yield return ("Renaming an inactive Bible and closing the list does not activate it", KeepsInactiveRenameInactive);
        yield return ("Bible list shows renamed entries and retains report and rename actions", ListShowsCustomNames);
        yield return ("Bible rename dialog validates a single line and cancellation leaves the library unchanged", RenameDialogValidation);
    }

    private static void RefreshesActiveNameOnly()
    {
        using var fixture = new Fixture();
        var controller = fixture.Controller;
        var old = NewBlock(1);
        controller.InsertPassage(old, 0);
        var originalName = old.Snapshot!.BibleTitle;
        var oldSnapshot = JsonSerializer.Serialize(old.Snapshot);
        var legacy = NewBlock(2);
        controller.CurrentPlan.Passages.Add(legacy);
        var copied = new ProjectionPage { Passages = { NewBlock(2) } };
        Set(controller, "_copiedPage", copied);
        var projection = fixture.NewProjection();
        var beforeLive = LivePages(projection)[0];
        var beforeScroll = Field<Dictionary<Guid, double>>(projection, "_scrollPositions")[controller.CurrentPage.Id];
        var beforeSmall = Field<Dictionary<Guid, int>>(projection, "_smallPagePositions")[controller.CurrentPage.Id];
        var beforeUpdated = controller.CurrentPlan.UpdatedAt;
        Set(controller, "_hasUnsavedSessionChanges", false);
        Set(controller, "_hasUnsynchronizedChanges", false);

        const string newName = "主日常用和合本";
        fixture.Library.Rename(fixture.Alpha.Id, newName);
        // Exercise the same post-dialog refresh used after closing the library,
        // without opening a modal window or running application startup.
        Invoke(controller, "RefreshActiveBibleName");

        Check(controller.Bible.Title == newName && ((TextBlock)controller.FindName("CurrentBibleText")).Text.Contains(newName, StringComparison.Ordinal) &&
            controller.Title.Contains(newName, StringComparison.Ordinal), "The current Bible name did not refresh after closing its list.");
        Check(JsonSerializer.Serialize(old.Snapshot) == oldSnapshot && legacy.Snapshot?.BibleTitle == originalName &&
            copied.Passages[0].Snapshot?.BibleTitle == originalName, "Renaming rewrote old snapshots or captured old references under the new name.");
        Check(ReferenceEquals(beforeLive, LivePages(projection)[0]) &&
            Field<Dictionary<Guid, double>>(projection, "_scrollPositions")[controller.CurrentPage.Id] == beforeScroll &&
            Field<Dictionary<Guid, int>>(projection, "_smallPagePositions")[controller.CurrentPage.Id] == beforeSmall, "Renaming rebuilt or moved the live projection.");
        Check(!Field<bool>(controller, "_hasUnsavedSessionChanges") && !Field<bool>(controller, "_hasUnsynchronizedChanges") &&
            controller.CurrentPlan.UpdatedAt == beforeUpdated, "Renaming marked the meeting changed.");
        var liveSource = Property<ProjectionPage>(beforeLive, "Source");
        Check(liveSource.Passages[0].Snapshot?.BibleTitle == originalName, "Live snapshot lost its source name.");

        ((TextBox)controller.FindName("QuickReferenceTextBox")).Text = "创1:2";
        Invoke(controller, "AddQuickReferences");
        var next = controller.CurrentPage.Passages[^1];
        Check(next.Snapshot?.BibleTitle == newName && next.Resolve(controller.Bible).Verses.Single().Text == "Alpha verse two.", "A new passage did not capture the renamed Bible.");
        Check(JsonSerializer.Serialize(old.Snapshot) == oldSnapshot, "Adding a renamed-Bible passage changed an earlier snapshot.");
    }

    private static void KeepsInactiveRenameInactive()
    {
        using var fixture = new Fixture();
        var controller = fixture.Controller;
        var oldName = controller.Bible.Title;
        var header = ((TextBlock)controller.FindName("CurrentBibleText")).Text;
        fixture.Library.Rename(fixture.Beta.Id, "非当前译本的新名称");
        Invoke(controller, "RefreshActiveBibleName");
        Check(fixture.Library.GetActiveEntry()?.Id == fixture.Alpha.Id && controller.Bible.Title == oldName &&
            ((TextBlock)controller.FindName("CurrentBibleText")).Text == header, "Renaming another Bible activated it or changed the current header.");
        var next = NewBlock(1);
        controller.InsertPassage(next, 0);
        Check(next.Snapshot?.BibleTitle == oldName && next.Resolve(controller.Bible).Verses.Single().Text.StartsWith("Alpha verse one.", StringComparison.Ordinal), "Selection after an inactive rename used another Bible.");
        Check(fixture.Library.Load(fixture.Beta.Id).Bible!.Title == "非当前译本的新名称", "The inactive name was not persisted.");
    }

    private static void ListShowsCustomNames()
    {
        using var fixture = new Fixture();
        var report = fixture.Library.GetReport(fixture.Alpha.Id).ToText();
        fixture.Library.Rename(fixture.Alpha.Id, "列表中的名称甲");
        fixture.Library.Rename(fixture.Beta.Id, "列表中的名称乙");
        var window = new BibleLibraryWindow(fixture.Library, new BibleLibraryWorkflow(fixture.Library));
        var entries = Field<ListBox>(window, "_entries");
        Check(entries.Items.Count == 2, "Renaming created or removed a list entry.");
        foreach (var row in entries.Items.OfType<ListBoxItem>())
        {
            entries.SelectedItem = row;
            var entry = (BibleLibraryEntry)row.Tag;
            var panel = (StackPanel)row.Content;
            Check(panel.Children.OfType<TextBlock>().Any(block => block.Text.Contains(entry.Name, StringComparison.Ordinal)), "The list row still displays a file name or old Bible name.");
            Check(Field<Button>(window, "_renameButton").IsEnabled && Field<Button>(window, "_reportButton").IsEnabled, "A renamed Bible lost rename/report actions.");
        }
        Check(fixture.Library.GetReport(fixture.Alpha.Id).ToText() == report && window.Selection is null,
            "Changing a display name replaced its report or selected a Bible.");
        window.Close();
    }

    private static void RenameDialogValidation()
    {
        using var fixture = new Fixture();
        var before = fixture.Library.GetEntries().Single(entry => entry.Id == fixture.Alpha.Id).Name;
        var window = new BibleRenameWindow(fixture.Alpha);
        var input = Field<TextBox>(window, "_name");
        var save = Field<Button>(window, "_save");
        Check(input.Text == before && save.IsEnabled && !input.AcceptsReturn && !input.AcceptsTab, "Rename dialog did not start with the persisted single-line name.");
        foreach (var invalid in new[] { "", " ", "line\nnext", "line\tvalue", "line\u2028next", "line\u2029next", new string('x', 101) })
        {
            input.Text = invalid;
            Check(!save.IsEnabled, "Rename dialog accepted a blank, multiline, control or overlong name.");
        }
        input.Text = "可以保存的名称";
        Check(save.IsEnabled && window.NewName is null, "Valid input should enable save without committing it.");
        window.Close();
        Check(fixture.Library.GetEntries().Single(entry => entry.Id == fixture.Alpha.Id).Name == before,
            "Cancelling the rename dialog changed the library.");
    }

    private static PassageBlock NewBlock(int verse) => new() { BookId = 1, Chapter = 1, StartVerse = verse, EndVerse = verse };
    private static object[] LivePages(ProjectionWindow projection) => Field<IList>(projection, "_livePages").Cast<object>().ToArray();
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
    private static T Property<T>(object target, string name) => (T)target.GetType().GetProperty(name)!.GetValue(target)!;
    private static void Set(object target, string name, object? value) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
    private static void Invoke(object target, string name, params object[] arguments) => target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, arguments);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Fixture : IDisposable
    {
        private ProjectionWindow? _projection;
        public Fixture()
        {
            if (Application.Current is null)
            {
                var app = new TestApplication();
                app.InitializeComponent();
            }
            DirectoryInfo? repository = new(AppContext.BaseDirectory);
            while (repository is not null && !File.Exists(Path.Combine(repository.FullName, "ScriptureCompare.sln"))) repository = repository.Parent;
            if (repository is null) throw new DirectoryNotFoundException("Repository not found.");
            var directory = Path.Combine(repository.FullName, "tests", "ScriptureCompare.App.Tests", "obj", "bible-rename", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var store = new LocalDataStore(Path.Combine(directory, "isolated-user-data"));
            Library = new BibleLibrary(store.RootDirectory);
            Alpha = Import(Path.Combine(directory, "alpha.xml"), "GEN", "Alpha verse one. " + string.Concat(Enumerable.Repeat("Original scripture. ", 35)), "Alpha verse two.");
            Beta = Import(Path.Combine(directory, "beta.xml"), "JHN", "Beta verse one.", "Beta verse two.");
            Library.SetActive(Alpha.Id);
            var loaded = Library.Load(Alpha.Id);
            Controller = new MainWindow(loaded.Bible!, store, new DisplaySettings());
            Controller.ConfigureBibleLibrary(Library, new BibleLibrarySelection(Alpha, loaded));
        }
        public BibleLibrary Library { get; }
        public BibleLibraryEntry Alpha { get; }
        public BibleLibraryEntry Beta { get; }
        public MainWindow Controller { get; }
        private BibleLibraryEntry Import(string path, string book, string first, string second)
        {
            File.WriteAllText(path, $"<verseFile><v b=\"{book}\" c=\"1\" v=\"1\">{first}</v><v b=\"{book}\" c=\"1\" v=\"2\">{second}</v></verseFile>");
            using var prepared = Library.PrepareImport(path);
            Check(prepared.Result.CanUse, prepared.Result.Report.ToText());
            return Library.CommitImport(prepared);
        }
        public ProjectionWindow NewProjection()
        {
            _projection = new ProjectionWindow(Controller, true);
            Set(Controller, "_projectionWindow", _projection);
            _projection.LoadSnapshot(Controller.CurrentPage.Id, 0, 73);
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
