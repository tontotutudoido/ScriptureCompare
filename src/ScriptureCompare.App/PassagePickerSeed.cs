using System;
using System.Collections.Generic;
using System.IO;
using ScriptureCompare.Core;

namespace ScriptureCompare.App;

internal static class PassagePickerSeed
{
    public static PassageBlock? ForBible(IBible bible, PassageBlock? existing)
    {
        if (existing is null) return null;
        try
        {
            // Re-selection uses the active translation, not the old text snapshot.
            bible.Select(existing.BookId, existing.Chapter, existing.StartVerse, existing.EndVerse);
            return existing;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }
}
