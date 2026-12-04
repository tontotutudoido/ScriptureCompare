using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

public partial class App : Application
{
    private const int RestoreWindowCommand = 9;
    private SingleInstanceCoordinator? _singleInstance;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Library loading/review can precede the main window, but cancelling import
        // must still allow opening the rest of the application without a Bible.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        try
        {
            var options = StartupOptions.Parse(e.Args);
            var store = new LocalDataStore(options.ProfileDirectory);
            var settings = store.LoadSettings();
            UiText.Initialize(settings.UiLanguage);
            _singleInstance = new SingleInstanceCoordinator(options.ProfileDirectory);
            if (!_singleInstance.IsPrimaryInstance)
            {
                var notified = _singleInstance.NotifyPrimaryAsync(e.Args).GetAwaiter().GetResult();
                if (!notified)
                {
                    MessageBox.Show(
                        UiText.T("圣经投影已经在运行，但原窗口暂时没有响应。请稍候再试。"),
                        UiText.T("圣经投影"),
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }

                Shutdown();
                return;
            }

            var library = new BibleLibrary(store.RootDirectory);
            var selection = await LoadBibleLibraryAsync(library);
            var hymnLibrary = options.HymnLibraryDirectory is { } hymnDirectory ? new HymnLibraryService(hymnDirectory) : null;
            var window = new MainWindow(selection?.Result.Bible ?? EmptyBible.Instance, store, settings, hymnLibrary);
            window.ConfigureBibleLibrary(library, selection);
            MainWindow = window;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            window.Show();
            _singleInstance.StartListening(request =>
                _ = Dispatcher.InvokeAsync(() => ActivatePrimaryWindow(window, request)));
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                UiText.F("程序暂时无法启动。\n\n{0}", exception.Message),
                UiText.T("圣经投影"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private async Task<BibleLibrarySelection?> LoadBibleLibraryAsync(BibleLibrary library)
    {
        try { return await LoadBibleLibraryCoreAsync(library); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            InvalidDataException or System.Text.Json.JsonException or InvalidOperationException)
        {
            MessageBox.Show(
                UiText.F("暂时无法读取已保存的译本列表。现有资料已保留。\n\n{0}\n\n仍可进入主界面使用其他功能，恢复译本库后再选择译本。", exception.Message),
                UiText.T("圣经投影 · 圣经译本"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
    }

    private static async Task<BibleLibrarySelection?> LoadBibleLibraryCoreAsync(BibleLibrary library)
    {
        var workflow = new BibleLibraryWorkflow(library);
        var active = library.GetActiveEntry();
        if (active is not null)
        {
            var selection = await workflow.LoadEntryAsync(active, null, makeActive: false);
            if (selection is not null) return selection;
            // Keep every library file and its report. The user can recover by
            // selecting another stored version or importing the original again.
            return await workflow.SelectAtStartupAsync();
        }
        if (library.GetEntries().Count > 0) return await workflow.SelectAtStartupAsync();
        // A deliberately emptied library is not a first launch. In particular,
        // deleting the last translation must not prompt to import the bundled
        // sample again on the next start.
        if (library.HasSavedCatalog) return null;

        // Retain the convenient first launch with a Bible supplied alongside the
        // program, but copy an accepted import into the managed library.
        var candidates = FindBibleCandidates();
        if (candidates.Length == 1) return await workflow.ImportFileAsync(candidates[0], null);
        // With no unambiguous first source, the main window's Import action is
        // the entry point. Cancelling import never closes the whole program.
        return null;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        _singleInstance = null;
        base.OnExit(e);
    }

    private static void ActivatePrimaryWindow(Window window, SingleInstanceRequest request)
    {
        // The request payload is deliberately retained for future .scsermon file activation.
        _ = request;
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;

        var handle = new WindowInteropHelper(window).Handle;
        var activated = false;
        if (handle != IntPtr.Zero)
        {
            ShowWindowAsync(handle, RestoreWindowCommand);
            activated = SetForegroundWindow(handle);
        }

        activated = window.Activate() || activated;
        if (!activated)
        {
            // Windows can refuse foreground activation across processes. A brief
            // topmost toggle is the fallback and is immediately reverted.
            window.Topmost = true;
            window.Topmost = false;
            window.Activate();
        }
        window.Focus();
    }

    private static string[] FindBibleCandidates()
    {
        var directory = FindBibleDirectory();
        return Directory.GetFiles(directory)
            .Where(BibleImportService.IsCandidate)
            .Where(path => !Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileNameWithoutExtension(path).EndsWith("_vpl", StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => Path.GetFileName(path), StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

    }

    private static string FindBibleDirectory()
    {
        // `dotnet run` executes from the project's bin directory; the source root
        // is where developers place the Bible. Published programs use their own directory.
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (directory.Name.Equals("bin", StringComparison.OrdinalIgnoreCase) && directory.Parent is { } project &&
                File.Exists(Path.Combine(project.FullName, "ScriptureCompare.App.csproj")) &&
                project.Parent?.Parent is { } root)
            {
                return root.FullName;
            }
        }
        return AppContext.BaseDirectory;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr windowHandle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(IntPtr windowHandle, int command);
}
