using System.Text.Json;

namespace ScriptureCompare.Core;

public sealed class DisplaySettings
{
    public string TextColor { get; set; } = "#FFFFFF";

    public string BackgroundColor { get; set; } = "#000000";

    public string? BiblePath { get; set; }

    public Guid? LastPlanId { get; set; }

    // Null means that the user has not yet chosen a size.
    public string? UiScale { get; set; }

    // Missing in older settings. The app then chooses a supported system UI language.
    public string? UiLanguage { get; set; }

    // Missing in older settings: show the newly introduced notice once, then
    // remember only an explicit acknowledgement by this local profile.
    public bool HasAcknowledgedDeclaration { get; set; }

    public WindowPlacementSettings? MainWindowPlacement { get; set; }
}

public sealed class WindowPlacementSettings
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
    public string? ScreenDeviceName { get; set; }
    public double DpiScaleX { get; set; }
    public double DpiScaleY { get; set; }
    public int WorkLeft { get; set; }
    public int WorkTop { get; set; }
    public int WorkWidth { get; set; }
    public int WorkHeight { get; set; }
}

public sealed class LocalDataStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public LocalDataStore(string? rootDirectory = null)
    {
        RootDirectory = rootDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ScriptureCompare");
    }

    public string RootDirectory { get; }

    public DisplaySettings LoadSettings() => Load(
        Path.Combine(RootDirectory, "settings.json"),
        () => new DisplaySettings());

    public IReadOnlyList<ComparisonPlan> LoadPlans() => Load(
        Path.Combine(RootDirectory, "plans.json"),
        () => new List<ComparisonPlan>());

    public void SaveSettings(DisplaySettings settings) => SaveAtomic(
        Path.Combine(RootDirectory, "settings.json"), settings);

    public void SavePlans(IEnumerable<ComparisonPlan> plans) => SaveAtomic(
        Path.Combine(RootDirectory, "plans.json"), plans.ToArray());

    private static T Load<T>(string path, Func<T> defaultFactory)
    {
        if (!File.Exists(path))
        {
            return defaultFactory();
        }

        var value = JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions);
        return value ?? defaultFactory();
    }

    private static void SaveAtomic<T>(string path, T value)
    {
        var directory = Path.GetDirectoryName(path)
            ?? throw new InvalidOperationException("无法确定设置文件目录。");
        Directory.CreateDirectory(directory);
        var temporaryPath = path + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(value, JsonOptions));
        File.Move(temporaryPath, path, true);
    }
}
