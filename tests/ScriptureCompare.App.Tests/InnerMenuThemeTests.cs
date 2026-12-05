using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScriptureCompare.App;
using ScriptureCompare.Core;

// Own windows and isolated libraries only. No production startup, installer,
// global mouse/keyboard input, normal profile or live projection is used.
internal static class InnerMenuThemeTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        foreach (var language in UiText.SupportedLanguages)
        {
            var id = language.Id;
            yield return ($"{id}: real themed menus retain submenus, check state, disabled actions and command invocation", () => Menus(id));
            yield return ($"{id}: seven themed dialogs keep their original content and reachable actions at normal and small sizes", () => Dialogs(id));
        }
        yield return ("Each page exposes its own accessible delete icon without the duplicate footer action", PageDeleteIcons);
        yield return ("Focusing the empty quick-reference input hides its hint and starts the caret at zero", FocusedQuickReference);
    }

    private static void Menus(string language)
    {
        using var fixture = new Fixture(language);
        var anchor = new Button { Content = UiText.T("外观 ▾") };
        var host = new Window { Content = anchor, Width = 260, Height = 110, ShowActivated = false, ShowInTaskbar = false };
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        UiText.ApplyDirection(menu);
        var parent = new MenuItem { Header = UiText.T("选择其他配色") };
        var action = new MenuItem { Header = UiText.T("恢复本页推荐字号；图片恢复为适合高度100%"), IsCheckable = true, StaysOpenOnClick = true };
        var disabled = new MenuItem { Header = UiText.T("粘贴到此页前"), IsEnabled = false };
        var invoked = 0;
        action.Click += (_, _) => invoked++;
        parent.Items.Add(action);
        parent.Items.Add(disabled);
        menu.Items.Add(new MenuItem { Header = UiText.T("当前使用 · ") + "Original العربية" });
        menu.Items.Add(new Separator());
        menu.Items.Add(parent);
        anchor.ContextMenu = menu;
        try
        {
            host.Show(); Pump();
            menu.IsOpen = true; Pump(); menu.UpdateLayout();
            Check(menu.IsOpen && MenuTheme.GetIsThemed(menu), "The real menu did not load the shared theme.");
            Check(menu.FlowDirection == (language == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight), "Menu direction was lost.");
            parent.IsSubmenuOpen = true; Pump(); parent.ApplyTemplate();
            var popup = (Popup)parent.Template.FindName("PART_Popup", parent);
            Check(popup.IsOpen && popup.Child is FrameworkElement { ActualWidth: > 0, ActualHeight: > 0 }, "The nested popup was hidden by the menu template.");
            Check(!disabled.IsEnabled, "A disabled action became enabled.");
            var peer = new MenuItemAutomationPeer(action);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke(); Pump();
            Check(invoked == 1 && action.IsChecked, "Invoking the themed action failed to toggle and run once.");
            Check(ReferenceEquals(action.Parent, parent) && !disabled.IsEnabled, "Submenu items changed after invocation.");
            if (language is "zh" or "ar" or "fr")
            {
                Screenshot(menu, language + "-menu");
                Screenshot((FrameworkElement)popup.Child!, language + "-submenu");
            }
            foreach (var element in Visual((DependencyObject)popup.Child!).OfType<AccessText>())
                Check(element.ActualWidth > 0 && element.ActualHeight > 0, "A menu header has no rendered text area.");
        }
        finally { parent.IsSubmenuOpen = false; menu.IsOpen = false; host.Close(); Pump(); }
    }

    private static void Dialogs(string language)
    {
        using var fixture = new Fixture(language);
        Window[] windows = [new PassagePickerWindow(fixture.Bible), new SingleScreenPassagePickerWindow(fixture.Bible),
            new HymnLibraryWindow(fixture.Hymns), new CropImageWindow(fixture.Page),
            new BibleLibraryWindow(fixture.Library, new BibleLibraryWorkflow(fixture.Library)),
            new BibleImportReportWindow(fixture.Report, true), new BibleRenameWindow(fixture.Entry)];
        foreach (var window in windows)
        {
            var content = window.Content;
            try
            {
                window.ShowActivated = false; window.ShowInTaskbar = false; window.Topmost = false;
                window.Show(); Pump();
                Check(ReferenceEquals(content, window.Content), "Applying chrome replaced the dialog content.");
                var title = window.Template.FindName("DialogTitleBar", window) as Border;
                var close = window.Template.FindName("DialogCloseButton", window) as Button;
                Check(title?.Background is SolidColorBrush { Color.R: 0, Color.G: 122, Color.B: 255 }, "Dialog header does not match the main window.");
                Check(close is not null && close.IsEnabled && close.Command is RoutedCommand closeCommand && closeCommand.CanExecute(null, window), "The caption close command is unavailable.");
                foreach (var size in new[] { new Size(900, 680), new Size(400, 300) })
                {
                    window.MinWidth = 0; window.MinHeight = 0;
                    window.Width = size.Width; window.Height = size.Height; Pump(); window.UpdateLayout();
                    foreach (var expanded in Logical((DependencyObject)window.Content).OfType<Expander>()) expanded.IsExpanded = true;
                    Pump(); window.UpdateLayout();
                    Inside(close!, window);
                    var buttons = Logical((DependencyObject)window.Content).OfType<Button>().Where(button => button.IsVisible && !InChoicePanel(button)).ToArray();
                    Check(buttons.Length > 0, "No dialog action was found.");
                    foreach (var button in buttons) Inside(button, window);
                    if (language is "zh" or "ar" or "fr") Screenshot(window, language + "-" + window.GetType().Name + (size.Width == 400 ? "-small" : "-normal"));
                }
                Check(fixture.Page.Title == Fixture.OriginalName && fixture.Page.ImageData.SequenceEqual(fixture.Image), "Presentation changed the source image/name.");
                if (window is BibleRenameWindow rename)
                {
                    var input = Logical((DependencyObject)rename.Content).OfType<TextBox>().Single();
                    Check(input.Text == fixture.Entry.Name, "Presentation translated a user Bible name.");
                }
                var closePeer = new ButtonAutomationPeer(close!);
                ((IInvokeProvider)closePeer.GetPattern(PatternInterface.Invoke)).Invoke(); Pump();
                Check(!window.IsVisible, "The dialog caption close button did not close its own window.");
            }
            finally { window.Close(); Pump(); }
        }
    }

    private static bool InChoicePanel(FrameworkElement element)
    {
        for (DependencyObject? parent = VisualTreeHelper.GetParent(element); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is FrameworkElement fe && fe.Name is "ChoicesPanel" or "TestamentPanel" or "BookPanel" or "ChapterPanel" or "StartVersePanel" or "EndVersePanel") return true;
        return false;
    }

    private static void PageDeleteIcons()
    {
        using var fixture = new Fixture("zh");
        var controller = fixture.Controller();
        controller.CurrentPlan.Pages.Add(new ProjectionPage());
        typeof(MainWindow).GetMethod("RefreshPages", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(controller, [false]);
        try
        {
            controller.Show(); Pump(); controller.UpdateLayout();
            var list = (ListBox)controller.FindName("PagesList");
            Check(list.Items.Count == 2, "Two page fixtures were not rendered.");
            var icons = Visual(list).OfType<Button>().Where(button => button.Name == "PageDeleteButton").ToArray();
            Check(icons.Length == 2 && icons.Select(button => ((ProjectionPage)button.Tag).Id).Distinct().Count() == 2,
                "Delete icons do not belong to their individual page.");
            Check(icons.All(button => System.Windows.Automation.AutomationProperties.GetName(button) == UiText.T("删除此页") && button.IsEnabled), "Page delete actions lost accessibility names.");
            Check(!Visual(controller).OfType<Button>().Any(button => Equals(button.Content, UiText.T("删除当前页"))), "The footer delete action was retained.");
            Screenshot(controller, "zh-page-delete-icons");
        }
        finally { CloseController(controller); }
    }

    private static void FocusedQuickReference()
    {
        using var fixture = new Fixture("zh");
        var controller = fixture.Controller();
        try
        {
            controller.Show(); Pump();
            var input = (TextBox)controller.FindName("QuickReferenceTextBox");
            var hint = (TextBlock)controller.FindName("QuickReferencePlaceholder");
            Check(input.Text == "", "The hint became real input text.");
            Keyboard.Focus(input); Pump();
            Check(input.IsKeyboardFocusWithin && hint.Visibility == Visibility.Collapsed && input.CaretIndex == 0,
                "The empty input still paints its hint behind the caret.");
            input.Text = "约3:16"; input.SelectAll();
            Check(input.SelectedText == "约3:16", "Selecting text included the placeholder.");
            input.Clear(); Pump();
            Check(hint.Visibility == Visibility.Collapsed && input.CaretIndex == 0, "Clearing while focused restored the interfering hint.");
        }
        finally { CloseController(controller); }
    }

    private static void CloseController(MainWindow window)
    {
        typeof(MainWindow).GetField("_allowClose", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true);
        window.Close(); Pump();
    }
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
    private static void Inside(FrameworkElement element, FrameworkElement root)
    {
        var bounds = element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
        var diagnostic = "";
        if (root is Window window && window.FindName("ContentScroll") is ScrollViewer viewport)
        {
            var content = (FrameworkElement)window.FindName("ContentRoot");
            diagnostic = $"; viewport={viewport.ActualWidth}x{viewport.ActualHeight}, content={content.ActualWidth}x{content.ActualHeight}, scale={content.LayoutTransform.Value}";
            if (bounds.Right > root.ActualWidth + 1 || bounds.Bottom > root.ActualHeight + 1 || bounds.Left < -1)
                Screenshot(window, UiText.CurrentLanguage + "-" + window.GetType().Name + "-overflow");
        }
        Check(element.ActualWidth > 0 && element.ActualHeight > 0 && bounds.Left >= -1 && bounds.Top >= -1 &&
              bounds.Right <= root.ActualWidth + 1 && bounds.Bottom <= root.ActualHeight + 1,
              $"{root.GetType().Name}: '{(element as ContentControl)?.Content ?? element.Name}' outside {root.ActualWidth}x{root.ActualHeight}: {bounds}{diagnostic}");
    }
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
    private static void Screenshot(FrameworkElement element, string name)
    {
        var folder = Path.Combine(Root(), "tests/ScriptureCompare.App.Tests/obj/inner-ui-screenshots");
        Directory.CreateDirectory(folder);
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(element.ActualWidth)), Math.Max(1, (int)Math.Ceiling(element.ActualHeight)), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(folder, name + ".png")); encoder.Save(stream);
    }
    private static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "ScriptureCompare.sln"))) return d.FullName;
        throw new DirectoryNotFoundException("Repository not found.");
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private sealed class Fixture : IDisposable
    {
        public const string OriginalName = "Original العربية 中文";
        private readonly string _previous = UiText.CurrentLanguage;
        public Fixture(string language)
        {
            UiText.SetLanguage(language);
            DirectoryPath = Path.Combine(Root(), "tests/ScriptureCompare.App.Tests/obj/inner-ui", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(DirectoryPath);
            var source = Path.Combine(DirectoryPath, "example.zip");
            using (var zip = ZipFile.Open(source, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(zip.CreateEntry("GEN.usfm").Open(), new UTF8Encoding(false)))
                writer.Write("\\id GEN\n\\h Original Genesis\n\\c 1\n\\v 1 Original scripture العربية 中文\n\\v 2 Another original verse\n");
            Library = new BibleLibrary(Path.Combine(DirectoryPath, "library"));
            using var prepared = Library.PrepareImport(source);
            Entry = Library.CommitImport(prepared);
            var loaded = Library.Load(Entry.Id);
            Bible = loaded.Bible!;
            Report = JsonSerializer.Deserialize<BibleImportReport>(JsonSerializer.Serialize(new { SourcePath = source, Format = "USFM", BookCount = 73, ChapterCount = 1334, VerseCount = 35000, BridgeCount = 2,
                Issues = new[] { new BibleImportIssue(BibleImportSeverity.Info, "EMPTY_VERSE", "Original report fact العربية 中文", "Genesis 1:2") } }))!;
            var pixels = Enumerable.Repeat((byte)255, 80 * 40 * 4).ToArray();
            var image = BitmapSource.Create(80, 40, 96, 96, PixelFormats.Bgra32, null, pixels, 80 * 4);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = new MemoryStream(); encoder.Save(stream); Image = stream.ToArray();
            Page = new ProjectionPage { ContentType = PageContentType.HymnImage, Title = OriginalName, ImageData = Image, ImageFileName = "original.png", ImageMimeType = "image/png" };
            Hymns = new HymnLibraryService(Path.Combine(DirectoryPath, "hymns")); Hymns.AddOrUpdate(Page);
        }
        public string DirectoryPath { get; }
        public IBible Bible { get; }
        public BibleLibrary Library { get; }
        public BibleLibraryEntry Entry { get; }
        public BibleImportReport Report { get; }
        public HymnLibraryService Hymns { get; }
        public ProjectionPage Page { get; }
        public byte[] Image { get; }
        public MainWindow Controller() => new(Bible, new LocalDataStore(Path.Combine(DirectoryPath, "user")), new DisplaySettings(), Hymns) { ShowActivated = false, ShowInTaskbar = false };
        public void Dispose() => UiText.SetLanguage(_previous);
    }
}
