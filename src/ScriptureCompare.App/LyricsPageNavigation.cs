using System;
using System.Collections.Generic;
using System.Linq;

namespace ScriptureCompare.App;

internal static class LyricsPageNavigation
{
    // Keep the first source line of the old page in view when font changes
    // repaginate the same selection. A long line can span multiple pages; in
    // that case keep the nearest page with that source line.
    public static int FindAnchor(IReadOnlyList<SelectedLyricsLayoutPage> before,
        IReadOnlyList<SelectedLyricsLayoutPage> after, int oldIndex)
    {
        if (before.Count == 0 || after.Count == 0) return 0;
        oldIndex = Math.Clamp(oldIndex, 0, before.Count - 1);
        var indices = before[oldIndex].SourceIndices;
        if (indices.Count == 0) return Math.Min(oldIndex, after.Count - 1);
        var anchor = indices[0];
        return Enumerable.Range(0, after.Count)
            .Where(index => after[index].SourceIndices.Contains(anchor))
            .OrderBy(index => Math.Abs(index - oldIndex))
            .DefaultIfEmpty(Math.Min(oldIndex, after.Count - 1))
            .First();
    }
}
