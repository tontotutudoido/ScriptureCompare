using System.Security.Cryptography;
using System.Text.Json;
using ScriptureCompare.Core;

static class BibleLibraryRenameTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("译本重命名重启后保留，源数据、报告及旧经文快照不变", PersistsNameWithoutChangingContent);
        yield return ("非当前译本重命名不会切换当前译本", RenamesInactiveWithoutSwitching);
        yield return ("相同内容重导入及副本修复保留用户自定义译本名", ReimportKeepsCustomName);
        yield return ("译本重命名写失败原子保留目录、报告与当前选择", PreservesFailedRename);
        yield return ("译本重命名拒绝空名、控制符、多行和超长名称", RejectsInvalidNames);
    }

    private static void PersistsNameWithoutChangingContent() => WithLibrary((directory, library) =>
    {
        var source = Source(directory, "download.xml", "Original scripture.");
        var entry = Import(library, source);
        var loaded = library.Load(entry.Id);
        var block = new PassageBlock { BookId = 1, Chapter = 1, StartVerse = 1, EndVerse = 1 };
        block.Capture(loaded.Bible!);
        var oldSnapshot = JsonSerializer.Serialize(block.Snapshot);
        var managed = ManagedSource(library, entry);
        var reportPath = ReportPath(library, entry);
        var originalBytes = File.ReadAllBytes(source);
        var managedBytes = File.ReadAllBytes(managed);
        var reportBytes = File.ReadAllBytes(reportPath);
        var reportText = library.GetReport(entry.Id).ToText();
        const string name = "主日常用译本（自定名称）";

        var renamed = library.Rename(entry.Id, name);
        var restarted = new BibleLibrary(Path.GetDirectoryName(library.RootDirectory)!);
        var reopened = restarted.Load(entry.Id);

        Require(renamed == (entry with { Name = name }), "重命名只能改条目名称");
        Require(restarted.GetEntries().Single().Name == name && reopened.Bible!.Title == name, "重启或重新读取时自定名称丢失");
        Require(restarted.GetActiveEntry()?.Id == entry.Id && renamed.Fingerprint == entry.Fingerprint, "重命名不能切换译本或更改源HASH");
        Require(File.ReadAllBytes(source).SequenceEqual(originalBytes) && File.ReadAllBytes(managed).SequenceEqual(managedBytes), "重命名不能改动原下载或管理副本");
        Require(File.ReadAllBytes(reportPath).SequenceEqual(reportBytes) && restarted.GetReport(entry.Id).ToText() == reportText, "重命名不能重写原导入报告");
        Require(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(managed))) == entry.Fingerprint, "重命名后管理源HASH改变");
        Require(JsonSerializer.Serialize(block.Snapshot) == oldSnapshot && block.Resolve(reopened.Bible!).Verses.Single().Text == "Original scripture.", "旧经文快照被改名影响");
        var next = new PassageBlock { BookId = 1, Chapter = 1, StartVerse = 1, EndVerse = 1 };
        next.Capture(reopened.Bible!);
        Require(next.Snapshot!.BibleTitle == name && next.Snapshot.Selection.Verses.Single().Text == "Original scripture.", "新经文未使用新名称或改变了正文");
    });

    private static void RenamesInactiveWithoutSwitching() => WithLibrary((directory, library) =>
    {
        var first = Import(library, Source(directory, "first.xml", "First body."));
        var second = Import(library, Source(directory, "second.xml", "Second body."));
        library.SetActive(first.Id);
        var source = File.ReadAllBytes(ManagedSource(library, second));
        library.Rename(second.Id, "另一个译本的自定名");
        Require(library.GetActiveEntry()?.Id == first.Id && library.Load(first.Id).Bible!.Title == first.Name, "给非当前译本改名导致切换");
        Require(library.Load(second.Id).Bible!.Title == "另一个译本的自定名" && File.ReadAllBytes(ManagedSource(library, second)).SequenceEqual(source), "非当前译本名称未保存或正文变化");
    });

    private static void ReimportKeepsCustomName() => WithLibrary((directory, library) =>
    {
        var source = Source(directory, "first.xml", "Reviewed body.");
        var first = Import(library, source);
        library.Rename(first.Id, "我选择的译本名称");
        var renamedDownload = Path.Combine(directory, "renamed-download.xml");
        File.Copy(source, renamedDownload);
        using (var duplicate = library.PrepareImport(renamedDownload))
        {
            Require(duplicate.ExistingEntry?.Name == "我选择的译本名称", "查重时丢失了用户名称");
            var reused = library.CommitImport(duplicate);
            Require(reused.Id == first.Id && reused.Name == "我选择的译本名称", "重复导入回退到文件名或自动名称");
        }
        File.WriteAllText(ManagedSource(library, first), "broken managed copy");
        using (var repaired = library.PrepareImport(source))
        {
            var updated = library.CommitImport(repaired);
            Require(updated.Id == first.Id && updated.Name == "我选择的译本名称", "修复副本时覆盖了用户自定名称");
        }
        Require(library.GetEntries().Count == 1 && library.Load(first.Id).Bible!.Title == "我选择的译本名称", "重导入/修复不应新增条目或丢失名称");
    });

    private static void PreservesFailedRename() => WithLibrary((directory, library) =>
    {
        var first = Import(library, Source(directory, "first.xml", "First."));
        var second = Import(library, Source(directory, "second.xml", "Second."));
        library.SetActive(first.Id);
        var catalog = Path.Combine(library.RootDirectory, "catalog.json");
        var catalogBytes = File.ReadAllBytes(catalog);
        var sourceBytes = File.ReadAllBytes(ManagedSource(library, second));
        var reportBytes = File.ReadAllBytes(ReportPath(library, second));
        var directories = Directory.GetDirectories(Path.Combine(library.RootDirectory, "entries")).Order().ToArray();
        File.SetAttributes(catalog, File.GetAttributes(catalog) | FileAttributes.ReadOnly);
        try
        {
            Throws<UnauthorizedAccessException>(() => library.Rename(second.Id, "不能提交的新名称"));
            Require(File.ReadAllBytes(catalog).SequenceEqual(catalogBytes) && library.GetActiveEntry()?.Id == first.Id, "写失败不能改变目录内容或活动选择");
            Require(library.GetEntries().Single(entry => entry.Id == second.Id).Name == second.Name, "失败改名留在列表中");
            Require(File.ReadAllBytes(ManagedSource(library, second)).SequenceEqual(sourceBytes) &&
                File.ReadAllBytes(ReportPath(library, second)).SequenceEqual(reportBytes), "改名写失败破坏正文或报告");
            Require(Directory.GetDirectories(Path.Combine(library.RootDirectory, "entries")).Order().SequenceEqual(directories), "重命名不应新建译本副本");
        }
        finally { File.SetAttributes(catalog, FileAttributes.Normal); }
    });

    private static void RejectsInvalidNames() => WithLibrary((directory, library) =>
    {
        var entry = Import(library, Source(directory, "source.xml", "Original."));
        var catalog = Path.Combine(library.RootDirectory, "catalog.json");
        var before = File.ReadAllBytes(catalog);
        foreach (var invalid in new[] { "", " ", "\t", "name\nnext", "name\rnext", "name\tvalue", "name\0value", "name\u2028next", "name\u2029next", new string('a', 101) })
        {
            Throws<InvalidDataException>(() => library.Rename(entry.Id, invalid));
            Require(File.ReadAllBytes(catalog).SequenceEqual(before), "无效名称不能改写译本目录");
        }
        Throws<ArgumentNullException>(() => library.Rename(entry.Id, null!));
        Throws<KeyNotFoundException>(() => library.Rename(Guid.NewGuid(), "合法名称"));
        Require(File.ReadAllBytes(catalog).SequenceEqual(before), "未知条目不能改写译本目录");
        var boundary = new string('名', 100);
        Require(library.Rename(entry.Id, boundary).Name == boundary, "100字符合法名称应能保存");
    });

    private static BibleLibraryEntry Import(BibleLibrary library, string source)
    {
        using var prepared = library.PrepareImport(source);
        Require(prepared.Result.CanUse, prepared.Result.Report.ToText());
        return library.CommitImport(prepared);
    }
    private static string Source(string directory, string name, string text)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, $"<verseFile><v b=\"GEN\" c=\"1\" v=\"1\">{text}</v></verseFile>");
        return path;
    }
    private static string ManagedSource(BibleLibrary library, BibleLibraryEntry entry) => Path.Combine(library.RootDirectory, "entries", (entry.StorageId ?? entry.Id).ToString("N"), entry.SourceFileName);
    private static string ReportPath(BibleLibrary library, BibleLibraryEntry entry) => Path.Combine(library.RootDirectory, "entries", (entry.StorageId ?? entry.Id).ToString("N"), entry.ReportFileName);
    private static void WithLibrary(Action<string, BibleLibrary> run)
    {
        var directory = Path.Combine(Path.GetTempPath(), "ScriptureCompareBibleRenameTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try { run(directory, new BibleLibrary(Path.Combine(directory, "isolated-user-data"))); }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(directory, true);
        }
    }
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
    private static void Throws<T>(Action run) where T : Exception
    {
        try { run(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
