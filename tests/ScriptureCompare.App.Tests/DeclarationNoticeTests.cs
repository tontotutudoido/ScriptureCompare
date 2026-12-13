using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScriptureCompare.App;
using ScriptureCompare.Core;

internal static class DeclarationNoticeTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("Declaration acknowledgement is explicit, persists per profile and review never clears it", AcknowledgementLifecycle);
        yield return ("Declaration confirmation write failure keeps first-run acknowledgement pending", SaveFailureRemainsPending);
        yield return ("Declaration links use the exact requested destinations without changing confirmation state", FixedLinks);
        yield return ("Declaration keeps the author's exact Chinese original and reachable focused links in eight languages", LayoutAndSource);
        yield return ("Declaration centered confirmation retains Enter activation and persistent acknowledgement", CenteredKeyboardConfirmation);
    }

    private static void AcknowledgementLifecycle()
    {
        var folder = NewFolder();
        var store = new LocalDataStore(folder);
        Directory.CreateDirectory(folder);
        // A pre-notice settings document retains its old fields and defaults to
        // unacknowledged rather than silently skipping the new declaration.
        File.WriteAllText(Path.Combine(folder, "settings.json"), "{\"TextColor\":\"#123456\",\"UiLanguage\":\"zh\"}");
        var settings = store.LoadSettings();
        var notice = new DeclarationNotice(settings, store);
        Check(notice.NeedsAcknowledgement, "Missing legacy setting did not request first acknowledgement.");
        var original = File.ReadAllBytes(Path.Combine(folder, "settings.json"));
        var dismissed = new DeclarationWindow(notice);
        dismissed.Close();
        Check(notice.NeedsAcknowledgement && original.SequenceEqual(File.ReadAllBytes(Path.Combine(folder, "settings.json"))),
            "Closing the notice acknowledged or changed settings.");
        var confirmed = new DeclarationWindow(notice) { ShowActivated = false, ShowInTaskbar = false };
        Exception? failure = null;
        confirmed.Loaded += (_, _) => confirmed.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            try
            {
                ((Button)confirmed.FindName("AcknowledgeButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (notice.NeedsAcknowledgement)
                { failure = new InvalidOperationException("The acknowledgement action failed to persist."); confirmed.Close(); }
            }
            catch (Exception error) { failure = error; confirmed.Close(); }
        }));
        Check(confirmed.ShowDialog() == true && failure is null, failure?.ToString() ?? "The real acknowledgement action did not close the modal notice.");
        var reloaded = store.LoadSettings();
        var restarted = new DeclarationNotice(reloaded, store);
        Check(!restarted.NeedsAcknowledgement && reloaded.TextColor == "#123456" && reloaded.UiLanguage == "zh",
            "Acknowledgement did not persist independently of other settings.");
        var saved = File.ReadAllBytes(Path.Combine(folder, "settings.json"));
        var review = new DeclarationWindow(restarted);
        review.Close();
        restarted.Acknowledge();
        Check(!restarted.NeedsAcknowledgement && saved.SequenceEqual(File.ReadAllBytes(Path.Combine(folder, "settings.json"))),
            "Reviewing or reconfirming reset or rewrote acknowledged state.");
        var independentStore = new LocalDataStore(NewFolder());
        Check(new DeclarationNotice(independentStore.LoadSettings(), independentStore).NeedsAcknowledgement,
            "Acknowledgement leaked to a different local profile.");
    }

    private static void SaveFailureRemainsPending()
    {
        var settings = new DisplaySettings();
        var notice = new DeclarationNotice(settings, _ => throw new IOException("isolated test write failure"));
        var rejected = false;
        try { notice.Acknowledge(); } catch (IOException) { rejected = true; }
        Check(rejected && notice.NeedsAcknowledgement && !settings.HasAcknowledgedDeclaration,
            "A failed settings write silently marked the declaration acknowledged.");
    }

    private static void FixedLinks()
    {
        var opened = new List<Uri>();
        var writes = 0;
        var notice = new DeclarationNotice(new DisplaySettings(), _ => writes++, uri => opened.Add(uri));
        var window = new DeclarationWindow(notice);
        try
        {
            ((Button)window.FindName("GitHubLinkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((Button)window.FindName("BibleListLinkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(opened.Select(uri => uri.AbsoluteUri).SequenceEqual(new[]
                { "https://github.com/tontotutudoido/ScriptureCompare", "https://ebible.org/find/" }),
                "A declaration link opened an unrequested destination.");
            Check(notice.NeedsAcknowledgement && writes == 0, "Opening a link acknowledged the notice or wrote settings.");
        }
        finally { window.Close(); }
    }

    private static void LayoutAndSource()
    {
        var folder = NewFolder();
        var previous = UiText.CurrentLanguage;
        try
        {
            foreach (var language in UiText.SupportedLanguages)
            {
                UiText.SetLanguage(language.Id);
                var notice = new DeclarationNotice(new DisplaySettings(), _ => { }, _ => { });
                var window = new DeclarationWindow(notice) { ShowActivated = false, ShowInTaskbar = false };
                try
                {
                    window.Show(); Pump(window);
                    // Exercise a narrower viewport as well as the normal 500 DIP minimum.
                    window.MinWidth = 420;
                    foreach (var size in new[] { new Size(660, 530), new Size(500, 320), new Size(420, 320) })
                    {
                        window.Width = size.Width; window.Height = size.Height; Pump(window);
                        var source = (TextBlock)window.FindName("DeclarationText");
                        Check(source.Text == "本软件由神差派使者协助MaEuntaek开发，项目开源且永久免费。如果您是从付费渠道取得，愿神夺取那人的财富补偿你。" &&
                            source.FlowDirection == FlowDirection.LeftToRight && source.TextWrapping == TextWrapping.Wrap,
                            "The author's Chinese statement was translated, mirrored, clipped to one line or changed.");
                        var acknowledge = (Button)window.FindName("AcknowledgeButton");
                        CheckInside(acknowledge, window);
                        var buttonBounds = acknowledge.TransformToAncestor(window).TransformBounds(new Rect(acknowledge.RenderSize));
                        Check(Math.Abs(buttonBounds.Left + buttonBounds.Width / 2 - window.ActualWidth / 2) <= 1 &&
                            buttonBounds.Width >= 150 && buttonBounds.Height >= 44 && acknowledge.IsDefault,
                            $"The confirmation is not a larger, centered default action: {language.Id}, requested {size}, actual {window.ActualWidth}x{window.ActualHeight}, button {buttonBounds}, default {acknowledge.IsDefault}.");
                        var scroll = (ScrollViewer)window.FindName("DeclarationBodyScroll");
                        Check(scroll.ScrollableWidth < 1, "The declaration requires horizontal scrolling.");
                        foreach (var name in new[] { "GitHubLinkButton", "BibleListLinkButton" })
                        {
                            var link = (Button)window.FindName(name);
                            Check(link.Focusable && link.IsTabStop && link.IsEnabled, "A declaration link has no keyboard access.");
                            link.BringIntoView(); Pump(window);
                            CheckInside(link, window);
                            var bounds = link.TransformToAncestor(scroll).TransformBounds(new Rect(link.RenderSize));
                            Check(bounds.Top >= -1 && bounds.Bottom <= scroll.ViewportHeight + 1, "A focused link cannot be fully read within the scrolling body.");
                            Check(link.Template.Triggers.OfType<Trigger>().Any(trigger => trigger.Property == UIElement.IsKeyboardFocusedProperty && Equals(trigger.Value, true)),
                                "A declaration link has no visible keyboard-focus trigger.");
                        }
                        if (language.Id is "zh" or "ar")
                        {
                            scroll.ScrollToTop(); Pump(window);
                            Screenshot(window, Path.Combine(folder, $"{language.Id}-{size.Width}x{size.Height}.png"));
                        }
                    }
                }
                finally { window.Close(); }
            }
        }
        finally { UiText.SetLanguage(previous); }
        Console.WriteLine("DECLARATION SCREENSHOTS: " + folder);
    }

    private static void CenteredKeyboardConfirmation()
    {
        var store = new LocalDataStore(NewFolder());
        var notice = new DeclarationNotice(store.LoadSettings(), store);
        var window = new DeclarationWindow(notice) { Width = 420, Height = 320, ShowInTaskbar = false };
        Exception? failure = null;
        window.Loaded += (_, _) => window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            try
            {
                window.MinWidth = 420;
                window.Width = 420; window.Height = 320;
                window.Activate();
                window.Focus();
                Pump(window);
                var button = (Button)window.FindName("AcknowledgeButton");
                Check(button.IsDefault && button.IsDefaulted, "The centered action is not the active Enter default.");
                Check(AccessKeyManager.IsKeyRegistered(null, "\r"), "The active dialog has no Enter access-key registration.");
                AccessKeyManager.ProcessKey(null, "\r", false);
                Pump(window);
                Check(!notice.NeedsAcknowledgement && !window.IsVisible,
                    "The WPF Enter access-key route failed to acknowledge and close the notice.");
            }
            catch (Exception error) { failure = error; window.Close(); }
        }));
        Check(window.ShowDialog() == true && failure is null,
            failure?.ToString() ?? "Keyboard confirmation did not return a successful dialog result.");
        Check(store.LoadSettings().HasAcknowledgedDeclaration, "Keyboard confirmation was not saved.");
        var review = new DeclarationWindow(new DeclarationNotice(store.LoadSettings(), store));
        try
        {
            var button = (Button)review.FindName("AcknowledgeButton");
            Check(button.HorizontalAlignment == HorizontalAlignment.Center && button.MinWidth == 180 && button.MinHeight == 50,
                "The review window did not reuse the centered confirmation.");
        }
        finally { review.Close(); }
    }

    private static void CheckInside(FrameworkElement element, Window window)
    {
        var bounds = element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));
        Check(element.IsVisible && bounds.Width > 0 && bounds.Height > 0 && bounds.Left >= -1 && bounds.Top >= -1 &&
            bounds.Right <= window.ActualWidth + 1 && bounds.Bottom <= window.ActualHeight + 1, element.Name + " is outside the declaration window.");
    }
    private static void Pump(Window window)
    {
        for (var i = 0; i < 3; i++) { window.UpdateLayout(); Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle); }
    }
    private static void Screenshot(Window window, string path)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight), 96, 96, PixelFormats.Pbgra32); bitmap.Render(window);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var stream = File.Create(path); encoder.Save(stream);
    }
    private static string NewFolder()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "ScriptureCompare.sln")))
            {
                var folder = Path.Combine(directory.FullName, "tests/ScriptureCompare.App.Tests/obj/declaration-notice", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder); return folder;
            }
        throw new DirectoryNotFoundException();
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
