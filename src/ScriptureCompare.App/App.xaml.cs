using System;
using System.IO;
using System.Linq;
using System.Windows;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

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
}
