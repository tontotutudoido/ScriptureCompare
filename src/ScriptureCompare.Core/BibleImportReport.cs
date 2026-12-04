using System.Text.Json.Serialization;

namespace ScriptureCompare.Core;

public enum BibleImportSeverity { Info, Warning, Error }

public sealed record BibleImportIssue(BibleImportSeverity Severity, string Code, string Message, string? Reference = null);

public sealed class BibleImportReport
{
    [JsonInclude] public string SourcePath { get; internal set; } = string.Empty;
    [JsonInclude] public string Fingerprint { get; internal set; } = string.Empty;
    [JsonInclude] public string Format { get; internal set; } = string.Empty;
    [JsonInclude] public int BookCount { get; internal set; }
    [JsonInclude] public int ChapterCount { get; internal set; }
    [JsonInclude] public int VerseCount { get; internal set; }
    [JsonInclude] public int BridgeCount { get; internal set; }
    [JsonInclude] public IReadOnlyList<BibleImportIssue> Issues { get; internal set; } = [];
    public bool HasErrors => Issues.Any(i => i.Severity == BibleImportSeverity.Error);
    public int WarningCount => Issues.Count(i => i.Severity == BibleImportSeverity.Warning);

    public BibleImportReportPresentation CreatePresentation() => BibleImportReportPresentation.Create(this);
    public BibleImportReportPresentation CreatePresentation(bool canUse) => BibleImportReportPresentation.Create(this, canUse);

    public string ToText() => CreatePresentation().ToText();
    public string ToText(bool canUse) => CreatePresentation(canUse).ToText();
}

public sealed record BibleImportResult(IBible? Bible, BibleImportReport Report)
{
    public bool CanUse => Bible is not null && !Report.HasErrors;
}
