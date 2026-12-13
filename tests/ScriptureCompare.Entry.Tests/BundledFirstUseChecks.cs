using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Automation;
using ScriptureCompare.Core;

/// <summary>Actual first-run EXE check, using only an explicitly isolated workspace profile.</summary>
internal static class BundledFirstUseChecks
{
    public static int Run(string executable, string root)
    {
        var appDirectory = Path.GetDirectoryName(executable)!;
        Require(Path.GetFileName(appDirectory).Equals("app", StringComparison.OrdinalIgnoreCase), "Expected a structured payload with the executable inside app/.");
        var payload = Path.GetDirectoryName(appDirectory)!;
        var bundleDirectory = Path.Combine(payload, "resources", "bibles");
        var sample = Path.Combine(bundleDirectory, "cmn-cu89s_usfm.zip");
        Require(File.Exists(sample), "Missing bundled Chinese sample: " + sample);
        Require(Directory.GetFiles(bundleDirectory, "*.zip").Length == 1, "This check requires exactly one bundled ZIP.");
        Require(Directory.GetFiles(payload, "*.zip").Length == 0 && Directory.GetFiles(appDirectory, "*.zip").Length == 0,
            "The package root and app directory must contain no ZIP for this check.");
        var originalHash = Hash(sample);

        var output = Path.GetFullPath(Path.Combine(root, "obj", "structured-entry-tests", "runs", Guid.NewGuid().ToString("N")));
        var profile = Path.Combine(output, "isolated-first-use-profile");
        Require(!Directory.Exists(output), "The test output must be fresh.");
        Directory.CreateDirectory(profile);
        var store = new LocalDataStore(profile);
        store.SaveSettings(new DisplaySettings { UiLanguage = "zh", HasAcknowledgedDeclaration = true });
        var catalog = Path.Combine(profile, "bible-library", "catalog.json");
        Require(!File.Exists(catalog) && !Directory.Exists(Path.GetDirectoryName(catalog)!), "The fresh profile unexpectedly contains a Bible library.");
        var library = new BibleLibrary(profile);

        int firstExit;
        int secondExit;
        int firstProcessId;
        int secondProcessId;
        long reportHandle;
        long mainHandle;
        long restartHandle;
        string header;
        BibleLibraryEntry entry;
        string managedSource;
        string managedReport;
        using (var process = Start(executable, profile))
        {
            firstProcessId = process.Id;
            try
            {
                var report = WaitForReport(process);
                reportHandle = report.Current.NativeWindowHandle;
                var confirm = FindButton(report, "导入并使用");
                Require(confirm.Current.ProcessId == process.Id && confirm.Current.IsEnabled && !confirm.Current.IsOffscreen,
                    "The import confirmation is not an available button in the test process.");
                // The report precedes the main window and has no owner, so the
                // UIA provider may report IsModal=false even for ShowDialog.
                Task.Run(() => ((InvokePattern)confirm.GetCurrentPattern(InvokePattern.Pattern)).Invoke())
                    .WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();

                var main = WaitForMain(process, rejectReport: false);
                mainHandle = main.Current.NativeWindowHandle;
                entry = library.GetActiveEntry() ?? throw new InvalidOperationException("The confirmed bundled import did not create an active entry.");
                Require(library.HasSavedCatalog && library.GetEntries().Count == 1 && File.Exists(catalog), "The confirmed import did not create exactly one catalog entry.");
                var entryDirectory = Path.Combine(profile, "bible-library", "entries", (entry.StorageId ?? entry.Id).ToString("N"));
                managedSource = Path.Combine(entryDirectory, entry.SourceFileName);
                managedReport = Path.Combine(entryDirectory, entry.ReportFileName);
                Require(File.Exists(managedSource) && File.Exists(managedReport), "The confirmed import is missing the managed ZIP or its report.");
                Require(Hash(managedSource) == originalHash && Hash(sample) == originalHash, "The managed copy differs or the original bundled ZIP changed.");
                var load = library.Load(entry.Id);
                Require(load.CanUse && load.Bible is { Books.Count: > 0 } && load.Report.BookCount > 0 && load.Report.VerseCount > 0,
                    "The newly saved translation or report could not be read.");
                header = VerifyUsableMain(main, process.Id, entry.Name);
                CloseMain(main, process.Id);
                firstExit = RequireExit(process, "first startup");
            }
            finally { Stop(process); }
        }

        var catalogHash = Hash(catalog);
        var managedReportHash = Hash(managedReport);
        using (var process = Start(executable, profile))
        {
            secondProcessId = process.Id;
            try
            {
                var main = WaitForMain(process, rejectReport: true);
                restartHandle = main.Current.NativeWindowHandle;
                VerifyUsableMain(main, process.Id, entry.Name);
                // Observe the same process after its main window has settled.
                var elapsed = Stopwatch.StartNew();
                while (elapsed.Elapsed < TimeSpan.FromSeconds(2))
                {
                    Require(!process.HasExited, "The restarted application exited unexpectedly.");
                    Require(FindReport(process.Id) is null, "The restarted application repeated first-use review.");
                    Thread.Sleep(100);
                }
                CloseMain(main, process.Id);
                secondExit = RequireExit(process, "restart");
            }
            finally { Stop(process); }
        }
        Require(Hash(sample) == originalHash && Hash(managedSource) == originalHash, "A startup changed the original or managed ZIP.");
        Require(Hash(catalog) == catalogHash && Hash(managedReport) == managedReportHash, "A normal restart modified the saved catalog or report.");
        Require(library.GetActiveEntry()?.Id == entry.Id && library.GetEntries().Count == 1,
            "A normal restart changed the active translation or created a duplicate.");
        var result = new
        {
            executable, payload, profile, sample, originalHash, catalog, managedSource, managedReport,
            firstProcessId, reportHandle, mainHandle, secondProcessId, restartHandle, header,
            firstExit, secondExit, actualFirstUseReviewConfirmed = true, actualMainTranslationAvailable = true,
            catalogManagedSourceAndReportCreated = true, originalAndManagedZipUnchanged = true,
            restartDidNotRepeatReview = true, installerExecuted = false, projectionStarted = false,
            scope = "Actual standalone EXE, fresh workspace-only profile, one resources/bibles sample. No installer, real user data, or projection."
        };
        File.WriteAllText(Path.Combine(output, "bundled-first-use-summary.json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("PASS actual bundled first-use review/import and same-profile restart; both normal exits 0. Results: " + output);
        return 0;
    }

    private static AutomationElement WaitForReport(Process process) => Wait(process, () => FindReport(process.Id),
        "The isolated EXE did not present the bundled sample's import report.");

    private static AutomationElement? FindReport(int processId) => Windows(processId).SingleOrDefault(window =>
        window.Current.Name.Contains("cmn-cu89s_usfm.zip", StringComparison.OrdinalIgnoreCase) &&
        TryFind(window, "ReportStatusTitle") is not null && TryFind(window, "ReportSummary") is not null &&
        TryFindButton(window, "导入并使用") is not null);

    private static AutomationElement WaitForMain(Process process, bool rejectReport) => Wait(process, () =>
    {
        if (rejectReport) Require(FindReport(process.Id) is null, "The restart unexpectedly displayed another import report.");
        return Windows(process.Id).SingleOrDefault(window => TryFind(window, "CurrentBibleText") is not null &&
            TryFind(window, "QuickReferenceTextBox") is not null && TryFind(window, "CloseShellButton") is not null);
    }, "The isolated EXE did not open its main window.");

    private static string VerifyUsableMain(AutomationElement window, int processId, string name)
    {
        Require(window.Current.ProcessId == processId && !window.Current.IsOffscreen, "Main window does not belong to the test process.");
        var header = TryFind(window, "CurrentBibleText") ?? throw new InvalidOperationException("Missing current Bible label.");
        var quick = TryFind(window, "QuickReferenceTextBox") ?? throw new InvalidOperationException("Missing scripture input.");
        Require(header.Current.Name.Contains(name, StringComparison.Ordinal) && quick.Current.IsEnabled,
            "The actual main window did not expose the imported active translation for scripture input.");
        return header.Current.Name;
    }

    private static void CloseMain(AutomationElement window, int processId)
    {
        Require(window.Current.ProcessId == processId && !window.Current.IsOffscreen, "Refusing to close another process's window.");
        Task.Run(() => ((WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern)).Close())
            .WaitAsync(TimeSpan.FromSeconds(15)).GetAwaiter().GetResult();
    }

    private static AutomationElement Wait(Process process, Func<AutomationElement?> find, string message)
    {
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < TimeSpan.FromSeconds(60))
        {
            Require(!process.HasExited, "The isolated EXE exited before the expected window appeared.");
            try { if (find() is { } element) return element; }
            catch (ElementNotAvailableException) { }
            Thread.Sleep(100);
        }
        throw new TimeoutException(message);
    }

    private static IEnumerable<AutomationElement> Windows(int processId)
    {
        var condition = new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty, processId),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
        var seen = new HashSet<int>();
        foreach (AutomationElement surface in AutomationElement.RootElement.FindAll(TreeScope.Children,
                     new PropertyCondition(AutomationElement.ProcessIdProperty, processId)))
        foreach (AutomationElement window in surface.FindAll(TreeScope.Subtree, condition))
            if (seen.Add(window.Current.NativeWindowHandle)) yield return window;
    }

    private static AutomationElement? TryFind(AutomationElement window, string id) => window.FindFirst(TreeScope.Descendants,
        new PropertyCondition(AutomationElement.AutomationIdProperty, id));
    private static AutomationElement? TryFindButton(AutomationElement window, string name) => window.FindFirst(TreeScope.Descendants,
        new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
            new PropertyCondition(AutomationElement.NameProperty, name)));
    private static AutomationElement FindButton(AutomationElement window, string name) => TryFindButton(window, name) ??
        throw new InvalidOperationException("Missing import confirmation: " + name);
    private static Process Start(string executable, string profile)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = profile };
        start.ArgumentList.Add("--profile-directory"); start.ArgumentList.Add(profile);
        return Process.Start(start) ?? throw new InvalidOperationException("Could not start the isolated application.");
    }
    private static int RequireExit(Process process, string stage)
    {
        Require(process.WaitForExit(15000) && process.ExitCode == 0, "The " + stage + " did not exit normally.");
        return process.ExitCode;
    }
    private static void Stop(Process process) { if (!process.HasExited) { process.Kill(); process.WaitForExit(5000); } }
    private static string Hash(string path) { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)); }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
