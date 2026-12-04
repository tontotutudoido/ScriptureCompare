using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using ScriptureCompare.Core;

static class SwordImportTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("SWORD 独立引擎保留真实合节，不合并同文的独立经节", ReadsLinkedIdentity);
        yield return ("SWORD 报告仅注释空节，保留诗题并排除脚注", KeepsCanonicalBody);
        yield return ("SWORD 拒绝加密模块和不支持的正文驱动", RejectsEncryptionAndDrivers);
        yield return ("SWORD 拒绝越界路径及重复文件", RejectsUnsafeArchivePaths);
    }

    private static void ReadsLinkedIdentity()
    {
        foreach (var driver in new[] { "zText", "zText4", "RawText", "RawText4" })
        {
            var result = BibleImportService.Load(Fixture(driver + ".zip"));
            if (!result.CanUse) throw new InvalidOperationException(result.Report.ToText());
            var bible = result.Bible!;
            Equal(4, bible.GetChapter(1, 1).Count);
            Equal(1, bible.Select(1, 1, 1).EndVerse);
            Equal(2, bible.Select(1, 1, 2).StartVerse);
            Equal("Same words.", bible.Select(1, 1, 1).Verses.Single().Text);
            Equal("Same words.", bible.Select(1, 1, 2).Verses.Single().Text);
            var bridge = bible.Select(1, 1, 4);
            Equal(3, bridge.StartVerse);
            Equal(4, bridge.EndVerse);
            Equal(1, bridge.Verses.Count);
            Equal(1, result.Report.BridgeCount);
        }
    }

    private static void KeepsCanonicalBody()
    {
        var result = BibleImportService.Load(Fixture("zText.zip"));
        if (!result.CanUse) throw new InvalidOperationException(result.Report.ToText());
        Equal("Canonical heading. One added bridge.", result.Bible!.Select(1, 1, 3).Verses.Single().Text);
        Equal(true, result.Report.Issues.Any(i => i.Code == "NOTE_ONLY" && i.Reference == "GEN 1:5"));
        Equal(true, result.Report.Issues.Any(i => i.Code == "SWORD_ENGINE"));
        try { result.Bible.Select(1, 1, 5); }
        catch (ArgumentOutOfRangeException) { return; }
        throw new InvalidOperationException("Note-only verse must not become scripture.");
    }

    private static void RejectsEncryptionAndDrivers()
    {
        foreach (var setting in new[] { "CipherKey=\n", "ModDrv=RawLD\n", "SourceType=ThML\n", "Encoding=Latin-1\n", "DataPath=../modules/texts/ztext/fixture/\n", "MinimumVersion=1.10.0\n", "moddrv=zText\n" })
        {
            WithArchive(path =>
            {
                using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
                {
                    var configuration = "[Fixture]\nModDrv=zText\nSourceType=OSIS\nEncoding=UTF-8\nDataPath=./modules/texts/ztext/fixture/\n";
                    var key = setting.Split('=')[0];
                    if (key is "ModDrv" or "SourceType" or "Encoding" or "DataPath")
                        configuration = string.Join('\n', configuration.Split('\n').Where(line => !line.StartsWith(key + "=", StringComparison.Ordinal))) + "\n";
                    Write(archive, "mods.d/fixture.conf", configuration + setting);
                    Write(archive, "modules/texts/ztext/fixture/ot.bzs", "invalid index");
                }
                var result = BibleImportService.Load(path);
                Equal(false, result.CanUse);
                Equal(true, result.Report.HasErrors);
            });
        }
    }

    private static void RejectsUnsafeArchivePaths()
    {
        foreach (var badPath in new[] { "../outside.txt", "/absolute.txt", "modules/texts/ztext/fixture/ot.bzs:stream", "mods.d/FIXTURE.conf" })
        {
            WithArchive(path =>
            {
                using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
                {
                    Write(archive, "mods.d/fixture.conf", "[Fixture]\nModDrv=zText\nSourceType=OSIS\nEncoding=UTF-8\nDataPath=./modules/texts/ztext/fixture/\n");
                    Write(archive, "modules/texts/ztext/fixture/ot.bzs", "invalid index");
                    Write(archive, badPath, "must not be extracted");
                }
                var result = BibleImportService.Load(path);
                Equal(false, result.CanUse);
                Equal(true, result.Report.HasErrors);
            });
        }
    }

    private static string Fixture(string file, [CallerFilePath] string source = "") => Path.Combine(Path.GetDirectoryName(source)!, "Fixtures", "Sword", file);
    private static void WithArchive(Action<string> action)
    {
        var directory = Path.Combine(Path.GetTempPath(), "ScriptureCompareSwordTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try { action(Path.Combine(directory, "fixture.zip")); }
        finally { Directory.Delete(directory, true); }
    }
    private static void Write(ZipArchive archive, string name, string text)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
        writer.Write(text);
    }
    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"Expected {expected}, actual {actual}.");
    }
}
