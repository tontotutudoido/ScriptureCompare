namespace ScriptureCompare.Core;

/// <summary>Selection uses zero-based source line indices, including blank lines.</summary>
public static class LyricsSelection
{
    public static IReadOnlyList<int> Toggle(
        IReadOnlyList<string> lines, IEnumerable<int> selected, int index, bool includeBlank)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(selected);
        if (index < 0 || index >= lines.Count) throw new ArgumentOutOfRangeException(nameof(index));
        var result = Normalize(lines, selected, includeBlank).ToHashSet();
        if (CanSelect(lines[index], includeBlank) && !result.Remove(index)) result.Add(index);
        return result.OrderBy(i => i).ToArray();
    }

    public static IReadOnlyList<int> SelectAll(IReadOnlyList<string> lines, bool includeBlank)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return Enumerable.Range(0, lines.Count).Where(i => CanSelect(lines[i], includeBlank)).ToArray();
    }

    public static IReadOnlyList<int> Move(
        IReadOnlyList<string> lines, IEnumerable<int> selected, bool forward, bool includeBlank,
        int pageSize = 0)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(selected);
        var current = Normalize(lines, selected, includeBlank);
        if (current.Length == 0) return current;
        var candidates = SelectAll(lines, includeBlank);
        var next = (forward
                ? candidates.Where(index => index > current[^1])
                : candidates.Reverse().Where(index => index < current[0]))
            .Take(pageSize > 0 ? Math.Min(pageSize, candidates.Count) : current.Length)
            .OrderBy(index => index).ToArray();
        // At either end, retain the current page rather than unexpectedly blanking it.
        return next.Length == 0 ? current : next;
    }

    private static int[] Normalize(IReadOnlyList<string> lines, IEnumerable<int> selected, bool includeBlank) =>
        selected.Where(index => index >= 0 && index < lines.Count && CanSelect(lines[index], includeBlank))
            .Distinct().OrderBy(index => index).ToArray();

    private static bool CanSelect(string line, bool includeBlank) => includeBlank || !string.IsNullOrWhiteSpace(line);
}
