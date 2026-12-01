namespace ScriptureCompare.Core;

/// <summary>Size choices are relative to the existing control layout in WPF units.</summary>
public static class UiScaleOptions
{
    public const string Small = "Small";
    public const string Medium = "Medium";
    public const string Large = "Large";
    public const string ExtraLarge = "ExtraLarge";

    public static string? Normalize(string? value) => value switch
    {
        Small or Medium or Large or ExtraLarge => value,
        _ => null
    };

    public static double GetScale(string? value) => Normalize(value) switch
    {
        Small => 0.80,
        Large => 1.10,
        ExtraLarge => 1.25,
        _ => 0.95
    };

    // The 1120x700 content plus its 36-unit margins is about 1098x699 at
    // medium scale. Reserve room for the toolbar, window chrome and rounding.
    // Compare both dimensions, not just area; scrolling remains available.
    public static string Recommend(double workWidth, double workHeight)
    {
        if (!double.IsFinite(workWidth) || !double.IsFinite(workHeight) || workWidth <= 0 || workHeight <= 0)
            return Medium;

        return workWidth >= 1120 && workHeight >= 800 ? Medium : Small;
    }
}
