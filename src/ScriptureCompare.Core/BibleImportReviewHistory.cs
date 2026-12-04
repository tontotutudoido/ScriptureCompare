using System.Text.Json;

namespace ScriptureCompare.Core;

/// <summary>Records that a user has seen a report, never that a translation is certified.</summary>
public sealed class BibleImportReviewHistory(string rootDirectory)
{
    private string HistoryPath => Path.Combine(rootDirectory, "bible-import-reviews.json");

    public bool IsReviewed(BibleImportReport report)
    {
        if (report.Fingerprint.Length == 0 || report.HasErrors) return false;
        return Read().Contains(report.Fingerprint, StringComparer.Ordinal);
    }

    public void MarkReviewed(BibleImportReport report)
    {
        if (report.HasErrors || report.BookCount == 0 || report.Fingerprint.Length == 0) return;
        var fingerprints = Read().Where(f => f != report.Fingerprint).TakeLast(127).Append(report.Fingerprint).ToArray();
        Directory.CreateDirectory(rootDirectory);
        var temporary = HistoryPath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(fingerprints));
        File.Move(temporary, HistoryPath, true);
    }

    private string[] Read()
    {
        try
        {
            return File.Exists(HistoryPath) ? JsonSerializer.Deserialize<string[]>(File.ReadAllText(HistoryPath)) ?? [] : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }
}
