using System.Runtime.CompilerServices;
using ScriptureCompare.Core;

static class UiLanguageSettingsTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("界面语言兼容旧设置并与窗口设置独立保存", KeepsLegacySettingsAndPersistsLanguage);
    }

    private static void KeepsLegacySettingsAndPersistsLanguage()
    {
        var directory = Path.Combine(TestDirectory(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "settings.json");
        File.WriteAllText(path, "{\"TextColor\":\"#FFD600\",\"UiScale\":\"large\",\"BiblePath\":\"original-source.zip\",\"MainWindowPlacement\":{\"Width\":960,\"Height\":640}}");
        var store = new LocalDataStore(directory);
        var settings = store.LoadSettings();
        Require(settings.UiLanguage is null, "旧设置不应凭空写入语言选择");
        foreach (var language in new[] { "ar", "zh", "en", "fr", "ru", "es", "ja", "ko" })
        {
            settings.UiLanguage = language;
            store.SaveSettings(settings);
            var reloaded = store.LoadSettings();
            Require(reloaded.UiLanguage == language && reloaded.TextColor == "#FFD600" &&
                reloaded.UiScale == "large" && reloaded.BiblePath == "original-source.zip" &&
                reloaded.MainWindowPlacement?.Width == 960 && reloaded.MainWindowPlacement.Height == 640,
                "语言保存修改了其他本机设置");
        }
    }

    private static string TestDirectory([CallerFilePath] string source = "") =>
        Path.Combine(Path.GetDirectoryName(source)!, "obj", "ui-language-settings");
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
