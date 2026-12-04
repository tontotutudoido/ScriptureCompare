using System.Security.Cryptography;
using System.Text.Json;

namespace ScriptureCompare.Core;

public sealed record BibleLibraryEntry(
    Guid Id, string Name, string SourceFileName, string Format, string Fingerprint,
    DateTimeOffset ImportedAt, int WarningCount)
{
    public string ReportFileName { get; init; } = "report.json";
    public Guid? StorageId { get; init; }
}

/// <summary>The catalog removal has committed. False means some stored files were safely retained.</summary>
public sealed record BibleLibraryDeleteResult(BibleLibraryEntry DeletedEntry, bool WasActive, bool StoredFilesDeleted);

/// <summary>A reviewed, staged copy. Only CommitImport adds it to the user's library.</summary>
public sealed class PreparedBibleImport : IDisposable
{
    internal PreparedBibleImport(BibleLibrary owner, string directory, string sourceFileName,
        BibleImportResult result, BibleLibraryEntry? existingEntry)
    {
        Owner = owner;
        Directory = directory;
        SourceFileName = sourceFileName;
        Result = result;
        ExistingEntry = existingEntry;
    }

    public BibleImportResult Result { get; }
    public BibleLibraryEntry? ExistingEntry { get; }
    internal BibleLibrary Owner { get; }
    internal string Directory { get; }
    internal string SourceFileName { get; }
    internal bool IsDisposed { get; private set; }
    internal bool IsCommitted { get; set; }

    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        Owner.CleanStage(this);
    }
}

/// <summary>
/// Owns imported source copies and the original review reports, independently of
/// application settings and meeting files. Catalog writes are atomic and never
/// recover a corrupt catalog by replacing it with an empty one.
/// </summary>
public sealed class BibleLibrary
{
    private const int SchemaVersion = 1;
    private const int MaxEntries = 256;
    private const long MaxSourceBytes = 256L * 1024 * 1024;
    private const long MaxLibraryBytes = 2L * 1024 * 1024 * 1024;
    private const long MaxJsonBytes = 16L * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public BibleLibrary(string localDataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localDataRoot);
        RootDirectory = Path.Combine(Path.GetFullPath(localDataRoot), "bible-library");
    }

    public string RootDirectory { get; }
    private string CatalogPath => Path.Combine(RootDirectory, "catalog.json");
    private string EntriesDirectory => Path.Combine(RootDirectory, "entries");
    private string StagingDirectory => Path.Combine(RootDirectory, ".staging");

    public IReadOnlyList<BibleLibraryEntry> GetEntries() => ReadCatalog().Entries.ToArray();

    public bool HasSavedCatalog
    {
        get
        {
            _ = ReadCatalog();
            return File.Exists(CatalogPath);
        }
    }

    public BibleLibraryEntry? GetActiveEntry()
    {
        var catalog = ReadCatalog();
        return catalog.ActiveId is { } active ? catalog.Entries.Single(e => e.Id == active) : null;
    }

    public BibleImportReport GetReport(Guid entryId)
    {
        var entry = FindEntry(ReadCatalog(), entryId);
        var report = ReadReport(entry);
        // The persisted report stores only the original filename. Callers need
        // the full managed path to prevent exporting a report over its source.
        report.SourcePath = SourcePath(entry);
        return report;
    }

    public PreparedBibleImport PrepareImport(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        // Reject a damaged catalog before creating any staged data.
        var catalog = ReadCatalog();
        var sourceFileName = SafeFileName(path);
        if (!BibleImportService.IsCandidate(sourceFileName))
            throw new InvalidDataException("请选择支持的圣经 ZIP、XML、USX、OSIS、USFM 或 VPL 文件。");
        EnsureDirectory(RootDirectory);
        EnsureDirectory(StagingDirectory);
        var stage = Path.Combine(StagingDirectory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        var target = Path.Combine(stage, sourceFileName);
        try
        {
            // A bounded copy also prevents a file growing during import from
            // filling the disk. The parser sees only this immutable copy.
            using (var source = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (source.Length > MaxSourceBytes) throw new InvalidDataException("译本文件超过 256 MB 大小限制。");
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = source.Read(buffer)) > 0)
                {
                    total += read;
                    if (total > MaxSourceBytes) throw new InvalidDataException("译本文件超过 256 MB 大小限制。");
                    destination.Write(buffer, 0, read);
                }
                destination.Flush(true);
            }
            var result = BibleImportService.Load(target);
            var hash = ContentHash(result.Report.Fingerprint);
            var existing = hash.Length == 0 ? null : catalog.Entries.FirstOrDefault(e => e.Fingerprint == hash);
            return new PreparedBibleImport(this, stage, sourceFileName, result, existing);
        }
        catch
        {
            CleanOwnedDirectory(stage, sourceFileName);
            throw;
        }
    }

    public BibleLibraryEntry CommitImport(PreparedBibleImport prepared, bool makeActive = true)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        if (!ReferenceEquals(prepared.Owner, this)) throw new InvalidOperationException("此导入不属于当前译本库。");
        ObjectDisposedException.ThrowIf(prepared.IsDisposed, prepared);
        if (prepared.IsCommitted) throw new InvalidOperationException("此译本已经完成导入。");
        if (!prepared.Result.CanUse) throw new InvalidOperationException("译本有无法安全读取的问题，不能加入列表。");
        using var mutation = LockForMutation();
        var catalog = ReadCatalog();
        var source = Path.Combine(prepared.Directory, prepared.SourceFileName);
        var hash = HashFile(source);
        if (hash != ContentHash(prepared.Result.Report.Fingerprint))
            throw new InvalidDataException("待导入文件在检查后发生变化，请重新导入。");
        var existing = catalog.Entries.FirstOrDefault(e => e.Fingerprint == hash);
        if (existing is not null)
        {
            var needsRepair = false;
            try
            {
                needsRepair = ReadReport(existing).Fingerprint != prepared.Result.Report.Fingerprint ||
                    HashFile(SourcePath(existing)) != hash;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                needsRepair = true;
            }
            if (needsRepair)
            {
                // Use a new directory even for a repair. Only the catalog
                // pointer changes atomically; the old source and report survive
                // a failed write and a user can inspect them afterwards.
                EnsureCapacity(source);
                var updated = existing with
                {
                    SourceFileName = prepared.SourceFileName,
                    Format = prepared.Result.Report.Format,
                    WarningCount = prepared.Result.Report.WarningCount,
                    ReportFileName = "report.json",
                    StorageId = Guid.NewGuid()
                };
                WriteStagedReport(prepared);
                EnsureDirectory(EntriesDirectory);
                var replacementDirectory = EntryDirectory(updated);
                Directory.Move(prepared.Directory, replacementDirectory);
                try
                {
                    WriteCatalog(catalog with
                    {
                        ActiveId = makeActive ? updated.Id : catalog.ActiveId,
                        Entries = catalog.Entries.Select(e => e.Id == updated.Id ? updated : e).ToList()
                    });
                }
                catch { CleanOwnedDirectory(replacementDirectory, updated.SourceFileName); throw; }
                existing = updated;
            }
            else if (makeActive && catalog.ActiveId != existing.Id)
                WriteCatalog(catalog with { ActiveId = existing.Id });
            prepared.IsCommitted = true;
            prepared.Result.Report.SourcePath = SourcePath(existing);
            prepared.Dispose();
            return existing;
        }
        if (catalog.Entries.Count >= MaxEntries)
            throw new InvalidDataException($"译本库目前最多支持 {MaxEntries} 个译本。");
        EnsureCapacity(source);

        var name = prepared.Result.Bible!.Title;
        if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(prepared.SourceFileName);
        var added = new BibleLibraryEntry(Guid.NewGuid(), name, prepared.SourceFileName,
            prepared.Result.Report.Format, hash, DateTimeOffset.UtcNow, prepared.Result.Report.WarningCount);
        WriteStagedReport(prepared);
        EnsureDirectory(EntriesDirectory);
        var entryDirectory = EntryDirectory(added);
        Directory.Move(prepared.Directory, entryDirectory);
        try
        {
            WriteCatalog(catalog with
            {
                ActiveId = makeActive ? added.Id : catalog.ActiveId,
                Entries = [.. catalog.Entries, added]
            });
        }
        catch
        {
            CleanOwnedDirectory(entryDirectory, added.SourceFileName);
            throw;
        }
        prepared.IsCommitted = true;
        prepared.Result.Report.SourcePath = SourcePath(added);
        prepared.Dispose();
        return added;
    }

    public BibleImportResult Load(Guid entryId)
    {
        var entry = FindEntry(ReadCatalog(), entryId);
        var storedReport = ReadReport(entry);
        storedReport.SourcePath = SourcePath(entry);
        if (!storedReport.Fingerprint.StartsWith(BibleImportService.ReaderVersion + ":", StringComparison.Ordinal))
        {
            storedReport.Issues = [.. storedReport.Issues, new BibleImportIssue(BibleImportSeverity.Error,
                "LIBRARY_READER_CHANGED", "经文读取程序已更新，请重新导入此译本并查看新的检查报告后使用。")];
            return new BibleImportResult(null, storedReport);
        }
        try
        {
            var path = SourcePath(entry);
            // Keep a lock through both hashing and parsing. A changed managed
            // source must never silently replace its approved report.
            using var source = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (source.Length > MaxSourceBytes || Convert.ToHexString(SHA256.HashData(source)) != entry.Fingerprint)
                throw new InvalidDataException("保存的译本文件已改变，请从原下载文件重新导入。");
            var result = BibleImportService.Load(path);
            if (!result.CanUse)
            {
                return result;
            }
            return new BibleImportResult(new NamedBible(result.Bible!, entry.Name), storedReport);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            storedReport.Issues = [.. storedReport.Issues,
                new BibleImportIssue(BibleImportSeverity.Error, "LIBRARY_SOURCE_UNAVAILABLE", exception.Message)];
            return new BibleImportResult(null, storedReport);
        }
    }

    public void SetActive(Guid entryId)
    {
        using var mutation = LockForMutation();
        var catalog = ReadCatalog();
        _ = FindEntry(catalog, entryId);
        if (catalog.ActiveId != entryId) WriteCatalog(catalog with { ActiveId = entryId });
    }

    public BibleLibraryEntry Rename(Guid entryId, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029'))
            throw new InvalidDataException("译本名称不能包含换行或控制字符。");
        var trimmed = name.Trim();
        if (trimmed.Length is < 1 or > 100)
            throw new InvalidDataException("请输入 1–100 个字符的译本名称。");
        using var mutation = LockForMutation();
        var catalog = ReadCatalog();
        var entry = FindEntry(catalog, entryId);
        if (entry.Name == trimmed) return entry;
        var updated = entry with { Name = trimmed };
        WriteCatalog(catalog with
        {
            Entries = catalog.Entries.Select(e => e.Id == entryId ? updated : e).ToList()
        });
        return updated;
    }

    public BibleLibraryDeleteResult Delete(Guid entryId)
    {
        using var mutation = LockForMutation();
        var catalog = ReadCatalog();
        var entry = FindEntry(catalog, entryId);
        var wasActive = catalog.ActiveId == entryId;
        WriteCatalog(catalog with
        {
            ActiveId = wasActive ? null : catalog.ActiveId,
            Entries = catalog.Entries.Where(candidate => candidate.Id != entryId).ToList()
        });

        // Commit the catalog before touching any source or report. A failed
        // catalog write leaves all stored files and the active choice intact;
        // inaccessible copies or links only make cleanup incomplete.
        var removed = false;
        try
        {
            var storage = PlanDeletion(entry, catalog);
            removed = true;
            foreach (var directory in storage)
                removed &= DeleteStoredFiles(directory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            removed = false;
        }
        return new BibleLibraryDeleteResult(entry, wasActive, removed);
    }

    private List<DeletionStorage> PlanDeletion(BibleLibraryEntry entry, Catalog catalog)
    {
        var current = EntryDirectory(entry);
        ThrowIfReparsePoint(current);
        var plan = new List<DeletionStorage> { PlanStorage(current, entry.SourceFileName, entry.ReportFileName, entry) };
        if (!Directory.Exists(EntriesDirectory)) return plan;
        // A retained entry also owns its original slot after a repair.
        var retained = catalog.Entries.Where(candidate => candidate.Id != entry.Id)
            .SelectMany(candidate => new[] { candidate.Id, candidate.StorageId ?? candidate.Id })
            .Select(id => id.ToString("N")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateDirectories(EntriesDirectory))
        {
            var name = Path.GetFileName(path);
            if (Path.GetFullPath(path).Equals(current, StringComparison.OrdinalIgnoreCase) || retained.Contains(name) ||
                !Guid.TryParseExact(name, "N", out _)) continue;
            var originalSlot = name.Equals(entry.Id.ToString("N"), StringComparison.OrdinalIgnoreCase);
            if (originalSlot) ThrowIfReparsePoint(path);
            else if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
            // Repairs retain old generations. A matching persisted report is
            // evidence for those unreferenced GUID directories; arbitrary other
            // folders are not deletion candidates.
            var oldReport = TryReadOwnedReport(Path.Combine(path, "report.json"), entry);
            if (!originalSlot && oldReport is null) continue;
            var sourceName = oldReport?.SourcePath ?? entry.SourceFileName;
            plan.Add(PlanStorage(path, sourceName, "report.json", entry));
        }
        return plan;
    }

    private DeletionStorage PlanStorage(string directory, string sourceFileName, string reportFileName, BibleLibraryEntry entry)
    {
        CheckDirectory(directory);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { sourceFileName, reportFileName, "report.json" };
        if (Directory.Exists(directory))
        {
            foreach (var path in Directory.EnumerateFiles(directory))
            {
                var name = Path.GetFileName(path);
                if (names.Contains(name)) ThrowIfReparsePoint(path);
                else if (IsReportFileName(name) && TryReadOwnedReport(path, entry) is not null) names.Add(name);
            }
        }
        return new DeletionStorage(Path.GetFullPath(directory), names.ToArray());
    }

    private static BibleImportReport? TryReadOwnedReport(string path, BibleLibraryEntry entry)
    {
        try
        {
            var report = ReadJson<BibleImportReport>(path);
            return ContentHash(report.Fingerprint) == entry.Fingerprint && report.Format == entry.Format &&
                   IsSafeFileName(report.SourcePath) && BibleImportService.IsCandidate(report.SourcePath)
                ? report : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private bool DeleteStoredFiles(DeletionStorage storage)
    {
        var directory = Path.GetFullPath(storage.Directory);
        if (!string.Equals(Path.GetDirectoryName(directory), EntriesDirectory, StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            CheckDirectory(RootDirectory);
            CheckDirectory(EntriesDirectory);
            ThrowIfReparsePoint(directory);
            if (!Directory.Exists(directory)) return !File.Exists(directory);
            var complete = true;
            foreach (var name in storage.FileNames)
            {
                try
                {
                    var file = Path.Combine(directory, name);
                    ThrowIfReparsePoint(file);
                    if (File.Exists(file)) File.Delete(file);
                    if (Directory.Exists(file)) complete = false;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    complete = false;
                }
            }
            // Nonrecursive removal deliberately preserves unrecognized files,
            // subdirectories and links, even inside this entry's own slot.
            try { Directory.Delete(directory, false); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { complete = false; }
            return complete && !Directory.Exists(directory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    private static void ThrowIfReparsePoint(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("译本库删除目标不能是链接。");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    private sealed record DeletionStorage(string Directory, string[] FileNames);

    internal void CleanStage(PreparedBibleImport prepared)
    {
        if (!ReferenceEquals(prepared.Owner, this)) return;
        CleanOwnedDirectory(prepared.Directory, prepared.SourceFileName);
    }

    private Catalog ReadCatalog()
    {
        CheckDirectory(RootDirectory);
        if (!File.Exists(CatalogPath))
        {
            if (Directory.Exists(CatalogPath)) throw new InvalidDataException("译本列表位置被文件夹占用，无法读取。");
            if (Directory.Exists(EntriesDirectory) && Directory.EnumerateFileSystemEntries(EntriesDirectory).Any())
                throw new InvalidDataException("译本列表文件缺失，已保留现有资料，请勿重新覆盖译本库。");
            return new Catalog(SchemaVersion, null, []);
        }
        try
        {
            var catalog = ReadJson<Catalog>(CatalogPath);
            if (catalog.Version != SchemaVersion || catalog.Entries is null || catalog.Entries.Count > MaxEntries ||
                catalog.Entries.Any(e => e is null || e.Id == Guid.Empty ||
                    string.IsNullOrWhiteSpace(e.Name) || !IsSafeFileName(e.SourceFileName) ||
                    !BibleImportService.IsCandidate(e.SourceFileName) || !IsHash(e.Fingerprint) ||
                    string.IsNullOrWhiteSpace(e.Format) || e.WarningCount < 0 || !IsReportFileName(e.ReportFileName) ||
                    e.StorageId == Guid.Empty) ||
                catalog.Entries.Select(e => e.Id).Distinct().Count() != catalog.Entries.Count ||
                catalog.Entries.Select(e => e.StorageId ?? e.Id).Distinct().Count() != catalog.Entries.Count ||
                catalog.Entries.Select(e => e.Fingerprint).Distinct().Count() != catalog.Entries.Count ||
                (catalog.ActiveId is { } id && !catalog.Entries.Any(e => e.Id == id)))
                throw new InvalidDataException("译本列表内容不完整或版本不受支持。");
            return catalog;
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or NotSupportedException)
        {
            throw new InvalidDataException("译本列表文件已损坏或不受支持，已保留原文件，不能继续改写。", exception);
        }
    }

    private BibleImportReport ReadReport(BibleLibraryEntry entry)
    {
        try
        {
            var report = ReadJson<BibleImportReport>(Path.Combine(EntryDirectory(entry), entry.ReportFileName));
            if (report.SourcePath != entry.SourceFileName || ContentHash(report.Fingerprint) != entry.Fingerprint ||
                report.Format != entry.Format || report.BookCount <= 0 || report.BookCount > 512 ||
                report.ChapterCount <= 0 || report.VerseCount <= 0 || report.BridgeCount < 0 ||
                report.Issues is null || report.Issues.Any(i => i is null || !Enum.IsDefined(i.Severity) ||
                    string.IsNullOrWhiteSpace(i.Code) || string.IsNullOrWhiteSpace(i.Message)) ||
                report.HasErrors || report.WarningCount != entry.WarningCount)
                throw new InvalidDataException("保存的检查报告与译本列表不一致。");
            return report;
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            throw new InvalidDataException("此译本保存的检查报告已损坏，已保留原文件。", exception);
        }
    }

    private FileStream LockForMutation()
    {
        EnsureDirectory(RootDirectory);
        return new FileStream(Path.Combine(RootDirectory, ".library.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
    }

    private void WriteCatalog(Catalog catalog)
    {
        if (File.Exists(CatalogPath) && (File.GetAttributes(CatalogPath) & FileAttributes.ReadOnly) != 0)
            throw new UnauthorizedAccessException("译本列表文件为只读，未更改已导入译本或当前选择。");
        var temporary = Path.Combine(RootDirectory, "catalog-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            WriteNewJson(temporary, catalog);
            if (File.Exists(CatalogPath)) File.Replace(temporary, CatalogPath, null);
            else File.Move(temporary, CatalogPath);
        }
        finally { TryDeleteFile(temporary); }
    }

    private static T ReadJson<T>(string path)
    {
        CheckDirectory(Path.GetDirectoryName(path)!);
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("译本库文件不能是链接。");
        using var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (input.Length > MaxJsonBytes) throw new InvalidDataException("译本库记录文件过大。");
        return JsonSerializer.Deserialize<T>(input, JsonOptions) ?? throw new InvalidDataException("译本库记录为空。");
    }

    private static void WriteNewJson<T>(string path, T value)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions);
        if (bytes.LongLength > MaxJsonBytes) throw new InvalidDataException("译本检查记录过大，未保存。");
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        output.Write(bytes);
        output.Flush(true);
    }

    private string EntryDirectory(BibleLibraryEntry entry)
    {
        CheckDirectory(EntriesDirectory);
        var path = Path.Combine(EntriesDirectory, (entry.StorageId ?? entry.Id).ToString("N"));
        CheckDirectory(path);
        return path;
    }

    private string SourcePath(BibleLibraryEntry entry)
    {
        var path = Path.Combine(EntryDirectory(entry), entry.SourceFileName);
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("译本库文件不能是链接。");
        return path;
    }

    private static BibleLibraryEntry FindEntry(Catalog catalog, Guid entryId) =>
        catalog.Entries.FirstOrDefault(e => e.Id == entryId) ?? throw new KeyNotFoundException("此译本不在已导入列表中。");

    private static string HashFile(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaxSourceBytes) throw new InvalidDataException("译本文件超过大小限制。");
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string ContentHash(string? fingerprint)
    {
        var value = fingerprint?.Split(':').LastOrDefault() ?? string.Empty;
        return IsHash(value) ? value : string.Empty;
    }

    private static bool IsHash(string? value) => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');

    private static BibleImportReport CloneReport(BibleImportReport report) =>
        JsonSerializer.Deserialize<BibleImportReport>(JsonSerializer.SerializeToUtf8Bytes(report, JsonOptions), JsonOptions)!;

    private static void WriteStagedReport(PreparedBibleImport prepared)
    {
        var report = CloneReport(prepared.Result.Report);
        report.SourcePath = prepared.SourceFileName;
        WriteNewJson(Path.Combine(prepared.Directory, "report.json"), report);
    }

    private void EnsureCapacity(string source)
    {
        var totalBytes = new FileInfo(source).Length;
        // Count preserved older copies as well as catalog entries, so repeated
        // repairs cannot bypass the library's storage limit.
        if (Directory.Exists(EntriesDirectory))
        {
            CheckDirectory(EntriesDirectory);
            foreach (var directory in Directory.EnumerateDirectories(EntriesDirectory))
            {
                CheckDirectory(directory);
                foreach (var file in Directory.EnumerateFiles(directory))
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException("译本库文件不能是链接。");
                    totalBytes = checked(totalBytes + new FileInfo(file).Length);
                    if (totalBytes > MaxLibraryBytes) throw new InvalidDataException("译本库已达到 2 GB 大小限制。");
                }
            }
        }
        if (totalBytes > MaxLibraryBytes) throw new InvalidDataException("译本库已达到 2 GB 大小限制。");
    }

    private static bool IsReportFileName(string? name) => name == "report.json" ||
        (name is { Length: 44 } && name.StartsWith("report-", StringComparison.Ordinal) &&
         name.EndsWith(".json", StringComparison.Ordinal) && Guid.TryParseExact(name.Substring(7, 32), "N", out _));

    private static string SafeFileName(string path)
    {
        var name = Path.GetFileName(Path.GetFullPath(path));
        if (!IsSafeFileName(name)) throw new InvalidDataException("译本文件名无效或过长，请缩短文件名后重新导入。");
        return name;
    }

    private static bool IsSafeFileName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 160 &&
        name == Path.GetFileName(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
        !name.EndsWith(' ') && !name.EndsWith('.') && !name.Contains('/') && !name.Contains('\\') &&
        !name.Equals("report.json", StringComparison.OrdinalIgnoreCase);

    private static void EnsureDirectory(string path)
    {
        CheckDirectory(path);
        Directory.CreateDirectory(path);
    }

    private static void CheckDirectory(string path)
    {
        if (Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("译本库目录不能是链接。");
    }

    private void CleanOwnedDirectory(string directory, string sourceFileName)
    {
        // Never recursively delete a computed directory or follow a link.
        var fullPath = Path.GetFullPath(directory);
        var parent = Path.GetDirectoryName(fullPath);
        if (parent != StagingDirectory && parent != EntriesDirectory) return;
        try
        {
            CheckDirectory(fullPath);
            TryDeleteFile(Path.Combine(fullPath, sourceFileName));
            TryDeleteFile(Path.Combine(fullPath, "report.json"));
            if (Directory.Exists(fullPath)) Directory.Delete(fullPath, false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException) { }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private sealed record Catalog(int Version, Guid? ActiveId, List<BibleLibraryEntry> Entries);
}
