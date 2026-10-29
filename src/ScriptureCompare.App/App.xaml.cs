using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

public partial class App : Application
{
    private const int RestoreWindowCommand = 9;
    private SingleInstanceCoordinator? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new SingleInstanceCoordinator();
        if (!_singleInstance.IsPrimaryInstance)
        {
            var notified = _singleInstance.NotifyPrimaryAsync(e.Args).GetAwaiter().GetResult();
            if (!notified)
            {
                MessageBox.Show(
                    "圣经投影已经在运行，但原窗口暂时没有响应。请稍候再试。",
                    "圣经投影",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }

            Shutdown();
            return;
        }

        try
        {
            var store = new LocalDataStore();
            var settings = store.LoadSettings();
            var biblePath = FindBiblePath(settings);
            var bible = SpbBible.Load(biblePath);
            settings.BiblePath = biblePath;
            store.SaveSettings(settings);

            var window = new MainWindow(bible, store, settings);
            MainWindow = window;
            window.Show();
            _singleInstance.StartListening(request =>
                _ = Dispatcher.InvokeAsync(() => ActivatePrimaryWindow(window, request)));
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                $"程序无法读取圣经文件。\n\n{exception.Message}\n\n" +
                "请确认 CHI_US_corrected.spb 位于程序旁边或 data 文件夹中。",
                "圣经投影",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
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

    private static string FindBiblePath(DisplaySettings settings)
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "CHI_US_corrected.spb"),
            Path.Combine(AppContext.BaseDirectory, "data", "CHI_US_corrected.spb"),
            settings.BiblePath
        };

        return candidates.FirstOrDefault(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path))
            ?? Path.Combine(AppContext.BaseDirectory, "CHI_US_corrected.spb");
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr windowHandle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(IntPtr windowHandle, int command);
}
