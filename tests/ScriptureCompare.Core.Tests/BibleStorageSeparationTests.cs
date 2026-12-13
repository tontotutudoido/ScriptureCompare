using System.Security.Cryptography;
using ScriptureCompare.Core;

internal static class BibleStorageSeparationTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("真实ZIP译本独立入库，原下载移动或删除后重启仍可读且不写安装目录", ManagedZipSurvivesDownloadRemoval);
        yield return ("独立资料库的报告、改名、切换与删除跨重启保留且安装和下载文件不变", LibraryActionsStayInDataDirectory);
    }

    private static void ManagedZipSurvivesDownloadRemoval()
    {
        var fixture = new Fixture();
        var previousDirectory = Environment.CurrentDirectory;
        try
        {
            // An installed shortcut often starts with the program directory as
            // its working directory. It must not become the library location.
            Environment.CurrentDirectory = fixture.InstallDirectory;
            var library = new BibleLibrary(fixture.DataDirectory);
            using var prepared = library.PrepareImport(fixture.DownloadZip);
            Check(prepared.Result.CanUse, prepared.Result.Report.ToText());
            var originalBible = prepared.Result.Bible ?? throw new InvalidOperationException("真实ZIP没有返回可用经文。");
            var expectedText = originalBible.Select(1, 1, 1).Verses.Single().Text;
            var expectedBookIds = originalBible.Books.Select(book => book.Id).ToArray();
            var entry = library.CommitImport(prepared);
            var report = library.GetReport(entry.Id);
            var managed = report.SourcePath;
            var reportPath = Path.Combine(Path.GetDirectoryName(managed)!, entry.ReportFileName);
            fixture.CheckOwned(managed); fixture.CheckOwned(reportPath);
            Check(Within(managed, Path.Combine(fixture.DataDirectory, "bible-library", "entries")) &&
                File.Exists(managed) && File.Exists(reportPath), "译本源副本和报告没有放入指定资料库的专用条目目录。");
            Check(Hash(managed) == fixture.OriginalSampleHash && !Path.GetFullPath(managed).Equals(fixture.DownloadZip, StringComparison.OrdinalIgnoreCase),
                "管理库没有保存与原下载独立且内容一致的ZIP副本。");
            var reportHash = Hash(reportPath);
            var reportText = report.ToText();

            var moved = Path.Combine(fixture.Directory, "moved-download", "original-download.zip");
            fixture.CheckOwned(fixture.DownloadZip); fixture.CheckOwned(moved);
            Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
            File.Move(fixture.DownloadZip, moved);
            Check(!File.Exists(fixture.DownloadZip), "测试下载未移动，无法证明已脱离原路径。");
            CheckRestart(new BibleLibrary(fixture.DataDirectory), entry.Id, expectedText, expectedBookIds, reportText);

            // Remove only this test's copied download, never the supplied sample.
            File.Delete(moved);
            Check(!File.Exists(moved), "测试下载未删除，无法证明译本副本可独立使用。");
            CheckRestart(new BibleLibrary(fixture.DataDirectory), entry.Id, expectedText, expectedBookIds, reportText);
            Check(Hash(managed) == fixture.OriginalSampleHash && Hash(reportPath) == reportHash,
                "重启读取改动了管理源或原读取报告。");
            fixture.CheckInstallAndOriginalSample();
        }
        finally { Environment.CurrentDirectory = previousDirectory; }
    }

    private static void LibraryActionsStayInDataDirectory()
    {
        var fixture = new Fixture();
        var previousDirectory = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = fixture.InstallDirectory;
            var secondDownload = Path.Combine(fixture.Directory, "downloads", "second.xml");
            fixture.CheckOwned(secondDownload);
            File.WriteAllText(secondDownload, "<verseFile><v b=\"GEN\" c=\"1\" v=\"1\">Second isolated translation.</v></verseFile>");
            var secondDownloadHash = Hash(secondDownload);
            var library = new BibleLibrary(fixture.DataDirectory);
            var first = Import(library, fixture.DownloadZip);
            var second = Import(library, secondDownload);
            var firstSource = library.GetReport(first.Id).SourcePath;
            var secondSource = library.GetReport(second.Id).SourcePath;
            var firstReport = Path.Combine(Path.GetDirectoryName(firstSource)!, first.ReportFileName);
            var secondReport = Path.Combine(Path.GetDirectoryName(secondSource)!, second.ReportFileName);
            foreach (var path in new[] { firstSource, secondSource, firstReport, secondReport }) fixture.CheckOwned(path);
            var firstReportHash = Hash(firstReport);
            var secondReportHash = Hash(secondReport);
            var secondSourceHash = Hash(secondSource);
            var firstReportText = library.GetReport(first.Id).ToText();
            const string customName = "妥善保存的自定译本名";
            library.Rename(first.Id, customName);
            library.SetActive(first.Id);

            var reopened = new BibleLibrary(fixture.DataDirectory);
            Check(reopened.GetActiveEntry()?.Id == first.Id && reopened.GetEntries().Single(e => e.Id == first.Id).Name == customName,
                "跨重启丢失了改名或当前译本选择。");
            var loaded = reopened.Load(first.Id);
            Check(loaded.CanUse && loaded.Bible!.Title == customName && reopened.GetReport(first.Id).ToText() == firstReportText,
                "重命名后不能加载独立副本或原报告。");
            reopened.SetActive(second.Id);
            reopened = new BibleLibrary(fixture.DataDirectory);
            Check(reopened.GetActiveEntry()?.Id == second.Id && reopened.Load(first.Id).CanUse && reopened.GetActiveEntry()?.Id == second.Id,
                "切换没有保存，或复看另一个已保存译本改变了当前选择。");
            Check(Hash(firstReport) == firstReportHash && Hash(secondReport) == secondReportHash,
                "改名、切换或重新读取重写了原报告。");

            var deletion = reopened.Delete(first.Id);
            Check(!deletion.WasActive && deletion.StoredFilesDeleted, "删除非当前译本没有只清理其管理副本。");
            reopened = new BibleLibrary(fixture.DataDirectory);
            Check(reopened.GetEntries().Single().Id == second.Id && reopened.GetActiveEntry()?.Id == second.Id &&
                reopened.Load(second.Id).Bible!.Select(1, 1, 1).Verses.Single().Text == "Second isolated translation.",
                "删除其他译本影响了仍保留的正文或活动选择。");
            Check(!File.Exists(firstSource) && !File.Exists(firstReport) && Hash(secondSource) == secondSourceHash && Hash(secondReport) == secondReportHash,
                "删除跨越了该译本的独立存储范围。");
            Check(File.Exists(fixture.DownloadZip) && Hash(fixture.DownloadZip) == fixture.OriginalSampleHash && Hash(secondDownload) == secondDownloadHash,
                "译本管理操作改动了原下载文件。");

            Check(reopened.Delete(second.Id).WasActive, "删除最后一个当前译本没有保留原删除语义。");
            reopened = new BibleLibrary(fixture.DataDirectory);
            Check(reopened.HasSavedCatalog && reopened.GetEntries().Count == 0 && reopened.GetActiveEntry() is null,
                "重启后没有保留明确的空译本库。");
            Check(Hash(secondDownload) == secondDownloadHash, "删除最后一个译本删除了原下载。");
            fixture.CheckInstallAndOriginalSample();
        }
        finally { Environment.CurrentDirectory = previousDirectory; }
    }

    private static void CheckRestart(BibleLibrary library, Guid id, string text, int[] bookIds, string reportText)
    {
        var loaded = library.Load(id);
        Check(loaded.CanUse, loaded.Report.ToText());
        var bible = loaded.Bible ?? throw new InvalidOperationException("重启未返回已保存译本。");
        Check(library.GetActiveEntry()?.Id == id && bible.Select(1, 1, 1).Verses.Single().Text == text &&
            bible.Books.Select(book => book.Id).SequenceEqual(bookIds), "没有从独立管理副本恢复原译本及正文。");
        Check(library.GetReport(id).ToText() == reportText, "脱离下载后原读取报告丢失或内容发生变化。");
    }

    private static BibleLibraryEntry Import(BibleLibrary library, string path)
    {
        using var prepared = library.PrepareImport(path);
        Check(prepared.Result.CanUse, prepared.Result.Report.ToText());
        return library.CommitImport(prepared);
    }

    private sealed class Fixture
    {
        internal string Directory { get; }
        internal string InstallDirectory { get; }
        internal string DataDirectory { get; }
        internal string DownloadZip { get; }
        internal string OriginalSampleHash { get; }
        private readonly string _originalSample;
        private readonly Dictionary<string, string> _installBefore;

        internal Fixture()
        {
            var root = FindRoot();
            Directory = Path.Combine(root, "tests", "ScriptureCompare.Core.Tests", "obj", "storage-separation", Guid.NewGuid().ToString("N"));
            InstallDirectory = Path.Combine(Directory, "program");
            DataDirectory = Path.Combine(Directory, "user-data");
            DownloadZip = Path.Combine(Directory, "downloads", "cmn-cu89s_usfm.zip");
            _originalSample = Path.Combine(root, "cmn-cu89s_usfm.zip");
            if (!File.Exists(_originalSample)) throw new FileNotFoundException("本回归需要现有真实中文USFM样本，不能静默跳过。", _originalSample);
            System.IO.Directory.CreateDirectory(Path.Combine(InstallDirectory, "app"));
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(DownloadZip)!);
            File.WriteAllText(Path.Combine(InstallDirectory, "app", "application.marker"), "Synthetic installation sentinel; never execute.");
            OriginalSampleHash = Hash(_originalSample);
            File.Copy(_originalSample, DownloadZip);
            _installBefore = Snapshot(InstallDirectory);
        }

        internal void CheckOwned(string path) => Check(Within(path, Directory), "测试只允许操作自身隔离目录中的副本。");

        internal void CheckInstallAndOriginalSample()
        {
            var after = Snapshot(InstallDirectory);
            Check(after.Count == _installBefore.Count && _installBefore.All(item => after.TryGetValue(item.Key, out var value) && value == item.Value),
                "译本导入或管理在模拟安装目录创建、移动或改写了文件。");
            Check(!System.IO.Directory.EnumerateFiles(InstallDirectory, "*.zip", SearchOption.TopDirectoryOnly).Any(),
                "导入后的ZIP被散放到程序根目录。");
            Check(Hash(_originalSample) == OriginalSampleHash, "回归测试改动了用户提供的原始样本。");
        }
    }

    private static Dictionary<string, string> Snapshot(string directory) => System.IO.Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
        .ToDictionary(path => Path.GetRelativePath(directory, path), Hash, StringComparer.OrdinalIgnoreCase);
    private static bool Within(string path, string directory) => Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    private static string Hash(string path) { using var file = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(file)); }
    private static string FindRoot()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
            if (File.Exists(Path.Combine(current.FullName, "ScriptureCompare.sln"))) return current.FullName;
        throw new DirectoryNotFoundException("Repository not found.");
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
