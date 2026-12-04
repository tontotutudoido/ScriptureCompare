using System.Text.Json.Nodes;
using ScriptureCompare.Core;

static class BibleLibraryTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("译本库保存独立副本和完整检查报告，原下载删除后重启仍可用", PersistsSourceAndReport);
        yield return ("译本库按文件内容查重，同名不同内容并存", DeduplicatesByContent);
        yield return ("译本库取消和失败导入不登记、不改变当前译本", CancelsAndRejects);
        yield return ("译本库持久当前译本，未知ID不改变选择", RemembersSelection);
        yield return ("译本库损坏列表不静默重建或覆盖资料", PreservesCorruptCatalog);
        yield return ("译本库写入失败保留原列表、报告和当前译本", PreservesFailedWrites);
        yield return ("译本库副本改变后拒绝使用且原检查报告仍可查看", RejectsChangedCopy);
        yield return ("译本库拒绝越界文件路径和损坏报告", RejectsUnsafeRecords);
        yield return ("译本库读取程序更新要求重看报告，确认重导入后原子升级", UpgradesReaderReport);
        yield return ("译本库不接受检查后已被修改的暂存文件", RejectsChangedStage);
        yield return ("译本库重导入可恢复坏副本和坏报告，保持原条目ID", RepairsExistingEntry);
        yield return ("译本库恢复提交写失败保留原损坏资料和活动选择", PreservesFailedRepair);
    }

    private static void PersistsSourceAndReport() => WithDirectory(directory =>
    {
        var source = Source(directory, "download.xml", "Original body.", sparse: true);
        var sourceBytes = File.ReadAllBytes(source);
        var root = Path.Combine(directory, "isolated-data");
        Directory.CreateDirectory(root);
        var settings = Path.Combine(root, "settings.json");
        File.WriteAllText(settings, "keep this exact old settings file");
        var library = new BibleLibrary(root);
        using var prepared = library.PrepareImport(source);
        var originalReport = prepared.Result.Report.ToText();
        Require(prepared.Result.CanUse && prepared.Result.Report.WarningCount > 0, "应有稀疏章报告");
        var entry = library.CommitImport(prepared);
        Require(File.ReadAllBytes(source).SequenceEqual(sourceBytes), "不能修改原下载");
        File.Delete(source);
        var restarted = new BibleLibrary(root);
        var loaded = restarted.Load(entry.Id);
        Require(loaded.CanUse, loaded.Report.ToText());
        Require(loaded.Bible!.Select(1, 1, 1).Verses.Single().Text == "Original body.", "应从管理副本读取正文");
        Require(loaded.Report.ToText() == originalReport, "重启应保留每一项完整导入观察");
        Require(restarted.GetReport(entry.Id).ToText() == originalReport, "菜单可复看原报告");
        Require(restarted.GetReport(entry.Id).SourcePath == ManagedSource(restarted, entry), "运行时报告应保护真实管理副本路径");
        var persisted = JsonNode.Parse(File.ReadAllText(Path.Combine(library.RootDirectory, "entries", entry.Id.ToString("N"), "report.json")))!;
        Require(persisted["SourcePath"]!.GetValue<string>() == "download.xml", "磁盘报告不保存原文件完整私有路径");
        Require(File.ReadAllText(settings) == "keep this exact old settings file", "不能改写现有设置");
    });

    private static void DeduplicatesByContent() => WithDirectory(directory =>
    {
        var library = Library(directory);
        var firstPath = Source(Path.Combine(directory, "first"), "same.xml", "One.");
        using var first = library.PrepareImport(firstPath);
        var one = library.CommitImport(first);
        var renamed = Path.Combine(directory, "renamed.xml");
        File.Copy(firstPath, renamed);
        using var duplicate = library.PrepareImport(renamed);
        Require(duplicate.ExistingEntry?.Id == one.Id, "相同字节不同名字也应识别已有译本");
        var same = library.CommitImport(duplicate);
        Require(same.Id == one.Id && library.GetEntries().Count == 1, "重复不新增，不更名");
        var secondPath = Source(Path.Combine(directory, "second"), "same.xml", "Different.");
        using var second = library.PrepareImport(secondPath);
        var two = library.CommitImport(second);
        Require(two.Id != one.Id && library.GetEntries().Count == 2, "同名不同内容不能互相覆盖");
        Require(library.Load(one.Id).Bible!.Select(1, 1, 1).Verses.Single().Text == "One.", "原译本应保持");
        Require(library.Load(two.Id).Bible!.Select(1, 1, 1).Verses.Single().Text == "Different.", "新译本应独立保存");
    });

    private static void CancelsAndRejects() => WithDirectory(directory =>
    {
        var library = Library(directory);
        var path = Source(directory, "good.xml", "Good.");
        using (var prepared = library.PrepareImport(path))
            Require(library.GetEntries().Count == 0, "准备不等于用户确认入库");
        Require(!Directory.EnumerateFileSystemEntries(Path.Combine(library.RootDirectory, ".staging")).Any(), "取消应清理暂存副本");
        File.WriteAllText(path, "<verseFile>broken");
        using var failed = library.PrepareImport(path);
        Require(!failed.Result.CanUse, "损坏文件应有失败报告");
        Throws<InvalidOperationException>(() => library.CommitImport(failed));
        Require(library.GetEntries().Count == 0 && library.GetActiveEntry() is null, "失败不能留下条目或选择");
    });

    private static void RemembersSelection() => WithDirectory(directory =>
    {
        var root = Path.Combine(directory, "data");
        var library = new BibleLibrary(root);
        var one = Import(library, Source(directory, "one.xml", "One."));
        var two = Import(library, Source(directory, "two.xml", "Two."));
        Require(library.GetActiveEntry()?.Id == two.Id, "新导入默认活动");
        library.SetActive(one.Id);
        Require(new BibleLibrary(root).GetActiveEntry()?.Id == one.Id, "重启应记住切换");
        var catalog = CatalogBytes(library);
        Throws<KeyNotFoundException>(() => library.SetActive(Guid.NewGuid()));
        Require(CatalogBytes(library).SequenceEqual(catalog), "无效切换不应写列表");
        Require(library.Load(two.Id).CanUse, "查看/加载不自动切换活动译本");
        Require(library.GetActiveEntry()?.Id == one.Id, "加载不能自动改选择");
    });

    private static void PreservesCorruptCatalog() => WithDirectory(directory =>
    {
        var library = Library(directory);
        var path = Source(directory, "good.xml", "Body.");
        var entry = Import(library, path);
        var catalog = Path.Combine(library.RootDirectory, "catalog.json");
        File.WriteAllText(catalog, "broken catalog preserve me");
        Throws<InvalidDataException>(() => library.GetEntries());
        Throws<InvalidDataException>(() => library.PrepareImport(path));
        Throws<InvalidDataException>(() => library.SetActive(entry.Id));
        Require(File.ReadAllText(catalog) == "broken catalog preserve me", "损坏列表必须原样保留");
        File.Delete(catalog);
        Throws<InvalidDataException>(() => library.GetEntries());
        Require(!File.Exists(catalog), "已有副本而列表丢失不能重建空列表");
    });

    private static void PreservesFailedWrites() => WithDirectory(directory =>
    {
        var library = Library(directory);
        var one = Import(library, Source(directory, "one.xml", "One."));
        var catalog = Path.Combine(library.RootDirectory, "catalog.json");
        var before = File.ReadAllBytes(catalog);
        var report = library.GetReport(one.Id).ToText();
        using var next = library.PrepareImport(Source(directory, "two.xml", "Two."));
        File.SetAttributes(catalog, File.GetAttributes(catalog) | FileAttributes.ReadOnly);
        try
        {
            Throws<UnauthorizedAccessException>(() => library.CommitImport(next));
            Require(File.ReadAllBytes(catalog).SequenceEqual(before), "写入失败不能改列表");
            Require(library.GetActiveEntry()?.Id == one.Id && library.GetEntries().Count == 1, "写失败保留选择及条目");
            Require(library.GetReport(one.Id).ToText() == report, "原报告不能改变");
            Require(Directory.GetDirectories(Path.Combine(library.RootDirectory, "entries")).Length == 1, "失败不遗留半个登记条目");
        }
        finally { File.SetAttributes(catalog, FileAttributes.Normal); }
    });

    private static void RejectsChangedCopy() => WithDirectory(directory =>
    {
        var library = Library(directory);
        var one = Import(library, Source(directory, "one.xml", "Reviewed original."));
        var report = library.GetReport(one.Id).ToText();
        var managed = ManagedSource(library, one);
        File.WriteAllText(managed, "<verseFile><v b=\"GEN\" c=\"1\" v=\"1\">Unreviewed replacement.</v></verseFile>");
        var result = library.Load(one.Id);
        Require(!result.CanUse && result.Bible is null && result.Report.HasErrors, "未核对的改文不可使用");
        Require(result.Report.Issues.Any(i => i.Code == "LIBRARY_SOURCE_UNAVAILABLE"), "应说明副本问题");
        Require(library.GetReport(one.Id).ToText() == report, "失败不能覆盖原检查报告");
        File.Delete(managed);
        Require(!library.Load(one.Id).CanUse, "丢失副本也应明确失败");
    });

    private static void RejectsUnsafeRecords() => WithDirectory(directory =>
    {
        var library = Library(directory);
        var one = Import(library, Source(directory, "one.xml", "Body."));
        var catalogPath = Path.Combine(library.RootDirectory, "catalog.json");
        var original = File.ReadAllText(catalogPath);
        var catalog = JsonNode.Parse(original)!;
        catalog["Entries"]![0]!["SourceFileName"] = "..\\outside.xml";
        File.WriteAllText(catalogPath, catalog.ToJsonString());
        Throws<InvalidDataException>(() => library.GetEntries());
        File.WriteAllText(catalogPath, original);
        var reportPath = Path.Combine(library.RootDirectory, "entries", one.Id.ToString("N"), "report.json");
        File.WriteAllText(reportPath, "{ \"SourcePath\": \"wrong.xml\" }");
        Throws<InvalidDataException>(() => library.GetReport(one.Id));
        Throws<InvalidDataException>(() => library.Load(one.Id));
    });

    private static void UpgradesReaderReport() => WithDirectory(directory =>
    {
        var library = Library(directory);
        var source = Source(directory, "one.xml", "Body.");
        var one = Import(library, source);
        var reportPath = Path.Combine(library.RootDirectory, "entries", one.Id.ToString("N"), one.ReportFileName);
        var report = JsonNode.Parse(File.ReadAllText(reportPath))!;
        report["Fingerprint"] = "older-reader:" + one.Fingerprint;
        File.WriteAllText(reportPath, report.ToJsonString());
        var oldBytes = File.ReadAllBytes(reportPath);
        var result = library.Load(one.Id);
        Require(!result.CanUse && result.Report.Issues.Any(i => i.Code == "LIBRARY_READER_CHANGED"), "读取程序变化应要求重新查看");
        Require(File.ReadAllBytes(reportPath).SequenceEqual(oldBytes), "提示不能偷偷改原报告");
        using (var prepared = library.PrepareImport(source))
        {
            Require(prepared.ExistingEntry?.Id == one.Id, "重导入依旧按内容查重");
            var upgraded = library.CommitImport(prepared);
            Require(upgraded.Id == one.Id && upgraded.StorageId != one.StorageId, "用户确认后原子切换新报告，不重复条目");
        }
        Require(library.GetEntries().Count == 1 && library.Load(one.Id).CanUse, "更新检查后可继续使用");
        Require(library.GetReport(one.Id).Fingerprint.StartsWith(BibleImportService.ReaderVersion + ":"), "应保留当前读取程序的新报告");
        Require(File.ReadAllBytes(reportPath).SequenceEqual(oldBytes), "旧报告仍保留原记录");
    });

    private static void RejectsChangedStage() => WithDirectory(directory =>
    {
        var library = Library(directory);
        var source = Source(directory, "one.xml", "Reviewed.");
        using var prepared = library.PrepareImport(source);
        var stage = Directory.GetDirectories(Path.Combine(library.RootDirectory, ".staging")).Single();
        File.AppendAllText(Path.Combine(stage, "one.xml"), "changed after report");
        Throws<InvalidDataException>(() => library.CommitImport(prepared));
        Require(library.GetEntries().Count == 0 && library.GetActiveEntry() is null, "暂存变更不能登记");
    });

    private static void RepairsExistingEntry() => WithDirectory(directory =>
    {
        var library = Library(directory);
        var source = Source(directory, "one.xml", "Reviewed original.");
        var one = Import(library, source);
        var oldSource = ManagedSource(library, one);
        File.WriteAllText(oldSource, "damaged source preserve me");
        using (var repair = library.PrepareImport(source))
        {
            Require(repair.ExistingEntry?.Id == one.Id && repair.Result.CanUse, "坏副本不应挡住本次可用的原下载检查");
            var fixedEntry = library.CommitImport(repair);
            Require(fixedEntry.Id == one.Id && fixedEntry.StorageId != one.StorageId, "恢复不添加重复列表条目");
            Require(repair.Result.Report.SourcePath == ManagedSource(library, fixedEntry), "提交后运行时报告应指向真实管理副本");
        }
        Require(library.GetEntries().Count == 1 && library.Load(one.Id).CanUse, "原ID恢复可用");
        Require(File.ReadAllText(oldSource) == "damaged source preserve me", "旧损坏资料留存，不能覆盖");
        var current = library.GetEntries().Single();
        var oldReport = Path.Combine(library.RootDirectory, "entries", (current.StorageId ?? current.Id).ToString("N"), current.ReportFileName);
        File.WriteAllText(oldReport, "damaged report preserve me");
        using (var repair = library.PrepareImport(source))
            Require(library.CommitImport(repair).Id == one.Id, "报告坏也应可确认重导入恢复");
        Require(library.Load(one.Id).CanUse && library.GetReport(one.Id).VerseCount == 1, "恢复报告完整可用");
        Require(File.ReadAllText(oldReport) == "damaged report preserve me", "旧坏报告保留");
    });

    private static void PreservesFailedRepair() => WithDirectory(directory =>
    {
        var library = Library(directory);
        var source = Source(directory, "one.xml", "Original.");
        var one = Import(library, source);
        var two = Import(library, Source(directory, "two.xml", "Another active."));
        var managed = ManagedSource(library, one);
        File.WriteAllText(managed, "damaged preserve me");
        var catalog = Path.Combine(library.RootDirectory, "catalog.json");
        var oldCatalog = File.ReadAllBytes(catalog);
        using var repair = library.PrepareImport(source);
        File.SetAttributes(catalog, FileAttributes.ReadOnly);
        try
        {
            Throws<UnauthorizedAccessException>(() => library.CommitImport(repair));
            Require(File.ReadAllBytes(catalog).SequenceEqual(oldCatalog), "修复写失败保留旧catalog");
            Require(library.GetActiveEntry()?.Id == two.Id, "修复失败不能改选中译本");
            Require(File.ReadAllText(managed) == "damaged preserve me", "修复失败不能覆盖旧资料");
            Require(Directory.GetDirectories(Path.Combine(library.RootDirectory, "entries")).Length == 2, "修复失败清理未登记新目录");
        }
        finally { File.SetAttributes(catalog, FileAttributes.Normal); }
    });

    private static BibleLibrary Library(string directory) => new(Path.Combine(directory, "isolated-data"));
    private static BibleLibraryEntry Import(BibleLibrary library, string source)
    {
        using var prepared = library.PrepareImport(source);
        Require(prepared.Result.CanUse, prepared.Result.Report.ToText());
        return library.CommitImport(prepared);
    }
    private static string Source(string directory, string name, string body, bool sparse = false)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, $"<verseFile><v b=\"GEN\" c=\"1\" v=\"1\">{body}</v>{(sparse ? "<v b=\"GEN\" c=\"3\" v=\"1\">Sparse chapter.</v>" : "")}</verseFile>");
        return path;
    }
    private static byte[] CatalogBytes(BibleLibrary library) => File.ReadAllBytes(Path.Combine(library.RootDirectory, "catalog.json"));
    private static string ManagedSource(BibleLibrary library, BibleLibraryEntry entry) => Path.Combine(library.RootDirectory, "entries", (entry.StorageId ?? entry.Id).ToString("N"), entry.SourceFileName);
    private static void WithDirectory(Action<string> run)
    {
        var directory = Path.Combine(FindRoot(), "obj", "bible-library-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try { run(directory); }
        finally { Directory.Delete(directory, true); }
    }
    private static string FindRoot()
    {
        var cursor = new DirectoryInfo(AppContext.BaseDirectory);
        while (cursor is not null)
        {
            if (File.Exists(Path.Combine(cursor.FullName, "README.md")) && Directory.Exists(Path.Combine(cursor.FullName, "src"))) return cursor.FullName;
            cursor = cursor.Parent;
        }
        throw new DirectoryNotFoundException("找不到测试工作区。");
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
