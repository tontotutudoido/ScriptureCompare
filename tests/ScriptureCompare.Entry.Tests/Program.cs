using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Automation;
using ScriptureCompare.Core;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try { return Run(args); }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }

    private static int Run(string[] args)
    {
        if (args.Length is < 1 or > 2 || (args.Length == 2 && args[1] is not "--usfm-only" and not "--delete-only" and not "--declaration-only" and not "--bundled-first-use-only"))
            throw new ArgumentException("Pass the extracted application executable, optionally --usfm-only, --delete-only, --declaration-only or --bundled-first-use-only; never an installer.");
        var root = FindRoot();
        var usfmOnly = args.Length == 2 && args[1] == "--usfm-only";
        var deleteOnly = args.Length == 2 && args[1] == "--delete-only";
        var declarationOnly = args.Length == 2 && args[1] == "--declaration-only";
        var executable = Path.GetFullPath(args[0]);
        Require(Path.GetFileName(executable).Equals("ScriptureCompare.exe", StringComparison.OrdinalIgnoreCase) && File.Exists(executable),
            "Expected the application's actual ScriptureCompare.exe; never pass a setup or uninstaller.");

        // This independent mode never snapshots or accesses the ordinary user's
        // settings/library and does not pre-populate a Bible catalog.
        if (args.Length == 2 && args[1] == "--bundled-first-use-only")
            return BundledFirstUseChecks.Run(executable, root);

        var chineseUsfm = Path.Combine(root, "cmn-cu89s_usfm.zip");
        var draUsfm = Path.Combine(root, "local-data", "bibles", "engDRA_usfm.zip");
        var draSword = Path.Combine(root, "local-data", "bibles", "engDRA1899eb.zip");
        if (!declarationOnly) Require(File.Exists(chineseUsfm), "Missing Chinese USFM sample: " + chineseUsfm);
        if (!usfmOnly && !deleteOnly && !declarationOnly)
        {
            var missing = new[] { draUsfm, draSword }.Where(path => !File.Exists(path)).ToArray();
            Require(missing.Length == 0,
                "Full entry checks require these local Bible samples:\n" + string.Join("\n", missing)
                + "\nPlace the original downloads in local-data/bibles, or pass --usfm-only for the explicit USFM-only check."
                + " In that mode Arabic uses the Chinese sample if the DRA USFM sample is absent; SWORD is not checked.");
        }
        var arabicUsfm = File.Exists(draUsfm) ? draUsfm : chineseUsfm;
        if (usfmOnly && arabicUsfm == chineseUsfm)
            Console.WriteLine("USFM-only: DRA USFM sample is absent; Arabic interface check will use the Chinese sample. SWORD is not checked.");
        var sources = new List<(string Language, string Format, string Source)>
        {
            ("en", "USFM", chineseUsfm),
            ("ar", "USFM", arabicUsfm)
        };
        if (!usfmOnly) sources.Add(("en", "SWORD", draSword));
        if (deleteOnly || declarationOnly) sources.Clear();

        var output = Path.Combine(root, "obj", "entry-tests", "runs", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(output);
        var regularData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScriptureCompare");
        var regularHymns = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "圣经投影", "歌篇库");
        var beforeData = Snapshot(regularData);
        var beforeHymns = Snapshot(regularHymns);
        var results = new List<object>();
        var liveLanguageSwitchVerified = false;
        var nativeCaptionButtonsVerified = false;
        foreach (var (language, format, source) in sources)
        {
            var profile = Path.Combine(output, language + "-" + format);
            var store = new LocalDataStore(profile);
            // First-run acknowledgement has a dedicated fresh-profile case.
            // Unrelated language/Bible checks must not block behind its modal.
            store.SaveSettings(new DisplaySettings { UiLanguage = language, HasAcknowledgedDeclaration = true });
            var library = new BibleLibrary(profile);
            using var preparation = library.PrepareImport(source);
            Require(preparation.Result.CanUse, preparation.Result.Report.ToText());
            var entry = library.CommitImport(preparation);
            var marker = "QA " + language + " " + format + " " + Guid.NewGuid().ToString("N")[..8];
            library.Rename(entry.Id, marker);
            var sourceHash = Hash(source);
            var start = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = profile };
            start.ArgumentList.Add("--profile-directory"); start.ArgumentList.Add(profile);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the application executable.");
            try
            {
                var ready = Stopwatch.StartNew();
                string title = "";
                while (ready.Elapsed < TimeSpan.FromSeconds(45))
                {
                    process.Refresh();
                    if (process.HasExited) throw new InvalidOperationException($"Application exited before showing its main window: {process.ExitCode}");
                    title = process.MainWindowTitle;
                    if (process.MainWindowHandle != IntPtr.Zero && title.Contains(marker, StringComparison.Ordinal)) break;
                    Thread.Sleep(150);
                }
                Require(title.Contains(marker, StringComparison.Ordinal), "The actual main window did not load the isolated Bible. Last owned title: " + title);
                // Let Loaded/ContentRendered finish before checking placement and UI automation.
                process.WaitForInputIdle(5000);
                Thread.Sleep(750);
                var window = AutomationElement.FromHandle(process.MainWindowHandle);
                var windowPattern = (WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern);
                Console.WriteLine($"Actual owned window: {windowPattern.Current.WindowVisualState}, {window.Current.BoundingRectangle}; profile: {profile}");
                Require(window.Current.ProcessId == process.Id, "UI check targeted a different process.");
                var ownedMainHandle = new IntPtr(window.Current.NativeWindowHandle);
                var languageButton = Find(window, "LanguageButton");
                var importButton = Find(window, "ImportButton");
                var presentButton = Find(window, "GoLiveButton");
                var bibleText = Find(window, "CurrentBibleText");
                Require(languageButton.Current.IsEnabled && importButton.Current.IsEnabled && presentButton.Current.IsEnabled, "Actual application actions are not available.");
                Require(bibleText.Current.Name.Contains(marker, StringComparison.Ordinal), "The actual Bible header lost the managed profile name.");
                Require(languageButton.Current.Name.Contains(language == "ar" ? "اللغة" : "Language", StringComparison.Ordinal), "The actual EXE did not load the saved interface language.");
                Require(!languageButton.Current.IsOffscreen && !importButton.Current.IsOffscreen && !presentButton.Current.IsOffscreen, "A main action is offscreen after actual startup fitting.");
                var startupSeconds = ready.Elapsed.TotalSeconds;
                IReadOnlyList<object> liveLanguageSwitches = Array.Empty<object>();
                var caseLiveLanguageSwitchVerified = false;
                var caseNativeCaptionButtonsVerified = false;
                WindowVisualState? maximizedState = null;
                WindowVisualState? restoredState = null;
                var closeButtonInvoked = false;
                if (language == "en" && format == "USFM")
                {
                    // UI Automation runs on a background MTA thread. The hard
                    // deadline also covers a provider call that stops responding;
                    // the existing outer catch then closes only this test process.
                    liveLanguageSwitches = Task.Run(() => VerifyLiveLanguageSwitch(process, marker, store))
                        .WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
                    caseLiveLanguageSwitchVerified = true;
                    liveLanguageSwitchVerified = true;
                    var captionStates = Task.Run(() => VerifyNativeCaptionButtons(process, ownedMainHandle))
                        .WaitAsync(TimeSpan.FromSeconds(45)).GetAwaiter().GetResult();
                    maximizedState = captionStates.Maximized;
                    restoredState = captionStates.Restored;
                    caseNativeCaptionButtonsVerified = true;
                    nativeCaptionButtonsVerified = true;
                }
                // Close the verified application window, not the transient WPF
                // popup that Process.MainWindowHandle may heuristically choose.
                if (caseNativeCaptionButtonsVerified)
                {
                    Task.Run(() =>
                    {
                        AssertOwnedMainWindow(process, ownedMainHandle);
                        InvokeOwned(Find(AutomationElement.FromHandle(ownedMainHandle), "CloseShellButton"), process.Id);
                    }).WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
                    closeButtonInvoked = true;
                }
                else ((WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern)).Close();
                var exited = process.WaitForExit(15000);
                if (!exited)
                {
                    foreach (AutomationElement remaining in AutomationElement.RootElement.FindAll(TreeScope.Children,
                                 new PropertyCondition(AutomationElement.ProcessIdProperty, process.Id)))
                    {
                        Console.WriteLine($"Owned window after close: {remaining.Current.NativeWindowHandle}; {remaining.Current.Name}; offscreen={remaining.Current.IsOffscreen}");
                        foreach (AutomationElement text in remaining.FindAll(TreeScope.Descendants,
                                     new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
                                         new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button))))
                            Console.WriteLine("  " + text.Current.ControlType.ProgrammaticName + ": " + text.Current.Name);
                    }
                }
                Require(exited && process.ExitCode == 0, "The application did not exit normally: " + (exited ? "exit=" + process.ExitCode : "process still running"));
                var saved = store.LoadSettings();
                Require(saved.UiLanguage == language && saved.MainWindowPlacement is not null, "Normal exit did not retain isolated language and window settings.");
                Require(library.GetActiveEntry()?.Id == entry.Id && library.Load(entry.Id).CanUse, "Actual startup changed the isolated active Bible or its report.");
                Require(sourceHash == Hash(source), "Actual startup changed the original download.");
                results.Add(new { language, format, source, executable, profile, title, startupSeconds, exitCode = process.ExitCode,
                    actualMainWindowVerified = true, savedLanguageVerified = true, mainActionsVisible = true, windowSettingsPersisted = true,
                    liveLanguageSwitchVerified = caseLiveLanguageSwitchVerified, liveLanguageSwitches,
                    nativeCaptionButtonsVerified = caseNativeCaptionButtonsVerified,
                    maximized = maximizedState == WindowVisualState.Maximized, restored = restoredState == WindowVisualState.Normal,
                    maximizedState = maximizedState?.ToString(), restoredState = restoredState?.ToString(), closeButtonInvoked });
                Console.WriteLine($"PASS actual EXE: {language}/{format}; main actions visible, isolated Bible loaded, normal exit 0.");
            }
            catch
            {
                if (!process.HasExited) { process.Kill(entireProcessTree: true); process.WaitForExit(5000); }
                throw;
            }
        }
        // Keep the established startup cases unchanged. Deletion has its own
        // profile, source-copy assertions and restart, outside that cases array.
        var deleteCase = declarationOnly ? null : VerifyActualBibleDeletion(executable, chineseUsfm, output);
        var declarationCase = deleteOnly ? null : DeclarationEntryChecks.Run(executable, output);
        Require(EqualSnapshots(beforeData, Snapshot(regularData)), "Regular application data changed during the isolated startup test.");
        Require(EqualSnapshots(beforeHymns, Snapshot(regularHymns)), "Regular hymn data changed during the isolated startup test.");
        var notVerified = new List<string>
        {
            "Installer execution and uninstallation", "Installed shortcuts and registry entries",
            "Interactive first-import and file chooser", "Dual-screen projection", "Clean Windows without developer tools"
        };
        if (usfmOnly) notVerified.Add("SWORD import and startup (explicit --usfm-only mode)");
        var summary = new { executable, mode = declarationOnly ? "declaration-only" : deleteOnly ? "delete-only" : usfmOnly ? "usfm-only" : "full", cases = results, deleteCase, declarationCase,
            regularApplicationDataUnchanged = true, regularHymnDataUnchanged = true,
            liveLanguageSwitchVerified,
            liveLanguageSwitchScope = "First en/USFM case only: UIA menu English -> Arabic -> English in the same process and native main window; no projection started.",
            nativeCaptionButtonsVerified,
            nativeCaptionButtonsScope = "First en/USFM case only: UIA InvokePattern on the verified native main window's MaximizeShellButton maximizes and restores; CloseShellButton closes normally with exit 0 and saved language/window settings. No physical mouse/keyboard input or dual-screen acceptance.",
            actualBibleDeletionVerified = !declarationOnly,
            bibleDeletionScope = "Separate en/USFM profile: native No cancels, native Yes deletes the last translation; empty-library actions and a normal restart are checked. No meeting or projection is created.",
            actualDeclarationVerified = !deleteOnly,
            declarationScope = "Separate fresh zh profile with an intentionally empty saved Bible catalog: first close remains pending; acknowledge persists; ordinary restart has no notice; the actual DeclarationIconButton reopens it; close preserves confirmation. Links are validated without opening a browser.",
            installerExecuted = false, installedOrUninstalled = false, projectionStarted = false, notVerified };
        File.WriteAllText(Path.Combine(output, "summary.json"), JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("PASS regular settings, Bible library and hymn data unchanged. Results: " + output);
        return 0;
    }

    private static object VerifyActualBibleDeletion(string executable, string source, string output)
    {
        var profile = Path.Combine(output, "en-USFM-delete-last");
        var store = new LocalDataStore(profile);
        store.SaveSettings(new DisplaySettings { UiLanguage = "en", HasAcknowledgedDeclaration = true });
        var library = new BibleLibrary(profile);
        BibleLibraryEntry entry;
        using (var preparation = library.PrepareImport(source))
        {
            Require(preparation.Result.CanUse, preparation.Result.Report.ToText());
            entry = library.CommitImport(preparation);
        }
        var marker = "QA DELETE " + Guid.NewGuid().ToString("N")[..8];
        entry = library.Rename(entry.Id, marker);
        var managedSource = library.GetReport(entry.Id).SourcePath;
        var entryDirectory = Path.GetDirectoryName(managedSource)!;
        var managedReport = Path.Combine(entryDirectory, entry.ReportFileName);
        Require(Path.GetFullPath(managedSource).StartsWith(Path.GetFullPath(profile) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase) && !Path.GetFullPath(source).Equals(managedSource, StringComparison.OrdinalIgnoreCase),
            "Deletion fixture did not create a separate source copy inside its own profile.");
        Require(File.Exists(managedSource) && File.Exists(managedReport), "Deletion fixture is missing its managed source or report.");
        var managedBefore = Snapshot(entryDirectory);
        var sourceHash = Hash(source);
        object deletion;
        int exitCode;
        using (var process = StartIsolatedApplication(executable, profile))
        {
            try
            {
                // InvokePattern may wait inside ShowDialog. A separate task
                // issues each modal action while this MTA worker finds and
                // answers only the owned dialog. The outer limit includes any
                // UI Automation provider call that fails to return.
                deletion = Task.Run(() => VerifyOwnedBibleDeletion(process, marker, library, entry,
                        managedSource, managedReport, entryDirectory, managedBefore))
                    .WaitAsync(TimeSpan.FromSeconds(90)).GetAwaiter().GetResult();
                Require(process.WaitForExit(15000), "Deletion test application did not exit after closing its own main window.");
                Require(process.ExitCode == 0, "Deletion test application did not exit normally: " + process.ExitCode);
                exitCode = process.ExitCode;
            }
            catch { StopTestProcess(process); throw; }
        }
        Require(sourceHash == Hash(source), "Deleting the isolated translation changed the original download.");
        RequireEmptySavedLibrary(library);

        object restart;
        int restartExitCode;
        using (var process = StartIsolatedApplication(executable, profile))
        {
            try
            {
                restart = Task.Run(() => VerifyEmptyLibraryRestart(process, marker))
                    .WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
                Require(process.WaitForExit(15000), "Empty-library restart did not exit after closing its own main window.");
                Require(process.ExitCode == 0, "Empty-library restart did not exit normally: " + process.ExitCode);
                restartExitCode = process.ExitCode;
            }
            catch { StopTestProcess(process); throw; }
        }
        RequireEmptySavedLibrary(library);
        Require(!File.Exists(managedSource) && !File.Exists(managedReport) && !Directory.Exists(entryDirectory),
            "Restart recreated the deleted managed source or report.");
        Require(sourceHash == Hash(source), "Empty-library restart changed the original download.");
        Require(store.LoadSettings().UiLanguage == "en", "Deletion/restart changed the isolated interface language.");
        Console.WriteLine("PASS actual EXE deletion: native No retained the translation; native Yes removed the final managed copy/report; empty-library restart and both normal exits 0.");
        return new
        {
            language = "en", format = "USFM", source, executable, profile, marker, entryId = entry.Id,
            managedSource, managedReport, deletion, exitCode, restart, restartExitCode,
            actualBibleDeletionVerified = true, emptyCatalogRetained = true,
            sourceDownloadUnchanged = true, sourceSha256 = sourceHash,
            managedCopyDeleted = true, managedReportDeleted = true,
            restartedWithoutFirstImportDialog = true
        };
    }

    private static object VerifyOwnedBibleDeletion(Process process, string marker, BibleLibrary library,
        BibleLibraryEntry entry, string managedSource, string managedReport, string entryDirectory,
        Dictionary<string, string> managedBefore)
    {
        var main = WaitForIsolatedMainWindow(process, marker, rejectStartupDialogs: false);
        var handle = new IntPtr(main.Current.NativeWindowHandle);
        Require(Find(main, "QuickReferenceTextBox").Current.IsEnabled, "Deletion fixture did not start with a usable active Bible.");
        var openList = Task.Run(() => InvokeOwned(Find(main, "BibleImportReportButton"), process.Id));
        AutomationElement? list = null;
        WaitForOwnedState(process, handle, () =>
        {
            list = FindOwnedVisibleWindow(process.Id, handle, "Bible translations");
            return list is not null && ContainsOwnedText(list, process.Id, marker)
                && TryFindNamedOwnedButton(list, process.Id, "Delete translation")?.Current.IsEnabled == true;
        }, "The launched test process did not open its owned translation list.");
        var libraryWindow = list ?? throw new InvalidOperationException("The owned translation list disappeared.");
        var listHandle = new IntPtr(libraryWindow.Current.NativeWindowHandle);

        var cancelAction = Task.Run(() => InvokeOwned(FindNamedOwnedButton(libraryWindow, process.Id, "Delete translation"), process.Id));
        var cancelDialog = WaitForDeleteConfirmation(process, handle, listHandle, marker);
        var no = FindNativeConfirmationButton(cancelDialog, process.Id, "7");
        var nativeNoName = no.Current.Name;
        InvokeNativeConfirmation(cancelDialog, no, process.Id, 7);
        WaitForOwnedState(process, handle, () =>
            FindOwnedVisibleWindow(process.Id, listHandle, "Delete translation", "#32770") is null
            && cancelAction.IsCompleted && FindNamedOwnedButton(libraryWindow, process.Id, "Delete translation").Current.IsEnabled,
            "Native No did not dismiss the owned confirmation and restore the translation list.");
        cancelAction.GetAwaiter().GetResult();
        Require(library.GetEntries().Count == 1 && library.GetActiveEntry()?.Id == entry.Id && library.Load(entry.Id).CanUse,
            "Native No removed or deactivated the isolated translation.");
        Require(EqualSnapshots(managedBefore, Snapshot(entryDirectory)), "Native No changed the isolated managed source or report.");

        var deleteAction = Task.Run(() => InvokeOwned(FindNamedOwnedButton(libraryWindow, process.Id, "Delete translation"), process.Id));
        var confirmDialog = WaitForDeleteConfirmation(process, handle, listHandle, marker);
        var yes = FindNativeConfirmationButton(confirmDialog, process.Id, "6");
        var nativeYesName = yes.Current.Name;
        InvokeNativeConfirmation(confirmDialog, yes, process.Id, 6);
        WaitForOwnedState(process, handle, () =>
            FindOwnedVisibleWindow(process.Id, listHandle, "Delete translation", "#32770") is null
            && deleteAction.IsCompleted && library.GetEntries().Count == 0
            && !FindNamedOwnedButton(libraryWindow, process.Id, "Delete translation").Current.IsEnabled,
            "Native Yes did not remove the final isolated translation.");
        deleteAction.GetAwaiter().GetResult();
        RequireEmptySavedLibrary(library);
        Require(!File.Exists(managedSource) && !File.Exists(managedReport) && !Directory.Exists(entryDirectory),
            "Native Yes left the isolated managed source or reading report behind.");

        CloseOwnedWindow(libraryWindow, process.Id);
        WaitForOwnedState(process, handle, () =>
            FindOwnedVisibleWindow(process.Id, handle, "Bible translations") is null && openList.IsCompleted
            && AutomationElement.FromHandle(handle).Current.IsEnabled
            && !Find(AutomationElement.FromHandle(handle), "QuickReferenceTextBox").Current.IsEnabled,
            "Closing the translation list did not return to an enabled empty-Bible main window.");
        openList.GetAwaiter().GetResult();
        main = AutomationElement.FromHandle(handle);
        var emptyActions = VerifyEmptyBibleActions(main, process.Id, marker);
        var title = main.Current.Name;
        CloseOwnedWindow(main, process.Id);
        return new
        {
            processId = process.Id, mainWindowHandle = handle.ToInt64(), listWindowHandle = listHandle.ToInt64(),
            nativeNoButtonId = "7", nativeNoButtonName = nativeNoName, cancellationKeptTranslationAndFiles = true,
            nativeYesButtonId = "6", nativeYesButtonName = nativeYesName, lastTranslationRemoved = true,
            emptyCatalogRetained = true, activeEntryCleared = true, managedCopyAndReportDeleted = true,
            emptyActions, title, mainWindowClosedNormally = true
        };
    }

    private static object VerifyEmptyLibraryRestart(Process process, string removedMarker)
    {
        var main = WaitForIsolatedMainWindow(process, marker: null, rejectStartupDialogs: true);
        var handle = new IntPtr(main.Current.NativeWindowHandle);
        var actions = VerifyEmptyBibleActions(main, process.Id, removedMarker);
        Require(!VisibleProcessWindows(process.Id).Any(window =>
                window.Current.NativeWindowHandle != handle.ToInt32()),
            "Empty-library restart displayed an additional owned window instead of going directly to the main window.");
        var title = main.Current.Name;
        CloseOwnedWindow(main, process.Id);
        return new { processId = process.Id, mainWindowHandle = handle.ToInt64(), title, actions,
            directlyOpenedEmptyMainWindow = true, firstImportDialogShown = false, mainWindowClosedNormally = true };
    }

    private static object VerifyEmptyBibleActions(AutomationElement main, int processId, string removedMarker)
    {
        var quickReference = Find(main, "QuickReferenceTextBox");
        var import = Find(main, "ImportButton");
        // This established toolbar button has no AutomationId; this dedicated
        // case fixes the UI language to English and requires its unique name.
        var hymns = FindNamedOwnedButton(main, processId, "Hymn library");
        var header = Find(main, "CurrentBibleText").Current.Name;
        Require(!quickReference.Current.IsEnabled, "Quick reference stayed enabled after the last translation was deleted.");
        foreach (var action in new[] { import, hymns })
            Require(action.Current.ProcessId == processId && action.Current.IsEnabled && !action.Current.IsOffscreen,
                "Import or hymn-library actions are unavailable with an empty Bible library.");
        Require(!header.Contains(removedMarker, StringComparison.Ordinal) && !main.Current.Name.Contains(removedMarker, StringComparison.Ordinal),
            "The deleted translation is still shown as the active source.");
        return new { quickReferenceEnabled = false, importEnabled = true, hymnLibraryEnabled = true,
            importButtonName = import.Current.Name, hymnLibraryButtonName = hymns.Current.Name, bibleHeader = header,
            deletedMarkerNoLongerActive = true };
    }

    private static AutomationElement WaitForIsolatedMainWindow(Process process, string? marker, bool rejectStartupDialogs)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(45))
        {
            process.Refresh();
            Require(!process.HasExited, "The deletion/restart test application exited before showing its main window.");
            foreach (var window in VisibleProcessWindows(process.Id))
            {
                try
                {
                    if (rejectStartupDialogs)
                        Require(window.Current.ClassName != "#32770"
                            && !window.Current.Name.Contains("Translation reading report", StringComparison.Ordinal)
                            && !(window.TryGetCurrentPattern(WindowPattern.Pattern, out var pattern) && ((WindowPattern)pattern).Current.IsModal),
                            "An emptied saved library unexpectedly displayed an import/startup dialog: " + window.Current.Name);
                    var header = window.FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.AutomationIdProperty, "CurrentBibleText"));
                    if (header is null || (marker is not null && !header.Current.Name.Contains(marker, StringComparison.Ordinal))) continue;
                    if (window.FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.AutomationIdProperty, "QuickReferenceTextBox")) is not null)
                        return window;
                }
                catch (ElementNotAvailableException) { /* A startup progress window may just have closed. */ }
            }
            Thread.Sleep(100);
        }
        throw new TimeoutException("The deletion/restart test did not reach its isolated main window.");
    }

    private static AutomationElement WaitForDeleteConfirmation(Process process, IntPtr mainHandle, IntPtr listHandle, string marker)
    {
        AutomationElement? dialog = null;
        WaitForOwnedState(process, mainHandle, () =>
        {
            dialog = FindOwnedVisibleWindow(process.Id, listHandle, "Delete translation", "#32770");
            return dialog is not null && ContainsOwnedText(dialog, process.Id, marker)
                && TryFindNativeConfirmationButton(dialog, process.Id, "6")?.Current.IsEnabled == true
                && TryFindNativeConfirmationButton(dialog, process.Id, "7")?.Current.IsEnabled == true;
        }, "The owned native Yes/No deletion confirmation was not found; no global key or mouse action was attempted.");
        return dialog!;
    }

    private static AutomationElement FindNativeConfirmationButton(AutomationElement dialog, int processId, string id) =>
        TryFindNativeConfirmationButton(dialog, processId, id)
        ?? throw new InvalidOperationException("Missing owned native confirmation button: " + id);

    private static AutomationElement? TryFindNativeConfirmationButton(AutomationElement dialog, int processId, string id) =>
        dialog.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ProcessIdProperty, processId),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
            new PropertyCondition(AutomationElement.AutomationIdProperty, id),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false)));

    private static AutomationElement FindNamedOwnedButton(AutomationElement window, int processId, string name) =>
        TryFindNamedOwnedButton(window, processId, name)
        ?? throw new InvalidOperationException("Missing visible owned button: " + name);

    private static AutomationElement? TryFindNamedOwnedButton(AutomationElement window, int processId, string name)
    {
        var buttons = window.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ProcessIdProperty, processId),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
            new PropertyCondition(AutomationElement.NameProperty, name),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false)));
        Require(buttons.Count <= 1, "Expected one visible owned button: " + name + "; found " + buttons.Count);
        return buttons.Count == 0 ? null : buttons[0];
    }

    private static bool ContainsOwnedText(AutomationElement window, int processId, string marker) =>
        window.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ProcessIdProperty, processId),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false)))
        .Cast<AutomationElement>().Any(element => element.Current.Name.Contains(marker, StringComparison.Ordinal));

    private static IEnumerable<AutomationElement> VisibleProcessWindows(int processId)
    {
        var condition = new AndCondition(
            new PropertyCondition(AutomationElement.ProcessIdProperty, processId),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
        var handles = new HashSet<int>();
        // Owned WPF modal windows can be nested in their owner's automation
        // tree instead of being exposed as separate desktop children.
        foreach (AutomationElement surface in AutomationElement.RootElement.FindAll(TreeScope.Children,
                     new PropertyCondition(AutomationElement.ProcessIdProperty, processId)))
            foreach (AutomationElement window in surface.FindAll(TreeScope.Subtree, condition))
                if (handles.Add(window.Current.NativeWindowHandle)) yield return window;
    }

    private static AutomationElement? FindOwnedVisibleWindow(int processId, IntPtr owner, string title, string? className = null) =>
        VisibleProcessWindows(processId).SingleOrDefault(window => window.Current.Name == title
            && (className is null || window.Current.ClassName == className)
            && GetWindow(new IntPtr(window.Current.NativeWindowHandle), 4) == owner);

    private static void CloseOwnedWindow(AutomationElement window, int processId)
    {
        Require(window.Current.ProcessId == processId && !window.Current.IsOffscreen,
            "Refusing to close a window outside the launched test process.");
        ((WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern)).Close();
    }

    private static void InvokeNativeConfirmation(AutomationElement dialog, AutomationElement button, int processId, int controlId)
    {
        Require(dialog.Current.ProcessId == processId && button.Current.ProcessId == processId &&
                button.Current.IsEnabled && !button.Current.IsOffscreen,
            "Refusing a confirmation outside the isolated test process.");
        var dialogHandle = new IntPtr(dialog.Current.NativeWindowHandle);
        var buttonHandle = new IntPtr(button.Current.NativeWindowHandle);
        GetWindowThreadProcessId(buttonHandle, out var actualProcessId);
        Require(buttonHandle != IntPtr.Zero && actualProcessId == (uint)processId &&
                GetParent(buttonHandle) == dialogHandle && GetDlgCtrlID(buttonHandle) == controlId && controlId is 6 or 7,
            "Native confirmation button ownership or ID changed.");
        // Address only this verified child button. The Win32 UIA proxy may
        // reject Invoke while its modal caller is active; BM_CLICK uses the
        // same native button path without global mouse or keyboard input.
        Require(PostMessageW(buttonHandle, 0x00F5, IntPtr.Zero, IntPtr.Zero), "The owned confirmation did not accept BM_CLICK.");
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr handle);
    [DllImport("user32.dll")]
    private static extern int GetDlgCtrlID(IntPtr handle);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr handle, uint message, IntPtr wParam, IntPtr lParam);

    private static void RequireEmptySavedLibrary(BibleLibrary library) =>
        Require(library.GetEntries().Count == 0 && library.GetActiveEntry() is null && library.HasSavedCatalog,
            "Deletion did not retain a valid deliberately empty catalog with no active translation.");

    private static Process StartIsolatedApplication(string executable, string profile)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = profile };
        start.ArgumentList.Add("--profile-directory");
        start.ArgumentList.Add(profile);
        return Process.Start(start) ?? throw new InvalidOperationException("Could not start the isolated deletion test application.");
    }

    private static void StopTestProcess(Process process)
    {
        if (!process.HasExited) { process.Kill(); process.WaitForExit(5000); }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    private static (WindowVisualState Maximized, WindowVisualState Restored) VerifyNativeCaptionButtons(Process process, IntPtr handle)
    {
        AssertOwnedMainWindow(process, handle);
        GetWindowThreadProcessId(handle, out var nativeProcessId);
        Require(handle != IntPtr.Zero && nativeProcessId == (uint)process.Id,
            "Refusing caption-button actions on a native window outside the launched test process.");
        var window = AutomationElement.FromHandle(handle);
        var pattern = (WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern);
        Require(pattern.Current.WindowVisualState == WindowVisualState.Normal,
            "The isolated caption-button fixture did not start in the normal window state.");

        InvokeOwned(Find(window, "MaximizeShellButton"), process.Id);
        WaitForOwnedState(process, handle, () =>
            ((WindowPattern)AutomationElement.FromHandle(handle).GetCurrentPattern(WindowPattern.Pattern))
                .Current.WindowVisualState == WindowVisualState.Maximized,
            "The owned MaximizeShellButton did not maximize the actual main window.");
        var maximized = ((WindowPattern)AutomationElement.FromHandle(handle).GetCurrentPattern(WindowPattern.Pattern))
            .Current.WindowVisualState;

        AssertOwnedMainWindow(process, handle);
        InvokeOwned(Find(AutomationElement.FromHandle(handle), "MaximizeShellButton"), process.Id);
        WaitForOwnedState(process, handle, () =>
            ((WindowPattern)AutomationElement.FromHandle(handle).GetCurrentPattern(WindowPattern.Pattern))
                .Current.WindowVisualState == WindowVisualState.Normal,
            "The owned MaximizeShellButton did not restore the actual main window.");
        var restored = ((WindowPattern)AutomationElement.FromHandle(handle).GetCurrentPattern(WindowPattern.Pattern))
            .Current.WindowVisualState;
        Console.WriteLine($"PASS owned caption button UIA Invoke: maximize={maximized}; restore={restored}; PID={process.Id}; HWND={handle}.");
        return (maximized, restored);
    }

    private static IReadOnlyList<object> VerifyLiveLanguageSwitch(Process process, string marker, LocalDataStore store)
    {
        var handle = process.MainWindowHandle;
        var initial = ReadActionNames(AutomationElement.FromHandle(handle));
        var previous = initial;
        var checks = new List<object>();
        foreach (var target in new[]
        {
            (Id: "ar", NativeName: "العربية", Language: "اللغة", Present: ExpectedProjectionAction("ar"), Import: "استيراد"),
            (Id: "en", NativeName: "English", Language: "Language", Present: ExpectedProjectionAction("en"), Import: "Import")
        })
        {
            AssertOwnedMainWindow(process, handle);
            var window = AutomationElement.FromHandle(handle);
            InvokeOwned(Find(window, "LanguageButton"), process.Id);
            AutomationElement? choice = null;
            WaitForOwnedState(process, handle, () =>
            {
                choice = FindOwnedMenuItem(AutomationElement.FromHandle(handle), process.Id, target.NativeName);
                return choice is not null;
            }, "The owned language menu did not expose " + target.NativeName);
            InvokeOwned(choice!, process.Id);
            WaitForOwnedState(process, handle, () =>
            {
                var main = AutomationElement.FromHandle(handle);
                var names = ReadActionNames(main);
                return names.Language.Contains(target.Language, StringComparison.Ordinal)
                    && names.Present.Contains(target.Present, StringComparison.Ordinal)
                    && names.Import.Contains(target.Import, StringComparison.Ordinal)
                    && Find(main, "CurrentBibleText").Current.Name.Contains(marker, StringComparison.Ordinal)
                    && main.Current.Name.Contains(marker, StringComparison.Ordinal)
                    && FindOwnedMenuItem(main, process.Id, "English") is null;
            }, "The existing main window did not immediately apply interface language " + target.Id);

            window = AutomationElement.FromHandle(handle);
            var current = ReadActionNames(window);
            Require(current.Language != previous.Language && current.Present != previous.Present && current.Import != previous.Import,
                "A main action kept its old UI Automation name after switching language.");
            Require(store.LoadSettings().UiLanguage == target.Id, "Live language selection was not saved in the isolated settings.");
            foreach (var id in new[] { "LanguageButton", "GoLiveButton", "ImportButton" })
            {
                var action = Find(window, id);
                Require(action.Current.ProcessId == process.Id && action.Current.IsEnabled && !action.Current.IsOffscreen,
                    "A translated action is unavailable or belongs to another process: " + id);
            }
            if (target.Id == "en")
                Require(current == initial, "Switching back to English did not restore the original action labels.");
            checks.Add(new
            {
                language = target.Id, languageButtonName = current.Language, goLiveButtonName = current.Present,
                importButtonName = current.Import, bibleHeader = Find(window, "CurrentBibleText").Current.Name,
                title = window.Current.Name, processId = process.Id, mainWindowHandle = handle.ToInt64(),
                sameProcessAndWindow = true, savedImmediately = true, languageMenuDismissed = true
            });
            Console.WriteLine($"PASS live language: {target.Id}; actual action names changed, same process/window and Bible marker retained.");
            previous = current;
        }
        return checks;
    }

    private static ActionNames ReadActionNames(AutomationElement window) => new(
        Find(window, "LanguageButton").Current.Name,
        Find(window, "GoLiveButton").Current.Name,
        Find(window, "ImportButton").Current.Name);

    private static AutomationElement? FindOwnedMenuItem(AutomationElement main, int processId, string name)
    {
        var condition = new AndCondition(
            new PropertyCondition(AutomationElement.ProcessIdProperty, processId),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
            new PropertyCondition(AutomationElement.NameProperty, name),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
        var item = main.FindFirst(TreeScope.Descendants, condition);
        if (item is not null) return item;
        // WPF popup menus can be separate native surfaces. Query only this
        // launched process's desktop children, and never act on another app.
        foreach (AutomationElement surface in AutomationElement.RootElement.FindAll(TreeScope.Children,
                     new PropertyCondition(AutomationElement.ProcessIdProperty, processId)))
        {
            item = surface.FindFirst(TreeScope.Subtree, condition);
            if (item is not null) return item;
        }
        return null;
    }

    private static void InvokeOwned(AutomationElement element, int processId)
    {
        Require(element.Current.ProcessId == processId && element.Current.IsEnabled && !element.Current.IsOffscreen,
            "Refusing to invoke an unavailable action or an action from another process.");
        if (!element.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern))
            throw new InvalidOperationException("Owned action has no InvokePattern: " + element.Current.Name
                + "; supported: " + string.Join(", ", element.GetSupportedPatterns().Select(item => item.ProgrammaticName)));
        ((InvokePattern)pattern).Invoke();
    }

    private static void AssertOwnedMainWindow(Process process, IntPtr expectedHandle)
    {
        process.Refresh();
        Require(!process.HasExited, "The test application exited during live language selection.");
        // Process.MainWindowHandle can choose a WPF popup instead of the main
        // window. Keep validating the originally captured, visible native
        // window itself rather than re-enumerating a heuristic "main" window.
        var original = AutomationElement.FromHandle(expectedHandle);
        Require(original.Current.ControlType == ControlType.Window && original.Current.ProcessId == process.Id && !original.Current.IsOffscreen,
            "The main window no longer belongs to the launched test process.");
    }

    private static void WaitForOwnedState(Process process, IntPtr handle, Func<bool> ready, string failure)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(15))
        {
            AssertOwnedMainWindow(process, handle);
            try { if (ready()) return; }
            catch (ElementNotAvailableException) { /* A popup peer may be replaced while it opens or closes. */ }
            Thread.Sleep(100);
        }
        foreach (var window in VisibleProcessWindows(process.Id))
        {
            Console.WriteLine($"Owned diagnostic window: {window.Current.NativeWindowHandle}; owner={GetWindow(new IntPtr(window.Current.NativeWindowHandle), 4)}; name={window.Current.Name}; class={window.Current.ClassName}");
            foreach (var element in window.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>().Take(30))
                Console.WriteLine($"  {element.Current.ControlType.ProgrammaticName}: {element.Current.Name}; id={element.Current.AutomationId}; visible={!element.Current.IsOffscreen}");
        }
        throw new TimeoutException(failure);
    }

    private sealed record ActionNames(string Language, string Present, string Import);

    private static string ExpectedProjectionAction(string language)
    {
        var resource = Path.Combine(FindRoot(), "src", "ScriptureCompare.App", "Localization", $"Startup.{language}.json");
        var labels = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(resource))
            ?? throw new InvalidDataException("Missing current interface labels.");
        // Forms.Screen.AllScreens and SM_CMONITORS both count active desktop
        // display areas; duplicate mode supplies a single projection area.
        return labels[GetSystemMetrics(80) > 1 ? "一键投屏" : "单屏全屏"];
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    private static string FindRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
                if (File.Exists(Path.Combine(directory.FullName, "ScriptureCompare.sln"))) return directory.FullName;
        }
        throw new DirectoryNotFoundException("Cannot locate ScriptureCompare.sln. Run this check from the project checkout.");
    }

    private static AutomationElement Find(AutomationElement root, string id) => root.FindFirst(TreeScope.Descendants,
        new PropertyCondition(AutomationElement.AutomationIdProperty, id)) ?? throw new InvalidOperationException("Missing actual UI control: " + id);
    private static string Hash(string path) { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)); }
    private static Dictionary<string, string> Snapshot(string root)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(root)) return result;
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var path in Directory.EnumerateFiles(root, "*", options)) result[Path.GetRelativePath(root, path)] = Hash(path);
        return result;
    }
    private static bool EqualSnapshots(Dictionary<string, string> before, Dictionary<string, string> after) =>
        before.Count == after.Count && before.All(pair => after.TryGetValue(pair.Key, out var hash) && hash == pair.Value);
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
