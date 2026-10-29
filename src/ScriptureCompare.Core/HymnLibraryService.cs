using System.Text.Json;

namespace ScriptureCompare.Core;

public sealed record HymnLibraryEntry(
    Guid Id,
    string Title,
    string StoredFileName,
    string MimeType,
    DateTimeOffset UpdatedAt);

public sealed record HymnBatchImportResult(
    int CandidateCount,
    int ImportedCount,
    int SkippedDuplicateCount,
    IReadOnlyList<string> FailedFiles);

/// <summary>
/// Persistent, user-visible hymn image library. Cropped images are stored once
/// under Documents\圣经投影\歌篇库 and meeting pages receive independent copies.
/// </summary>
public sealed class HymnLibraryService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public HymnLibraryService(string? rootDirectory = null)
    {
        RootDirectory = rootDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "圣经投影",
            "歌篇库");
        ImagesDirectory = Path.Combine(RootDirectory, "images");
    }

    public string RootDirectory { get; }

    public string ImagesDirectory { get; }

    private string IndexPath => Path.Combine(RootDirectory, "library.json");

    public IReadOnlyList<HymnLibraryEntry> LoadEntries()
    {
        EnsureDirectories();
        if (!File.Exists(IndexPath)) return [];
        try
        {
            var entries = JsonSerializer.Deserialize<List<HymnLibraryEntry>>(File.ReadAllText(IndexPath), JsonOptions) ?? [];
            return entries
                .Where(entry => entry.Id != Guid.Empty && !string.IsNullOrWhiteSpace(entry.Title) &&
                                string.Equals(Path.GetFileName(entry.StoredFileName), entry.StoredFileName, StringComparison.Ordinal) &&
                                File.Exists(Path.Combine(ImagesDirectory, entry.StoredFileName)))
                .OrderBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToArray();
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("歌篇库索引已损坏，请保留文件并联系维护人员。", exception);
        }
    }

    public HymnLibraryEntry AddOrUpdate(ProjectionPage page, Guid? existingId = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (page.ContentType != PageContentType.HymnImage || page.ImageData.Length == 0)
            throw new InvalidDataException("只有已裁剪的歌篇图片可以存入歌篇库。");
        if (page.ImageData.Length > HymnImageFileService.MaximumFileBytes ||
            page.ImageMimeType is not ("image/png" or "image/jpeg"))
            throw new InvalidDataException("歌篇图片格式无效或超过20MB。");
        var title = page.Title.Trim();
        if (title.Length is < 1 or > 160) throw new InvalidDataException("歌篇名称为空或过长。");
        EnsureDirectories();
        var entries = LoadEntries().ToList();
        var id = existingId ?? Guid.NewGuid();
        var old = entries.FirstOrDefault(entry => entry.Id == id);
        var extension = page.ImageMimeType == "image/png" ? ".png" : ".jpg";
        var storedFileName = id.ToString("N") + extension;
        var target = Path.Combine(ImagesDirectory, storedFileName);
        var temporary = target + ".tmp";
        File.WriteAllBytes(temporary, page.ImageData);
        File.Move(temporary, target, true);
        if (old is not null && !string.Equals(old.StoredFileName, storedFileName, StringComparison.OrdinalIgnoreCase))
        {
            var oldPath = Path.Combine(ImagesDirectory, old.StoredFileName);
            if (File.Exists(oldPath)) File.Delete(oldPath);
        }
        entries.RemoveAll(entry => entry.Id == id);
        var saved = new HymnLibraryEntry(id, title, storedFileName, page.ImageMimeType, DateTimeOffset.Now);
        entries.Add(saved);
        SaveIndex(entries);
        return saved;
    }

    public ProjectionPage LoadPage(Guid id)
    {
        var entry = LoadEntries().FirstOrDefault(item => item.Id == id)
            ?? throw new FileNotFoundException("歌篇库中找不到所选歌篇。");
        var data = File.ReadAllBytes(Path.Combine(ImagesDirectory, entry.StoredFileName));
        return new ProjectionPage
        {
            ContentType = PageContentType.HymnImage,
            Title = entry.Title,
            ImageFileName = entry.StoredFileName,
            ImageMimeType = entry.MimeType,
            ImageData = data,
            ImageViewMode = ImageViewMode.FitHeight,
            ImageZoom = 1d
        };
    }

    public void Delete(Guid id)
    {
        var entries = LoadEntries().ToList();
        var entry = entries.FirstOrDefault(item => item.Id == id);
        if (entry is null) return;
        entries.Remove(entry);
        SaveIndex(entries);
        var path = Path.Combine(ImagesDirectory, entry.StoredFileName);
        if (File.Exists(path)) File.Delete(path);
    }

    public IReadOnlyList<HymnLibraryEntry> Search(string? query)
    {
        var entries = LoadEntries();
        var normalized = Normalize(query);
        if (normalized.Length == 0) return entries;
        return entries.Where(entry =>
                Normalize(entry.Title).Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
                Normalize(entry.Title).StartsWith(normalized, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    public HymnBatchImportResult ImportPreparedFolder(string directory, bool includeSubdirectories = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException("找不到所选歌篇文件夹。");
        EnsureDirectories();
        var sourceRoot = Path.GetFullPath(directory);
        var libraryRoot = Path.GetFullPath(RootDirectory);
        if (IsPathWithin(sourceRoot, libraryRoot))
            throw new InvalidDataException("请选择原来保存歌篇的文件夹，不要选择软件内部的歌篇库文件夹。");

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = includeSubdirectories,
            IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive
        };
        var paths = Directory.EnumerateFiles(directory, "*", options)
            .Where(path => !IsPathWithin(Path.GetFullPath(path), libraryRoot))
            .Where(path => Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase) ||
                           Path.GetExtension(path).Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                           Path.GetExtension(path).Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => path, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        var entries = LoadEntries().ToList();
        var knownTitles = entries.Select(entry => Normalize(entry.Title)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var importedFiles = new List<string>();
        var failures = new List<string>();
        var skipped = 0;
        var imageFiles = new HymnImageFileService();
        try
        {
            foreach (var path in paths)
            {
                string? target = null;
                string? temporary = null;
                try
                {
                    var page = imageFiles.Import(path);
                    var normalizedTitle = Normalize(page.Title);
                    if (normalizedTitle.Length == 0 || page.Title.Length > 160)
                        throw new InvalidDataException("文件名不能作为有效歌篇名称。");
                    if (knownTitles.Contains(normalizedTitle))
                    {
                        skipped++;
                        continue;
                    }

                    var id = Guid.NewGuid();
                    var extension = page.ImageMimeType == "image/png" ? ".png" : ".jpg";
                    var storedFileName = id.ToString("N") + extension;
                    target = Path.Combine(ImagesDirectory, storedFileName);
                    temporary = target + ".tmp";
                    File.WriteAllBytes(temporary, page.ImageData);
                    File.Move(temporary, target, true);
                    importedFiles.Add(target);
                    knownTitles.Add(normalizedTitle);
                    entries.Add(new HymnLibraryEntry(id, page.Title, storedFileName, page.ImageMimeType, DateTimeOffset.Now));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    if (temporary is not null && File.Exists(temporary)) File.Delete(temporary);
                    if (target is not null && File.Exists(target)) File.Delete(target);
                    failures.Add($"{Path.GetFileName(path)}：{exception.Message}");
                }
            }

            if (importedFiles.Count > 0) SaveIndex(entries);
        }
        catch
        {
            foreach (var path in importedFiles)
            {
                if (File.Exists(path)) File.Delete(path);
            }
            throw;
        }

        return new HymnBatchImportResult(paths.Length, importedFiles.Count, skipped, failures);
    }

    private void EnsureDirectories()
    {
        Directory.CreateDirectory(RootDirectory);
        Directory.CreateDirectory(ImagesDirectory);
    }

    private void SaveIndex(IEnumerable<HymnLibraryEntry> entries)
    {
        EnsureDirectories();
        var temporary = IndexPath + ".tmp";
        var ordered = entries.OrderBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
        File.WriteAllText(temporary, JsonSerializer.Serialize(ordered, JsonOptions));
        File.Move(temporary, IndexPath, true);
    }

    private static string Normalize(string? value) => new(
        (value ?? string.Empty).Where(character => !char.IsWhiteSpace(character) && !char.IsPunctuation(character)).ToArray());

    private static bool IsPathWithin(string candidate, string parent)
    {
        var normalizedCandidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate));
        var normalizedParent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        return normalizedCandidate.Equals(normalizedParent, StringComparison.OrdinalIgnoreCase) ||
               normalizedCandidate.StartsWith(normalizedParent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
