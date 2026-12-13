using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using ScriptureCompare.App;
using ScriptureCompare.Core;

internal static class BibleSourceDiscoveryTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("First-use Bible discovery prefers dedicated resources in nested and flat deployments without scanning dependencies", DedicatedBundle);
        yield return ("Empty Bible resources fall back to legacy roots while ambiguous sources remain multiple choices", LegacyFallbackAndAmbiguity);
        yield return ("Development Bible discovery retains the original source-root fallback", DevelopmentFallback);
        yield return ("Bundled Bible import retains original ZIP bytes and stores its managed copy and report inside the profile", ManagedImport);
    }

    private static void DedicatedBundle()
    {
        foreach (var nested in new[] { false, true })
        {
            var root = NewFolder();
            var app = nested ? Path.Combine(root, "app") : root;
            Directory.CreateDirectory(app);
            var bundled = Touch(root, "resources/bibles/cmn-cu89s_usfm.zip");
            Touch(root, "old-root.xml");
            Touch(app, "tools/sword/helper.zip");
            Touch(app, "runtime/unrelated.zip");
            if (nested) Touch(app, "old-app-root.zip");
            var before = Snapshot(root);
            Check(BibleSourceDiscovery.FindCandidates(app).SequenceEqual([bundled]),
                "The dedicated sample was combined with retained root downloads or dependency archives.");
            Check(Same(before, Snapshot(root)), "Candidate discovery changed or moved deployment files.");
        }
    }

    private static void LegacyFallbackAndAmbiguity()
    {
        var root = NewFolder();
        var app = Path.Combine(root, "app");
        Directory.CreateDirectory(app);
        Touch(root, "resources/bibles/README.txt");
        Touch(root, "resources/bibles/archive/ignored.zip");
        var oldParent = Touch(root, "old-root.zip");
        var oldApp = Touch(app, "old-app.xml");
        var legacy = BibleSourceDiscovery.FindCandidates(app);
        Check(legacy.Length == 2 && legacy.Contains(oldParent) && legacy.Contains(oldApp),
            "Legacy application/package roots were lost or one source was silently chosen.");
        var first = Touch(root, "resources/bibles/first.zip");
        var second = Touch(root, "resources/bibles/second.usx");
        var resources = BibleSourceDiscovery.FindCandidates(app);
        Check(resources.Length == 2 && resources.Contains(first) && resources.Contains(second),
            "A populated resource directory did not retain its original ambiguity.");
        var textRoot = NewFolder();
        Touch(textRoot, "ordinary-lyrics.txt");
        var vpl = Touch(textRoot, "source_vpl.TXT");
        Check(BibleSourceDiscovery.FindCandidates(textRoot).SequenceEqual([vpl]), "Ordinary lyrics became an automatic Bible candidate.");
        var absent = Path.Combine(NewFolder(), "not-created");
        Check(BibleSourceDiscovery.FindCandidates(absent).Length == 0 && !Directory.Exists(absent),
            "Looking for an absent bundle created folders or invented a source.");
    }

    private static void DevelopmentFallback()
    {
        var repository = NewFolder();
        var project = Path.Combine(repository, "src", "ScriptureCompare.App");
        var app = Path.Combine(project, "bin", "Release", "net8.0-windows");
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(project, "ScriptureCompare.App.csproj"), "<Project />");
        var source = Touch(repository, "developer-source.zip");
        Touch(app, "output-only.zip");
        Check(BibleSourceDiscovery.FindCandidates(app).SequenceEqual([source]), "The original dotnet source-root lookup changed.");
        var resource = Touch(repository, "resources/bibles/bundled.xml");
        Check(BibleSourceDiscovery.FindCandidates(app).SequenceEqual([resource]), "Development resources did not take precedence over the legacy source root.");
    }

    private static void ManagedImport()
    {
        var root = NewFolder();
        var app = Path.Combine(root, "app");
        Directory.CreateDirectory(app);
        var bundled = Path.Combine(root, "resources", "bibles", "sample_usfm.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(bundled)!);
        using (var archive = ZipFile.Open(bundled, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(archive.CreateEntry("01-GEN.usfm").Open(), new UTF8Encoding(false)))
            writer.Write("\\id GEN\n\\h Genesis\n\\c 1\n\\v 1 In the beginning, the source remains unchanged.\n");
        var original = File.ReadAllBytes(bundled);
        var profile = Path.Combine(root, "profile");
        var library = new BibleLibrary(profile);
        var candidate = BibleSourceDiscovery.FindCandidates(app).Single();
        using var prepared = library.PrepareImport(candidate);
        Check(prepared.Result.CanUse, prepared.Result.Report.ToText());
        var entry = library.CommitImport(prepared);
        var stored = Path.Combine(library.RootDirectory, "entries", (entry.StorageId ?? entry.Id).ToString("N"));
        var storedSource = Path.Combine(stored, entry.SourceFileName);
        var storedReport = Path.Combine(stored, entry.ReportFileName);
        Check(File.Exists(storedSource) && File.Exists(storedReport) && File.ReadAllBytes(storedSource).SequenceEqual(original),
            "The import did not keep its source copy and report inside the profile entry.");
        Check(File.ReadAllBytes(bundled).SequenceEqual(original) && !Directory.GetFiles(root, "*.zip").Any() && !Directory.GetFiles(app, "*.zip").Any(),
            "Import moved or rewrote the bundle or left a ZIP in a program root.");
        var loaded = library.Load(entry.Id);
        Check(loaded.CanUse && loaded.Report.SourcePath == storedSource, "The managed translation still depends on the installation resource path.");
    }

    private static string Touch(string root, string relative)
    {
        var path = Path.GetFullPath(Path.Combine(root, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "Isolated candidate fixture.");
        return path;
    }
    private static Dictionary<string, string> Snapshot(string root) => Directory.GetFiles(root, "*", SearchOption.AllDirectories)
        .ToDictionary(path => path, path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), StringComparer.OrdinalIgnoreCase);
    private static bool Same(Dictionary<string, string> left, Dictionary<string, string> right) => left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out var hash) && hash == pair.Value);
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static string NewFolder()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "ScriptureCompare.sln")))
            {
                var result = Path.Combine(directory.FullName, "tests/ScriptureCompare.App.Tests/obj/bible-source-discovery", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(result); return result;
            }
        throw new DirectoryNotFoundException();
    }
}
