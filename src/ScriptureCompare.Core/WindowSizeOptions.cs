namespace ScriptureCompare.Core;

/// <summary>Initial window sizes in device-independent pixels.</summary>
public static class WindowSizeOptions
{
    private static readonly (double Width, double Height)[] Presets =
    [
        (800, 500),
        (1000, 650),
        (1200, 760),
        (1440, 900)
    ];

    /// <summary>Select a preset within the available desktop, leaving a small margin.</summary>
    public static (double Width, double Height) ChooseInitial(double workWidth, double workHeight)
    {
        if (!double.IsFinite(workWidth) || !double.IsFinite(workHeight) || workWidth <= 0 || workHeight <= 0)
            return (1200, 760);

        var maxWidth = workWidth * 0.95;
        var maxHeight = workHeight * 0.95;
        for (var i = Presets.Length - 1; i >= 0; i--)
        {
            var preset = Presets[i];
            if (preset.Width <= maxWidth && preset.Height <= maxHeight)
                return preset;
        }

        // Even the smallest preset will not fit: keep its proportions while
        // reducing it to the available working area.
        var smallest = Presets[0];
        var scale = Math.Min(maxWidth / smallest.Width, maxHeight / smallest.Height);
        return (smallest.Width * scale, smallest.Height * scale);
    }
}
