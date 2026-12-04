using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using ScriptureCompare.Core;

static class BibleLibraryDeleteTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("删除非当前译本只移除管理副本，原下载、其他译本库及其他资料保持原样", DeletesInactiveWithoutChangingOtherData);
        yield return ("删除当前译本清空活动ID，不自动切换，已读取经文及快照保持可用", ClearsActiveWithoutChoosingReplacement);
        yield return ("最后一个译本删除后空库持久保存，原下载可重新导入", PersistsEmptyLibraryAndAllowsReimport);
        yield return ("删除未知译本不改写列表或已保存资料", RejectsUnknownWithoutWrites);
        yield return ("删除时列表只读失败原子保留当前选择、副本及报告", PreservesFailedCatalogWrite);
        yield return ("删除后的受限副本清理只报告未清完，不撤销已提交的列表删除", RetainsRestrictedCopyAfterCommit);
        yield return ("删除保留条目目录中的额外文件和子目录，不递归清除", RetainsUnrecognizedFiles);
        yield return ("删除不跟随条目目录链接且不触碰链接目标", DoesNotFollowEntryDirectoryLink);
        yield return ("删除不跟随管理源文件位置的链接且不触碰链接目标", DoesNotFollowSourceLink);
        yield return ("删除清理可证明归属的旧StorageId修复代副本，保留其他条目及未知目录", DeletesRepairGenerations);
        yield return ("删除兼容旧版报告文件名，只清理本译本的报告", DeletesOnlyOwnedVersionedReports);
    }

    private static void DeletesInactiveWithoutChangingOtherData() => WithLibrary((directory, library) =>
    {
        var firstSource = Source(directory, "first.xml", "First body.");
        var secondSource = Source(directory, "second.xml", "Second body.");
        var first = Import(library, firstSource);
        var second = Import(library, secondSource);
        var other = new BibleLibrary(Path.Combine(directory, "another-profile"));
        var otherEntry = Import(other, firstSource);
        var otherBefore = Files(other.RootDirectory);
        var sourceBefore = File.ReadAllBytes(firstSource);
        var secondBefore = Files(EntryDirectory(library, second));
        var profile = Path.GetDirectoryName(library.RootDirectory)!;
        var settings = Path.Combine(profile, "settings.json");
        var meeting = Path.Combine(profile, "saved-meeting.scsermon");
        var hymn = Path.Combine(profile, "hymns", "retain.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(hymn)!);
        File.WriteAllText(settings, "unchanged settings");
        File.WriteAllText(meeting, "unchanged meeting");
        File.WriteAllText(hymn, "unchanged hymn");

        var result = library.Delete(first.Id);
        var restarted = Restart(library);

        Require(result.DeletedEntry == first && !result.WasActive && result.StoredFilesDeleted, "非当前译本删除结果不正确");
        Require(!Directory.Exists(EntryDirectory(library, first)), "已确认的管理副本目录未清理");
        Require(restarted.GetEntries().Single() == second && restarted.GetActiveEntry()?.Id == second.Id, "删除非当前译本不能改动当前选择");
        Require(restarted.Load(second.Id).CanUse && SameFiles(secondBefore, EntryDirectory(library, second)), "其他译本副本或报告被删除影响");
        Require(File.ReadAllBytes(firstSource).SequenceEqual(sourceBefore) && File.Exists(secondSource), "不能删除或改变原下载文件");
        Require(SameFiles(otherBefore, other.RootDirectory) && other.Load(otherEntry.Id).CanUse, "不能扫描或删除另一个译本库");
        Require(File.ReadAllText(settings) == "unchanged settings" && File.ReadAllText(meeting) == "unchanged meeting" &&
            File.ReadAllText(hymn) == "unchanged hymn", "不能改变设置、聚会文件或歌篇库");
    });

    private static void ClearsActiveWithoutChoosingReplacement() => WithLibrary((directory, library) =>
    {
        var first = Import(library, Source(directory, "first.xml", "First body."));
        var current = Import(library, Source(directory, "current.xml", "Current scripture."));
        var loaded = library.Load(current.Id).Bible!;
        var passage = new PassageBlock { BookId = 1, Chapter = 1, StartVerse = 1, EndVerse = 1 };
        passage.Capture(loaded);
        var snapshot = JsonSerializer.Serialize(passage.Snapshot);

        var result = library.Delete(current.Id);

        Require(result.WasActive && result.StoredFilesDeleted && result.DeletedEntry == current, "当前译本删除结果不正确");
        Require(library.GetActiveEntry() is null && Restart(library).GetActiveEntry() is null, "删除当前译本应清空ActiveId，不能自动选择其他译本");
        Require(library.GetEntries().Single() == first && library.Load(first.Id).CanUse, "其他译本必须保留");
        Require(loaded.Select(1, 1, 1).Verses.Single().Text == "Current scripture.", "删除磁盘副本不能破坏已读取的当前正文");
        Require(JsonSerializer.Serialize(passage.Snapshot) == snapshot && passage.Resolve(loaded).Verses.Single().Text == "Current scripture.", "删除不能改动已有经文快照");
        Throws<KeyNotFoundException>(() => library.Load(current.Id));
        Throws<KeyNotFoundException>(() => library.GetReport(current.Id));
    });

    private static void PersistsEmptyLibraryAndAllowsReimport() => WithLibrary((directory, library) =>
    {
        Require(!library.HasSavedCatalog, "新建隔离库不应被误认为已有保存列表");
        var source = Source(directory, "last.xml", "Original download.");
        var sourceBytes = File.ReadAllBytes(source);
        var entry = Import(library, source);

        var result = library.Delete(entry.Id);
        var restarted = Restart(library);

        Require(result.WasActive && result.StoredFilesDeleted, "最后一个译本应完成副本清理");
        Require(restarted.HasSavedCatalog && restarted.GetEntries().Count == 0 && restarted.GetActiveEntry() is null, "重启必须区分已保存的空库和首次使用");
        var catalog = JsonNode.Parse(File.ReadAllText(CatalogPath(library)))!;
        Require(catalog["ActiveId"] is null && catalog["Entries"]!.AsArray().Count == 0, "空列表及空活动ID必须实际落盘");
        using var prepared = restarted.PrepareImport(source);
        Require(prepared.ExistingEntry is null && prepared.Result.CanUse, "删除后的原下载应重新作为可导入译本检查");
        var importedAgain = restarted.CommitImport(prepared);
        Require(importedAgain.Id != entry.Id && restarted.GetEntries().Count == 1 && restarted.Load(importedAgain.Id).CanUse, "重新导入必须生成可使用的新条目");
        Require(File.ReadAllBytes(source).SequenceEqual(sourceBytes), "删除和重导入都不能改写原下载");
    });

    private static void RejectsUnknownWithoutWrites() => WithLibrary((directory, library) =>
    {
        var entry = Import(library, Source(directory, "source.xml", "Keep body."));
        var before = Files(library.RootDirectory);
        Throws<KeyNotFoundException>(() => library.Delete(Guid.NewGuid()));
        Require(SameFiles(before, library.RootDirectory) && library.GetActiveEntry()?.Id == entry.Id, "未知ID不能改写列表、当前选择或资料");
    });

    private static void PreservesFailedCatalogWrite() => WithLibrary((directory, library) =>
    {
        var first = Import(library, Source(directory, "first.xml", "First."));
        Import(library, Source(directory, "second.xml", "Second."));
        library.SetActive(first.Id);
        var before = Files(library.RootDirectory);
        var catalog = CatalogPath(library);
        File.SetAttributes(catalog, File.GetAttributes(catalog) | FileAttributes.ReadOnly);
        try
        {
            Throws<UnauthorizedAccessException>(() => library.Delete(first.Id));
            Require(SameFiles(before, library.RootDirectory), "列表提交失败不能先删除副本、报告或改变列表字节");
            Require(library.GetEntries().Count == 2 && library.GetActiveEntry()?.Id == first.Id && library.Load(first.Id).CanUse, "列表提交失败不能移除条目或清空当前译本");
        }
        finally { File.SetAttributes(catalog, FileAttributes.Normal); }
    });

    private static void RetainsRestrictedCopyAfterCommit() => WithLibrary((directory, library) =>
    {
        var entry = Import(library, Source(directory, "source.xml", "Read-only managed copy."));
        var managed = ManagedSource(library, entry);
        var before = File.ReadAllBytes(managed);
        File.SetAttributes(managed, File.GetAttributes(managed) | FileAttributes.ReadOnly);
        try
        {
            using var held = File.Open(managed, FileMode.Open, FileAccess.Read, FileShare.Read);
            var result = library.Delete(entry.Id);
            Require(!result.StoredFilesDeleted && result.WasActive, "受限副本清理应通过结果报告，不能把已提交的删除说成失败");
            Require(library.GetEntries().Count == 0 && Restart(library).GetActiveEntry() is null, "受限副本不能撤销已持久化的列表删除");
            Require(File.ReadAllBytes(managed).SequenceEqual(before), "受限副本应安全留存");
        }
        finally { File.SetAttributes(managed, FileAttributes.Normal); }
    });

    private static void RetainsUnrecognizedFiles() => WithLibrary((directory, library) =>
    {
        var entry = Import(library, Source(directory, "source.xml", "Known managed file."));
        var slot = EntryDirectory(library, entry);
        var extra = Path.Combine(slot, "user-notes.txt");
        var nested = Path.Combine(slot, "user-folder", "keep.xml");
        Directory.CreateDirectory(Path.GetDirectoryName(nested)!);
        File.WriteAllText(extra, "preserve extra file");
        File.WriteAllText(nested, "preserve nested file");

        var result = library.Delete(entry.Id);

        Require(!result.StoredFilesDeleted && library.GetEntries().Count == 0, "额外资料留存时应报告未完全清理");
        Require(!File.Exists(ManagedSource(library, entry)) && !File.Exists(ReportPath(library, entry)), "能够证明归属的源副本和报告应被清理");
        Require(File.ReadAllText(extra) == "preserve extra file" && File.ReadAllText(nested) == "preserve nested file", "不能递归删除未知文件和子目录");
    });

    private static void DoesNotFollowEntryDirectoryLink() => WithLibrary((directory, library) =>
    {
        var entry = Import(library, Source(directory, "source.xml", "Linked target must survive."));
        var slot = EntryDirectory(library, entry);
        var target = Path.Combine(directory, "outside-managed-entries");
        Directory.Move(slot, target);
        var before = Files(target);
        CreateDirectoryLink(slot, target);

        var result = library.Delete(entry.Id);

        Require(!result.StoredFilesDeleted && library.GetEntries().Count == 0, "链接目录应安全保留并完成列表删除");
        Require((File.GetAttributes(slot) & FileAttributes.ReparsePoint) != 0 && SameFiles(before, target), "不能清理链接本身或链接指向的副本和报告");
    });

    private static void DoesNotFollowSourceLink() => WithLibrary((directory, library) =>
    {
        var entry = Import(library, Source(directory, "source.xml", "Keep linked target."));
        var managed = ManagedSource(library, entry);
        File.Delete(managed);
        var target = Path.Combine(directory, "outside-source-link");
        Directory.CreateDirectory(target);
        var targetFile = Path.Combine(target, "keep.txt");
        File.WriteAllText(targetFile, "do not follow this link");
        CreateDirectoryLink(managed, target);

        var result = library.Delete(entry.Id);

        Require(!result.StoredFilesDeleted && library.GetEntries().Count == 0, "源文件位置为链接时应只报告未清完");
        Require((File.GetAttributes(managed) & FileAttributes.ReparsePoint) != 0 && File.ReadAllText(targetFile) == "do not follow this link", "不能跟随源文件位置的链接清理目标");
    });

    private static void DeletesRepairGenerations() => WithLibrary((directory, library) =>
    {
        var source = Source(directory, "source.xml", "Original source.");
        var original = Import(library, source);
        File.WriteAllText(ManagedSource(library, original), "first damaged managed copy");
        var repaired = Import(library, source);
        File.WriteAllText(ManagedSource(library, repaired), "second damaged managed copy");
        var alias = Path.Combine(directory, "renamed-download.xml");
        File.Copy(source, alias);
        var current = Import(library, alias);
        var ownedSlots = new[] { EntryDirectory(library, original), EntryDirectory(library, repaired), EntryDirectory(library, current) };
        Require(current.Id == original.Id && ownedSlots.Distinct().Count() == 3, "夹具应真实创建两个StorageId修复代");
        var otherSource = Source(directory, "other.xml", "Other library entry.");
        var otherOriginal = Import(library, otherSource);
        File.WriteAllText(ManagedSource(library, otherOriginal), "other preserved damaged copy");
        var otherCurrent = Import(library, otherSource);
        var otherOriginalBefore = Files(EntryDirectory(library, otherOriginal));
        var otherCurrentBefore = Files(EntryDirectory(library, otherCurrent));
        var unknown = Path.Combine(library.RootDirectory, "entries", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(unknown);
        File.WriteAllText(Path.Combine(unknown, "keep.txt"), "unrecognized GUID directory");

        var result = library.Delete(current.Id);

        Require(result.StoredFilesDeleted && !result.WasActive && ownedSlots.All(slot => !Directory.Exists(slot)), "应清理原始ID和匹配报告证明归属的所有旧StorageId副本");
        Require(SameFiles(otherOriginalBefore, EntryDirectory(library, otherOriginal)) && SameFiles(otherCurrentBefore, EntryDirectory(library, otherCurrent)), "不能删除其他译本的新旧修复代");
        Require(library.GetEntries().Single() == otherCurrent && library.Load(otherCurrent.Id).CanUse, "其他条目及当前选择应保留可用");
        Require(File.ReadAllText(Path.Combine(unknown, "keep.txt")) == "unrecognized GUID directory" && File.Exists(source) && File.Exists(alias), "未知目录或原下载不能被清理");
    });

    private static void DeletesOnlyOwnedVersionedReports() => WithLibrary((directory, library) =>
    {
        var entry = Import(library, Source(directory, "source.xml", "Owned body."));
        var other = Import(library, Source(directory, "other.xml", "Other body."));
        var slot = EntryDirectory(library, entry);
        var configured = "report-" + Guid.NewGuid().ToString("N") + ".json";
        var additional = "report-" + Guid.NewGuid().ToString("N") + ".json";
        var unowned = "report-" + Guid.NewGuid().ToString("N") + ".json";
        File.Copy(ReportPath(library, entry), Path.Combine(slot, configured));
        File.Copy(ReportPath(library, entry), Path.Combine(slot, additional));
        File.Copy(ReportPath(library, other), Path.Combine(slot, unowned));
        var unownedBefore = File.ReadAllBytes(Path.Combine(slot, unowned));
        var catalog = JsonNode.Parse(File.ReadAllText(CatalogPath(library)))!;
        var node = catalog["Entries"]!.AsArray().Single(value => value!["Id"]!.GetValue<Guid>() == entry.Id)!;
        node["ReportFileName"] = configured;
        File.WriteAllText(CatalogPath(library), catalog.ToJsonString());
        Require(library.GetReport(entry.Id).VerseCount == 1, "夹具应能读取旧版命名的报告");

        var result = library.Delete(entry.Id);

        Require(!result.StoredFilesDeleted && !File.Exists(ManagedSource(library, entry)) &&
            !File.Exists(Path.Combine(slot, "report.json")) && !File.Exists(Path.Combine(slot, configured)) && !File.Exists(Path.Combine(slot, additional)), "默认、旧版配置及匹配额外报告应一并清理");
        Require(File.ReadAllBytes(Path.Combine(slot, unowned)).SequenceEqual(unownedBefore) && library.Load(other.Id).CanUse, "其他译本报告不能因文件名形似报告而被删除");
    });

    private static BibleLibraryEntry Import(BibleLibrary library, string source)
    {
        using var prepared = library.PrepareImport(source);
        Require(prepared.Result.CanUse, prepared.Result.Report.ToText());
        return library.CommitImport(prepared);
    }
    private static string Source(string directory, string name, string body)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, $"<verseFile><v b=\"GEN\" c=\"1\" v=\"1\">{body}</v></verseFile>");
        return path;
    }
    private static BibleLibrary Restart(BibleLibrary library) => new(Path.GetDirectoryName(library.RootDirectory)!);
    private static string CatalogPath(BibleLibrary library) => Path.Combine(library.RootDirectory, "catalog.json");
    private static string EntryDirectory(BibleLibrary library, BibleLibraryEntry entry) => Path.Combine(library.RootDirectory, "entries", (entry.StorageId ?? entry.Id).ToString("N"));
    private static string ManagedSource(BibleLibrary library, BibleLibraryEntry entry) => Path.Combine(EntryDirectory(library, entry), entry.SourceFileName);
    private static string ReportPath(BibleLibrary library, BibleLibraryEntry entry) => Path.Combine(EntryDirectory(library, entry), entry.ReportFileName);
    private static Dictionary<string, byte[]> Files(string directory) => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
        .ToDictionary(path => Path.GetRelativePath(directory, path), File.ReadAllBytes);
    private static bool SameFiles(Dictionary<string, byte[]> expected, string directory)
    {
        var actual = Files(directory);
        return actual.Count == expected.Count && expected.All(pair => actual.TryGetValue(pair.Key, out var bytes) && pair.Value.SequenceEqual(bytes));
    }
    private static void CreateDirectoryLink(string path, string target)
    {
        if (!OperatingSystem.IsWindows()) { Directory.CreateSymbolicLink(path, target); return; }
        var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "/d", "/c", "mklink", "/J", path, target }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("无法创建隔离测试目录链接。");
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        Require(process.ExitCode == 0 && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0, "隔离测试目录链接创建失败：" + output);
    }
    private static void WithLibrary(Action<string, BibleLibrary> run)
    {
        var directory = Path.Combine(Path.GetTempPath(), "ScriptureCompareBibleDeleteTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try { run(directory, new BibleLibrary(Path.Combine(directory, "isolated-user-data"))); }
        finally { RemoveTestDirectory(directory); }
    }
    private static void RemoveTestDirectory(string directory)
    {
        // Test cleanup also removes links themselves and never follows their targets.
        foreach (var path in Directory.EnumerateFileSystemEntries(directory))
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                if ((attributes & FileAttributes.Directory) != 0) Directory.Delete(path, false);
                else File.Delete(path);
            }
            else if ((attributes & FileAttributes.Directory) != 0) RemoveTestDirectory(path);
            else { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); }
        }
        Directory.Delete(directory, false);
    }
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"预期抛出 {typeof(T).Name}");
    }
}
