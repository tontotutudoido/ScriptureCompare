using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Automation;
using ScriptureCompare.Core;

/// <summary>Checks only processes launched here, always with an explicit workspace profile.</summary>
internal static class DeclarationEntryChecks
{
    private const string ExpectedStatement = "本软件由神差派使者协助MaEuntaek开发，项目开源且永久免费。如果您是从付费渠道取得，愿神夺取那人的财富补偿你。";
    private const string GitHubAddress = "https://github.com/tontotutudoido/ScriptureCompare";
    private const string BibleListAddress = "https://ebible.org/find/";

    internal static object Run(string executable, string output)
    {
        var profile = Path.GetFullPath(Path.Combine(output, "zh-declaration-first-run"));
        Directory.CreateDirectory(profile);
        var store = new LocalDataStore(profile);
        store.SaveSettings(new DisplaySettings { UiLanguage = "zh" });
        var catalogDirectory = Path.Combine(profile, "bible-library");
        Directory.CreateDirectory(catalogDirectory);
        File.WriteAllText(Path.Combine(catalogDirectory, "catalog.json"), "{\"Version\":1,\"ActiveId\":null,\"Entries\":[]}");
        var library = new BibleLibrary(profile);
        Require(library.HasSavedCatalog && library.GetEntries().Count == 0 && library.GetActiveEntry() is null,
            "The declaration check did not create its deliberately empty isolated catalog.");
        var exits = new List<int>();
        object firstNotice;
        object acknowledgedNotice;
        object reviewNotice;

        // Closing the first window is not an acknowledgement. The next launch
        // must still show it, while the normal empty main window remains usable.
        using (var process = Start(executable, profile))
        {
            try
            {
                firstNotice = Task.Run(() =>
                {
                    var main = WaitMain(process);
                    var mainHandle = new IntPtr(main.Current.NativeWindowHandle);
                    var notice = WaitNotice(process, mainHandle);
                    var details = VerifyNotice(notice, process.Id, mainHandle);
                    CloseOwned(notice, process.Id);
                    Wait(process, () => FindNotice(process.Id, mainHandle) is null, "First close did not dismiss the owned declaration.");
                    Require(!store.LoadSettings().HasAcknowledgedDeclaration, "Closing the first declaration recorded acknowledgement.");
                    InvokeOwned(Find(main, "CloseShellButton"), process.Id);
                    return details;
                }).WaitAsync(TimeSpan.FromSeconds(80)).GetAwaiter().GetResult();
                exits.Add(RequireNormalExit(process, "first close"));
            }
            catch { Stop(process); throw; }
        }
        Require(!store.LoadSettings().HasAcknowledgedDeclaration, "Unacknowledged state changed on normal shutdown.");

        using (var process = Start(executable, profile))
        {
            try
            {
                acknowledgedNotice = Task.Run(() =>
                {
                    var main = WaitMain(process);
                    var mainHandle = new IntPtr(main.Current.NativeWindowHandle);
                    var notice = WaitNotice(process, mainHandle);
                    var details = VerifyNotice(notice, process.Id, mainHandle);
                    InvokeOwned(Find(notice, "AcknowledgeDeclaration"), process.Id);
                    Wait(process, () => FindNotice(process.Id, mainHandle) is null && store.LoadSettings().HasAcknowledgedDeclaration,
                        "The acknowledgement did not close and persist in the isolated settings.");
                    InvokeOwned(Find(main, "CloseShellButton"), process.Id);
                    return details;
                }).WaitAsync(TimeSpan.FromSeconds(80)).GetAwaiter().GetResult();
                exits.Add(RequireNormalExit(process, "acknowledgement"));
            }
            catch { Stop(process); throw; }
        }
        Require(store.LoadSettings().HasAcknowledgedDeclaration, "Acknowledgement was not retained after normal shutdown.");

        using (var process = Start(executable, profile))
        {
            try
            {
                reviewNotice = Task.Run(() =>
                {
                    var main = WaitMain(process);
                    var mainHandle = new IntPtr(main.Current.NativeWindowHandle);
                    var quiet = Stopwatch.StartNew();
                    while (quiet.Elapsed < TimeSpan.FromSeconds(1))
                    {
                        Require(FindNotice(process.Id, mainHandle) is null, "An ordinary acknowledged restart displayed the declaration again.");
                        Thread.Sleep(100);
                    }
                    var icon = Find(main, "DeclarationIconButton");
                    Require(icon.Current.IsKeyboardFocusable, "The application icon cannot receive keyboard focus.");
                    // A provider may remain inside the modal click until it
                    // closes, so issue that one owned action independently.
                    var open = Task.Run(() => InvokeOwned(icon, process.Id));
                    var notice = WaitNotice(process, mainHandle);
                    var details = VerifyNotice(notice, process.Id, mainHandle);
                    CloseOwned(notice, process.Id);
                    Wait(process, () => FindNotice(process.Id, mainHandle) is null, "Review close did not return to its main window.");
                    open.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                    Require(store.LoadSettings().HasAcknowledgedDeclaration, "Reviewing the declaration reset its confirmation.");
                    Require(new IntPtr(main.Current.NativeWindowHandle) == mainHandle && main.Current.ProcessId == process.Id,
                        "Reopening the declaration replaced the original main window.");
                    InvokeOwned(Find(main, "CloseShellButton"), process.Id);
                    return details;
                }).WaitAsync(TimeSpan.FromSeconds(80)).GetAwaiter().GetResult();
                exits.Add(RequireNormalExit(process, "acknowledged restart and icon review"));
            }
            catch { Stop(process); throw; }
        }

        Require(store.LoadSettings().HasAcknowledgedDeclaration && library.HasSavedCatalog && library.GetEntries().Count == 0,
            "The declaration lifecycle changed its saved acknowledgement or empty Bible catalog.");
        Console.WriteLine("PASS actual EXE declaration: fresh display, close remains pending, acknowledgement persisted, restart quiet, icon review and X close preserved confirmation; all normal exits 0.");
        return new
        {
            profile, firstNotice, acknowledgedNotice, reviewNotice, exitCodes = exits,
            firstLaunchVerified = true, closeDoesNotAcknowledge = true, acknowledgementPersisted = true,
            ordinaryRestartHasNoNotice = true, actualIconInvocationVerified = true, reviewPreservesAcknowledgement = true,
            exactStatementVerified = true, exactLinkTextAndButtonsVerified = true, browserOpened = false,
            physicalMouseKeyboardTested = false, normalUserDataUsed = false, projectionStarted = false
        };
    }

    private static object VerifyNotice(AutomationElement notice, int processId, IntPtr mainHandle)
    {
        var noticeHandle = new IntPtr(notice.Current.NativeWindowHandle);
        Require(notice.Current.ProcessId == processId && !notice.Current.IsOffscreen && GetWindow(noticeHandle, 4) == mainHandle,
            "The declaration is not the visible owned dialog of this test main window.");
        Require(notice.TryGetCurrentPattern(WindowPattern.Pattern, out var windowPattern) && ((WindowPattern)windowPattern).Current.IsModal,
            "The declaration was not presented through the modal application path.");
        var acknowledge = Find(notice, "AcknowledgeDeclaration");
        var github = Find(notice, "DeclarationGitHubLink");
        var bibleList = Find(notice, "DeclarationBibleListLink");
        var texts = notice.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ProcessIdProperty, processId),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))).Cast<AutomationElement>().Select(element => element.Current.Name).ToArray();
        Require(texts.Contains(ExpectedStatement, StringComparer.Ordinal), "The actual EXE changed the author's exact Chinese statement.");
        Require(texts.Contains(GitHubAddress, StringComparer.Ordinal) && texts.Contains(BibleListAddress, StringComparer.Ordinal),
            "The actual EXE does not expose both requested link addresses.");
        foreach (var link in new[] { github, bibleList })
            Require(link.Current.ProcessId == processId && link.Current.IsEnabled && link.Current.IsKeyboardFocusable,
                "A declaration link is unavailable or lacks keyboard focus.");
        Require(acknowledge.Current.IsEnabled && !acknowledge.Current.IsOffscreen, "The actual acknowledgement action is outside the dialog.");
        return new
        {
            processId, mainWindowHandle = mainHandle.ToInt64(), declarationWindowHandle = noticeHandle.ToInt64(),
            statement = ExpectedStatement, githubAddress = GitHubAddress, bibleListAddress = BibleListAddress,
            githubButtonName = github.Current.Name, bibleListButtonName = bibleList.Current.Name,
            acknowledgementButtonName = acknowledge.Current.Name, actualOwnedModal = true, browserOpened = false
        };
    }

    private static AutomationElement WaitMain(Process process)
    {
        AutomationElement? main = null;
        Wait(process, () =>
        {
            main = Windows(process.Id).FirstOrDefault(window => TryFind(window, "DeclarationIconButton") is not null && TryFind(window, "QuickReferenceTextBox") is not null);
            return main is not null;
        }, "The declaration check did not reach its isolated main window.", 45);
        return main!;
    }
    private static AutomationElement WaitNotice(Process process, IntPtr mainHandle)
    {
        AutomationElement? notice = null;
        Wait(process, () => (notice = FindNotice(process.Id, mainHandle)) is not null, "The actual application did not show its owned declaration.", 20);
        return notice!;
    }
    private static AutomationElement? FindNotice(int processId, IntPtr owner) => Windows(processId).SingleOrDefault(window =>
        GetWindow(new IntPtr(window.Current.NativeWindowHandle), 4) == owner && TryFind(window, "AcknowledgeDeclaration") is not null);
    private static IEnumerable<AutomationElement> Windows(int processId)
    {
        var condition = new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty, processId),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window), new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
        var seen = new HashSet<int>();
        foreach (AutomationElement surface in AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, processId)))
        foreach (AutomationElement window in surface.FindAll(TreeScope.Subtree, condition))
            if (seen.Add(window.Current.NativeWindowHandle)) yield return window;
    }
    private static AutomationElement? TryFind(AutomationElement window, string id) => window.FindFirst(TreeScope.Descendants,
        new PropertyCondition(AutomationElement.AutomationIdProperty, id));
    private static AutomationElement Find(AutomationElement window, string id) => TryFind(window, id) ?? throw new InvalidOperationException("Missing owned declaration action: " + id);
    private static void InvokeOwned(AutomationElement element, int processId)
    {
        Require(element.Current.ProcessId == processId && element.Current.IsEnabled && !element.Current.IsOffscreen,
            "Refusing to invoke an action outside this available test process.");
        Require(element.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern), "The declaration action does not expose InvokePattern.");
        ((InvokePattern)pattern).Invoke();
    }
    private static void CloseOwned(AutomationElement window, int processId)
    {
        Require(window.Current.ProcessId == processId && !window.Current.IsOffscreen, "Refusing to close an unrelated window.");
        ((WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern)).Close();
    }
    private static void Wait(Process process, Func<bool> ready, string failure, int seconds = 15)
    {
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            Require(!process.HasExited, "The isolated declaration process exited before verification completed.");
            try { if (ready()) return; } catch (ElementNotAvailableException) { }
            Thread.Sleep(100);
        }
        throw new TimeoutException(failure);
    }
    private static Process Start(string executable, string profile)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = profile };
        start.ArgumentList.Add("--profile-directory"); start.ArgumentList.Add(profile);
        return Process.Start(start) ?? throw new InvalidOperationException("Cannot start the actual declaration test executable.");
    }
    private static int RequireNormalExit(Process process, string stage)
    {
        Require(process.WaitForExit(15000) && process.ExitCode == 0, "The declaration " + stage + " did not exit normally.");
        return process.ExitCode;
    }
    private static void Stop(Process process) { if (!process.HasExited) { process.Kill(); process.WaitForExit(5000); } }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr handle, uint command);
}
